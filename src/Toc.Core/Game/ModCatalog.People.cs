using Toc.Core.Unreal;

namespace Toc.Core.Game;

public static partial class ModCatalog
{
    // ---- actions sur un personnage (aussi utilisées par la carte) ------------

    public static void Arrest(GameContext g, IReadOnlyList<GameObject> who)
    {
        var me = g.Me.Address;
        g.DoAll(who.Where(c => !c.GetBool("bSurrendered")), "Surrender");
        g.DoAll(who, "ArrestComplete", (k, _) => k.Set("PlayerMakingArrest", me));
        Report(g, who);
    }

    public static int Report(GameContext g, IEnumerable<GameObject> who)
    {
        var calls = new List<GameCall>();
        foreach (var c in who)
            if (!c.GetBool("bHasBeenReported") && g.Make(g.Me, "Server_ReportTarget", k => k.Set("Character", c.Address)) is { } call)
                calls.Add(call);
        return g.Execute(calls);
    }

    public static void Neutralise(GameContext g, IReadOnlyList<GameObject> who)
    {
        g.DoAll(who, "Kill");
        foreach (var c in who)
            if (GameContext.IsDead(c)) c.Ref("CharacterHealth").Set("HealthStatus", (byte)4); // « Kill » oublie cet état, que le jeu affiche
    }

    public static void KnockOut(GameContext g, IReadOnlyList<GameObject> who) =>
        g.DoAll(who, "Knockout", (k, _) => k.Set("Duration", 120f).Set("bPlayVO", false));

    public static void Heal(GameContext g, IReadOnlyList<GameObject> who) => g.DoAll(who, "ResetHealth");

    /// <summary>Place les personnages en arc devant un point.</summary>
    public static int Gather(GameContext g, IReadOnlyList<GameObject> who, FVector center, double yaw, double distance = 260)
    {
        int moved = 0;
        for (int i = 0; i < who.Count; i++)
        {
            int perRow = 5, row = i / perRow, col = i % perRow;
            int inRow = Math.Min(perRow, who.Count - row * perRow);
            double a = yaw + (col - (inRow - 1) / 2.0) * 24;
            var at = center + new FRotator(0, a, 0).Forward * (distance + row * 130);
            at = FloorNear(g, at, 150, 200) is { } f ? f + new FVector(0, 0, 92) : at;
            if (g.Teleport(who[i], at, a + 180)) moved++;
        }
        return moved;
    }

    static List<GameObject> Free(List<GameObject> l) => [.. l.Where(GameContext.IsActive)];

    static IEnumerable<Mod> People()
    {
        yield return new Mod
        {
            Id = "arrest_suspects", Section = Section.People, Kind = ModKind.Action, Name = "Menotter tous les suspects", Keywords = "arrêter arrestation",
            Help = "Les suspects encore actifs se rendent, sont menottés et signalés au TOC.",
            Needs = InMission,
            Run = r =>
            {
                var l = Free(r.Game.Suspects());
                Arrest(r.Game, l);
                return Count(l.Count, "Aucun suspect à menotter", "suspect menotté", "suspects menottés");
            },
        };
        yield return new Mod
        {
            Id = "arrest_civilians", Section = Section.People, Kind = ModKind.Action, Name = "Menotter tous les civils", Keywords = "arrêter otages",
            Help = "Met tous les civils en sécurité et les signale au TOC.",
            Needs = InMission,
            Run = r =>
            {
                var l = Free(r.Game.Civilians());
                Arrest(r.Game, l);
                return Count(l.Count, "Aucun civil à menotter", "civil menotté", "civils menottés");
            },
        };
        yield return new Mod
        {
            Id = "surrender", Section = Section.People, Kind = ModKind.Action, Name = "Forcer la reddition", Keywords = "rendre mains en l'air",
            Help = "Tout le monde lâche son arme et se met à genoux, sans être menotté.",
            Needs = InMission,
            Run = r =>
            {
                var l = Free([.. r.Game.Suspects(), .. r.Game.Civilians()]);
                r.Game.DoAll(l, "Surrender");
                return Count(l.Count, "Personne à faire se rendre", "personne se rend", "personnes se rendent");
            },
        };
        yield return new Mod
        {
            Id = "kill_suspects", Section = Section.People, Kind = ModKind.Action, Name = "Neutraliser tous les suspects", Keywords = "tuer kill",
            Help = "Met fin à la menace d'un coup. Les suspects menottés sont épargnés.",
            Needs = InMission,
            Run = r =>
            {
                var l = Free(r.Game.Suspects());
                Neutralise(r.Game, l);
                return Count(l.Count, "Aucun suspect à neutraliser", "suspect neutralisé", "suspects neutralisés");
            },
        };
        yield return new Mod
        {
            Id = "ko_suspects", Section = Section.People, Kind = ModKind.Action, Name = "Assommer tous les suspects", Keywords = "knockout ko non létal",
            Help = "Les met au sol deux minutes sans les tuer.",
            Needs = InMission,
            Run = r =>
            {
                var l = Free(r.Game.Suspects());
                KnockOut(r.Game, l);
                return Count(l.Count, "Aucun suspect à assommer", "suspect assommé", "suspects assommés");
            },
        };
        yield return new Mod
        {
            Id = "disarm", Section = Section.People, Kind = ModKind.Action, Name = "Désarmer les suspects", Keywords = "lâcher armes",
            Help = "Fait tomber toutes leurs armes au sol.",
            Needs = InMission,
            Run = r =>
            {
                var l = Free(r.Game.Suspects());
                r.Game.DoAll(l.Select(c => c.Ref("InventoryComp")), "ThrowAllWeapons");
                return Count(l.Count, "Aucun suspect à désarmer", "suspect désarmé", "suspects désarmés");
            },
        };
        yield return new Mod
        {
            Id = "weaken", Section = Section.People, Kind = ModKind.Action, Name = "Affaiblir les suspects", Keywords = "vie faible un coup",
            Help = "Leur laisse un seul point de vie.",
            Needs = InMission,
            Run = r =>
            {
                var l = Free(r.Game.Suspects());
                foreach (var c in l) c.Ref("CharacterHealth").Set("Resource", 1f);
                return Count(l.Count, "Aucun suspect à affaiblir", "suspect affaibli", "suspects affaiblis");
            },
        };
        yield return new Mod
        {
            Id = "freeze", Section = Section.People, Name = "Figer suspects et civils", IntervalMs = 300, Keywords = "geler pause ia statue",
            Help = "Tout le monde s'arrête net, comme des statues. Ton escouade continue de bouger.",
            Needs = InMission,
            Tick = r =>
            {
                foreach (var c in (List<GameObject>)[.. r.Game.Suspects(), .. r.Game.Civilians()])
                {
                    if (GameContext.IsDown(c)) continue;
                    r.Patches.Set(c, "CustomTimeDilation", 0.0001f);
                    r.Patches.SetBool(c.Ref("Controller"), "bStopDecisionMaking", true);
                }
            },
        };
        yield return new Mod
        {
            Id = "passive", Section = Section.People, Name = "Suspects pacifiques", IntervalMs = 300, Keywords = "aveugles sourds ne tirent pas",
            Help = "Ils ne voient, n'entendent et ne visent plus personne.",
            Needs = InMission,
            Tick = r =>
            {
                foreach (var c in r.Game.Suspects())
                    r.Patches.SetBool(c.Ref("Controller"), "bDisableSensePerception", true);
            },
        };
        yield return new Mod
        {
            Id = "ai_speed", Section = Section.People, Kind = ModKind.Slider, Name = "Vitesse des suspects et civils", IntervalMs = 300, Keywords = "ralenti lent rapide",
            Help = "Ralentis ou accélère leurs mouvements sans toucher aux tiens.",
            Min = 0.1, Max = 3, Step = 0.1, Neutral = 1, Unit = "×", Needs = InMission,
            Tick = r =>
            {
                foreach (var c in (List<GameObject>)[.. r.Game.Suspects(), .. r.Game.Civilians()])
                    r.Patches.Set(c, "CustomTimeDilation", (float)r.Value);
            },
        };
        yield return new Mod
        {
            Id = "ai_size", Section = Section.People, Kind = ModKind.Slider, Name = "Taille des suspects et civils", IntervalMs = 700, Keywords = "géant nain drôle fun",
            Help = "Des suspects minuscules ou géants. Juste pour rire.",
            Min = 0.3, Max = 2.5, Step = 0.1, Neutral = 1, Unit = "×", Needs = InMission,
            Tick = r => Resize(r, [.. r.Game.Suspects(), .. r.Game.Civilians()], r.Value),
            Off = r => Resize(r, [.. r.Game.Suspects(), .. r.Game.Civilians()], 1),
        };
        yield return new Mod
        {
            Id = "gather_suspects", Section = Section.People, Kind = ModKind.Action, Name = "Amener les suspects devant moi", Keywords = "téléporter teleport rassembler",
            Help = "Rassemble tous les suspects actifs en face de toi.",
            Needs = InMission,
            Run = r =>
            {
                var l = Free(r.Game.Suspects());
                int n = Gather(r.Game, l, GameContext.PositionOf(r.Game.Me), r.Game.CameraRotation.Yaw);
                return Count(n, "Aucun suspect à déplacer", "suspect devant toi", "suspects devant toi");
            },
        };
        yield return new Mod
        {
            Id = "gather_civilians", Section = Section.People, Kind = ModKind.Action, Name = "Amener les civils devant moi", Keywords = "téléporter teleport rassembler otages",
            Help = "Rassemble tous les civils en face de toi, loin du danger.",
            Needs = InMission,
            Run = r =>
            {
                var l = Free(r.Game.Civilians());
                int n = Gather(r.Game, l, GameContext.PositionOf(r.Game.Me), r.Game.CameraRotation.Yaw);
                return Count(n, "Aucun civil à déplacer", "civil devant toi", "civils devant toi");
            },
        };
        yield return new Mod
        {
            Id = "tp_suspect", Section = Section.People, Kind = ModKind.Action, Name = "Aller au prochain suspect", Keywords = "teleport téléporter trouver dernier",
            Help = "Te place derrière le suspect actif le plus proche. Pratique pour trouver le dernier.",
            Needs = InMission,
            Run = r => GoTo(r.Game, r.Game.Suspects(), N("suspect")),
        };
        yield return new Mod
        {
            Id = "tp_civilian", Section = Section.People, Kind = ModKind.Action, Name = "Aller au prochain civil", Keywords = "teleport téléporter trouver dernier otage",
            Help = "Te place derrière le civil le plus proche qui n'est pas encore en sécurité.",
            Needs = InMission,
            Run = r => GoTo(r.Game, r.Game.Civilians(), N("civil")),
        };
        yield return new Mod
        {
            Id = "spawn", Section = Section.People, Kind = ModKind.Action, Name = "Faire apparaître quelqu'un", Keywords = "spawn suspect civil ajouter ennemi",
            Help = "Ajoute un suspect ou un civil prévu pour ce niveau, là où tu regardes.",
            Needs = InMission,
            Options = g => g is null ? [] : [.. Spawner.Rows(g).Select(x => new Option(x.Name, x.Label))],
            Run = r =>
            {
                var g = r.Game;
                var row = Spawner.Rows(g).FirstOrDefault(x => x.Name == r.Choice || r.Choice.Length == 0);
                if (row is null) return T("Ce niveau ne propose personne à faire apparaître");
                var from = g.CameraPosition;
                var hit = Trace(g, from, from + g.CameraRotation.Forward * 1500);
                var at = hit is { } h ? h.Point + h.Normal * 60 : from + g.CameraRotation.Forward * 400;
                at = FloorNear(g, at, 300, 400) is { } f ? f + new FVector(0, 0, 92) : at;
                var point = Spawner.Points(g, at, 0).FirstOrDefault();
                var who = point.Ue is null ? point : Spawner.Spawn(g, row, point);
                if (who.IsNull) return T("Le jeu n'a pas pu créer ce personnage");
                var d = GameContext.PositionOf(g.Me) - at;
                g.Teleport(who, at, Math.Atan2(d.Y, d.X) * 180 / Math.PI);
                return T($"{row.Label} arrive");
            },
        };
    }

    static string GoTo(GameContext g, List<GameObject> who, string noun)
    {
        var me = GameContext.PositionOf(g.Me);
        var t = Free(who).OrderBy(c => (GameContext.PositionOf(c) - me).Length).FirstOrDefault();
        if (t.Ue is null) return T($"Plus aucun {T(noun)} actif");
        return Behind(g, t) ? T($"Derrière le {T(noun)} le plus proche") : T("Pas assez de place derrière lui");
    }

    /// <summary>Téléporte le joueur derrière un personnage, tourné vers lui.</summary>
    public static bool Behind(GameContext g, GameObject target)
    {
        Remember(g);
        var p = GameContext.PositionOf(target);
        double yaw = GameContext.YawOf(target);
        foreach (double angle in new[] { 180.0, 135, 225, 90, 270, 0 })
        {
            var at = p + new FRotator(0, yaw + angle, 0).Forward * 130;
            if (FloorNear(g, at, 40, 150) is not { } f) continue;
            var to = f + new FVector(0, 0, 95);
            if (!g.Teleport(g.Me, to, yaw)) continue;
            var d = p - to;
            g.Do(g.Controller, "SetControlRotation", k => k.Set("NewRotation", new FRotator(0, Math.Atan2(d.Y, d.X) * 180 / Math.PI, 0)));
            return true;
        }
        return false;
    }
}
