using System.Diagnostics;
using Toc.Core.Game;
using Toc.Core.Unreal;

namespace Toc.Probe;

/// <summary>Derniers mods à prouver par leur effet, et non par la valeur écrite.</summary>
static partial class Live
{
    static double Far(GameObject c) => Ask(g => (GameContext.PositionOf(c) - GameContext.PositionOf(g.Me)).Length / 100);
    static string Shape(GameObject c) => Ask(g => $"{(GameContext.IsKnockedOut(c) ? "assommé" : GameContext.IsActive(c) ? "debout" : "hors de combat")}, pv {Hp(c):0}");
    static void Gone() => Tell(g => { foreach (var c in _foes) if (c.IsLive) g.Do(c, "K2_DestroyActor"); });
    static void Put(GameObject c, double metres) => Tell(g => ModCatalog.Gather(g, [c], GameContext.PositionOf(g.Me), g.CameraRotation.Yaw, metres * 100));

    /// <summary>Isole la musique en coupant les autres sons, puis la coupe avec le mod, et écoute le niveau sonore du jeu.</summary>
    static void Music()
    {
        double Level(string when) { var (a, b) = AudioMeter.Listen(_pid, 2.5, Sleep); P($"       {when,-22} moyenne {a:0.0000}, maximum {b:0.0000}"); return a; }
        void Others(bool on) => Tell(g => { var set = g.First("ReadyOrNotGameUserSettings"); foreach (var (vca, field) in new[] { ("SFX", "SFXSoundVolume"), ("UI", "UISoundVolume") }) g.Do(g.Default("FMODBlueprintStatics"), "VCASetVolume", k => k.Set("Vca", g.Scan("FMODVCA", fresh: true).First(v => v.Name == vca).Address).Set("Volume", on ? set.Get<float>(field) : 0f)); });
        double all = Level("tout"); Others(false); Sleep(900); double only = Level("musique seule"); On("nomusic", wait: 1200); double none = Level("musique coupée"); Off("nomusic", 1000); double back = Level("musique remise"); Others(true); Sleep(600); Level("tout");
        if (only < 0.0005) P("       le jeu ne joue pas de musique en ce moment : essai non concluant"); else Check("couper la musique", none < only * 0.05 && back > 0.0001, $"{only:0.0000} -> {none:0.0000} -> {back:0.0000}"); // au poste, la musique passe sans cesse du fort au très faible
    }

    /// <summary>Coup de crosse : rien à 3 m sans le mod, assommé avec, et jamais un officier.</summary>
    static void Butt()
    {
        Hush(true); On("god"); On("stay"); On("freeze"); Off("melee");
        string Swing(GameObject who)
        {
            Look(Ask(g => GameContext.PositionOf(who) + new FVector(0, 0, 20))); Tell(g => g.Me.Set("LastMeleeTarget", (nint)0)); Sleep(250); bool can = Ask(g => g.Do(g.Me, "CanMelee")!.ResultBool()), hit = false; Tell(g => g.Do(g.Me, "Melee"));
            for (var sw = Stopwatch.StartNew(); sw.ElapsedMilliseconds < 1500; Sleep(4)) hit |= Ask(g => g.Me.Ref("LastMeleeTarget").Address == who.Address);
            return $"à {Far(who):0.0} m, possible={can}, touché={hit}, {Shape(who)}";
        }
        Fresh(3); var foe = _foes[0]; Tell(g => { foreach (var c in _foes.Skip(1)) g.Do(c, "K2_DestroyActor"); }); Put(foe, 1.1); string near = Swing(foe); P($"       sans le mod, tout près : {near}"); Sleep(600);
        Put(foe, 3); string a = Swing(foe); P($"       sans le mod : {a}"); bool still = Ask(g => !GameContext.IsKnockedOut(foe)); Sleep(600);
        On("melee"); string b = Swing(foe); P($"       avec le mod : {b}"); Photo("crosse", 960); Check("coup de crosse assommant", still && Ask(g => GameContext.IsKnockedOut(foe) && Hp(foe) > 0), $"{a} -> {b}");
        var mate = Ask(g => Free(g.Squad()).FirstOrDefault()); if (mate.Ue is not null) { Put(mate, 2); Sleep(500); string c = Swing(mate); Check("officier épargné", Ask(g => !GameContext.IsKnockedOut(mate) && GameContext.IsActive(mate)), c); }
        Off("melee"); Check("portée remise", Ask(g => g.Me.Get<float>("MeleeRange")) < 250, Ask(g => $"{g.Me.Get<float>("MeleeRange")}")); Gone(); Off("freeze"); Off("stay"); NoEnd(); Hush(false);
    }

    /// <summary>Vue et ouïe des suspects, jugées sur ce qu'ils perçoivent vraiment.</summary>
    static void Senses()
    {
        Hush(true); On("god"); Off("passive"); Off("freeze"); On("foe_brave"); On("stay"); Fresh(20);
        double yaw0 = Ask(g => g.CameraRotation.Yaw), best = yaw0; int most = -1;
        void Place(double yaw, double metres) => Tell(g => { ModCatalog.Gather(g, _foes, GameContext.PositionOf(g.Me), yaw, metres * 100); foreach (var c in _foes) { double y = (GameContext.PositionOf(g.Me) - GameContext.PositionOf(c)) is var d ? Math.Atan2(d.Y, d.X) * 180 / Math.PI : 0; g.Do(c.Ref("Controller"), "SetControlRotation", k => k.Set("NewRotation", new FRotator(0, y, 0))); } });
        int Clear() => Ask(g => _foes.Count(c => c.IsLive && g.Do(c.Ref("Controller"), "LineOfSightTo", k => k.Set("Other", g.Me.Address))?.ResultBool() == true));
        for (int k = 0; k < 8 && most < 5; k++) { Place(yaw0 + 45 * k, 20); Sleep(150); int n = Clear(); if (n > most) (most, best) = (n, yaw0 + 45 * k); }
        P($"       à 20 m, au mieux {most} suspects sur {_foes.Count} ont une vue dégagée");
        int Eyes(string name, double value)
        {
            if (value != 1) On("foe_sight", value, 700); Fresh(20); Place(best, 20); Unknown(); int n = Watch($"{name} ({Clear()} en vue, à {_foes.Average(Far):0} m)", 3).Seen; if (value != 1) Off("foe_sight"); return n;
        }
        int a = Eyes("vue normale", 1), b = Eyes("vue ×0,1", 0.1), c = Eyes("vue normale", 1); if (a == 0) P("       personne ne voit à 20 m même sans le mod : non concluant"); else Check("vue des suspects", b == 0 && c > 0, $"{a} -> {b} -> {c} me voient à 20 m");

        On("unseen"); // ils ne peuvent plus que m'entendre
        int Ears(string name, double value)
        {
            if (value != 1) On("foe_hearing", value, 700); Fresh(12); Sleep(900); string t0 = Ask(g => string.Join(" ", _foes.Select(x => x.Ref("Controller").Get<float>("TimeSinceLastExposedToSoundStimulus").ToString("0.0"))));
            Look(Ask(g => g.CameraPosition + new FVector(0, 0, 2000))); Sleep(250); Shoot(80); Sleep(500);
            var l = Ask(g => _foes.Select(x => x.Ref("Controller")).Select(x => (T: x.Get<float>("TimeSinceLastExposedToSoundStimulus"), Ever: x.GetBool("bEverHeardAggressiveStimulus"))).ToList());
            int n = l.Count(x => x.Ever); P($"       {name} : avant {t0} ; après {string.Join(" ", l.Select(x => $"{x.T:0.0}{(x.Ever ? "*" : "")}"))}"); if (value != 1) Off("foe_hearing"); return n;
        }
        int d = Ears("ouïe normale", 1), e = Ears("ouïe ×0", 0), f = Ears("ouïe normale", 1); if (d == 0) P("       aucun n'entend même sans le mod : non concluant"); else Check("ouïe des suspects", e == 0 && f > 0, $"{d} -> {e} -> {f} entendent mon tir à 12 m");
        Off("unseen"); Gone(); Off("foe_brave"); Off("stay"); NoEnd(); Hush(false);
    }

    /// <summary>D'où vient ce qu'un suspect sait de moi : réglage recopié par le jeu, dernier stimulus, liste des officiers vus.</summary>
    static void Sight()
    {
        Hush(true); On("god"); Off("passive"); Off("freeze"); On("foe_brave"); On("stay");
        string Digest() => Ask(g =>
        {
            nint sense = g.Ue.FindObjects("ReadyOrNotAISense_Sight").FirstOrDefault(); if (sense == 0) return "?";
            var m = g.Ue.Mem; nint data = m.Read<nint>(sense + 0xC8); int n = m.Read<int>(sense + 0xD0); var l = new List<string>();
            for (int i = 0; i < Math.Min(n, 64); i++) { float r2 = m.Read<float>(data + 32 * i + 8), lose = m.Read<float>(data + 32 * i + 16), cos = m.Read<float>(data + 32 * i + 4); l.Add($"{Math.Sqrt(Math.Max(r2, 0)) / 100:0}/{Math.Sqrt(Math.Max(lose, 0)) / 100:0} m {Math.Acos(Math.Clamp(cos, -1, 1)) * 180 / Math.PI:0}°"); }
            return string.Join(" | ", l.GroupBy(x => x).Select(x => $"{x.Count()}× {x.Key}"));
        });
        double yaw = Ask(g => g.CameraRotation.Yaw);
        void Place(double metres) => Tell(g => { ModCatalog.Gather(g, _foes, GameContext.PositionOf(g.Me), yaw, metres * 100); foreach (var c in _foes) { var d = GameContext.PositionOf(g.Me) - GameContext.PositionOf(c); g.Do(c.Ref("Controller"), "SetControlRotation", k => k.Set("NewRotation", new FRotator(0, Math.Atan2(d.Y, d.X) * 180 / Math.PI, 0))); } });
        foreach (double v in new[] { 1, 0.1 })
        {
            if (v != 1) On("foe_sight", v, 300); Fresh(30); Place(20); Sleep(300); Unknown(); P($"   vue ×{v} : réglages du jeu {Digest()}");
            for (int k = 0; k < 4; k++)
            {
                Sleep(700); P("     " + Ask(g => string.Join("  ", _foes.Where(c => c.IsLive).Select(c => { var x = c.Ref("Controller"); bool los = g.Do(x, "LineOfSightTo", q => q.Set("Other", g.Me.Address))?.ResultBool() == true; return $"[{(GameContext.PositionOf(c) - GameContext.PositionOf(g.Me)).Length / 100:0} m {(los ? "vue" : "caché")} vu={x.List("RecentlySeenSwat").Any(o => o.Address == g.Me.Address)} stim={x.Get<float>("TimeSinceLastExposedToSightStimulus"):0.0} son={x.Get<float>("TimeSinceLastExposedToSoundStimulus"):0.0} alerte={x.Get<byte>("AwarenessState")} portée={x.Ref("SightConfig").Get<float>("SightRadius") / 100:0} repère={g.Ue.Mem.Read<byte>(x.Ref("AIPerceptionComponent").AddressOf("DominantSense", out _) + 8)}:{g.Ue.NameAt(x.Ref("AIPerceptionComponent").AddressOf("DominantSense", out _) + 12)}]"; }))));
            }
            if (v != 1) Off("foe_sight");
        }
        Gone(); Off("foe_brave"); Off("stay"); NoEnd(); Hush(false);
    }

    /// <summary>Visée rapide, arme levée, vitesse de vol.</summary>
    static void Handling()
    {
        Hush(true); On("passive"); Tell(g => g.Do(g.Me, "EquipPrimaryItem")); Sleep(2000);
        var a = Aim(); On("ads", 3, 500); var b = Aim(); Off("ads", 500); var c = Aim(); string s0 = $"{a.Text} ; avec ×3 {b.Text} ; après {c.Text}";
        if (a.Zoom < 0 || a.Gun < 0) P($"       la visée ne change pas l'image : non concluant ({s0})"); else Check("vitesse de visée", b.Zoom < a.Zoom * 0.6 && b.Gun < a.Gun * 0.6 && c.Zoom > b.Zoom * 1.5 && c.Gun > b.Gun * 1.5, s0);

        // arme baissée : avancer jusqu'à un obstacle
        FVector fwd = default; void Walk(int ms) { for (var sw = Stopwatch.StartNew(); sw.ElapsedMilliseconds < ms; Sleep(8)) Tell(g => g.Do(g.Me, "AddMovementInput", k => k.Set("WorldDirection", fwd).Set("ScaleValue", 1f).Set("bForce", true))); }
        bool Low() => Ask(g => g.Me.GetBool("bLowReadyPointUp") || g.Me.GetBool("bLowReadyPointDown")); Act("tp_save"); bool low = false; double yaw = Ask(g => g.CameraRotation.Yaw);
        for (int k = 0; k < 4 && !low; k++) { fwd = new FRotator(0, yaw + 90 * k, 0).Forward; Look(Ask(g => g.CameraPosition + fwd * 1000)); for (int i = 0; i < 5 && !low; i++) { Walk(900); low = Low(); } }
        if (!low) P("       pas d'obstacle trouvé : non concluant");
        else { On("ready", wait: 1200); Walk(300); bool on = Low(); Photo("arme levée", 960); Off("ready", 900); Walk(300); bool off = Low(); Check("arme toujours levée", !on && off, $"baissée devant l'obstacle : {low} -> {on} -> {off}"); }
        Act("tp_load"); Sleep(400);

        // vol libre à deux vitesses
        double Fly(double v) { Act("tp_load"); Sleep(200); On("flyspeed", v, 100); On("noclip"); Tell(g => g.Teleport(g.Me, GameContext.PositionOf(g.Me) + new FVector(0, 0, 900))); Sleep(400); var p = Pos(); ModCatalog.TestKeys = k => k == 0x39 /* Espace */; Sleep(700); ModCatalog.TestKeys = _ => false; double m = (Pos() - p).Length / 100; Off("noclip"); Off("flyspeed"); ModCatalog.TestKeys = null; return m; }
        double x1 = Fly(1), x3 = Fly(3); Act("tp_load"); Sleep(500); Check("vitesse de vol", x3 > x1 * 1.8, $"{x1:0.0} m puis {x3:0.0} m en 0,7 s à ×3"); Off("passive"); Hush(false);
    }

    /// <summary>Met en joue et suit l'image : délai du zoom et délai de l'arme jusqu'au centre, en millisecondes.</summary>
    static (double Zoom, double Gun, string Text) Aim()
    {
        var gun = Ask(g => ModCatalog.EquippedItem(g, g.Me)); var scope = gun.Ref("ScopeAttachment"); var part = scope.IsNull ? gun.Ref("ItemMesh") : scope;
        (double Fov, double Side) Now() => Ask(g =>
        {
            var c = SnapshotReader.Camera(g); var at = g.Do(part, "K2_GetComponentLocation")!.Result<FVector>() - c.Position; double y = (c.Rotation.Yaw + 90) * Math.PI / 180; return (c.Fov, at.X * Math.Cos(y) + at.Y * Math.Sin(y));
        });
        Tell(g => g.Do(g.Me, "GamepadADSReleased")); Sleep(1000); var l = new List<(double T, double Fov, double Side)>(); var a = Now(); Tell(g => g.Do(g.Me, "GamepadADSPressed")); var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 1100) { var v = Now(); l.Add((sw.Elapsed.TotalMilliseconds, v.Fov, v.Side)); }
        Tell(g => g.Do(g.Me, "GamepadADSReleased")); var z = l[^1]; double At(Func<(double T, double Fov, double Side), double> f, double from, double to) => Math.Abs(to - from) < 0.5 ? -1 : l.First(x => Math.Abs(f(x) - from) >= Math.Abs(to - from) * 0.9).T;
        double t = At(x => x.Fov, a.Fov, z.Fov), m = At(x => x.Side, a.Side, z.Side); return (t, m, $"zoom {t:0} ms, arme {m:0} ms");
    }

    /// <summary>Les actions proposées d'un clic sur la carte de l'outil.</summary>
    static void MapMenu()
    {
        Hush(true); On("god"); On("stay"); On("passive"); On("freeze");
        string Do(TargetKind kind, GameObject o, string label)
        {
            Sleep(500); var t = new MapTarget(kind, o.Address, Ask(g => GameContext.PositionOf(o))); var all = MapActions.For(t, s.Snapshot); var a = all.FirstOrDefault(x => x.Label == label);
            if (a is null) return $"« {label} » absent : {string.Join(", ", all.Select(x => x.Label))}"; string r = Ask(g => a.Do(g, t)); Sleep(600); return r;
        }
        PersonState? St(GameObject c) => s.Snapshot.People.FirstOrDefault(p => p.Address == c.Address)?.State;
        Fresh(9); var (u, v, w, x) = (_foes[0], _foes[1], _foes[2], _foes[3]);
        string r1 = Do(TargetKind.Suspect, u, "L'amener ici"); Check("carte : amener", Far(u) < 3.2, $"{r1}, à {Far(u):0.0} m");
        string r2 = Do(TargetKind.Suspect, u, "Faire se rendre"); Sleep(1500); Check("carte : faire se rendre", St(u) == PersonState.Surrendered, $"{r2} ({St(u)})");
        string r3 = Do(TargetKind.Suspect, v, "Menotter"); Sleep(2500); Check("carte : menotter", St(v) == PersonState.Arrested, $"{r3} ({St(v)})"); string r4 = Do(TargetKind.Suspect, v, "Signaler au TOC"); P($"       signaler : {r4}");
        string r5 = Do(TargetKind.Suspect, w, "Assommer"); Sleep(600); Check("carte : assommer", St(w) == PersonState.KnockedOut, $"{r5} ({St(w)})"); string r5b = Do(TargetKind.Suspect, w, "Menotter"); Sleep(2500); Check("carte : menotter un assommé", St(w) == PersonState.Arrested, $"{r5b} ({St(w)})"); string r6 = Do(TargetKind.Suspect, x, "Neutraliser"); Sleep(600); Check("carte : neutraliser", St(x) == PersonState.Dead, $"{r6} ({St(x)})");
        string r7 = Do(TargetKind.Suspect, _foes[4], "Aller derrière"); Check("carte : aller derrière", Far(_foes[4]) < 2.6, $"{r7}, à {Far(_foes[4]):0.0} m");
        var mate = Ask(g => Free(g.Squad()).FirstOrDefault()); if (mate.Ue is not null) { string r8 = Do(TargetKind.Squad, mate, "L'amener ici"); Check("carte : amener l'officier", Far(mate) < 3.2, $"{r8}, à {Far(mate):0.0} m"); string r9 = Do(TargetKind.Squad, mate, "Soigner"), r10 = Do(TargetKind.Squad, mate, "Le rejoindre"); P($"       {r9} ; {r10}"); }

        var d = s.Snapshot.Doors.First(q => !q.Broken && !q.Trapped && !q.Locked && Math.Abs(q.OpenAngle) < 5); var door = Ask(g => g.O(d.Address)); DoorInfo D() => s.Snapshot.Doors.First(q => q.Address == d.Address);
        string o1 = Do(TargetKind.Door, door, "Ouvrir"); Sleep(1500); Check("carte : ouvrir", Math.Abs(D().OpenAngle) > 5, $"{o1} ({D().OpenAngle:0}°)"); string o2 = Do(TargetKind.Door, door, "Fermer"); Sleep(1500); Check("carte : fermer", Math.Abs(D().OpenAngle) < 5, $"{o2} ({D().OpenAngle:0}°)");
        string o3 = Do(TargetKind.Door, door, "Verrouiller"); bool k1 = D().Locked; string o4 = Do(TargetKind.Door, door, "Déverrouiller"); bool k2 = D().Locked; Check("carte : serrure", k1 && !k2 || o3.StartsWith("Cette porte"), $"{o3} ; {o4}"); string o5 = Do(TargetKind.Door, door, "Défoncer"); Sleep(700); Check("carte : défoncer", D().Broken, o5);
        Act("tp_save"); string o6 = Do(TargetKind.Door, door, "Y aller"); Check("carte : y aller", Ask(g => (GameContext.PositionOf(door) - GameContext.PositionOf(g.Me)).Length) < 400, o6);
        if (s.Snapshot.Evidence.FirstOrDefault() is { } ev) { var eo = Ask(g => g.O(ev.Address)); int n0 = s.Snapshot.Evidence.Count; string e1 = Do(TargetKind.Evidence, eo, "Ramasser"); Sleep(900); Check("carte : ramasser", s.Snapshot.Evidence.Count < n0, $"{e1}, {n0} -> {s.Snapshot.Evidence.Count}"); }
        Act("tp_load"); Sleep(500); Tell(g => { foreach (var c in _foes) if (c.IsLive) g.Do(c, "K2_DestroyActor"); }); Off("freeze"); Off("passive"); Off("stay"); NoEnd(); Hush(false);
    }

    /// <summary>Tous les suspects d'un coup, puis retour au poste. La fin de mission reste bloquée jusqu'au départ.</summary>
    static void Wipe()
    {
        _sealed = true; On("god"); NoEnd(); int n0 = Ask(g => Free(g.Suspects()).Count); string a = Act("ko_suspects"); Sleep(1500); var l = Ask(g => g.Suspects().Select(c => (Up: GameContext.IsActive(c) && !GameContext.IsKnockedOut(c), Hp: Hp(c))).ToList());
        Check("assommer tous les suspects", n0 > 0 && !l.Any(x => x.Up), $"{a} ; {n0} debout -> {l.Count(x => x.Up)}, {l.Count(x => x.Hp > 0)} en vie"); Photo("assommés", 960);
        Act("reinforce"); Sleep(1800); int n1 = Ask(g => Free(g.Suspects()).Count); string b = Act("kill_suspects"); Sleep(1200); int n2 = Ask(g => Free(g.Suspects()).Count); Check("neutraliser tous les suspects", n1 > 0 && n2 == 0, $"{b} ; {n1} debout -> {n2}");
        bool held = Ask(g => g.Mode.GetBool("bMissionExfiltrated")); P($"       fin de mission bloquée : {held}, mission toujours en cours : {s.Snapshot.Playing}"); if (!held) { P("  NON la fin n'est pas bloquée"); return; }
        string c = Act("station"); var sw = Stopwatch.StartNew(); while (s.Snapshot.Scene != Toc.Core.Game.Scene.Station && sw.Elapsed.TotalSeconds < 70) Sleep(100); Check("retour au poste", s.Snapshot.Scene == Toc.Core.Game.Scene.Station, $"{c}, {sw.Elapsed.TotalSeconds:0} s"); Sleep(4000);
        _sealed = false; P($"       au poste : personnage={Ask(g => g.HasPlayer)} hôte={s.Snapshot.IsHost} ; mods utilisables : {string.Join(" ", s.Mods.All.Where(m => m.Ready).Select(m => m.Id))}");
    }

    /// <summary>Met en place une scène immobile : cinq suspects, deux civils et un officier devant moi, pour contrôler les repères de la surcouche.</summary>
    static void Scenery()
    {
        On("god"); On("stay"); Fresh(9); Tell(g =>
        {
            var at = GameContext.PositionOf(g.Me); double yaw = g.CameraRotation.Yaw; var civil = Free(g.Civilians()).Take(2).ToList(); ModCatalog.Gather(g, civil, at, yaw + 6, 600); ModCatalog.Gather(g, [.. Free(g.Squad()).Take(1)], at, yaw - 22, 400);
            foreach (var c in g.Suspects().Concat(g.Civilians()).Concat(g.Squad())) { c.Set("CustomTimeDilation", 0.0001f); c.Ref("Controller").SetBool("bStopDecisionMaking", true); }
        });
        Look(Ask(g => GameContext.PositionOf(_foes[2]) + new FVector(0, 0, 10))); Sleep(900); Photo("scène", 1280); P($"       {string.Join(" ; ", s.Snapshot.People.Where(p => p.Active).Select(p => $"{p.Label} {(p.Position - s.Snapshot.Me!.Position).Length / 100:0} m"))}");
    }

    /// <summary>
    /// Se place pour une photo de présentation : retire les suspects d'essai qui m'entourent, puis va où le dit TOC_VUE
    /// (« x y z vers-x vers-y vers-z ») ; sans elle, liste seulement les positions.
    /// </summary>
    static void Postcard()
    {
        On("god"); On("stay"); var me = Pos();
        Tell(g =>
        {
            foreach (var c in g.Suspects()) if ((GameContext.PositionOf(c) - me).Length < 2000) g.Do(c, "K2_DestroyActor");
            var near = g.Civilians().ToLookup(c => (GameContext.PositionOf(c) - me).Length < 2000);
            if (near[true].Any() && near[false].Any()) ModCatalog.Gather(g, [.. near[true]], GameContext.PositionOf(near[false].First()), 0, 300);
            foreach (var c in g.Suspects().Concat(g.Civilians()).Concat(g.Squad())) { c.Set("CustomTimeDilation", 1f); c.Ref("Controller").SetBool("bStopDecisionMaking", false); }
        });
        var view = (Environment.GetEnvironmentVariable("TOC_VUE") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        if (view.Length == 6)
        {
            var at = new FVector(view[0], view[1], view[2]);
            bool ok = Ask(g => g.Teleport(g.Me, (ModCatalog.FloorNear(g, at) ?? at) + new FVector(0, 0, 95))); Sleep(300); Look(new(view[3], view[4], view[5])); Tell(g => ModCatalog.Gather(g, [.. Free(g.Squad())], GameContext.PositionOf(g.Me), g.CameraRotation.Yaw, 350)); Sleep(1500); P($"       placé={ok} {Pos()}"); Photo("carte postale", 1600);
        }
        else Sleep(700);
        var w = s.Snapshot; string At(FVector p) => $"{p.X:0},{p.Y:0},{p.Z:0}";
        P($"       moi {At(w.Me!.Position)} ; {string.Join(" ; ", w.People.Select(p => $"{p.Label} {At(p.Position)}"))}"); P($"       portes {string.Join(" ; ", w.Doors.Select(d => $"{At(d.Position)}"))}");
    }
}
