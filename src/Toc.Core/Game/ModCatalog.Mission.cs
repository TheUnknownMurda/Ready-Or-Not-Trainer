using Toc.Core.Unreal;

namespace Toc.Core.Game;

public static partial class ModCatalog
{
    // =========================================================================
    //  Escouade
    // =========================================================================

    const byte SquadTeam = 5; // ETeamType::TT_SQUAD (rouge et bleu ensemble)

    static Mod Order(string id, string name, string help, string function, string words, Func<ModRun, Action<GameCall>> args) => new()
    {
        Id = id, Section = Section.Squad, Kind = ModKind.Action, Name = name, Help = help, Keywords = "ordre commande swat " + words,
        Needs = InMission,
        Run = r =>
        {
            var manager = r.Game.First("SWATManager");
            return r.Game.Do(manager, function, args(r))?.Ok == true ? T($"Ordre donné : {Lang.Inside(T(name))}") : T("L'escouade ne répond pas");
        },
    };

    static IEnumerable<Mod> Squad()
    {
        yield return new Mod
        {
            Id = "squad_god", Section = Section.Squad, Name = "Escouade invincible", IntervalMs = 300, Keywords = "swat coéquipiers god mode",
            Help = "Tes officiers ne peuvent plus être blessés ni tués.",
            Needs = InMission,
            Tick = r =>
            {
                foreach (var c in r.Game.Squad())
                {
                    r.Patches.SetBool(c, "bGodMode", true);
                    r.Patches.SetBool(c, "bCanBeDamaged", false);
                    r.Patches.SetBool(c.Ref("CharacterHealth"), "bUnlimited", true);
                }
            },
        };
        yield return new Mod
        {
            Id = "squad_ammo", Section = Section.Squad, Name = "Munitions infinies pour l'escouade", IntervalMs = 800, Keywords = "swat balles chargeurs officiers",
            Help = "Les chargeurs de tes officiers ne se vident plus.",
            Needs = InMission,
            Tick = r =>
            {
                foreach (var c in r.Game.Squad())
                    foreach (var w in Weapons(c)) r.Patches.SetBool(w, "bInfiniteAmmo", true);
            },
        };
        yield return new Mod
        {
            Id = "squad_heal", Section = Section.Squad, Kind = ModKind.Action, Name = "Soigner l'escouade", Keywords = "swat vie santé",
            Help = "Remet tous les officiers debout à pleine santé.",
            Needs = InMission,
            Run = r =>
            {
                var l = r.Game.Squad();
                Heal(r.Game, l);
                return Count(l.Count, "Aucun officier à soigner", "officier soigné", "officiers soignés");
            },
        };
        yield return new Mod
        {
            Id = "squad_here", Section = Section.Squad, Kind = ModKind.Action, Name = "Amener l'escouade ici", Keywords = "swat téléporter rassembler",
            Help = "Téléporte tes officiers juste derrière toi.",
            Needs = InMission,
            Run = r =>
            {
                var l = r.Game.Squad().Where(c => !GameContext.IsDown(c)).ToList();
                int n = Gather(r.Game, l, GameContext.PositionOf(r.Game.Me), r.Game.CameraRotation.Yaw + 180, 170);
                return Count(n, "Aucun officier à déplacer", "officier derrière toi", "officiers derrière toi");
            },
        };
        yield return new Mod
        {
            Id = "squad_speed", Section = Section.Squad, Kind = ModKind.Slider, Name = "Vitesse de l'escouade", IntervalMs = 300, Keywords = "swat rapide",
            Help = "Tes officiers se déplacent, tirent et rechargent plus vite.",
            Min = 0.5, Max = 3, Step = 0.1, Neutral = 1, Unit = "×", Needs = InMission,
            Tick = r =>
            {
                foreach (var c in r.Game.Squad()) r.Patches.Set(c, "CustomTimeDilation", (float)r.Value);
            },
        };
        yield return Order("order_fallin", "En formation", "L'escouade se regroupe derrière toi.", "GiveFallInCommand", "suivre regrouper",
            _ => k => k.Set("TeamType", SquadTeam).Set("FallInPattern", (byte)0));
        yield return Order("order_hold", "Tenez la position", "L'escouade s'arrête et couvre la zone.", "GiveHoldCommand", "arrêter attendre",
            _ => k => k.Set("TeamType", SquadTeam));
        yield return Order("order_search", "Fouillez et sécurisez", "L'escouade nettoie la zone autour de toi et ramasse les preuves.", "GiveSearchAndSecureCommand", "fouiller nettoyer preuves",
            r =>
            {
                var at = GameContext.PositionOf(r.Game.Me);
                return k => k.Set("TeamType", SquadTeam).Set("CommandLocation", at).Set("bOnlyCurrentRoom", false);
            });
        yield return Order("order_move", "Allez là où je regarde", "L'escouade avance jusqu'au point que tu vises.", "GiveMoveCommand", "avancer déplacer",
            r =>
            {
                var from = r.Game.CameraPosition;
                var to = Trace(r.Game, from, from + r.Game.CameraRotation.Forward * 20000)?.Point ?? from;
                return k => k.Set("TeamType", SquadTeam).Set("CommandLocation", to);
            });
        yield return new Mod
        {
            Id = "roster_calm", Section = Section.Squad, Kind = ModKind.Action, Name = "Commandant : stress à zéro", Keywords = "roster moral psychologue campagne",
            Help = "Efface le stress de tous les officiers de ta campagne.",
            Warning = "Modifie ta campagne Commandant. Fais une sauvegarde avant (page Sauvegardes).",
            Needs = Needs.Host,
            Run = r =>
            {
                var l = Roster(r.Game);
                foreach (var c in l) c.Set("StressLevel", 0f);
                return Count(l.Count, "Aucun officier dans ta campagne", "officier détendu", "officiers détendus");
            },
        };
        yield return new Mod
        {
            Id = "roster_ready", Section = Section.Squad, Kind = ModKind.Action, Name = "Commandant : tout le monde disponible", Keywords = "roster thérapie blessé repos campagne",
            Help = "Les officiers blessés, en repos ou en thérapie redeviennent disponibles tout de suite.",
            Warning = "Modifie ta campagne Commandant. Fais une sauvegarde avant (page Sauvegardes).",
            Needs = Needs.Host,
            Run = r =>
            {
                var l = Roster(r.Game);
                if (l.Count == 0) return T("Aucune campagne Commandant chargée");
                r.Game.Do(r.Game.Controller, "RosterInstantFinishStatus");
                foreach (var c in l) c.Set("MissionsUntilReturn", 0);
                return T("Tous les officiers sont disponibles");
            },
        };
        yield return new Mod
        {
            Id = "roster_traits", Section = Section.Squad, Kind = ModKind.Action, Name = "Commandant : débloquer les traits", Keywords = "roster compétence bonus campagne",
            Help = "Active tout de suite le trait spécial de chaque officier.",
            Warning = "Modifie ta campagne Commandant. Fais une sauvegarde avant (page Sauvegardes).",
            Needs = Needs.Host,
            Run = r =>
            {
                var l = Roster(r.Game);
                foreach (var c in l) c.SetBool("bTraitUnlocked", true);
                return Count(l.Count, "Aucun officier dans ta campagne", "trait débloqué", "traits débloqués");
            },
        };
    }

    static List<GameObject> Roster(GameContext g) => g.First("RosterManager").List("Characters");

    // =========================================================================
    //  Portes et pièges
    // =========================================================================

    public static void OpenDoor(GameContext g, IReadOnlyList<GameObject> doors, bool open)
    {
        if (open)
        {
            g.DoAll(doors.Where(d => d.GetBool("bLocked")), "UnlockDoor", (k, _) => k.Set("bUnlockSubDoor", true));
            g.DoAll(doors, "OpenDoor_Debug");
        }
        else g.DoAll(doors, "CloseDoor_Debug");
    }

    public static int DisarmTraps(GameContext g, bool fresh = true)
    {
        var live = Traps(g, fresh).Where(t => t.Get<byte>("TrapStatus") == 0).ToList();
        return g.DoAll(live, "OnTrapDisarmed", (k, _) => k.Set("DisarmedBy", g.Me.Address));
    }

    /// <summary>Pièges de porte et pièges isolés du niveau.</summary>
    public static List<GameObject> Traps(GameContext g, bool fresh = false) =>
        [.. g.State.List("AllDoorTrapActors")
            .Concat(g.State.List("AllDoors").Select(d => d.Ref("AttachedTrap")).Where(t => !t.IsNull))
            .Concat(g.Scan("TrapActor", fresh))
            .Where(t => t.IsLive).Distinct()];

    static Mod DoorAction(string id, string name, string help, string words, Func<GameContext, List<GameObject>, string> act) => new()
    {
        Id = id, Section = Section.Doors, Kind = ModKind.Action, Name = name, Help = help, Keywords = "portes " + words, Needs = InMission,
        Run = r => act(r.Game, [.. r.Game.Doors().Where(d => !d.GetBool("bDoorBroken"))]),
    };

    static IEnumerable<Mod> Doors()
    {
        yield return DoorAction("doors_unlock", "Déverrouiller toutes les portes", "Plus besoin de crocheter ni de défoncer.", "serrure crochet clé",
            (g, l) =>
            {
                var locked = l.Where(d => d.GetBool("bLocked")).ToList();
                g.DoAll(locked, "UnlockDoor", (k, _) => k.Set("bUnlockSubDoor", true));
                return Count(locked.Count, "Aucune porte verrouillée", "porte déverrouillée", "portes déverrouillées");
            });
        yield return DoorAction("doors_open", "Ouvrir toutes les portes", "Déverrouille et ouvre tout le bâtiment.", "ouvrir",
            (g, l) => { OpenDoor(g, l, true); return T($"{l.Count} portes ouvertes"); });
        yield return DoorAction("doors_close", "Fermer toutes les portes", "Referme tout le bâtiment.", "fermer",
            (g, l) => { OpenDoor(g, l, false); return T($"{l.Count} portes fermées"); });
        yield return DoorAction("doors_lock", "Verrouiller toutes les portes", "Ferme tout et verrouille les portes qui ont une serrure. Sans suspect libre, le jeu les déverrouille aussitôt, sauf avec « Rester dans la mission ».", "bloquer enfermer",
            (g, l) =>
            {
                g.DoAll(l, "CloseDoor_Debug");
                g.DoAll(l, "LockDoor", (k, _) => k.Set("bLockSubDoor", true));
                if (Free(g.Suspects()).Count == 0 && !g.Mode.GetBool("bMissionExfiltrated")) return T("Plus aucun suspect libre : le jeu garde les portes déverrouillées");
                int locked = l.Count(d => d.GetBool("bLocked"));
                return locked == l.Count ? T($"{locked} portes verrouillées") : T($"{locked} portes verrouillées ; {l.Count - locked} sans serrure, seulement fermées");
            });
        yield return DoorAction("doors_wedges", "Retirer toutes les cales", "Enlève les cales posées sous les portes.", "cale wedge",
            (g, l) => { g.DoAll(l, "RemoveWedges"); return T("Cales retirées"); });
        yield return DoorAction("doors_reveal", "Révéler serrures et pièges à l'escouade", "Tes officiers savent quelles portes sont verrouillées ou piégées.", "scanner connaître",
            (g, l) =>
            {
                g.DoAll(l, "SetDoorTrapKnowledge", (k, _) => k.Set("bSuspectTeam", false).Set("bKnowledge", true));
                g.DoAll(l, "SetDoorLockKnowledge", (k, _) => k.Set("bSuspectTeam", false).Set("bKnowledge", true));
                return T("L'escouade connaît l'état de toutes les portes");
            });
        yield return new Mod
        {
            Id = "traps_off", Section = Section.Doors, Kind = ModKind.Action, Name = "Désamorcer tous les pièges", Keywords = "bombe explosif alarme flash fil",
            Help = "Neutralise explosifs, flashs, alarmes et gaz posés sur les portes.",
            Needs = InMission,
            Run = r => Count(DisarmTraps(r.Game), "Aucun piège actif", "piège désamorcé", "pièges désamorcés"),
        };
        yield return new Mod
        {
            Id = "traps_auto", Section = Section.Doors, Name = "Désamorçage automatique", IntervalMs = 3000, Keywords = "pièges bombe sécurité",
            Help = "Désamorce les pièges dès qu'ils apparaissent, pendant toute la mission.",
            Needs = InMission,
            Tick = r => DisarmTraps(r.Game, false),
        };
        yield return new Mod
        {
            Id = "ghostdoors", Section = Section.Doors, Name = "Portes ouvertes devant moi", IntervalMs = 200, Keywords = "ouvrir automatique",
            Help = "Les portes à moins de 2 m s'ouvrent toutes seules quand tu avances.",
            Needs = InMission,
            Tick = r =>
            {
                var me = GameContext.PositionOf(r.Game.Me);
                var fwd = new FRotator(0, r.Game.CameraRotation.Yaw, 0).Forward;
                var near = r.Game.Doors().Where(d =>
                {
                    var v = GameContext.PositionOf(d) - me;
                    return v.Length < 210 && v.Dot(fwd) > 0 && !r.Memo.ContainsKey($"d{d.Address}");
                }).ToList();
                if (near.Count == 0) return;
                foreach (var d in near) r.Memo[$"d{d.Address}"] = true;
                OpenDoor(r.Game, near, true);
            },
        };
    }

    // =========================================================================
    //  Mission
    // =========================================================================

    /// <summary>Preuves pas encore ramassées : objets de mission et armes tombées au sol.</summary>
    public static List<GameObject> Evidence(GameContext g)
    {
        var res = new List<GameObject>();
        foreach (var e in g.State.List("AllEvidenceActors").Concat(g.State.List("AllItems")))
        {
            if (!e.IsLive) continue;
            var c = e.Ref("EvidenceComponent");
            if (c.IsNull || c.Get<byte>("EvidenceState") is 1 or 2) continue;
            if (e.IsA("BaseItem") && (e.GetBool("bInInventory") || !e.Ref("Owner").IsNull || !c.GetBool("bIsActive"))) continue;
            res.Add(e);
        }
        return res;
    }

    static IEnumerable<Mod> Mission()
    {
        yield return new Mod
        {
            Id = "win", Section = Section.Mission, Kind = ModKind.Action, Name = "Terminer la mission", Keywords = "gagner victoire réussir finir",
            Help = "Règle tout ce qui reste (suspects, civils, pièges, objectifs, preuves) puis termine la mission en succès.",
            Warning = "Compte comme une vraie réussite dans ta progression.",
            Needs = InMission,
            Run = r =>
            {
                var g = r.Game;
                Arrest(g, Free([.. g.Suspects(), .. g.Civilians()]));
                DisarmTraps(g);
                ReportEverything(g);
                CollectEvidence(g);
                g.DoAll(g.State.List("MissionObjectives").Where(o => o.Get<byte>("ObjectiveStatus") == 0), "ObjectiveCompleted");
                g.Do(g.Mode, "MissionEnd", k => k.Set("bSuccess", true));
                return T("Mission réussie");
            },
        };
        yield return new Mod
        {
            // le jeu vérifie en boucle si tout est réglé, sauf quand l'équipe est déjà notée comme repartie
            Id = "stay", Section = Section.Mission, Name = "Rester dans la mission", IntervalMs = 300, Keywords = "fin automatique terminer continuer explorer finir",
            Help = "La mission ne se termine plus toute seule quand tout est réglé. Coupe ce mod pour la laisser se terminer.",
            Needs = InMission,
            Tick = r => r.Patches.SetBool(r.Game.Mode, "bMissionExfiltrated", true),
        };
        yield return new Mod
        {
            Id = "objectives", Section = Section.Mission, Kind = ModKind.Action, Name = "Accomplir tous les objectifs", Keywords = "objectif valider",
            Help = "Valide chaque objectif. Quand tout le reste est réglé aussi, le jeu termine la mission, sauf avec « Rester dans la mission ».",
            Needs = InMission,
            Run = r =>
            {
                var l = r.Game.State.List("MissionObjectives").Where(o => o.Get<byte>("ObjectiveStatus") == 0).ToList();
                return Count(r.Game.DoAll(l, "ObjectiveCompleted"), "Aucun objectif en cours", "objectif accompli", "objectifs accomplis");
            },
        };
        yield return new Mod
        {
            Id = "evidence", Section = Section.Mission, Kind = ModKind.Action, Name = "Ramasser toutes les preuves", Keywords = "armes sécuriser indices",
            Help = "Sécurise les armes au sol et les indices du niveau.",
            Needs = InMission,
            Run = r => Count(CollectEvidence(r.Game), "Aucune preuve à ramasser", "preuve ramassée", "preuves ramassées"),
        };
        yield return new Mod
        {
            Id = "report", Section = Section.Mission, Kind = ModKind.Action, Name = "Tout signaler au TOC", Keywords = "rapport radio corps",
            Help = "Signale les corps, les arrestations et les éléments importants encore non rapportés.",
            Needs = InMission,
            Run = r => Count(ReportEverything(r.Game), "Rien à signaler", "élément signalé", "éléments signalés"),
        };
        yield return new Mod
        {
            Id = "notime", Section = Section.Mission, Name = "Sans limite de temps", IntervalMs = 500, Keywords = "chrono timer bombe illimité",
            Help = "Arrête le compte à rebours de la mission.",
            Needs = InMission,
            Tick = r =>
            {
                r.Patches.SetBool(r.Game.State, "bUseTimelimit", false);
                float left = r.Game.State.Get<float>("RoundTimeRemaining");
                if (left is > 0 and < 600) r.Game.State.Set("RoundTimeRemaining", 3600f);
            },
        };
        yield return new Mod
        {
            Id = "restart", Section = Section.Mission, Kind = ModKind.Action, Name = "Recommencer la mission", Keywords = "relancer restart",
            Help = "Recharge le même niveau avec de nouveaux placements.",
            Needs = Needs.Mission | Needs.Host,
            Run = r => MissionLauncher.Reload(r.Game),
        };
        yield return new Mod
        {
            Id = "station", Section = Section.Mission, Kind = ModKind.Action, Name = "Retourner au poste", Keywords = "station lobby quitter",
            Help = "Quitte la mission et revient au poste de police.",
            Needs = Needs.Mission | Needs.Host,
            Run = r => r.Game.Do(r.Game.Mode, "ReturnToStation")?.Ok == true ? T("Retour au poste") : T("Retour impossible pour l'instant"),
        };
        yield return new Mod
        {
            Id = "respawn", Section = Section.Mission, Kind = ModKind.Action, Name = "Réapparaître", Keywords = "mort ressusciter revive respawn",
            Help = "Revient en jeu après être mort, sans relancer la mission.",
            Needs = Needs.Mission | Needs.Host,
            Run = r => r.Game.Do(r.Game.Mode, "RespawnPlayer", k => k.Set("Player", r.Game.Controller.Address).Set("bForceSpectator", false))?.Ok == true
                ? T("De retour en jeu") : T("Réapparition impossible"),
        };
    }

    public static int ReportEverything(GameContext g)
    {
        var people = g.State.List("AllReadyOrNotCharacters").Where(c =>
            c.IsLive && GameContext.KindOf(c) is CharacterKind.Suspect or CharacterKind.Civilian or CharacterKind.Squad &&
            (GameContext.IsDown(c) || GameContext.IsArrested(c)));
        var calls = new List<GameCall>();
        foreach (var a in g.State.List("AllReportableActors").Where(a => a.GetBool("bReportableEnabled") && !a.GetBool("bHasBeenReported")))
            if (g.Make(g.Me, "Server_ReportToTOC", k => k.Set("Actor", a.Address).Set("bPlayAnimation", false).Set("bTocResponse", false)) is { } c)
                calls.Add(c);
        return Report(g, people) + g.Execute(calls);
    }

    public static int CollectEvidence(GameContext g) => Collect(g, Evidence(g));

    public static int Collect(GameContext g, IEnumerable<GameObject> evidence)
    {
        var calls = new List<GameCall>();
        foreach (var e in evidence)
        {
            // le jeu attribue la preuve à ce personnage et suppose qu'il est renseigné
            e.Ref("EvidenceComponent").Set("CollectingCharacter", g.Me.Address);
            if (g.Make(g.Me, "PickupEvidence", k => k.Set("InEvidence", e.Address)) is { } c) calls.Add(c);
        }
        return g.Execute(calls);
    }
}
