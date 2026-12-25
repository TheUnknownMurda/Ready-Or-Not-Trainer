using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using Toc.Core.Game;
using Toc.Core.Unreal;

namespace Toc.Probe;

static partial class Live
{
    // ---- outils de mesure -----------------------------------------------------

    /// <summary>Assemble plusieurs photos en une planche.</summary>
    static void Sheet(string file, int columns, params string[] names)
    {
        var imgs = names.Select(n => (n, Img: Image.FromFile(Path.Combine(Dir, n + ".jpg")))).ToList();
        int w = imgs[0].Img.Width, h = imgs[0].Img.Height, rows = (imgs.Count + columns - 1) / columns;
        using var b = new Bitmap(w * columns, h * rows);
        using (var g = Graphics.FromImage(b))
        using (var f = new Font("Segoe UI", 16, FontStyle.Bold))
            for (int i = 0; i < imgs.Count; i++)
            {
                g.DrawImage(imgs[i].Img, i % columns * w, i / columns * h, w, h);
                g.DrawString(imgs[i].n, f, Brushes.Black, i % columns * w + 7, i / columns * h + 23);
                g.DrawString(imgs[i].n, f, Brushes.Yellow, i % columns * w + 5, i / columns * h + 21);
            }
        b.Save(Path.Combine(Dir, file + ".jpg"), ImageFormat.Jpeg);
        foreach (var i in imgs) i.Img.Dispose();
    }

    static GameObject Weapon() => Ask(g => ModCatalog.EquippedItem(g, g.Me));

    static int Rounds() => Ask(g =>
    {
        var w = ModCatalog.EquippedItem(g, g.Me);
        if (w.Has("Shells") && w.Get<TArrayHeader>("Shells").Num > 0) return w.Get<TArrayHeader>("Shells").Num;
        var h = w.Get<TArrayHeader>("Magazines");
        int i = w.Get<int>("MagIndex");
        return i >= 0 && i < h.Num ? g.Ue.Mem.Read<ushort>(h.Data + i * g.Ue.ArrayElementSize(P(w, "Magazines"))) : -1;
    });

    static UeProperty P(GameObject o, string name) { o.AddressOf(name, out var p); return p!; }

    /// <summary>Appuie sur la détente pendant un moment ; retourne le nombre de tirs.</summary>
    static int Shoot(int ms)
    {
        int a = Rounds();
        Tell(g => g.Do(g.Me, "PrimaryUse"));
        Sleep(ms);
        Tell(g => g.Do(g.Me, "EndPrimaryUse"));
        Sleep(180);
        return a - Rounds();
    }

    // ---- grenades -------------------------------------------------------------

    static void Stuns()
    {
        Off("god");
        string St() => Ask(g => $"étourdi={g.Me.GetBool("bRepStunned")} avec={g.Me.Get<byte>("RepStunnedWith")} mult={g.Me.Get<float>("StunMovementSpeedMultiplier"):0.00} visée bloquée={g.Me.GetBool("bStunAimLocked")} pv={g.Health.Get<float>("Resource"):0}");
        void Zap(string cls) => Tell(g => g.Do(g.Default("GameplayStatics"), "ApplyDamage", k => k.Set("DamagedActor", g.Me.Address).Set("BaseDamage", 1f)
            .Set("EventInstigator", g.Controller.Address).Set("DamageCauser", g.Me.Address).Set("DamageTypeClass", g.ClassAddress(cls))));
        var pics = new List<string>();
        foreach (string cls in new[] { "FlashThunderDamageType_C", "TaserDamage_C", "StingerDamageType", "CSGasDamageType", "PepperSprayDamageType" })
        {
            string n = cls.Replace("DamageType", "").Replace("Damage", "").Replace("_C", "");
            Zap(cls); Sleep(420); string a = St(); Photo(n + " sans", 480);
            On("nostun"); Sleep(500); string b = St(); Photo(n + " coupé", 480);
            Zap(cls); Sleep(420); string c = St(); Photo(n + " avec", 480);
            Off("nostun"); Act("heal");
            pics.AddRange([n + " sans", n + " coupé", n + " avec"]);
            P($"   {n,-14} sans : {a}\n                  puis : {b}\n                  avec : {c}");
        }
        Sheet("grenades", 3, [.. pics]);
        On("god");
    }

    static void Speed()
    {
        double Walk(int ms)
        {
            var from = Pos(); var fwd = Ask(g => new FRotator(0, g.CameraRotation.Yaw, 0).Forward); double best = 0;
            var (brake, factor) = Ask(g => (g.Movement.Get<float>("BrakingDecelerationWalking"), g.Movement.Get<float>("BrakingFrictionFactor")));
            Tell(g => { g.Movement.Set("BrakingDecelerationWalking", 0f); g.Movement.Set("BrakingFrictionFactor", 0f); });
            for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms;)
            {
                Tell(g => g.Do(g.Me, "AddMovementInput", k => k.Set("WorldDirection", fwd).Set("ScaleValue", 1f).Set("bForce", true)));
                best = Math.Max(best, Ask(g => g.Movement.Get<FVector>("Velocity").Length));
            }
            Tell(g => { g.Movement.Set("BrakingDecelerationWalking", brake); g.Movement.Set("BrakingFrictionFactor", factor); });
            Sleep(250); Tell(g => g.Teleport(g.Me, from)); Sleep(150);
            return best;
        }
        string F() => Ask(g => $"RunSpeed={g.Me.Get<float>("RunSpeed"):0} MaxWalk={g.Movement.Get<float>("MaxWalkSpeed"):0} accel={g.Movement.Get<float>("MaxAcceleration"):0}");
        double v1 = Walk(1200); string f1 = F(); On("speed", 3); Sleep(500); string f3 = F(); double v3 = Walk(1200); Off("speed"); Sleep(300); double v1b = Walk(1000);
        Check("vitesse ×3", v3 > v1 * 2 && v1b < v1 * 1.3, $"{v1:0} -> {v3:0} -> {v1b:0} cm/s ; {f1} -> {f3}");
        P("       " + Ask(g => string.Join(" ; ", g.Inventory.List("InventoryItems").Select(i => $"{i.ClassName} poids={i.Get<float>("ItemWeight"):0.0} vit={i.Get<float>("MovementSpeedMultiplier"):0.00}"))));
        On("weight", wait: 700); string fw = F(); Off("weight", 500); P($"       sans poids : {fw} ; après {F()}");
    }

    static IEnumerable<UeStruct> Chain(UeStruct? c) { for (; c is not null; c = c.Super) yield return c; }

    /// <summary>Vraie grenade jetée à mes pieds, sans puis avec le mod.</summary>
    static void Bang()
    {
        Off("god");
        string St() => Ask(g => $"étourdi={g.Me.GetBool("bRepStunned")} avec={g.Me.Get<byte>("RepStunnedWith")} aveuglé={g.Do(g.Me, "IsFlashed")?.ResultBool()} gazé={g.Do(g.Me, "IsGassed")?.ResultBool()} visée bloquée={g.Me.GetBool("bStunAimLocked")} pv={g.Health.Get<float>("Resource"):0}");
        var pics = new List<string>();
        foreach (string cls in new[] { "Grenade_Flashbang_V2_C", "Grenade_Stinger_V2_C", "Grenade_9Banger_V3_C" })
            foreach (bool on in new[] { false, true })
            {
                if (on) On("nostun"); string n = cls.Split('_')[1] + (on ? " avec" : " sans");
                string res = Ask(g =>
                {
                    var fwd = new FRotator(0, g.CameraRotation.Yaw, 0).Forward; var at = GameContext.PositionOf(g.Me) + fwd * 170;
                    var tr = new FTransform { Rotation = new(0, 0, 0, 1), Translation = at, Scale = new(1, 1, 1) }; var gs = g.Default("GameplayStatics");
                    nint made = g.Do(gs, "BeginDeferredActorSpawnFromClass", k => k.Set("WorldContextObject", g.World.Address).Set("ActorClass", g.ClassAddress(cls)).Set("SpawnTransform", tr).Set("CollisionHandlingOverride", (byte)1).Set("Owner", g.Me.Address))?.Result<nint>() ?? 0;
                    if (made == 0) return "pas créée";
                    g.Do(gs, "FinishSpawningActor", k => k.Set("Actor", made).Set("SpawnTransform", tr));
                    var o = g.O(made); o.Set("Instigator", g.Me.Address);
                    return $"{o.ClassName} Throw={g.Do(o, "Throw", k => k.Set("bLocalOnly", false).Set("bOverarmThrow", false).Set("ThrowDirection", new FVector(0, 0, -1)).Set("ThrowStart", at))?.Status}";
                });
                Sleep(450); Look(Pos() + Ask(g => new FRotator(0, g.CameraRotation.Yaw, 0).Forward) * 170 - new FVector(0, 0, 60)); Sleep(120);
                Tell(g => { foreach (var o in g.Scan(cls, true).Where(o => (GameContext.PositionOf(o) - GameContext.PositionOf(g.Me)).Length < 400 && !o.GetBool("bDetonationEffectsPlayed") && o.Ref("Owner") == g.Me && !o.GetBool("bInInventory")).Take(1)) { P($"       {o.ClassName} Detonate={g.Do(o, "Detonate")?.Status}"); } });
                string seen = "-"; int ms = 0; for (int i = 0; i < 12; i++) { Sleep(60); if (Ask(g => g.Me.GetBool("bRepStunned") || g.Me.GetBool("bStunAimLocked"))) { seen = St(); ms = i * 60; break; } }
                Sleep(150); Photo(n, 480); pics.Add(n); P($"   {n,-16} {res} ; {(seen == "-" ? "aucun effet : " + St() : $"touché à {ms} ms : {seen}")}");
                Sleep(on ? 200 : 100); if (on) Off("nostun"); else { On("nostun"); Sleep(300); Off("nostun"); Act("heal"); Sleep(2500); }
            }
        Sheet("bang", 2, [.. pics]); On("god");
    }

    /// <summary>D'où viennent le recul et la durée des gestes.</summary>
    static void Hands()
    {
        var w = Weapon();
        if (w.ClassName != "Primary_M4A1_C") { Act("give", "Primary_M4A1_C"); Sleep(3200); w = Weapon(); }
        P($"   {w.ClassName}");
        string Pat() => Ask(g => { var h = w.Get<TArrayHeader>("RecoilPattern"); return $"motif {h.Num} : {string.Join(" ", g.Ue.Mem.ReadArray<FRotator>(h.Data, Math.Min(h.Num, 8)).Select(r => $"({r.Pitch:0.00};{r.Yaw:0.00})"))} GetRecoil={g.Do(w, "GetRecoil")!.Result<FRotator>().Pitch:0.00}"; });
        string Fl() => Ask(g => string.Join(" ", new[] { "RecoilMultiplierPitch", "RecoilMultiplierYaw", "FirstShotRecoil", "VelocityRecoilMultiplier", "ADSRecoilMultiplier", "RecoilInterpSpeed", "RecoilReturnRate", "RecoilReturnPercentage", "RecoilReturnInterpSpeed", "RecoilFireStrength", "RecoilFireTime" }.Select(f => $"{f}={w.Get<float>(f):0.##}")));
        P($"   {Pat()}\n   {Fl()}"); On("norecoil"); P($"   avec : {Pat()}\n   {Fl()}");
        On("ammo"); On("auto"); M("ready").Enabled = true;
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1) Off("norecoil", 400);
            var r0 = Ask(g => g.Do(g.Controller, "GetControlRotation")!.Result<FRotator>()); Tell(g => g.Do(g.Me, "PrimaryUse")); var line = new List<string>();
            for (int i = 0; i < 10; i++) { Sleep(45); line.Add(Ask(g => { var r = g.Do(g.Controller, "GetControlRotation")!.Result<FRotator>(); var p = g.Me.Get<FRotator>("PendingRecoil"); return $"{Math.IEEERemainder(r.Pitch - r0.Pitch, 360):0.0}/{Math.IEEERemainder(r.Yaw - r0.Yaw, 360):0.0}[{p.Pitch:0.00}]"; })); }
            Tell(g => g.Do(g.Me, "EndPrimaryUse")); P($"   rafale {(pass == 0 ? "sans recul" : "normale   ")} : {string.Join(" ", line)}"); Sleep(700);
        }
        Off("auto"); Off("ammo"); Off("ready");
        var meshes = Ask(g => g.Ue.FindObjects("SkeletalMeshComponent").Select(g.O).Where(m => { nint o = g.Ue.Header(m.Address).Outer; return o == g.Me.Address || g.Inventory.List("InventoryItems").Any(i => i.Address == o); }).ToList());
        P($"   maillages : {string.Join(", ", meshes.Select(m => m.Name))}");
        void Watch(string what, Action<GameContext> act, int ms)
        {
            Tell(act); var t = Stopwatch.StartNew(); var seen = new Dictionary<string, (long, long)>();
            while (t.ElapsedMilliseconds < ms)
            {
                foreach (string x in Ask(g => meshes.Where(m => m.IsLive).Select(m =>
                {
                    var an = g.O(g.Do(m, "GetAnimInstance")?.Result<nint>() ?? 0); if (an.IsNull) return "";
                    nint mo = g.Do(an, "GetCurrentActiveMontage")?.Result<nint>() ?? 0; if (mo == 0) return "";
                    return $"{g.O(g.Ue.Header(m.Address).Outer).ClassName}/{m.Name} : {g.O(mo).Name} vitesse={g.Do(an, "Montage_GetPlayRate", k => k.Set("Montage", mo))?.Result<float>():0.0}";
                }).Where(x => x.Length > 0).ToList())) seen[x] = seen.TryGetValue(x, out var v) ? (v.Item1, t.ElapsedMilliseconds) : (t.ElapsedMilliseconds, t.ElapsedMilliseconds);
                Sleep(20);
            }
            P($"   {what} :"); foreach (var (k, v) in seen) P($"      {v.Item1,5}..{v.Item2,5} ms  {k}");
        }
        Shoot(150); Sleep(300);
        Watch("rechargement", g => g.Do(g.Me, "Reload"), 2600);
        Watch("vers le pistolet", g => g.Do(g.Me, "EquipSecondaryItem"), 1800);
        Watch("vers le fusil", g => g.Do(g.Me, "EquipPrimaryItem"), 2200);
        P($"   en main : {Weapon().ClassName}, rythmes : {Ask(g => string.Join(" ; ", g.Inventory.List("InventoryItems").Where(i => i.IsA("BaseWeapon")).Select(i => $"{i.ClassName} sortir={i.Get<float>("DrawPlayRate")} ranger={i.Get<float>("HolsterPlayRate")}")))}");
    }

    static void Quick()
    {
        if (Weapon().ClassName != "Primary_M4A1_C") { Act("give", "Primary_M4A1_C"); Sleep(3200); }
        foreach (double v in new[] { 1.0, 4.0 })
        {
            On("ammo"); M("ready").Enabled = true; Shoot(100); Off("ammo"); Shoot(100); Sleep(300);
            if (v > 1) On("reload", v);
            Tell(g => g.Do(g.Me, "Reload")); var t = Stopwatch.StartNew(); string last = "";
            while (t.ElapsedMilliseconds < 2600)
            {
                string x = Ask(g =>
                {
                    var to = g.O(g.Inventory.Ref("LatestItemChangeRequest.ToItem").Address); var w = ModCatalog.EquippedItem(g, g.Me);
                    string A(GameObject m) { var an = g.O(g.Do(m, "GetAnimInstance")?.Result<nint>() ?? 0); if (an.IsNull) return "sans anim"; nint mo = g.Do(an, "GetCurrentActiveMontage")?.Result<nint>() ?? 0; return mo == 0 ? "-" : $"{g.O(mo).Name} ×{g.Do(an, "Montage_GetPlayRate", k => k.Set("Montage", mo))?.Result<float>():0.0}"; }
                    return $"ToItem={to.ClassName} en main={w.ClassName} recharge={w.GetBool("bReloading")}/{to.GetBool("bReloading")} corps={A(g.Me.Ref("Mesh1P"))} arme={A(w.Ref("ItemMesh"))}";
                });
                if (x != last) P($"   ×{v} {t.ElapsedMilliseconds,5} ms {last = x}"); Sleep(15);
            }
            if (v > 1) Off("reload"); Sleep(500);
        }
        Off("ready");
    }

    static void Effects()
    {
        string Fx() => Ask(g =>
        {
            var pp = g.Scan("PlayerPostProcessing", true).First(x => x.Ref("OwningCharacter") == g.Me); nint at = pp.AddressOf("PostProcessEffects", out _); var h = g.Ue.Mem.Read<TArrayHeader>(at);
            return string.Join(" ", Enumerable.Range(0, Math.Min(h.Num, 40)).Select(i => { nint e = h.Data + i * 0x28; return $"{g.Ue.NameAt(e + 4)}={(g.Ue.Mem.Read<byte>(e) & 1)}{(g.Ue.Mem.Read<byte>(e + 0x20) & 1)}"; }));
        });
        P($"   repos : {Fx()}");
        var pps = Ask(g => g.Scan("PlayerPostProcessing", true).First(x => x.Ref("OwningCharacter") == g.Me)); Off("god"); var pics = new List<string>();
        foreach (string f in new[] { "StartFlashbangEffect", "StartGasEffect", "StartTaserEffect", "StartStingerEffect", "StartPeppersprayEffect", "StartInjuryEffects", "StartBleedingEffect", "StartHeartbeatEffect" })
        {
            string n = f[5..].Replace("Effects", "").Replace("Effect", ""); static string Lit(string x) => string.Join(" ", x.Split(' ').Where(y => y.EndsWith("=11")).Select(y => y[..^3]).Except(["Mask", "WeaponHighlight"]));
            Tell(g => g.Do(pps, f, k => { if (k.Function.Param("DamageCauser") is not null) k.Set("DamageCauser", g.Controller.Address); })); Sleep(200); string a = Lit(Fx()); Photo(n + " a", 480); On("nostun"); On("clearview"); Sleep(150); string b = Lit(Fx()); Photo(n + " b", 480); Off("nostun"); Off("clearview");
            Check(n, a.Length > 0 && b.Length == 0, $"actif : [{a}] puis [{b}]"); pics.AddRange([n + " a", n + " b"]);
        }
        Sheet("effets", 4, [.. pics]); On("god");
    }

    /// <summary>Dispersion réelle : fusil à pompe à 12 m, plombs qui touchent.</summary>
    static void Pellets()
    {
        if (!Ask(g => ModCatalog.EquippedItem(g, g.Me).Has("Shells"))) { Act("give", "Primary_Benelli_M4_C"); Sleep(3000); }
        M("ready").Enabled = true; On("freeze"); Act("tp_save");
        float Hit(string t, int index, double at)
        {
            if (Ask(g => Free(g.Suspects()).Count) <= index) { Act("reinforce"); Sleep(1500); }
            var c = Ask(g => Free(g.Suspects()).Skip(index).First()); Tell(g => g.Do(c, "ResetHealth")); Sleep(350);
            Tell(g => { var d = GameContext.PositionOf(g.Me) + new FRotator(0, g.CameraRotation.Yaw, 0).Forward * at; g.Teleport(c, ModCatalog.FloorNear(g, d, 200, 300) is { } f ? f + new FVector(0, 0, 92) : d); }); Sleep(250);
            Look(Ask(_ => GameContext.PositionOf(c)) + new FVector(0, 0, 15)); Sleep(250); float a = Hp(c); int n = Shoot(60); Sleep(250); float b = Hp(c);
            P($"       {t,-14} {a:0} -> {b:0} ({n} tir de {Ask(g => ModCatalog.EquippedItem(g, g.Me).Get<float>("Damage")):0} à {Ask(g => (GameContext.PositionOf(c) - GameContext.PositionOf(g.Me)).Length) / 100:0.0} m, {Ask(g => ModCatalog.EquippedItem(g, g.Me).ClassName)})");
            Tell(g => g.Teleport(c, GameContext.PositionOf(c) + new FVector(0, 0, 0) + new FRotator(0, g.CameraRotation.Yaw + 90, 0).Forward * 400)); return a - b;
        }
        double far = 1100; float d1 = Hit("normal", 0, far); On("nospread", wait: 200); float d2 = Hit("précis", 1, far); Off("nospread"); Check("tir précis (plombs)", d2 > d1, $"{d1:0} -> {d2:0} de dégâts à 11 m");
        Off("ready"); Off("freeze"); Act("refill");
    }

    /// <summary>Armes et orientation de chaque suspect : ceux du niveau et ceux que l'outil a ajoutés.</summary>
    static void Armed()
    {
        P(Ask(g => string.Join("\n", g.Suspects().Select(c =>
        {
            var to = GameContext.PositionOf(g.Me) - GameContext.PositionOf(c);
            double turn = Math.IEEERemainder(Math.Atan2(to.Y, to.X) * 180 / Math.PI - c.Ref("RootComponent").Get<FRotator>("RelativeRotation").Yaw, 360);
            var inv = c.Ref("InventoryComp");
            return $"   {c.Name} à {to.Length / 100:0} m, tourné de {turn:0}°, pv={Hp(c):0} rendu={c.GetBool("bSurrendered")} menotté={c.GetBool("bArrestComplete")} hors combat={GameContext.IsDown(c)} ; objets=[{string.Join(",", inv.List("InventoryItems").Select(i => i.ClassName))}] en main={ModCatalog.EquippedItem(g, c).ClassName} ; inventaire={inv.ClassName}";
        }))));
    }

    /// <summary>Chaque modèle de suspect, avec et sans déplacement juste après sa naissance : lesquels ont une arme ?</summary>
    static void Rearm()
    {
        On("passive");
        var born = new List<(string What, GameObject Who)>();
        foreach (var row in Ask(g => Spawner.Rows(g).Where(r => r.IsSuspect).ToList()))
        {
            GameObject Last() => Ask(g => g.Suspects().Last());
            Tell(g => { if (Spawner.Points(g, GameContext.PositionOf(g.Me), 1200).FirstOrDefault() is { Ue: not null } p) born.Add(($"{row.Name} sur place", Spawner.Spawn(g, row, p))); });
            Act("spawn", row.Name); born.Add(($"{row.Name} déplacé", Last()));
        }
        foreach (int wait in new[] { 300, 1500, 3000 })
        {
            Sleep(wait);
            P($"   après {wait} ms de plus");
            foreach (var (what, who) in born) P(Ask(g => $"      {what,-36} {who.Name} objets=[{string.Join(",", who.Ref("InventoryComp").List("InventoryItems").Select(i => i.ClassName))}] à {(GameContext.PositionOf(who) - GameContext.PositionOf(g.Me)).Length / 100:0} m"));
        }
        Off("passive");
    }

    /// <summary>Un suspect ajouté pendant « Figer » reçoit-il quand même son arme ?</summary>
    static void Cold()
    {
        On("passive"); On("freeze", wait: 600);
        var row = Ask(g => Spawner.Rows(g).First(r => r.IsSuspect)); var born = new List<GameObject>();
        for (int i = 0; i < 3; i++) { Act("spawn", row.Name); born.Add(Ask(g => g.Suspects().Last())); Sleep(250); }
        string Bag() => Ask(g => string.Join(" ", born.Select(c => $"[{string.Join(",", c.Ref("InventoryComp").List("InventoryItems").Select(i => i.ClassName))}] ×{c.Get<float>("CustomTimeDilation"):0.####}")));
        Sleep(500); P($"   peu après : {Bag()}"); Sleep(4000); string cold = Bag(); P($"   figés     : {cold}");
        Check("arme reçue pendant « Figer »", !cold.Contains("[]"), ""); Off("freeze", 3000); P($"   relâchés  : {Bag()}"); Off("passive");
    }

    static void Spawns()
    {
        P(Ask(g => $"   {g.Scan("AISpawn", fresh: true).Count} points, {Spawner.Points(g, default, 0).Count(p => p.Ref("SpawnedCharacter").IsNull)} libres ; {Spawner.Rows(g).Count(r => r.IsSuspect)} suspects et {Spawner.Rows(g).Count(r => !r.IsSuspect)} civils au choix"));
        P($"       {Ask(g => string.Join(", ", Spawner.Rows(g).Select(r => r.Label)))}");
        Fragile(); On("freeze"); On("passive");
        Tell(g => { if (ModCatalog.FloorNear(g, GameContext.PositionOf(g.Me)) is { } f) g.Teleport(g.Me, f + new FVector(0, 0, 95)); });
        var rows = Ask(g => Spawner.Rows(g).ToList());
        foreach (var row in new[] { rows.First(r => r.IsSuspect), rows.First(r => !r.IsSuspect) })
        {
            int a = Ask(g => g.State.List("AllReadyOrNotCharacters").Count); Act("spawn", row.Name); Sleep(700);
            var (n, near) = Ask(g => (g.State.List("AllReadyOrNotCharacters").Count, g.Suspects().Concat(g.Civilians()).OrderBy(c => (GameContext.PositionOf(c) - GameContext.PositionOf(g.Me)).Length).First()));
            Check($"apparition {row.Name}", n == a + 1, Ask(g => $"{a} -> {n} personnages ; le plus proche {near.ClassName} à {(GameContext.PositionOf(near) - GameContext.PositionOf(g.Me)).Length / 100:0.0} m, pv={Hp(near)} objets=[{string.Join(",", near.Ref("InventoryComp").List("InventoryItems").Select(i => i.ClassName))}]"));
            Photo("né " + row.Name, 960); Fragile();
        }
        int b = Ask(g => g.Suspects().Count); Act("reinforce"); Sleep(1500); int d = Ask(g => g.Suspects().Count);
        Check("renforts", d == b + 5, $"suspects {b} -> {d}, à {Ask(g => string.Join(", ", g.Suspects().TakeLast(5).Select(c => $"{(GameContext.PositionOf(c) - GameContext.PositionOf(g.Me)).Length / 100:0} m")))}"); Fragile();
        Act("order_fallin"); Off("freeze"); Off("passive"); Sleep(4000); Check("le jeu tient avec l'escouade en formation", s.Link == Link.Connected, $"objectifs : {string.Join(" ; ", s.Snapshot.Objectives.Select(o => o.Label))}");
    }

    static void Swaps()
    {
        foreach (double v in new[] { 1.0, 4.0 })
        {
            if (v > 1) On("quickswap");
            foreach (string f in new[] { "EquipSecondaryItem", "EquipPrimaryItem" })
            {
                Tell(g => g.Do(g.Me, f)); var t = Stopwatch.StartNew(); string last = "";
                while (t.ElapsedMilliseconds < 2300)
                {
                    string x = Ask(g =>
                    {
                        var to = g.Inventory.Ref("LatestItemChangeRequest.ToItem"); var from = g.Inventory.Ref("LatestItemChangeRequest.FromItem");
                        string A(GameObject an) { if (an.IsNull) return "sans"; nint mo = g.Do(an, "GetCurrentActiveMontage")?.Result<nint>() ?? 0; return mo == 0 ? "-" : $"{g.O(mo).Name.Replace("_Montage", "")}×{g.Do(an, "Montage_GetPlayRate", k => k.Set("Montage", mo))?.Result<float>():0.0}"; }
                        return $"{from.ClassName}->{to.ClassName} fini={g.Inventory.GetBool("LatestItemChangeRequest.bIsComplete")} équipe={g.Do(g.Inventory, "IsEquippingItem")!.ResultBool()} bloque={g.Do(g.Inventory, "IsAnyBlockingAnimationPlaying")!.ResultBool()} 1P={A(g.Me.Ref("Mesh1P.AnimScriptInstance").IsNull ? g.Me.Ref("Mesh1P").Ref("AnimScriptInstance") : g.Me.Ref("Mesh1P.AnimScriptInstance"))} 3P={A(g.Me.Ref("Mesh").Ref("AnimScriptInstance"))} neuf={A(to.Ref("ItemMesh").Ref("AnimScriptInstance"))} ancien={A(from.Ref("ItemMesh").Ref("AnimScriptInstance"))}";
                    });
                    if (x != last) P($"   ×{v} {t.ElapsedMilliseconds,5} ms {last = x}"); Sleep(10);
                }
            }
            if (v > 1)
            {
                M("ready").Enabled = true; Tell(g => g.Do(g.Me, "EquipSecondaryItem")); Sleep(180); int n = Shoot(80); Check("tirer aussitôt après", n == 1, $"{n} tir avec {Weapon().ClassName} 0,2 s après le changement"); Photo("swap", 800);
                Act("refill"); Tell(g => g.Do(g.Me, "EquipPrimaryItem")); Sleep(400); Off("ready"); Off("quickswap");
            }
        }
    }

    static void Formula()
    {
        float Mw() => Ask(g => g.Movement.Get<float>("MaxWalkSpeed")); float m0 = Mw(); P($"   MaxWalk={m0}");
        void Try(GameObject o, string f, float v) { float old = Ask(_ => o.Get<float>(f)); Tell(_ => o.Set(f, v)); Sleep(220); float m = Mw(); Tell(_ => o.Set(f, old)); Sleep(120); P($"   {(m == m0 ? "      " : "  >>> ")}{o.ClassName}.{f} {old:0.###} -> {v} : MaxWalk {m:0}"); }
        var me = Ask(g => g.Me);
        foreach (string f in new[] { "StunMovementSpeedMultiplier", "ForwardStrafeSpeedMultiplier", "BackwardStrafeSpeedMultiplier", "SideStrafeSpeedMultiplier", "LeanSpeedMultiplier", "HitSpeedMultiplier", "SlowDownSpeedMultiplier", "WalkSpeedRampMultiplier", "WalkSpeedMultiplier", "CurrentRunSpeedPercent", "MaxRunSpeedPercent", "LastSetRunSpeed" }) Try(me, f, 0.5f);
        foreach (var i in Ask(g => g.Inventory.List("InventoryItems")).Take(6)) { Try(i, "ItemWeight", 40f); Try(i, "MovementSpeedMultiplier", 0.5f); }
        foreach (string k in Ask(g => Chain(g.Me.Class).SelectMany(c => c.Props.Values).Where(p => p.Type == "FloatProperty" && (p.Name.Contains("Speed") || p.Name.Contains("Weight") || p.Name.Contains("Encumb"))).Select(p => p.Name).Distinct().ToList())) P($"       {k} = {Ask(g => g.Me.Get<float>(k)):0.###}");
    }

    // ---- arsenal --------------------------------------------------------------

    static void Give()
    {
        var o = Ask(g => M("give").Options!(g));
        P($"   {o.Count} objets : {string.Join(" | ", o.Take(400).Select(x => x.Id))}");
    }

    static void Arsenal()
    {
        string first = Weapon().ClassName;
        var o = Ask(g => M("give").Options!(g));
        string rifle = "Primary_M4A1_C"; Check("liste d'objets", o.Count > 50, $"{o.Count}");
        Act("give", rifle); Sleep(3200);
        var w = Weapon(); Check("recevoir une arme", w.ClassName == rifle, $"{first} -> {w.ClassName}"); Photo("arme", 1000);
        string Info() => Ask(g => { var x = ModCatalog.EquippedItem(g, g.Me); return $"mode={x.Get<byte>("CurrentFireMode")} cadence={x.Get<float>("FireRate"):0.000} dégâts={x.Get<float>("Damage"):0} projectiles={x.Get<int>("SpawnProjectileCount")} lowready={g.Me.GetBool("bLowReady")}"; });
        P($"       {Info()} balles={Rounds()}");
        M("ready").Enabled = true; Sleep(400);
        int a = Shoot(120), b = Shoot(700); P($"       tirs : 120 ms -> {a}, 700 ms -> {b}, {Info()}");
        On("ammo"); int c = Shoot(500); Off("ammo"); Check("munitions infinies", c == 0 && b > 0, $"{c} balle consommée (sans : {b})");
        Act("refill"); Sleep(200); int full = Rounds(); Check("tout recharger", full >= 20, $"{full} balles");
        On("auto"); int d = Shoot(700); Check("tout en automatique", d > 3, $"{d} tirs en 0,7 s"); Act("refill");
        On("firerate", 3); int e = Shoot(700); Off("firerate"); Check("cadence ×3", e > d * 1.6, $"{d} -> {e} tirs en 0,7 s"); Act("refill"); Sleep(100);
        // recul : écart de visée pendant une rafale
        double Kick()
        {
            var r0 = Ask(g => g.Do(g.Controller, "GetControlRotation")!.Result<FRotator>()); Tell(g => g.Do(g.Me, "PrimaryUse")); double m = 0;
            for (int i = 0; i < 12; i++) { Sleep(50); var r = Ask(g => g.Do(g.Controller, "GetControlRotation")!.Result<FRotator>()); double dp = Math.IEEERemainder(r.Pitch - r0.Pitch, 360), dy = Math.IEEERemainder(r.Yaw - r0.Yaw, 360); m = Math.Max(m, Math.Sqrt(dp * dp + dy * dy)); }
            Tell(g => g.Do(g.Me, "EndPrimaryUse")); Sleep(700); Act("refill"); return m;
        }
        double k1 = Kick(); On("norecoil"); double k2 = Kick(); Off("norecoil"); Check("sans recul", k2 < k1 * 0.25, $"{k1:0.00}° -> {k2:0.00}°");
        double Spread() => Ask(g => { var x = ModCatalog.EquippedItem(g, g.Me); var s1 = x.Get<FRotator>("PendingSpread"); return Math.Abs(s1.Pitch) + Math.Abs(s1.Yaw); });
        On("nospread"); Shoot(300); double sp = Spread(); Off("nospread"); Shoot(300); Check("tir précis", sp < 0.001, $"dispersion {sp:0.000} (sans : {Spread():0.000})"); Act("refill");
        Off("auto"); P($"       après : {Info()}");
        // rechargement
        double Reload()
        {
            Shoot(300); Sleep(300); var st = Ask(g => g.Do(g.Me, "Reload")?.Status); var t = Stopwatch.StartNew(); bool seen = false; string how = "";
            while (t.ElapsedMilliseconds < 7000)
            {
                var (a1, a2) = Ask(g => (ModCatalog.EquippedItem(g, g.Me).GetBool("bReloading"), g.Do(g.Me, "IsReloading")!.ResultBool())); bool on = a1 || a2;
                if (on && !seen) how = $"bReloading={a1} IsReloading={a2} à {t.ElapsedMilliseconds} ms"; if (on) seen = true; else if (seen) break; if (!seen && t.ElapsedMilliseconds > 1200) break; Sleep(15);
            }
            P($"       Reload {st} {how} balles={Rounds()}"); return seen ? t.Elapsed.TotalSeconds : -1;
        }
        double r1 = Reload(); Sleep(400); On("reload", 4); double r4 = Reload(); Off("reload"); Check("rechargement ×4", r1 > 0 && r4 > 0 && r4 < r1 * 0.6, $"{r1:0.00} s -> {r4:0.00} s");
        double Swap()
        {
            Tell(g => g.Do(g.Me, "EquipSecondaryItem")); var t = Stopwatch.StartNew(); bool seen = false;
            while (t.ElapsedMilliseconds < 5000) { bool on = Ask(g => g.Do(g.Inventory, "IsEquippingItem")!.ResultBool() || g.Do(g.Inventory, "IsAnyBlockingAnimationPlaying")!.ResultBool()); if (on) seen = true; else if (seen || t.ElapsedMilliseconds > 1500) break; Sleep(10); }
            double x = t.Elapsed.TotalSeconds; Sleep(900); Tell(g => g.Do(g.Me, "EquipPrimaryItem")); Sleep(2200); return x;
        }
        double h1 = Swap(); On("quickswap", wait: 200); double h4 = Swap(); Off("quickswap"); Check("changement instantané", h4 < h1 * 0.5, $"{h1:0.00} s -> {h4:0.00} s");
        Off("ready");
        foreach (string id in new[] { "pierce", "cuffs", "weight" })
        {
            string V() => Ask(g => id switch
            {
                "pierce" => $"{ModCatalog.EquippedItem(g, g.Me).GetBool("bArmorPiercing")} {ModCatalog.EquippedItem(g, g.Me).Get<float>("PenetrationDistance"):0}",
                "cuffs" => string.Join(",", g.Inventory.List("InventoryItems").Where(i => i.IsA("Zipcuffs")).Select(i => i.Get<float>("ArrestTime").ToString("0.00"))),
                _ => string.Join(",", g.Inventory.List("InventoryItems").Select(i => i.Get<float>("ItemWeight").ToString("0.0"))),
            });
            string v0 = V(); On(id); string v1 = V(); Off(id); Check(id, v0 != v1 && V() == v0, $"{v0} -> {v1} -> {V()}");
        }
    }

    // ---- suspects et civils ------------------------------------------------------


    /// <summary>Endort l'escouade : sinon elle tire sur les cibles et fausse les mesures.</summary>
    static void Hush(bool on) => Tell(g =>
    {
        foreach (var c in g.Squad()) { c.Set("CustomTimeDilation", on ? 0.0001f : 1f); c.Ref("Controller").SetBool("bStopDecisionMaking", on); }
    });

    /// <summary>Vise la poitrine jusqu'à ce que la caméra y soit vraiment, et retourne l'écart restant en degrés.</summary>
    static double Aim(GameObject c)
    {
        double off = 99;
        for (int i = 0; i < 12 && off > 0.3; i++)
        {
            var chest = Ask(g => Bone(g, c, "pelvis") + new FVector(0, 0, 32));
            Look(chest); Sleep(90);
            off = Ask(g => { var d = chest - g.CameraPosition; return Math.Acos(Math.Clamp(d.Dot(g.CameraRotation.Forward) / d.Length, -1, 1)) * 180 / Math.PI; });
        }
        return off;
    }

    static FVector Bone(GameContext g, GameObject c, string name) =>
        g.Do(c.Ref("Mesh"), "GetSocketLocation", k => k.Set("InSocketName", (long)g.Ue.FindNameIndex(name)))?.Result<FVector>() ?? GameContext.PositionOf(c);

    static void Bones()
    {
        P(Ask(g =>
        {
            var c = g.Suspects().First(GameContext.IsActive); var mesh = c.Ref("Mesh");
            int n = g.Do(mesh, "GetNumBones")?.Result<int>() ?? 0;
            var names = Enumerable.Range(0, Math.Min(n, 60)).Select(i => g.Ue.Name(g.Do(mesh, "GetBoneName", k => k.Set("BoneIndex", i))!.Result<int>()));
            return $"   {n} os : {string.Join(",", names)}\n   centre {GameContext.PositionOf(c)} bassin {Bone(g, c, "pelvis")} cou {Bone(g, c, "neck")}";
        }));
    }

    /// <summary>Où sont vraiment le corps, les os et la caméra quand je vise une cible figée ?</summary>
    static void Target()
    {
        On("freeze", wait: 500);
        for (int k = 0; k < 3; k++)
        {
            var c = Ask(g => Free(g.Suspects()).Where(x => !x.GetBool("bSurrendered")).Skip(k).First());
            string Spot(string t) => Ask(g => $"   {t} acteur z={GameContext.PositionOf(c).Z:0} bassin z={Bone(g, c, "pelvis").Z:0} cou z={Bone(g, c, "neck").Z:0} maillage z={Bone(g, c, "Root").Z:0} ; caméra z={g.CameraPosition.Z:0} tangage={g.CameraRotation.Pitch:0} ; demi-hauteur={c.Ref("CapsuleComponent").Get<float>("CapsuleHalfHeight"):0} moi z={GameContext.PositionOf(g.Me).Z:0}");
            P(Spot("avant   ")); Tell(g => ModCatalog.Gather(g, [c], GameContext.PositionOf(g.Me), g.CameraRotation.Yaw, 300)); Sleep(300); P(Spot("déplacé "));
            double off = Aim(c); P(Spot($"visé {off:0.0}")); Photo($"cible {k}", 960);
            Tell(g => g.Teleport(c, GameContext.PositionOf(g.Me) + new FRotator(0, g.CameraRotation.Yaw + 180, 0).Forward * 900));
        }
        Off("freeze");
    }

    /// <summary>Un tir sur un suspect figé placé à 3 m ; renvoie les points de vie perdus.</summary>
    static float Hit(string t, bool photo = false, double dist = 300, FVector? at = null)
    {
        if (Ask(g => Free(g.Suspects()).Count) < 5) { Act("reinforce"); Sleep(2000); }
        Tell(g => { foreach (var x in g.Suspects()) if (!GameContext.IsDown(x)) g.Do(x, "ResetHealth"); });
        var c = Ask(g => Free(g.Suspects()).OrderBy(x => x.GetBool("bSurrendered")).ThenByDescending(x => (GameContext.PositionOf(x) - GameContext.PositionOf(g.Me)).Length).First());
        Tell(g => ModCatalog.Gather(g, [c], GameContext.PositionOf(g.Me), g.CameraRotation.Yaw, dist)); if (at is { } spot) Tell(g => g.Teleport(c, spot)); Sleep(250);
        float a = Hp(c); double off = Aim(c); if (photo) Photo($"cible {t}", 960);
        float Zone() => Ask(g => ModCatalog.EquippedItem(g, g.Me).Get<float>("CurrentAmmoType.UpperBodyDamageMultiplier"));
        float z0 = Zone(); int n = Shoot(60); Sleep(200); float b = Hp(c), z1 = Zone();
        P($"       {t,-22} {a:0} -> {b:0} (zone {z0}/{z1}, {n} tir, visée à {off:0.0}°, {Ask(g => ModCatalog.EquippedItem(g, g.Me).ClassName)}, brut {Ask(_ => c.Get<float>("LastDamageEvent.RawDamage")):0.#}, final {Ask(_ => c.Get<float>("LastDamageEvent.FinalDamage")):0.#}, état {Ask(_ => c.Ref("CharacterHealth").Get<byte>("HealthStatus"))})");
        Tell(g => g.Teleport(c, GameContext.PositionOf(g.Me) + new FRotator(0, g.CameraRotation.Yaw + 180, 0).Forward * 900)); return a - b;
    }

    static readonly string[] Slots = ["EquipPrimaryItem", "EquipSecondaryItem"];

    static void Ammo()
    {
        // d'où viennent les dégâts : fiche de munition, copie portée par l'arme ou courbe de distance ?
        On("freeze"); Act("refill"); M("ready").Enabled = true;
        string[] parts = ["Head", "UpperBody", "LowerBody", "Arm", "Hand", "Leg", "Foot"];
        foreach (string slot in Slots)
        {
            Tell(g => g.Do(g.Me, slot)); Sleep(2300);
            var w = Ask(g => ModCatalog.EquippedItem(g, g.Me)); const int Curve = 0xD30;
            P(Ask(g => $"   {w.ClassName} : arme {w.Get<float>("Damage")}, munition {w.Get<float>("CurrentAmmoType.Damage")}, points de courbe {g.Ue.Mem.Read<int>(w.Address + Curve + 0x78)} / externe {g.Ue.Mem.Read<long>(w.Address + Curve + 0x80):x}, zones {string.Join(" ", parts.Select(x => w.Get<float>($"CurrentAmmoType.{x}DamageMultiplier")))}"));
            Hit("témoin");
            float d = Ask(_ => w.Get<float>("CurrentAmmoType.Damage")); Tell(_ => w.Set("CurrentAmmoType.Damage", d * 3)); Hit("munition de l'arme ×3"); P($"       après le tir : {Ask(_ => w.Get<float>("CurrentAmmoType.Damage"))}"); Tell(_ => w.Set("CurrentAmmoType.Damage", d));
            var z = Ask(_ => parts.Select(x => w.Get<float>($"CurrentAmmoType.{x}DamageMultiplier")).ToArray());
            Tell(_ => { for (int i = 0; i < parts.Length; i++) w.Set($"CurrentAmmoType.{parts[i]}DamageMultiplier", z[i] * 3); }); Hit("zones de l'arme ×3"); P($"       après le tir : {Ask(_ => w.Get<float>("CurrentAmmoType.UpperBodyDamageMultiplier"))}");
            Tell(_ => { for (int i = 0; i < parts.Length; i++) w.Set($"CurrentAmmoType.{parts[i]}DamageMultiplier", z[i]); });
        }
        Tell(g => g.Do(g.Me, "EquipPrimaryItem")); Off("ready"); Off("freeze");
    }

    static void Dose()
    {
        On("freeze"); Act("refill"); M("ready").Enabled = true; Tell(g => g.Do(g.Me, "EquipPrimaryItem")); Sleep(2300);
        string Z() { int n = Rounds(); return Ask(g => { var w = ModCatalog.EquippedItem(g, g.Me); return $"zone {w.Get<float>("CurrentAmmoType.UpperBodyDamageMultiplier")}, chargeur {w.Get<int>("MagIndex")}, {n} coups"; }); }
        foreach (double f in new[] { 1, 0, 3, 0, 0.5, 3 })
        {
            if (f == 1) Off("damage"); else On("damage", f);
            P($"       avant : {Z()}"); float d = Hit($"×{f}"); P($"       après : {Z()} -> {d:0} points");
        }
        Off("damage"); Off("ready"); Off("freeze");
    }

    /// <summary>Tire une fois dans une direction et mesure l'écart entre les impacts laissés au mur.</summary>
    static (int Count, int Same, double Size) Holes(FVector eye, double pitch, double yaw)
    {
        // les effets d'impact sont recyclés : ceux qui ont bougé pendant le tir marquent les points touchés
        Dictionary<nint, FVector> Effects() => Ask(g => g.Ue.FindObjects("ImpactEffect").ToDictionary(o => o, o => GameContext.PositionOf(g.O(o))));
        Look(eye + new FRotator(pitch, yaw, 0).Forward * 1000); Sleep(900); var before = Effects(); int n = Shoot(60); Sleep(300);
        var at = Effects().Where(p => !before.TryGetValue(p.Key, out var o) || (o - p.Value).Length > 0.01).Select(p => p.Value).Where(p => (p - eye).Length > 150).ToList();
        double size = at.SelectMany(p => at.Select(q => (p - q).Length)).DefaultIfEmpty().Max();
        P($"       {yaw}° : {n} tir, {at.Count} impacts, écart max {size:0.0} cm : {string.Join(" ", at.Take(9).Select(p => $"({p.X:0},{p.Y:0},{p.Z:0})"))}");
        return (at.Count, at.Select(p => at.Count(q => (p - q).Length < 1)).DefaultIfEmpty().Max(), size);
    }

    static void Far()
    {
        // gerbe de plombs sur les murs, avec et sans le tir précis
        Act("refill"); M("ready").Enabled = true; Tell(g => g.Do(g.Me, "EquipPrimaryItem")); Sleep(2300);
        var eye = Ask(g => g.CameraPosition); double[] yaws = [45, 105, 240]; var free = yaws.Select(y => Holes(eye, 2, y)).ToList();
        On("nospread"); var tight = yaws.Select(y => Holes(eye, 5, y)).ToList(); Off("nospread"); Off("ready");
        string Same(List<(int Count, int Same, double Size)> l) => string.Join(" ", l.Select(x => $"{x.Same}/{x.Count}"));
        Check("tir précis au fusil à pompe", tight.Sum(x => x.Same) > tight.Sum(x => x.Count) * 0.8 && free.Sum(x => x.Same) < free.Sum(x => x.Count) * 0.5, $"plombs au même point : {Same(free)} -> {Same(tight)}");
    }

    static void Walls()
    {
        On("freeze"); Act("refill"); M("ready").Enabled = true; Tell(g => g.Do(g.Me, "EquipSecondaryItem")); Sleep(2300);
        var walls = Ask(g =>
        {
            var l = new List<(FVector At, string What)>(); var eye = g.CameraPosition;
            for (int yaw = 0; yaw < 360; yaw += 15)
            {
                var dir = new FRotator(0, yaw, 0).Forward;
                if (ModCatalog.Trace(g, eye, eye + dir * 1500) is { } h && (h.Point - eye).Length > 200)
                    l.Add((new FVector(h.Point.X, h.Point.Y, GameContext.PositionOf(g.Me).Z) + dir * 110, $"{yaw}° à {(h.Point - eye).Length / 100:0.0} m"));
            }
            return l;
        });
        P($"   {walls.Count} obstacles : {string.Join(" ; ", walls.Select(x => x.What))}");
        int ok = 0, n = 0;
        foreach (var (at, what) in walls.Where((_, i) => i % Math.Max(1, walls.Count / 4) == 0).Take(4))
        {
            float a = Hit($"derrière {what}", false, 300, at); On("pierce"); float b = Hit("  perforantes", false, 300, at); Off("pierce"); n++; if (b > a) ok++;
        }
        Check("balles perforantes", ok > 0, $"{ok}/{n} obstacles traversés avec plus de force"); Off("ready"); Off("freeze");
    }

    static void Bullets()
    {
        On("freeze"); Act("refill"); M("ready").Enabled = true;
        foreach (string slot in Slots)
        {
            Tell(g => g.Do(g.Me, slot)); Sleep(2300); string w = slot == "EquipPrimaryItem" ? "long" : "poing";
            float d1 = Hit("témoin " + w, true); On("damage", 0); float d0 = Hit("dégâts ×0 " + w); On("damage", 3); float d3 = Hit("dégâts ×3 " + w, true); Off("damage");
            On("pellets", 4); float p4 = Hit("4 projectiles " + w); Off("pellets");
            Check($"dégâts ({w})", d1 > 0 && d0 == 0 && d3 > d1, $"×1 : {d1:0}, ×0 : {d0:0}, ×3 : {d3:0}"); Check($"projectiles ×4 ({w})", p4 > d1, $"{d1:0} -> {p4:0}");
        }
        Tell(g => g.Do(g.Me, "EquipPrimaryItem"));
        Off("ready"); Off("freeze");
    }

    static void People()
    {
        List<GameObject> Su() => Ask(g => Free(g.Suspects()));
        List<GameObject> Ci() => Ask(g => Free(g.Civilians()));
        string Pool() => $"{Su().Count} suspects, {Ci().Count} civils libres";
        P($"   {Pool()}");
        FVector[] At(List<GameObject> l) => Ask(_ => l.Select(GameContext.PositionOf).ToArray());
        On("freeze", wait: 600); var l0 = Su().Concat(Ci()).ToList(); var a = At(l0); Sleep(1200); var b = At(l0); double moved = a.Zip(b, (x, y) => (x - y).Length).DefaultIfEmpty().Max();
        Check("figer", moved < 2, $"déplacement max {moved:0.0} cm, dilatation {Ask(_ => l0[0].Get<float>("CustomTimeDilation"))}"); Off("freeze", 300);
        P($"       relâché : dilatation {Ask(_ => l0[0].Get<float>("CustomTimeDilation"))}");
        On("ai_speed", 0.5); Check("vitesse IA", Ask(_ => l0.All(c => Math.Abs(c.Get<float>("CustomTimeDilation") - 0.5) < 0.01)), ""); Off("ai_speed");
        On("ai_size", 0.5, 900); Check("taille IA", Ask(_ => l0.All(c => Math.Abs(c.Ref("RootComponent").Get<FVector>("RelativeScale3D").Z - 0.5) < 0.01)), ""); Off("ai_size", 400);
        Check("taille IA remise", Ask(_ => l0.All(c => Math.Abs(c.Ref("RootComponent").Get<FVector>("RelativeScale3D").Z - 1) < 0.01)), "");
        On("passive", wait: 500);
        Act("gather_suspects"); Sleep(500); var me = Pos(); var s1 = Su(); double far = At(s1).Select(p => (p - me).Length).DefaultIfEmpty().Max(); Check("amener suspects", far < 600, $"le plus loin à {far / 100:0.0} m"); Photo("suspects", 1000);
        Sleep(1500); int hunting = Ask(g => g.Me.List("AITrackingMe").Count); Check("pacifiques", hunting == 0, $"{hunting} me visent"); Off("passive");
        Act("gather_civilians"); Sleep(500); far = At(Ci()).Select(p => (p - me).Length).DefaultIfEmpty().Max(); Check("amener civils", far < 600, $"le plus loin à {far / 100:0.0} m");
        var opts = Ask(g => M("spawn").Options!(g)); P($"   {opts.Count} apparitions possibles : {string.Join(", ", opts.Take(12).Select(x => x.Label))}");
        int n0 = Ask(g => g.Suspects().Count), c0 = Ask(g => g.Civilians().Count);
        if (opts.FirstOrDefault(x => x.Id.StartsWith("Suspect", StringComparison.OrdinalIgnoreCase)) is { } so) { Act("spawn", so.Id); Sleep(1500); }
        if (opts.FirstOrDefault(x => x.Id.StartsWith("Civ", StringComparison.OrdinalIgnoreCase)) is { } co) { Act("spawn", co.Id); Sleep(1500); }
        Check("faire apparaître", Ask(g => g.Suspects().Count) > n0, $"suspects {n0} -> {Ask(g => g.Suspects().Count)}, civils {c0} -> {Ask(g => g.Civilians().Count)}");
        Act("weaken"); Check("affaiblir", Su().All(c => Hp(c) <= 1), string.Join(",", Su().Select(c => Hp(c).ToString("0"))));
        int Armed() => Ask(g => Free(g.Suspects()).Count(c => c.Ref("InventoryComp").List("InventoryItems").Any(i => i.IsA("BaseWeapon"))));
        int ar = Armed(); Act("disarm"); Sleep(500); Check("désarmer", Armed() < ar || ar == 0, $"armés {ar} -> {Armed()}");
        Act("surrender"); Sleep(600); Check("reddition", Su().All(c => c.GetBool("bSurrendered")), $"{Su().Count(c => c.GetBool("bSurrendered"))}/{Su().Count}"); Photo("reddition", 1000);
    }

    static string Fate(GameObject c) => Ask(g =>
    {
        string B(string f) => $"{f}={(g.Do(c, f) is { Ok: true } r ? r.ResultBool() : "?")}";
        return $"pv={Hp(c):0} santé={c.Ref("CharacterHealth").Get<byte>("HealthStatus")} BA0={g.Ue.Mem.Read<byte>(c.Address + 0xBA0)} {B("IsDeadNotUnconscious")} {B("IsDeadOrUnconscious")} {B("IsIncapacitated")} {B("IsInRagdoll")} rendu={c.GetBool("bSurrendered")} menotté={c.GetBool("bArrestComplete")} signalé={c.GetBool("bHasBeenReported")}";
    });

    static void Fates()
    {
        foreach (var c in Ask(g => g.Suspects().Concat(g.Civilians()).ToList())) P($"   {Ask(_ => c.Name)[^10..]} {Fate(c)}");
    }

    static void Endings()
    {
        List<GameObject> Su() => Ask(g => Free(g.Suspects()));
        bool Ko(GameObject c) => Ask(g => g.Do(c, "IsInRagdoll")!.ResultBool());
        var l = Su(); P($"   {l.Count} suspects libres");
        if (l.Count < 3) { Act("reinforce"); Sleep(1500); l = Su(); }
        var ko = l[0]; Tell(g => ModCatalog.KnockOut(g, [ko])); Sleep(700); bool k1 = Ko(ko); Look(Ask(_ => GameContext.PositionOf(ko))); Sleep(300); Photo("assomme", 1000); Sleep(2500); Check("assommer", k1 && Ko(ko), Fate(ko));
        var k = l[1]; Tell(g => ModCatalog.Neutralise(g, [k])); Sleep(500); Check("neutraliser", Ask(_ => GameContext.IsDead(k)), Fate(k));
        Act("arrest_suspects"); Sleep(700); var rest = Ask(g => g.Suspects().Where(c => !GameContext.IsDown(c)).ToList());
        Check("menotter les suspects", rest.All(GameContext.IsArrested), $"{rest.Count(GameContext.IsArrested)}/{rest.Count}, signalés {rest.Count(c => c.GetBool("bHasBeenReported"))}");
        Act("arrest_civilians"); Sleep(700); var civ = Ask(g => g.Civilians().Where(c => !GameContext.IsDown(c)).ToList());
        Check("menotter les civils", civ.All(GameContext.IsArrested), $"{civ.Count(GameContext.IsArrested)}/{civ.Count}, signalés {civ.Count(c => c.GetBool("bHasBeenReported"))}"); Photo("menottes", 1000);
    }

    // ---- escouade ---------------------------------------------------------------

    static void SquadTests()
    {
        List<GameObject> Sq() => Ask(g => g.Squad());
        void Hurt1(GameObject c, float d) => Tell(g => g.Do(g.Default("GameplayStatics"), "ApplyDamage", k => k.Set("DamagedActor", c.Address).Set("BaseDamage", d).Set("EventInstigator", g.Controller.Address).Set("DamageCauser", g.Me.Address).Set("DamageTypeClass", g.ClassAddress("DamageType"))));
        var l = Sq(); P($"   {l.Count} officiers"); var x = l[0];
        On("squad_god"); float a = Hp(x); Hurt1(x, 20); Sleep(120); float b = Hp(x); Off("squad_god"); Hurt1(x, 20); Sleep(120); float c = Hp(x); Check("escouade invincible", b >= a && c < b, $"{a:0} -> {b:0}, sans : {c:0}");
        Act("squad_heal"); Sleep(150); Check("soigner l'escouade", Hp(x) > c, $"{c:0} -> {Hp(x):0}");
        On("squad_ammo", wait: 900); Check("munitions escouade", Ask(g => g.Squad().All(q => q.Ref("InventoryComp").List("InventoryItems").Where(i => i.IsA("BaseWeapon")).All(i => i.GetBool("bInfiniteAmmo")))), ""); Off("squad_ammo");
        On("squad_speed", 2); Check("vitesse escouade", Ask(g => g.Squad().All(q => q.Get<float>("CustomTimeDilation") == 2)), ""); Off("squad_speed");
        double Far() { var m = Pos(); return Ask(g => g.Squad().Select(q => (GameContext.PositionOf(q) - m).Length).Max()); }
        Act("tp_aim"); Sleep(300); double f0 = Far(); Act("squad_here"); Sleep(400); double f1 = Far(); Check("amener l'escouade", f1 < 500, $"{f0 / 100:0.0} -> {f1 / 100:0.0} m");
        FVector[] At() => Ask(g => g.Squad().Select(GameContext.PositionOf).ToArray());
        Act("order_hold"); Sleep(1200); var h0 = At(); Sleep(1000); var h1 = At(); P($"       tenir : bougent de {h0.Zip(h1, (p, q) => (p - q).Length).Max():0} cm");
        Act("order_move"); Sleep(3500); var m1 = At(); P($"       avancer : bougent de {h1.Zip(m1, (p, q) => (p - q).Length).Max():0} cm");
        Act("order_fallin"); Sleep(3000); P($"       formation : le plus loin à {Far() / 100:0.0} m");
        Act("order_search"); Sleep(3000); var s1 = At(); Sleep(2500); P($"       fouille : bougent de {s1.Zip(At(), (p, q) => (p - q).Length).Max():0} cm"); Act("order_fallin");
    }

    // ---- portes -------------------------------------------------------------------

    static void DoorList()
    {
        Act("doors_open"); Sleep(1500);
        var rows = Ask(g => g.State.List("AllDoors").Select(d =>
        {
            string B(string f) => g.Do(d, f) is { Ok: true } r ? (r.ResultBool() ? "1" : "0") : "?";
            return $"{d.Name,-32} angle={d.Get<float>("OpenCloseAmount"),5:0} doorway={B("IsDoorway")} sous-porte={(d.Ref("SubDoor").IsNull ? "-" : d.Ref("SubDoor").Name[^6..])} principale={d.GetBool("bMainSubDoor")} joueur={d.GetBool("bCanPlayerInteract")} verrou={d.GetBool("bLocked")} cassée={d.GetBool("bDoorBroken")} maille={(d.Ref("DoorMesh").Ref("StaticMesh").IsNull ? "-" : d.Ref("DoorMesh").Ref("StaticMesh").Name)} cachée={d.GetBool("bHidden")}";
        }).ToList());
        foreach (var r in rows) P("   " + r);
    }

    static void Locks()
    {
        List<GameObject> D(GameContext g) => [.. g.Doors().Where(d => !d.GetBool("bDoorBroken"))];
        void Watch(string t)
        {
            var sw = Stopwatch.StartNew(); var l = new List<string>();
            foreach (int ms in new[] { 0, 100, 300, 600, 1000, 2000 }) { Sleep(Math.Max(0, ms - (int)sw.ElapsedMilliseconds)); l.Add($"{ms} ms: {Ask(g => D(g).Count(d => d.GetBool("bLocked")))}"); }
            P($"       {t,-24} {string.Join(", ", l)}"); Tell(g => g.DoAll(D(g), "UnlockDoor", (k, _) => k.Set("bUnlockSubDoor", true))); Sleep(300);
        }
        Tell(g => g.DoAll(D(g), "CloseDoor_Debug")); Sleep(2500); P($"   {Ask(g => D(g).Count)} portes, {Ask(g => D(g).Count(d => g.Do(d, "IsClosed")!.ResultBool()))} fermées, {Ask(g => D(g).Count(d => g.Do(d, "IsLockable")!.ResultBool()))} avec serrure");
        Tell(g => g.DoAll(D(g), "LockDoor", (k, _) => k.Set("bLockSubDoor", true))); Watch("LockDoor(sous-porte)");
        Tell(g => g.DoAll(D(g), "LockDoor", (k, _) => k.Set("bLockSubDoor", false))); Watch("LockDoor");
        Tell(g => g.DoAll(D(g), "SetLocked", (k, _) => k.Set("bNewLocked", true))); Watch("SetLocked");
        Tell(g => { g.DoAll(D(g), "CloseDoor_Debug"); g.DoAll(D(g), "LockDoor", (k, _) => k.Set("bLockSubDoor", false)); }); Watch("CloseDoor + LockDoor");
    }

    static void Doors()
    {
        List<GameObject> D() => Ask(g => g.Doors());
        string C() { var l = D(); return Ask(_ => $"{l.Count} portes, {l.Count(d => Math.Abs(d.Get<float>("OpenCloseAmount")) > 5)} ouvertes, {l.Count(d => d.GetBool("bLocked"))} verrouillées, {l.Count(d => d.GetBool("bDoorBroken"))} cassées"); }
        int Open() => Ask(g => g.Doors().Count(d => Math.Abs(d.Get<float>("OpenCloseAmount")) > 5)); int Locked() => Ask(g => g.Doors().Count(d => d.GetBool("bLocked")));
        P($"   {C()}"); int total = D().Count;
        Act("doors_unlock"); Sleep(300); Check("déverrouiller", Locked() == 0, C());
        Act("doors_open"); Sleep(1500); int broken = Ask(g => g.Doors().Count(d => d.GetBool("bDoorBroken"))); Check("ouvrir", Open() >= total - broken, C());
        Act("doors_close"); Sleep(1500); Check("fermer", Open() < total * 0.2, C());
        int able = Ask(g => g.Doors().Count(d => !d.GetBool("bDoorBroken") && g.Do(d, "IsLockable")!.ResultBool()));
        Act("doors_lock"); Sleep(500); Check("verrouiller", able > 0 && Locked() == able, $"{C()}, {able} avec serrure");
        Act("doors_reveal"); Act("doors_wedges");
        Act("doors_unlock"); Sleep(300);
        // portes automatiques
        var d0 = D().First(d => Ask(_ => Math.Abs(d.Get<float>("OpenCloseAmount")) < 5 && !d.GetBool("bDoorBroken"))); var at = Ask(_ => GameContext.PositionOf(d0)); double yaw = Ask(_ => GameContext.YawOf(d0));
        P($"       {d0.ClassName} centre={at} angle={yaw:0}");
        Tell(g => { ModCatalog.Remember(g); g.Do(g.Movement, "StopMovementImmediately"); }); bool there = Ask(g => ModCatalog.FloorNear(g, at + new FRotator(0, yaw, 0).Forward * 170, 80, 200) is { } f && g.Teleport(g.Me, f + new FVector(0, 0, 95))); Sleep(200); Look(at + new FVector(0, 0, 100)); Sleep(150);
        On("ghostdoors", wait: 900); Check("portes automatiques", Ask(_ => Math.Abs(d0.Get<float>("OpenCloseAmount")) > 5), $"placé={there}, ouverture {Ask(_ => d0.Get<float>("OpenCloseAmount")):0}°"); Photo("porte", 1000); Off("ghostdoors");
        // défoncer depuis la carte
        var d1 = D().First(d => d != d0 && Ask(_ => !d.GetBool("bDoorBroken")));
        var t = new MapTarget(TargetKind.Door, d1.Address, Ask(_ => GameContext.PositionOf(d1))); Sleep(500);
        foreach (string act in new[] { "Verrouiller", "Déverrouiller", "Ouvrir", "Fermer", "Défoncer" })
        {
            Sleep(500); var ma = MapActions.For(t, s.Snapshot).FirstOrDefault(m => m.Label == act);
            string res = ma is null ? "(absente)" : Ask(g => ma.Do(g, t)); Sleep(1100);
            P($"       carte « {act} » : {res} -> {Ask(_ => $"ouverture {d1.Get<float>("OpenCloseAmount"):0} verrou {d1.GetBool("bLocked")} cassée {d1.GetBool("bDoorBroken")}")}");
        }
        Act("tp_back");
    }

    /// <summary>Désamorçage un par un, automatique, puis d'un coup, sur de vrais pièges.</summary>
    static void TrapsReal()
    {
        List<GameObject> T() => Ask(g => ModCatalog.Traps(g, true)); int Live() { var l = T(); return Ask(_ => l.Count(t => t.Get<byte>("TrapStatus") == 0)); }
        var all = T(); P($"   {string.Join(" ; ", Ask(_ => all.Select(t => $"{t.ClassName} type={t.Get<byte>("TrapType")} statut={t.Get<byte>("TrapStatus")}").ToList()))}");
        P($"   sur la carte : {string.Join(" ; ", s.Snapshot.Traps.Select(t => $"{t.Label} actif={t.Live}"))}");
        if (all.Count == 0) { P("   aucun piège ici"); return; }
        int n = Live(); var spot = s.Snapshot.Traps.FirstOrDefault(t => t.Live);
        if (spot is not null) { var to = new MapTarget(TargetKind.Trap, spot.Address, spot.Position); var a = MapActions.For(to, s.Snapshot).First(x => x.Label == "Désamorcer"); string say = Ask(g => a.Do(g, to)); Sleep(400); int left = Live(); Check("désamorcer un piège", left == n - 1, $"{n} -> {left} actifs « {say} »"); }
        if (Live() > 0) { On("traps_auto", wait: 1200); Check("désamorçage automatique", Live() == 0, $"{Live()} actif(s)"); Off("traps_auto"); }
        Tell(_ => { foreach (var t in all) t.Set<byte>("TrapStatus", 0); }); Sleep(200); int back = Live(); Act("traps_off"); Sleep(400); Check("désamorcer tout", back == all.Count && Live() == 0, $"{back} -> {Live()} actifs");
    }

    static void TrapTests()
    {
        P($"   classes : {Ask(g => string.Join(", ", g.Ue.ClassNames.Where(n => g.Ue.FindClass(n)?.IsA("TrapActor") == true)))}");
        P($"   pièges : {string.Join(" ; ", Ask(g => ModCatalog.Traps(g, true).Select(t => $"{t.ClassName} statut={t.Get<byte>("TrapStatus")}").ToList()))}");
        Act("traps_off"); Sleep(300);
        P($"   après : {string.Join(" ; ", Ask(g => ModCatalog.Traps(g, true).Select(t => $"{t.ClassName} statut={t.Get<byte>("TrapStatus")}").ToList()))}");
    }

    // ---- mission --------------------------------------------------------------------

    static string Score() => Ask(g =>
    {
        var sm = g.State.Ref("ScoringManager");
        var e = g.Do(sm, "GetEvidenceCount"); var r = g.Do(sm, "GetReportCount"); var su = g.Do(sm, "GetSuspectCount"); var c = g.Do(sm, "GetCivilianCount"); var o = g.Do(sm, "GetObjectiveCompletionStatus");
        return $"preuves {e!.Get<int>("EvidenceCollected")}/{e.Get<int>("TotalEvidence")} rapports {r!.Get<int>("ReportedCount")}/{r.Get<int>("TotalReports")} suspects a{su!.Get<int>("OutArrested")} t{su.Get<int>("OutKilled")}/{su.Get<int>("OutTotal")} civils a{c!.Get<int>("OutArrested")}/{c.Get<int>("OutTotal")} objectifs {o!.Get<int>("ObjectivesComplete")}/{o.Get<int>("TotalObjectives")} note {g.Do(sm, "GetCurrentScoreAsPercentage")!.Result<float>():0}%";
    });

    /// <summary>Qui le jeu attend-il encore dans les rapports ?</summary>
    static void Reports()
    {
        P($"   {Score()}");
        P(Ask(g => string.Join("\n", g.State.List("AllReadyOrNotCharacters").Where(c => c.IsLive).Select(c => $"   {GameContext.KindOf(c)} {c.Name} état={c.Ref("CharacterHealth").Get<byte>("HealthStatus")} menotté={c.GetBool("bArrestComplete")} signalé={c.GetBool("bHasBeenReported")}"))));
        P(Ask(g => string.Join("\n", g.State.List("AllReportableActors").Select(a => $"   objet {a.ClassName} actif={a.GetBool("bReportableEnabled")} signalé={a.GetBool("bHasBeenReported")}"))));
    }

    static void Tidy()
    {
        Look(Ask(g => g.CameraPosition + new FRotator(-20, g.CameraRotation.Yaw, 0).Forward * 500)); Sleep(300);
        int Corpses() => Ask(g => g.State.List("AllReadyOrNotCharacters").Count(c => c.IsLive && GameContext.IsDown(c)));
        Photo("corps avant", 960); int a = Corpses(); Act("cleanbodies"); Sleep(1500); Photo("corps après", 960); Check("corps retirés", Corpses() < a, $"{a} -> {Corpses()}");
        Sheet("corps", 2, "corps avant", "corps après");
    }

    /// <summary>Quitte l'écran de préparation, et mesure ce que le jeu attend.</summary>
    static void Go()
    {
        if (s.Snapshot.Playing) return;
        var sw = Stopwatch.StartNew(); long asked = 0; string last = "";
        while (sw.Elapsed.TotalSeconds < 20 && !s.Snapshot.Playing)
        {
            string now = Ask(g => $"préparation={g.Planning} hôte chargé={g.State.GetBool("bHasHostFinishedLoading")} prêt={g.Controller.Ref("PlayerState").GetBool("bReady")} état={g.Mode.Get<byte>("CurrentMatchState")} joueurs={g.State.List("PlayerArray").Count}");
            if (now != last) P($"   {sw.Elapsed.TotalSeconds,5:0.0} s  {last = now}");
            if (sw.ElapsedMilliseconds - asked > 1500 && Ask(g => g.Planning && g.State.GetBool("bHasHostFinishedLoading")))
            {
                asked = sw.ElapsedMilliseconds; Tell(g => g.Controller.Ref("PlayerState").SetBool("bReady", true)); P($"   {sw.Elapsed.TotalSeconds,5:0.0} s  je me déclare prêt ; tout le monde prêt : {Ask(g => g.Do(g.State, "IsEveryoneReady")?.ResultBool())}");
            }
            Sleep(60);
        }
        P($"   mission commencée après {sw.Elapsed.TotalSeconds:0.0} s ; {Ask(g => $"{g.Suspects().Count(c => c.Ref("InventoryComp").List("InventoryItems").Count > 0)}/{g.Suspects().Count} suspects armés")}");
        sw.Restart();
        while (sw.Elapsed.TotalSeconds < 6 && Ask(g => g.Suspects().Any(c => c.Ref("InventoryComp").List("InventoryItems").Count == 0))) Sleep(50);
        P($"   tous armés {sw.Elapsed.TotalSeconds:0.0} s plus tard");
    }

    /// <summary>Recommence la mission et suit le moment où les suspects reçoivent leur arme.</summary>
    static void Restart()
    {
        var sw = Stopwatch.StartNew(); int gen = Ask(g => g.Generation); Act("restart"); string last = "";
        while (sw.Elapsed.TotalSeconds < 70)
        {
            string now;
            try { now = $"{s.Snapshot.Scene} jouée={s.Snapshot.Playing} préparation={Ask(g => g.Planning)}"; } catch { now = "jeu occupé"; }
            if (now != last) P($"   {sw.Elapsed.TotalSeconds,5:0.0} s  {last = now}");
            if (sw.Elapsed.TotalSeconds > 4 && s.Snapshot.Scene == Toc.Core.Game.Scene.Mission && Ask(g => g.Generation) != gen && (s.Snapshot.Playing || Ask(g => g.Planning))) break;
            Sleep(100);
        }
        Check("recommencer", Ask(g => g.Generation) != gen, $"{sw.Elapsed.TotalSeconds:0} s");
    }

    static void MissionTests()
    {
        P($"   {Score()}");
        var ev = Ask(g => ModCatalog.Evidence(g)); P($"   preuves : {string.Join(", ", ev.Select(e => e.ClassName))}");
        if (ev.Count > 0) { Act("evidence"); Sleep(700); int left = Ask(g => ModCatalog.Evidence(g).Count); Check("ramasser les preuves", left < ev.Count, $"{ev.Count} -> {left}"); P($"   {Score()}"); }
        Act("report"); Sleep(500); P($"   {Score()}");
        On("notime", wait: 600); P($"       chrono : limite={Ask(g => g.State.GetBool("bUseTimelimit"))} reste={Ask(g => g.State.Get<float>("RoundTimeRemaining")):0}"); Off("notime");
        Act("objectives"); Sleep(500); P($"   {Score()}");
    }

    // ---- monde et image ----------------------------------------------------------------

    static void WorldTests()
    {
        double Rate(int ms = 900) { double a = Ask(g => g.Do(g.State, "GetServerWorldTimeSeconds")!.Result<double>()); var t = Stopwatch.StartNew(); Sleep(ms); double b = Ask(g => g.Do(g.State, "GetServerWorldTimeSeconds")!.Result<double>()); return (b - a) / t.Elapsed.TotalSeconds; }
        double r1 = Rate(); On("time", 0.4, 300); double r2 = Rate(); Off("time", 300); double r3 = Rate(); Check("vitesse du temps", Math.Abs(r2 - 0.4) < 0.1 && Math.Abs(r3 - 1) < 0.15, $"{r1:0.00} -> {r2:0.00} -> {r3:0.00}");
        On("bullettime", wait: 300); double r4 = Rate(); float mine = Ask(g => g.Me.Get<float>("CustomTimeDilation")); Off("bullettime", 300); Check("ralenti pour les autres", Math.Abs(r4 - 0.33) < 0.1 && mine == 3 && Ask(g => g.Me.Get<float>("CustomTimeDilation")) == 1, $"monde {r4:0.00}, moi ×{mine}");
        On("pause", wait: 600); double r5 = Rate(); Off("pause", 400); double r6 = Rate(600); Check("pause", r5 < 0.05 && r6 > 0.8, $"{r5:0.00} puis {r6:0.00}");
        On("nomusic", wait: 300); Off("nomusic"); P($"       musique : volume remis à {Ask(g => g.First("ReadyOrNotGameUserSettings").Get<float>("MusicSoundVolume")):0.0}");
        float V(string n) => Ask(g => g.ConsoleVariable(n));
        void Var(string id, string v, double val = double.NaN) { float a = V(v); On(id, val, 1600); float b = V(v); Off(id, 500); float c = V(v); Check(id, b != a && Math.Abs(c - a) < 0.001, $"{v} {a:0.##} -> {b:0.##} -> {c:0.##}"); }
        Var("nofog", "r.Fog"); Var("clear", "r.MotionBlurQuality"); Var("nobloom", "r.BloomQuality"); Var("sharpen", "r.Tonemapper.Sharpen"); Var("viewdist", "r.ViewDistanceScale"); Var("fps", "t.MaxFPS"); Var("renderscale", "r.ScreenPercentage");
    }

    static void Pictures()
    {
        Photo("départ", 640); On("bright", 3, 1500); Photo("éclaircir 3", 640); M("bright").Value = 6; Sleep(1300); Photo("éclaircir 6", 640); Off("bright", 1300); Photo("éclaircir coupé", 640);
        On("nofog", wait: 1800); Photo("sans brouillard", 640); Off("nofog", 600);
        Act("hud"); Sleep(500); Photo("sans interface", 640); Act("hud"); Sleep(500); Photo("interface remise", 640);
        Sheet("image", 3, "départ", "éclaircir 3", "éclaircir 6", "éclaircir coupé", "sans brouillard", "sans interface", "interface remise");
    }

    // ---- difficulté ------------------------------------------------------------------------

    /// <summary>Se laisse tirer dessus par les suspects, sans dégâts puis normalement.</summary>
    static void UnderFire()
    {
        Off("god"); Hush(true); Act("reinforce"); Sleep(1500); On("foe_damage", 0, 700); Act("heal");
        var l = Ask(g => Free(g.Suspects()).Where(x => !x.GetBool("bSurrendered")).ToList()); Tell(g => ModCatalog.Gather(g, l, GameContext.PositionOf(g.Me), g.CameraRotation.Yaw, 700));
        P($"   {l.Count} suspects devant moi"); Act("refill"); Shoot(60);
        (int Hits, float Lost, float Raw) Wait(double seconds, bool stopAtWound)
        {
            var sw = Stopwatch.StartNew(); float hp0 = Ask(g => g.Health.Get<float>("Resource")), hp = hp0, top = 0; int hits = 0; Tell(g => g.Me.Set("LastDamageEvent.RawDamage", 0f));
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                var (raw, h) = Ask(g => { float d = g.Me.Get<float>("LastDamageEvent.RawDamage"); if (d > 0) g.Me.Set("LastDamageEvent.RawDamage", 0f); return (d, g.Health.Get<float>("Resource")); });
                if (raw > 0) { hits++; top = Math.Max(top, raw); } hp = Math.Min(hp, h);
                if (stopAtWound ? hp < hp0 - 3 : hits >= 4) break; Sleep(15);
            }
            return (hits, hp0 - hp, top);
        }
        bool Bleeds() => Ask(g => g.Do(g.Me.Ref("BleedComponent"), "IsBleeding")!.ResultBool());
        var safe = Wait(14, false); Sleep(700); bool dry = !Bleeds(); Photo("sous le feu", 960); P($"       ×0 : {safe.Hits} balles reçues, la plus forte {safe.Raw:0}, {safe.Lost:0} points perdus");
        Off("foe_damage", 300); var real = Wait(14, true); bool wet = Bleeds(); On("god"); Act("heal"); bool healed = !Bleeds(); P($"       saignement : ×0 {!dry}, ×1 {wet}, après soin {!healed}"); P($"       ×1 : {real.Hits} balles reçues, la plus forte {real.Raw:0}, {real.Lost:0} points perdus");
        Check("dégâts des suspects ×0", safe.Hits > 0 && safe.Lost == 0 && dry && healed && real.Lost > 3, $"{safe.Hits} balles sans effet, puis {real.Lost:0} points en {real.Hits} balle"); Hush(false);
    }

    /// <summary>Verrouille tout, puis note chaque changement pendant 40 s ; reverrouille dès que le jeu rouvre.</summary>
    static void Hold()
    {
        int Locked() => Ask(g => g.Doors().Count(d => d.GetBool("bLocked")));
        void LockAll() => Tell(g => g.DoAll(g.Doors().Where(d => !d.GetBool("bDoorBroken")).ToList(), "LockDoor", (k, _) => k.Set("bLockSubDoor", true)));
        LockAll(); var sw = Stopwatch.StartNew(); int last = -1;
        while (sw.Elapsed.TotalSeconds < 40)
        {
            int n = Locked(); if (n != last) { P($"     {sw.Elapsed.TotalSeconds,5:0.00} s : {n} verrouillées"); last = n; }
            if (n < 10) { LockAll(); last = Locked(); P($"     {sw.Elapsed.TotalSeconds,5:0.00} s : reverrouillées, {last}"); }
            Sleep(50);
        }
    }

    static void Guard()
    {
        int at = Ask(g => AchievementGuard.ReadyOffset(g.Ue.Mem.ReadBytes(g.Ue.Mem.ModuleBase + 0x4f2b800, 0x80)!));
        byte Flag() => Ask(g => g.Ue.Mem.Read<byte>(g.First("AchievementSubsystem").Address + 0xF0));
        Sleep(500); byte on = Flag(); s.ProtectAchievements = false; Sleep(500); byte off = Flag(); s.ProtectAchievements = true; Sleep(500); byte again = Flag();
        Check("protection des succès", at == 0xF0 && s.CanProtectAchievements && (on, off, again) == (0, 1, 0), $"octet trouvé en 0x{at:X} ; protégé {on}, normal {off}, protégé {again}");
    }

    /// <summary>Pièces du personnage du joueur : ce que le jeu masque à son propriétaire.</summary>
    static void Pieces()
    {
        P(Ask(g =>
        {
            var l = new List<string>();
            foreach (var c in g.Ue.FindObjects("PrimitiveComponent").Select(g.O))
            {
                var outer = g.O(g.Ue.Header(c.Address).Outer);
                bool mine = outer.Address == g.Me.Address || outer.Ref("Owner").Address == g.Me.Address;
                if (!mine) continue;
                string mesh = c.Ref("SkeletalMesh").IsNull ? c.Ref("StaticMesh").Name : c.Ref("SkeletalMesh").Name;
                l.Add($"   {outer.ClassName,-34} {c.ClassName,-28} {c.Name,-34} noSee={c.GetBool("bOwnerNoSee"),-5} onlySee={c.GetBool("bOnlyOwnerSee"),-5} visible={c.GetBool("bVisible"),-5} cachéEnJeu={c.GetBool("bHiddenInGame"),-5} parent={c.Ref("AttachParent").Name} mesh={mesh}");
            }
            return string.Join("\n", l);
        }));
    }

    static void Devices() => P(Ask(g => string.Join("\n", g.Ue.ClassNames.Select(n => (n, c: g.Ue.FindClass(n)))
        .Where(x => x.c?.IsA("BaseItem") == true && !x.c.IsA("BaseWeapon") && !x.c.IsA("BaseArmour") && !x.c.IsA("BaseGrenade"))
        .Select(x => { var d = g.O(g.Ue.DefaultObject(x.n)); var up = new List<string>(); for (var c = x.c!.Super; c is not null && c.Name != "BaseItem"; c = c.Super) up.Add(c.Name); return $"   {x.n,-34} < {string.Join(" < ", up),-50} type={d.Get<byte>("ItemClass")} catégorie={d.Get<byte>("ItemCategory")}"; }).Order())));

    static string Bag() => Ask(g => string.Join(", ", g.Inventory.List("InventoryItems").GroupBy(i => i.ClassName).Select(x => $"{x.Key.Replace("_C", "")}×{x.Count()}")));

    /// <summary>Lance de vraies grenades et pose de vrais C2 et cales : le sac doit se remplir tout seul, sans rien retirer des mains.</summary>
    static void Gear()
    {
        string Hand() => Ask(g => ModCatalog.EquippedItem(g, g.Me).ClassName); int N(string cls) => Ask(g => g.Inventory.List("InventoryItems").Count(i => i.IsA(cls)));
        void Take(string cls) { Tell(g => g.Do(g.Inventory, "PutItemInHands", k => k.Set("Item", g.Inventory.List("InventoryItems").First(i => i.IsA(cls)).Address).Set("bInstant", true).Set("bForce", true))); Sleep(1300); }
        Hush(true); Act("refill"); Sleep(500); P($"   {Bag()}"); int full = N("BaseGrenade");
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1) On("gear"); Take("BaseGrenade"); string held = Hand(); Sleep(1500); string still = Hand();
            Tell(g => g.Do(g.Me, "PrimaryUse")); Sleep(900); Tell(g => g.Do(g.Me, "EndPrimaryUse")); var sw = Stopwatch.StartNew(); var l = new List<string>(); string last = "";
            while (sw.ElapsedMilliseconds < 5000) { string now = $"{N("BaseGrenade")} grenades, en main {Hand()}"; if (now != last) l.Add($"{sw.ElapsedMilliseconds} ms : {last = now}"); if (sw.ElapsedMilliseconds > 2500 && Hand().Contains("Grenade")) Tell(g => g.Do(g.Me, "EquipPrimaryItem")); Sleep(60); }
            P($"       {(pass == 0 ? "sans" : "avec")} : {string.Join(" | ", l)}");
            if (pass == 0) Check("lancer une grenade", N("BaseGrenade") == full - 1, $"{full} -> {N("BaseGrenade")}"); else Check("grenades infinies", held == still && held.Contains("Grenade") && N("BaseGrenade") == full, $"tenue 1,5 s : {held} -> {still} ; {N("BaseGrenade")}/{full}");
        }
        Off("gear");
        foreach (var (cls, item, name) in new[] { ("C2Explosive", "Device_C2_Charge_C", "C2"), ("DoorJam", "Device_Doorjam_C", "cale") })
        {
            Act("give", item); Sleep(1500); int n0 = N(cls); On("gear", wait: 900); var door = Ask(g => g.Doors().Where(d => !d.GetBool("bDoorBroken")).OrderBy(d => (GameContext.PositionOf(d) - GameContext.PositionOf(g.Me)).Length).ToList()); var target = door[item.Contains("C2") ? 0 : 1];
            var obj = Ask(g => g.Inventory.List("InventoryItems").First(i => i.IsA(cls)));
            if (cls == "DoorJam") Tell(g => g.Do(obj, "JamDoor", k => k.Set("Door", target.Address)));
            else { Tell(g => g.Do(obj, "Server_StartC2Placement", k => k.Set("Actor", target.Address))); Sleep(400); Tell(g => g.Do(obj, "Server_FinishC2Placement")); }
            Sleep(500); int n1 = N(cls); string h1 = Hand(); Tell(g => g.Do(g.Me, "EquipPrimaryItem")); Sleep(1800); int n2 = N(cls); P($"       {name} : {n0} au départ, {n1} après la pose (en main {h1}), {n2} arme reprise"); Check($"{name} remplacé", n2 >= n0, $"{n1} -> {n2}"); Off("gear");
        }
        Tell(g => { foreach (var i in g.Inventory.List("InventoryItems").Where(i => i.IsA("Chemlight"))) i.Ref("Ammo").Set("Resource", 1f); }); On("gear", wait: 700); float c = Ask(g => g.Inventory.List("InventoryItems").First(i => i.IsA("Chemlight")).Ref("Ammo").Get<float>("Resource")); Off("gear"); Check("bâtons lumineux", c == 10, $"1 -> {c}");
        P($"   {Bag()}"); Hush(false);
    }

    static List<GameObject> _foes = [];

    /// <summary>Remplace les suspects d'essai par cinq nouveaux, posés à la distance voulue devant moi et ne sachant rien de moi.</summary>
    static void Fresh(double metres)
    {
        Tell(g => { foreach (var c in _foes) if (c.IsLive) g.Do(c, "K2_DestroyActor"); });
        var before = Ask(g => g.Suspects().Select(c => c.Address).ToHashSet()); Act("reinforce"); Sleep(1500);
        _foes = Ask(g => g.Suspects().Where(c => !before.Contains(c.Address)).ToList());
        Tell(g => ModCatalog.Gather(g, _foes, GameContext.PositionOf(g.Me), g.CameraRotation.Yaw, metres * 100)); Unknown();
    }

    /// <summary>Efface ce que les suspects d'essai ont déjà vu de moi.</summary>
    static void Unknown() => Tell(g => { foreach (var c in _foes.Where(c => c.IsLive)) { var k = c.Ref("Controller"); foreach (string l in new[] { "RecentlySeenSwat" }) { nint at = k.AddressOf(l, out _); if (at != 0) g.Ue.Mem.Write(at + 8, 0); } } });

    readonly record struct Watched(int Seen, int Aim, int Shots, int AtMe, Dictionary<nint, double> Gaps)
    {
        /// <summary>Rythme de tir par rapport à une autre observation, arme par arme (2 = deux fois plus vite).</summary>
        public double PaceVersus(Watched other)
        {
            var mine = Gaps; var pace = mine.Keys.Where(other.Gaps.ContainsKey).Select(w => other.Gaps[w] / mine[w]).Order().ToList();
            return pace.Count == 0 ? 0 : pace.Average();
        }
    }

    /// <summary>Observe les suspects d'essai : qui me voit, qui me vise, combien de coups partent et à quel rythme.</summary>
    static Watched Watch(string name, double seconds)
    {
        var seen = new HashSet<nint>(); var aim = new HashSet<nint>(); var mags = new Dictionary<nint, (int N, double At)>(); var gaps = new Dictionary<nint, List<double>>(); int shots = 0, atMe = 0; double first = -1; var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            Tell(g =>
            {
                nint me = g.Me.Address; double t = sw.Elapsed.TotalMilliseconds;
                foreach (var c in _foes.Where(c => c.IsLive))
                {
                    var k = c.Ref("Controller"); if (k.List("RecentlySeenSwat").Any(x => x.Address == me)) seen.Add(c.Address);
                    bool onMe = g.Do(k, "GetTrackedTarget")?.Result<nint>() == me; if (onMe) aim.Add(c.Address);
                    foreach (var w in c.Ref("InventoryComp").List("InventoryItems").Where(i => i.IsA("BaseMagazineWeapon")))
                    {
                        var h = w.Get<TArrayHeader>("Magazines"); int n = 0; for (int q = 0; q < Math.Min(h.Num, 12); q++) n += w.Ue.Mem.Read<ushort>(h.Data + 4 * q);
                        if (mags.TryGetValue(w.Address, out var old) && n < old.N && old.N - n <= 4) {
                            shots += old.N - n; if (onMe) atMe += old.N - n; if (first < 0) first = t / 1000;
                            if (old.At > 0 && t - old.At < 4000) { if (!gaps.TryGetValue(w.Address, out var l)) gaps[w.Address] = l = []; l.Add((t - old.At) / (old.N - n)); }
                            mags[w.Address] = (n, t);
                        }
                        else if (!mags.ContainsKey(w.Address) || n != old.N) mags[w.Address] = (n, 0);
                    }
                }
            });
            Sleep(8);
        }
        // le premier quart : les pauses (visée, rechargement, vue coupée) allongent les autres écarts sans rien dire de la cadence
        var mid = gaps.Where(p => p.Value.Count > 3).ToDictionary(p => p.Key, p => p.Value.Order().ElementAt(p.Value.Count / 4));
        P($"       {name,-30} {seen.Count} m'ont vu, {aim.Count} m'ont visé, {shots} coups tirés dont {atMe} sur moi{(first >= 0 ? $" (dès {first:0.0} s ; par arme : {string.Join(", ", mid.Values.Select(v => $"{v:0}"))} ms)" : "")}");
        return new(seen.Count, aim.Count, shots, atMe, mid);
    }

    /// <summary>Un coup de feu en l'air : tout le monde sait que je suis là.</summary>
    static void Provoke() { var at = Ask(g => g.CameraPosition + new FVector(0, 0, 2000)); Look(at); Sleep(250); Shoot(80); Look(Ask(g => GameContext.PositionOf(_foes[0]))); }

    static void Ghost()
    {
        Hush(true); On("god"); Off("passive"); Off("freeze"); On("foe_brave"); On("stay"); Act("refill"); Fresh(8); Provoke(); var a = Watch("visible", 7); Photo("suspects visible", 960);
        nint src = Ask(g => g.Do(g.Me, "AddComponentByClass", k => k.Set("Class", g.ClassAddress("AIPerceptionStimuliSourceComponent")).Set("bManualAttachment", true).Set("RelativeTransform", new FTransform { Rotation = new(0, 0, 0, 1), Scale = new(1, 1, 1) }))?.Result<nint>() ?? 0);
        string Reg() => Ask(g => $"{g.O(src).Get<TArrayHeader>("RegisterAsSourceForSenses").Num}"); P($"       composant {src:X} {Ask(g => g.O(src).ClassName)} sens={Reg()}");
        foreach (string sense in new[] { "AISense_Sight", "ReadyOrNotAISense_Sight" })
        {
            Tell(g => g.Do(g.O(src), "RegisterForSense", k => k.Set("SenseClass", g.ClassAddress(sense)))); string n1 = Reg(); Tell(g => g.Do(g.O(src), "UnregisterFromSense", k => k.Set("SenseClass", g.ClassAddress(sense)))); P($"       {sense} : sens {n1} -> {Reg()}");
        }
        for (int k = 0; k < 3; k++) { Unknown(); Watch($"retiré de la vue, +{k * 3} s", 3); }
        Fresh(8); Provoke(); Watch("retiré, suspects neufs", 7);
        Tell(g => g.Do(g.O(src), "RegisterForSense", k => k.Set("SenseClass", g.ClassAddress("AISense_Sight")))); Unknown(); Watch("remis dans la vue", 6);
        Tell(g => { foreach (var c in _foes) if (c.IsLive) g.Do(c, "K2_DestroyActor"); }); Off("foe_brave"); Off("stay"); NoEnd(); Hush(false);
    }

    /// <summary>Effet réel des réglages de difficulté sur des suspects qui me font face.</summary>
    static void Foes()
    {
        Hush(true); On("god"); Off("passive"); Off("freeze"); On("foe_brave"); On("stay"); Act("refill");
        Watched Try(string name, double metres, double seconds) { Fresh(metres); Provoke(); return Watch(name, seconds); }
        var a = Try("normal", 8, 7); On("unseen"); var b = Try("invisible", 8, 7); Off("unseen"); 
        // les mêmes suspects à chaque vitesse : le rythme dépend beaucoup de l'arme
        Fresh(8); Provoke(); var n1 = Watch("cadence normale", 7); On("foe_rate", 3, 700); var f = Watch("cadence ×3", 6); Off("foe_rate"); Sleep(300); On("foe_rate", 0.25, 700); var e = Watch("cadence ×0,25", 9); Off("foe_rate");
        Tell(g => { foreach (var c in _foes) if (c.IsLive) g.Do(c, "K2_DestroyActor"); });
        Check("invisible pour l'IA", a.Aim > 0 && b.Seen + b.Aim + b.AtMe == 0, $"visé par {a.Aim} -> {b.Aim}, coups sur moi {a.AtMe} -> {b.AtMe}");
        double fast = f.PaceVersus(n1), slow = e.PaceVersus(n1); Check("cadence", fast > 1.8 && slow is > 0 and < 0.5, $"rythme de tir ×{fast:0.00} à ×3, ×{slow:0.00} à ×0,25");
        Off("foe_brave"); Off("stay"); NoEnd(); Hush(false);
    }

    /// <summary>
    /// Le contrôle de fin de mission réécrit sans cesse bMissionSoftCompleted : s'il ne le corrige plus, c'est qu'il ne tourne plus.
    /// Preuve sans jamais approcher de la fin de la mission.
    /// </summary>
    static void Stay()
    {
        int Corrected(bool on)
        {
            Tell(g => g.Mode.SetBool("bMissionExfiltrated", false)); Sleep(200); if (on) On("stay", wait: 500);
            bool was = Ask(g => g.State.GetBool("bMissionSoftCompleted")); int n = 0; var times = new List<string>();
            for (int k = 0; k < 3; k++)
            {
                Tell(g => g.State.SetBool("bMissionSoftCompleted", !was)); var w = Stopwatch.StartNew();
                while (w.ElapsedMilliseconds < 5000 && Ask(g => g.State.GetBool("bMissionSoftCompleted")) != was) Sleep(20);
                if (w.ElapsedMilliseconds < 5000) n++; times.Add($"{w.ElapsedMilliseconds}");
            }
            P($"       avant : {was} ; remis en place après {string.Join(" / ", times)} ms");
            Tell(g => g.State.SetBool("bMissionSoftCompleted", was)); if (on) { bool set = Ask(g => g.Mode.GetBool("bMissionExfiltrated")); Off("stay"); P($"       allumé : {set}, éteint : {Ask(g => g.Mode.GetBool("bMissionExfiltrated"))}"); } return n;
        }
        var free = Ask(g => Free(g.Suspects()).Count); P($"   {free} suspects libres"); if (free < 2) { NoEnd(); P("   trop peu de suspects libres : essai refusé"); return; }
        int a = Corrected(false), b = Corrected(true), c = Corrected(false); NoEnd();
        Check("rester dans la mission", a == 3 && b == 0 && c == 3, $"contrôle de fin actif {a}/3, avec le mod {b}/3, après {c}/3");
    }

    static void Bleed()
    {
        Hush(true); On("passive"); Off("god", 300);
        bool Bleeds() => Ask(g => g.Do(g.Me.Ref("BleedComponent"), "IsBleeding")!.ResultBool());
        void Cut() { Tell(g => g.Do(g.Me.Ref("BleedComponent"), "StartBleeding")); Sleep(700); }
        Cut(); bool a = Bleeds(); Photo("saigne", 640); Act("heal"); Sleep(900); bool b = Bleeds(); Photo("soigné", 640); Check("soin arrête le saignement", a && !b, $"{a} -> {b}");
        Cut(); bool c = Bleeds(); On("foe_damage", 0, 900); bool d = Bleeds(); Off("foe_damage"); Act("heal"); Check("dégâts ×0 arrêtent le saignement", c && !d, $"{c} -> {d}");
        Sheet("saignement", 2, "saigne", "soigné"); Off("passive"); Hush(false);
    }

    static void Difficulty()
    {
        if (Ask(g => Free(g.Suspects()).Count) == 0) { int n0 = Ask(g => g.Suspects().Count); Act("reinforce"); Sleep(2000); Check("ajouter 5 suspects", Ask(g => g.Suspects().Count) >= n0 + 3, $"{n0} -> {Ask(g => g.Suspects().Count)}"); }
        On("passive", wait: 400);
        string W(string f) => Ask(g => string.Join(",", Free(g.Suspects()).SelectMany(c => c.Ref("InventoryComp").List("InventoryItems")).Where(i => i.IsA("BaseWeapon")).Take(4).Select(i => i.Get<float>(f).ToString("0.###"))));
        string Cx(string comp, string f) => Ask(g => string.Join(",", Free(g.Suspects()).Take(4).Select(c => c.Ref("Controller").Ref(comp).Get<float>(f).ToString("0.#"))));
        string Hx() => Ask(g => string.Join(",", Free(g.Suspects()).Take(4).Select(c => $"{Hp(c):0}/{c.Ref("CharacterHealth").Get<float>("MaxResource"):0}")));
        void T(string id, double v, Func<string> read) { string a = read(); On(id, v, 700); string b = read(); Off(id, 400); string c = read(); Check(id, a != b && a == c, $"{a} -> {b} -> {c}"); }
        T("foe_damage", 0, () => W("CurrentAmmoType.UpperBodyDamageMultiplier")); T("foe_rate", 0.5, () => W("FireRate")); T("foe_health", 3, Hx);
        T("foe_sight", 0.3, () => Cx("SightConfig", "SightRadius")); T("foe_hearing", 0.2, () => Cx("HearingConfig", "HearingRange"));
        string Mo() => Cx("MoraleComponent", "Resource"); string m0 = Mo(); On("foe_nervous", wait: 900); string m1 = Mo(); On("foe_brave", wait: 900); string m2 = Mo(); Check("moral", m1 != m2 && !M("foe_nervous").Enabled, $"{m0} -> au plus bas {m1} -> au plus haut {m2}"); Off("foe_brave");
        Off("passive");
    }
}
