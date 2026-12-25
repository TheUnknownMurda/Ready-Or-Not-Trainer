using System.Diagnostics;
using Toc.Core.Game;
using Toc.Core.Memory;
using Toc.Core.Unreal;

namespace Toc.Probe;

/// <summary>Validation en jeu : fait tourner la vraie session de l'outil et mesure l'effet de chaque mod.</summary>
static partial class Live
{
    static GameSession s = null!;
    static int _pid, _good, _bad;
    static string Dir = "";

    static void P(string t) => Console.WriteLine(t);
    static void Sleep(int ms) { Thread.Sleep(ms); Absent(); }

    // ---- le joueur d'abord : aucun essai pendant qu'il se sert de l'ordinateur --------------------

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput l);
    sealed class PlayerIsBack : Exception;
    static bool _alone;

    /// <summary>Secondes écoulées depuis la dernière touche ou le dernier mouvement de souris.</summary>
    static double Idle() { var l = new LastInput { Size = 8 }; GetLastInputInfo(ref l); return unchecked((uint)Environment.TickCount - l.Time) / 1000.0; }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint GetForegroundWindow();

    /// <summary>Le joueur est-il en train de jouer ? Se servir d'un autre programme pendant que le jeu attend derrière ne gêne pas les essais.</summary>
    static bool PlayerPlays(double seconds) => Idle() < seconds && GetForegroundWindow() == Toc.Core.Native.Win32.FindUnrealWindow(_pid);

    static void Absent() { if (_alone && PlayerPlays(1.5)) { _alone = false; throw new PlayerIsBack(); } }

    /// <summary>Un essai a réglé toute la mission : sa fin doit rester bloquée, sinon elle serait enregistrée comme réussie.</summary>
    static bool _sealed;

    /// <summary>Rend la partie telle qu'elle serait sans mes essais.</summary>
    static void Normal() => Tell(g =>
    {
        foreach (var c in _foes) if (c.IsLive) g.Do(c, "K2_DestroyActor");
        foreach (var c in g.Squad()) { c.Set("CustomTimeDilation", 1f); c.Ref("Controller").SetBool("bStopDecisionMaking", false); }
        if (g.HasPlayer) { g.Me.SetBool("bGodMode", false); g.Me.SetBool("bCanBeDamaged", true); }
        if (!_sealed && !g.Mode.IsNull && g.Mode.IsA("CoopGM")) g.Mode.SetBool("bMissionExfiltrated", false);
    });
    static Mod M(string id) => s.Mods.Find(id) ?? throw new ArgumentException(id);

    static T Ask<T>(Func<GameContext, T> f)
    {
        Absent();
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Post(g =>
        {
            if (g is null) { done.TrySetException(new InvalidOperationException("jeu déconnecté")); return; }
            try { done.TrySetResult(f(g)); }
            catch (Exception e) { done.TrySetException(e); }
        });
        if (Task.WhenAny(done.Task, Task.Delay(15000)).Result != done.Task) throw new TimeoutException("la session ne répond pas");
        return done.Task.GetAwaiter().GetResult();
    }

    static void Tell(Action<GameContext> f) => Ask(g => { f(g); return 0; });

    static string Act(string id, string? choice = null)
    {
        var m = M(id);
        if (choice is not null) m.Choice = choice;
        return s.Run(m).GetAwaiter().GetResult();
    }

    /// <summary>Allume un mod et attend qu'il ait agi.</summary>
    static void On(string id, double value = double.NaN, int wait = 0)
    {
        var m = M(id);
        if (m.Kind == ModKind.Slider) m.Value = double.IsNaN(value) ? m.Preset : value; else m.Enabled = true;
        Sleep(Math.Max(wait, Math.Min(m.IntervalMs, 500) + 80));
    }

    static void Off(string id, int wait = 120) { M(id).Reset(); Sleep(wait); }

    static void Check(string what, bool ok, string detail)
    {
        if (ok) _good++; else _bad++;
        P($"{(ok ? "  ok " : "  NON")} {what,-26} {detail}");
    }

    static float Hp() => Ask(g => g.Health.Get<float>("Resource"));
    static float Hp(GameObject c) => c.Ref("CharacterHealth").Get<float>("Resource");
    static FVector Pos() => Ask(g => GameContext.PositionOf(g.Me));
    static void Photo(string name, int width = 1280) => Shot.Save(_pid, Path.Combine(Dir, name + ".jpg"), width);
    static List<GameObject> Free(IEnumerable<GameObject> l) => [.. l.Where(GameContext.IsActive)];

    static void Hurt(float dmg) => Tell(g => g.Do(g.Default("GameplayStatics"), "ApplyDamage", k => k
        .Set("DamagedActor", g.Me.Address).Set("BaseDamage", dmg).Set("EventInstigator", g.Controller.Address)
        .Set("DamageCauser", g.Me.Address).Set("DamageTypeClass", g.ClassAddress("DamageType"))));

    static void Look(FVector at) => Tell(g =>
    {
        var d = at - g.CameraPosition;
        g.Do(g.Controller, "SetControlRotation", k => k.Set("NewRotation", new FRotator(
            Math.Atan2(d.Z, Math.Sqrt(d.X * d.X + d.Y * d.Y)) * 180 / Math.PI, Math.Atan2(d.Y, d.X) * 180 / Math.PI, 0)));
    });

    public static int Run(string[] a)
    {
        Dir = a[1];
        Directory.CreateDirectory(Dir);
        using var probe = GameProcess.TryAttach();
        if (probe is null) { P("Le jeu ne tourne pas."); return 1; }
        _pid = probe.Pid;
        if (PlayerPlays(180)) { P($"Quelqu'un joue (dernière saisie il y a {Idle():0} s) : essais refusés."); return 2; }
        _alone = true;
        s = new GameSession(Dir);
        s.Said += t => P($"       « {t} »");
        s.Start();
        var sw = Stopwatch.StartNew();
        while ((s.Link != Link.Connected || s.Snapshot.Scene == Scene.None) && sw.Elapsed.TotalSeconds < 12) Sleep(30);
        P($"connecté en {sw.ElapsedMilliseconds} ms : {s.Snapshot.Scene} {s.Snapshot.Map} hôte={s.Snapshot.IsHost} joué={s.Snapshot.Playing}");
        Sleep(1900); // liste des classes relue
        if (s.Snapshot.Playing && !Ask(g => g.HasPlayer) && !a.Contains("respawn")) { Act("respawn"); Sleep(2500); }
        Shield(false);
        if (s.Snapshot.Playing) On("god");
        foreach (string t in a.Skip(2))
        {
            if (t == "hold") break;
            NoEnd();
            P($"=== {t}");
            sw.Restart();
            try { Tests[t](); }
            catch (PlayerIsBack) { P("  Le joueur est de retour : essais arrêtés."); break; }
            catch (Exception e) { _bad++; P($"  EXC {e.GetType().Name}: {e.Message}"); }
            P($"    ({sw.Elapsed.TotalSeconds:0.0} s)");
            if (s.Snapshot.Playing) Fragile();
        }
        bool hold = _alone && a[^1] == "hold";
        _alone = false;
        foreach (var m in s.Mods.All) m.Reset();
        Sleep(300);
        if (s.Snapshot.Scene == Toc.Core.Game.Scene.Mission) { if (hold) Shield(true); else Normal(); }
        P(hold ? "    protections gardées pour la suite des essais" : "    partie remise à la normale");
        s.Dispose();
        P($"--- {_good} bons, {_bad} mauvais");
        return 0;
    }

    /// <summary>
    /// Se connecte comme le ferait l'outil, sans rien changer dans la partie, et mesure ce que cela coûte seconde par seconde.
    /// Sans danger pendant que le joueur est là.
    /// </summary>
    public static int Cost(int seconds, string dir)
    {
        s = new GameSession(dir) { ProtectAchievements = false }; s.Said += t => P($"       « {t} »"); long linked = -1; var sw = Stopwatch.StartNew(); s.LinkChanged += () => { if (s.Link == Link.Connected) linked = sw.ElapsedMilliseconds; };
        var me = Process.GetCurrentProcess(); s.Start(); double last = me.TotalProcessorTime.TotalMilliseconds; var l = new List<string>();
        for (int i = 0; i < seconds; i++) { Thread.Sleep(1000); me.Refresh(); double now = me.TotalProcessorTime.TotalMilliseconds; l.Add($"{(now - last) / 10:0}"); last = now; }
        P($"connecté après {linked} ms, {s.Snapshot.Scene} ; % d'un cœur par seconde : {string.Join(" ", l)}"); s.Dispose(); return 0;
    }

    static readonly Dictionary<string, Action> Tests = new()
    {
        ["launch"] = Launch, ["music"] = Music, ["scenery"] = Scenery, ["postcard"] = Postcard, ["butt"] = Butt, ["senses"] = Senses, ["sight"] = Sight, ["handling"] = Handling, ["mapmenu"] = MapMenu, ["wipe"] = Wipe, ["scene"] = SceneInfo, ["plan"] = Plan, ["replan"] = () => { Tell(g => s.Scanner.Redo(g)); Plan(); }, ["operator"] = OperatorTests, ["tp"] = Teleports, ["view"] = Views,
        ["types"] = Types, ["respawn"] = Respawn, ["formula"] = Formula, ["swaps"] = Swaps, ["spawns"] = Spawns, ["go"] = Go, ["reports"] = Reports, ["tidy"] = Tidy, ["restart"] = Restart, ["target"] = Target, ["bones"] = Bones, ["hush"] = () => Hush(true), ["wake"] = () => Hush(false), ["cold"] = Cold, ["rearm"] = Rearm, ["armed"] = Armed, ["effects"] = Effects, ["pellets"] = Pellets, ["quick"] = Quick, ["hands"] = Hands, ["bang"] = Bang, ["stun"] = Stuns, ["speed"] = Speed, ["give"] = Give, ["arsenal"] = Arsenal, ["bullets"] = Bullets, ["ammo"] = Ammo, ["far"] = Far, ["walls"] = Walls, ["dose"] = Dose, ["people"] = People, ["endings"] = Endings, ["doorlist"] = DoorList, ["locks"] = Locks, ["fates"] = Fates, ["squad"] = SquadTests,
        ["doors"] = Doors, ["traps"] = TrapTests, ["mission"] = MissionTests, ["world"] = WorldTests, ["pictures"] = Pictures, ["difficulty"] = Difficulty, ["underfire"] = UnderFire, ["bleed"] = Bleed, ["gear"] = Gear, ["foes"] = Foes, ["ghost"] = Ghost, ["stay"] = Stay, ["devices"] = Devices, ["pieces"] = Pieces, ["trapsreal"] = TrapsReal, ["guard"] = Guard, ["hold"] = Hold,
    };

    /// <summary>
    /// Activités d'équipe sans données partagées : le jeu plante quand un officier en formation les lit.
    /// Aucun mod ne doit en laisser derrière lui.
    /// </summary>
    static void Fragile()
    {
        var l = Ask(g =>
        {
            int at = (g.Ue.FindClass("TeamBaseActivity")?.Size ?? 0) - 8; // dernier champ de la classe, privé
            return at <= 0 ? ["classe introuvable"] : g.Scan("TeamBaseActivity", fresh: true)
                .Where(a => !a.Ref("OwningController").IsNull && g.Ue.Mem.ReadPtr(a.Address + at) == 0)
                .Select(a => $"{a.ClassName} de {a.Ref("OwningCharacter").Name} état={a.Get<byte>("ActivityStatus")}").ToList();
        });
        if (l.Count > 0) { _bad++; P($"  NON activités incomplètes : {string.Join(" ; ", l.Take(6))}"); }
    }

    static void Respawn()
    {
        Photo("mort", 800); P($"   pion={Ask(g => g.Controller.Ref("Pawn").ClassName)} joué={s.Snapshot.Playing}");
        if (Ask(g => g.HasPlayer)) { Off("god"); for (int i = 0; i < 12 && Ask(g => g.HasPlayer && !GameContext.IsDown(g.Me)); i++) { Hurt(60); Sleep(150); } Sleep(2500); Photo("mort", 800); P($"   mort : pion={Ask(g => g.Controller.Ref("Pawn").ClassName)}"); }
        Act("respawn"); var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 8000 && !Ask(g => g.HasPlayer && !GameContext.IsDown(g.Me))) Sleep(50);
        On("god"); Sleep(1500);
        Check("réapparaître", Ask(g => g.HasPlayer && !GameContext.IsDown(g.Me)), $"{sw.ElapsedMilliseconds} ms, pion={Ask(g => g.Controller.Ref("Pawn").ClassName)} pv={Hp()} arme={Ask(g => ModCatalog.EquippedItem(g, g.Me).ClassName)} objets={Ask(g => g.Inventory.List("InventoryItems").Count)}"); Photo("revenu", 800);
        Sheet("reapparition", 2, "mort", "revenu");
    }

    /// <summary>
    /// Une mission terminée est enregistrée dans la vraie progression du joueur : pendant les essais, et après eux,
    /// aucune ne doit se terminer. Volontairement jamais remis à zéro.
    /// </summary>
    static void NoEnd() => Tell(g => { if (!g.Mode.IsNull && g.Mode.IsA("CoopGM")) g.Mode.SetBool("bMissionExfiltrated", true); });

    /// <summary>Protège mon personnage entre deux séries d'essais, quand l'outil est fermé.</summary>
    static void Shield(bool on) => Tell(g =>
    {
        if (!g.HasPlayer || g.Scene != Toc.Core.Game.Scene.Mission) return;
        g.Me.SetBool("bGodMode", on); g.Me.SetBool("bCanBeDamaged", !on);
    });

    static void Types()
    {
        for (int i = 0; i < 6; i++)
        {
            P(Ask(g => $"   {g.Ue.ClassNames.Count()} classes dont {g.Ue.ClassNames.Count(n => n.EndsWith("_C"))} du contenu ; Superbnova={g.Ue.FindClass("Primary_Superbnova_C") is not null} ; objets={g.Ue.ObjectCount} ; dons={M("give").Options!(g).Count}"));
            if (i == 2) { var sw = Stopwatch.StartNew(); Tell(g => g.Ue.ReindexTypes()); P($"   relecture forcée : {sw.ElapsedMilliseconds} ms"); }
            Sleep(700);
        }
    }

    static void Launch()
    {
        var m = MissionLauncher.Defaults.First(x => x.Id == (Environment.GetEnvironmentVariable("TOC_CARTE") ?? "Gas"));
        s.Post(_ => s.Launcher.Start(m, true));
        var sw = Stopwatch.StartNew();
        string last = "";
        while (s.Snapshot.Playing && sw.Elapsed.TotalSeconds < 15) Sleep(20); // l'ancienne mission s'affiche encore un instant
        while (sw.Elapsed.TotalSeconds < 100)
        {
            string now = $"{s.Snapshot.Scene} jouée={s.Snapshot.Playing} « {s.Launcher.Status} » {Ask(g => $"préparation={g.Planning} chargé={g.State.GetBool("bHasHostFinishedLoading")} prêt={g.Controller.Ref("PlayerState").GetBool("bReady")} décompte={g.State.Get<float>("TimeTillGameStartCountdown"):0}")}";
            if (now != last) P($"   {sw.Elapsed.TotalSeconds,5:0.0} s  {last = now}");
            if (s.Snapshot.Playing) break;
            Sleep(50);
        }
        NoEnd(); On("god");
        Check("mission lancée", s.Snapshot.Playing, $"{sw.Elapsed.TotalSeconds:0} s");
    }

    static void SceneInfo()
    {
        Sleep(1200);
        var w = s.Snapshot;
        P($"   « {w.Title} » {w.Map} hôte={w.IsHost} temps={w.Elapsed:0} caméra={w.Camera.Position} fov={w.Camera.Fov:0} aspect={w.Camera.Aspect:0.00} vertical={w.Camera.KeepVertical}");
        P($"   moi={w.Me?.Position} pv={w.Me?.Health:0.00} arme={w.Me?.Weapon}");
        foreach (var k in w.People.GroupBy(p => p.Kind))
            P($"   {k.Key} : {string.Join(" ; ", k.Select(p => $"{p.Label}[{p.State}{(p.Alert ? " alerte" : "")}{(p.Weapon.Length > 0 ? " " + p.Weapon : "")} {p.Health:0.0}]"))}");
        P($"   portes {w.Doors.Count} verrouillées {w.Doors.Count(d => d.Locked)} piégées {w.Doors.Count(d => d.Trapped)} ouvertes {w.Doors.Count(d => Math.Abs(d.OpenAngle) > 5)}");
        P($"   pièges : {string.Join(" ; ", w.Traps.Select(t => $"{t.Label} actif={t.Live} {t.Position}"))}");
        P($"   preuves : {string.Join(" ; ", w.Evidence.Select(t => $"{t.Label}{(t.Weapon ? " (arme)" : "")}"))}");
        P($"   objectifs : {string.Join(" ; ", w.Objectives.Select(t => $"{t.Label}={t.Status}"))}");
        var ready = s.Mods.All.Where(m => !m.Ready).Select(m => $"{m.Id}({m.Blocked})").ToList();
        P($"   mods indisponibles : {(ready.Count == 0 ? "aucun" : string.Join(", ", ready))}");
    }

    static void Plan()
    {
        var sw = Stopwatch.StartNew();
        int last = -1;
        while (sw.Elapsed.TotalSeconds < 50)
        {
            var p = s.Scanner.Plan;
            if (p is { Complete: true }) break;
            int n = p?.Count ?? 0;
            if (n / 2000 != last / 2000) P($"   {sw.Elapsed.TotalSeconds,5:0.0} s  {last = n} cases");
            Sleep(200);
        }
        var plan = s.Scanner.Plan;
        var cells = plan?.Since(0) ?? [];
        if (cells.Length > 0) Draw(cells, Path.Combine(Dir, "plan.png"));
        Check("plan relevé", plan is { Complete: true } && cells.Length > 200, $"{cells.Length} cases en {sw.Elapsed.TotalSeconds:0.0} s, hauteurs {(cells.Length > 0 ? $"{cells.Min(c => c.Z)}..{cells.Max(c => c.Z)}" : "-")}");
    }

    static void Draw(FloorCell[] cells, string file)
    {
        int x0 = cells.Min(c => c.X), y0 = cells.Min(c => c.Y), w = cells.Max(c => c.X) - x0 + 1, h = cells.Max(c => c.Y) - y0 + 1, z0 = cells.Min(c => c.Z), z1 = Math.Max(z0 + 1, cells.Max(c => c.Z));
        int k = Math.Clamp(1400 / Math.Max(w, h), 1, 8);
        using var b = new System.Drawing.Bitmap(w * k, h * k);
        using var g = System.Drawing.Graphics.FromImage(b);
        g.Clear(System.Drawing.Color.Black);
        void Dot(double x, double y, System.Drawing.Brush c, int r) => g.FillEllipse(c, (float)((x / MapPlan.Cell - x0) * k - r), (float)((y / MapPlan.Cell - y0) * k - r), 2 * r, 2 * r);
        foreach (var c in cells.OrderBy(c => c.Z))
        {
            int t = 60 + 190 * (c.Z - z0) / (z1 - z0);
            using var br = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(t / 2, t, 255 - t / 3));
            g.FillRectangle(br, (c.X - x0) * k, (c.Y - y0) * k, k, k);
        }
        foreach (var d in s.Snapshot.Doors) Dot(d.Position.X, d.Position.Y, System.Drawing.Brushes.Yellow, 4);
        foreach (var p in s.Snapshot.People) Dot(p.Position.X, p.Position.Y, p.Kind == CharacterKind.Suspect ? System.Drawing.Brushes.Red : p.Kind == CharacterKind.Civilian ? System.Drawing.Brushes.Cyan : System.Drawing.Brushes.Lime, 5);
        b.Save(file);
        P($"       étendue {w * 0.4:0} x {h * 0.4:0} m");
    }

    static void OperatorTests()
    {
        // invincible (déjà allumé)
        float a = Hp(); Hurt(25); Sleep(150); float b = Hp();
        Check("invincible", b >= a, $"{a:0} -> {b:0} après 25 de dégâts");
        Off("god"); Hurt(20); Sleep(150); float c = Hp(); On("god");
        Check("témoin sans le mod", c < b, $"{b:0} -> {c:0}");
        Act("heal"); Sleep(150); Check("me soigner", Hp() >= a && Hp() > c, $"{c:0} -> {Hp():0}");

        // grenades
        string Stun() => Ask(g => $"étourdi={g.Do(g.Me, "IsStunned")!.ResultBool()} avec={g.Me.Get<byte>("RepStunnedWith")} mult={g.Me.Get<float>("StunMovementSpeedMultiplier"):0.00}");
        bool Dazed() => Ask(g => g.Do(g.Me, "IsStunned")!.ResultBool());
        void Daze(byte t, float d = 3) => Tell(g => g.Do(g.Me, "StartStun", k => k.Set("StunType", t).Set("StunCauser", g.Controller.Address).Set("Duration", d)));
        Daze(3); Sleep(250); string w = Stun(); bool hit = Dazed();
        On("nostun"); Sleep(200); Check("insensible (en cours)", hit && !Dazed(), $"{w} -> {Stun()}");
        Daze(3); Sleep(150); Check("insensible (nouvelle)", !Dazed(), Stun());
        Off("nostun");

        // « Invisible pour l'IA » se vérifie face à de vrais suspects : essai « foes »

        // déplacement
        double Walk(int ms)
        {
            var from = Pos(); var fwd = Ask(g => new FRotator(0, g.CameraRotation.Yaw, 0).Forward); double best = 0;
            for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms;)
            {
                Tell(g => g.Do(g.Me, "AddMovementInput", k => k.Set("WorldDirection", fwd).Set("ScaleValue", 1f).Set("bForce", true)));
                best = Math.Max(best, Ask(g => g.Movement.Get<FVector>("Velocity").Length));
            }
            var d = Pos() - from; Sleep(250);
            Tell(g => g.Teleport(g.Me, from)); Sleep(150);
            return best;
        }
        double v1 = Walk(900); On("speed", 3); double v3 = Walk(700); Off("speed"); double v1b = Walk(900);
        Check("vitesse ×3", v3 > v1 * 1.8 && v1b < v1 * 1.3, $"{v1:0} -> {v3:0} -> {v1b:0} cm/s");

        // saut et gravité
        double Jump()
        {
            double z = Pos().Z, max = 0; Act("jump");
            for (int i = 0; i < 26; i++) { Sleep(40); max = Math.Max(max, Pos().Z - z); }
            Sleep(300); return max;
        }
        double j1 = Jump(); On("gravity", 0.3); double j2 = Jump(); Sleep(700); Off("gravity"); Sleep(400);
        Check("sauter", j1 > 30, $"{j1:0} cm"); Check("gravité ×0,3", j2 > j1 * 1.5, $"{j2:0} cm");

        On("size", 0.5, 700); double sc = Ask(g => g.Me.Ref("RootComponent").Get<FVector>("RelativeScale3D").Z); Off("size", 300);
        double sc1 = Ask(g => g.Me.Ref("RootComponent").Get<FVector>("RelativeScale3D").Z); Check("taille", Math.Abs(sc - 0.5) < 0.01 && Math.Abs(sc1 - 1) < 0.01, $"{sc:0.0} puis {sc1:0.0}");

        // vol libre
        var p0 = Pos(); On("noclip"); Sleep(300); byte mode = Ask(g => g.Movement.Get<byte>("MovementMode")); var p1 = Pos();
        Tell(g => g.Teleport(g.Me, p0 + new FVector(0, 0, 150))); Sleep(500); var p2 = Pos();
        Off("noclip"); Sleep(900); var p3 = Pos(); byte mode2 = Ask(g => g.Movement.Get<byte>("MovementMode"));
        Check("vol libre", mode == 5 && (p1 - p0).Length < 15 && Math.Abs(p2.Z - p0.Z - 150) < 15, $"mode {mode}, reste en l'air à {p2.Z - p0.Z:0} cm");
        Check("vol libre coupé", mode2 is 1 or 2 && Math.Abs(p3.Z - p0.Z) < 25, $"mode {mode2}, écart au sol {p3.Z - p0.Z:0} cm");

        Act("unstick");
    }

    static void Teleports()
    {
        var p0 = Pos(); Act("tp_save");
        Act("tp_aim"); Sleep(250); var p1 = Pos(); Check("au viseur", (p1 - p0).Length > 80, $"{(p1 - p0).Length / 100:0.0} m");
        Act("tp_back"); Sleep(250); Check("annuler", (Pos() - p0).Length < 40, $"écart {(Pos() - p0).Length:0} cm");
        Act("tp_aim"); Sleep(200); Act("tp_load"); Sleep(250); Check("position mémorisée", (Pos() - p0).Length < 40, $"écart {(Pos() - p0).Length:0} cm");
        Act("tp_suspect"); Sleep(300);
        var d = Ask(g => Free(g.Suspects()).Select(c => (GameContext.PositionOf(c) - GameContext.PositionOf(g.Me)).Length).DefaultIfEmpty(1e9).Min());
        Check("aller au suspect", d < 250, $"à {d / 100:0.0} m"); Act("tp_back"); Sleep(200);
        Act("tp_civilian"); Sleep(300);
        d = Ask(g => Free(g.Civilians()).Select(c => (GameContext.PositionOf(c) - GameContext.PositionOf(g.Me)).Length).DefaultIfEmpty(1e9).Min());
        Check("aller au civil", d < 250, $"à {d / 100:0.0} m"); Act("tp_back"); Sleep(200);
    }

    static List<GameObject> Body(GameContext g)
    {
        var l = new List<GameObject>(); Walk(g.Me.Ref("RootComponent"), 0); return l;
        void Walk(GameObject p, int d) { if (p.IsNull || d > 8) return; if (p.IsA("PrimitiveComponent")) l.Add(p); foreach (var c in p.List("AttachChildren")) Walk(c, d + 1); }
    }

    static void Views()
    {
        double Away() => Ask(g => (g.CameraPosition - GameContext.PositionOf(g.Me)).Length);
        // un mur derrière le joueur arrête la caméra : on garde l'orientation la plus dégagée
        string Flags() => Ask(g => string.Join("", Body(g).Select(p => (p.GetBool("bOwnerNoSee") ? "1" : "0") + (p.GetBool("bOnlyOwnerSee") ? "1" : "0"))));
        string f0 = Flags(); double a = Away(); On("third", wait: 900); On("thirddist", 500, 300); double yaw0 = Ask(g => g.CameraRotation.Yaw), best = yaw0, c = 0;
        for (int k = 0; k < 8; k++) { Look(Ask(g => g.CameraPosition + new FRotator(-5, yaw0 + 45 * k, 0).Forward * 800)); Sleep(250); double x = Away(); if (x > c) (c, best) = (x, yaw0 + 45 * k); }
        Look(Ask(g => g.CameraPosition + new FRotator(-5, best, 0).Forward * 800)); Sleep(500); Photo("v3p", 1000);
        Off("thirddist", 500); double b = Away(); Photo("v3p normal", 1000); Off("third", 700); double e = Away(); string f1 = Flags(); Photo("v1p retour", 1000);
        Check("3e personne", b > a + 80, $"{a:0} -> {b:0} cm"); Check("recul 5 m", c > b + 80, $"{c:0} puis {b:0} cm"); Check("retour 1re personne", Math.Abs(e - a) < 25, $"{e:0} cm"); Check("corps remis comme avant", f0 == f1, $"{f0.Length / 2} pièces");
        Act("nvg"); Sleep(1500); bool on = Ask(g => g.Me.GetBool("bNVGOn")); Photo("nvg", 1000); Act("nvg"); Sleep(1200); Check("vision nocturne", on && !Ask(g => g.Me.GetBool("bNVGOn")), "");
    }
}
