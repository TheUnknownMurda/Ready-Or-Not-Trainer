using Toc.Core.Unreal;

namespace Toc.Core.Game;

public static partial class ModCatalog
{
    // =========================================================================
    //  Monde et image
    // =========================================================================

    /// <summary>Interrupteur qui force des variables d'affichage du moteur et les remet à l'arrêt.</summary>
    static Mod Render(string id, string name, string help, string words, params (string Variable, float Value)[] vars) => new()
    {
        Id = id, Section = Section.World, Name = name, Help = help, Keywords = "image graphismes " + words, Needs = Needs.Nothing, IntervalMs = 1500,
        Tick = r => { foreach (var (v, x) in vars) SetVariable(r.Game, v, x); },
        Off = r => { foreach (var (v, _) in vars) RestoreVariable(r.Game, v); },
    };

    static Mod RenderSlider(string id, string name, string help, string words, string variable, double min, double max, double step, double preset, string unit) => new()
    {
        Id = id, Section = Section.World, Kind = ModKind.Slider, Name = name, Help = help, Keywords = "image graphismes " + words, Needs = Needs.Nothing, IntervalMs = 300,
        Min = min, Max = max, Step = step, Neutral = min, Rest = "jeu", Preset = preset, Unit = unit,
        Tick = r => SetVariable(r.Game, variable, (float)r.Value),
        Off = r => RestoreVariable(r.Game, variable),
    };

    static void SetVariable(GameContext g, string variable, float value)
    {
        if (!g.Variables.TryGetValue(variable, out var v))
        {
            var read = g.Do(g.Default("KismetSystemLibrary"), "GetConsoleVariableFloatValue", k => k.Set("VariableName", variable));
            if (read is not { Ok: true }) return;
            g.Variables[variable] = v = (read.Result<float>(), float.NaN);
        }
        if (v.Current == value) return;
        g.Console(FormattableString.Invariant($"{variable} {value}"));
        g.Variables[variable] = (v.Original, value);
    }

    static void RestoreVariable(GameContext g, string variable)
    {
        if (!g.Variables.Remove(variable, out var v)) return;
        g.Console(FormattableString.Invariant($"{variable} {v.Original}"));
    }

    static void SetTime(ModRun r, double speed)
    {
        if (Math.Abs(r.Game.World.Ref("PersistentLevel").Ref("WorldSettings").Get<float>("TimeDilation") - speed) < 0.001) return;
        r.Game.Do(r.Game.State, "SetTimeDilationSynced", k => k.Set("TimeDilation", (float)speed));
    }

    static IEnumerable<Mod> World()
    {
        yield return new Mod
        {
            Id = "time", Section = Section.World, Kind = ModKind.Slider, Group = "temps", Preset = 0.4, Name = "Vitesse du temps", IntervalMs = 250, Keywords = "ralenti slow motion accéléré matrix",
            Help = "Ralentis toute la partie pour viser tranquillement, ou accélère-la.",
            Min = 0.1, Max = 3, Step = 0.05, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r => SetTime(r, r.Value),
            Off = r => SetTime(r, 1),
        };
        yield return new Mod
        {
            Id = "bullettime", Section = Section.World, Group = "temps", Name = "Ralenti pour les autres", IntervalMs = 100, Keywords = "bullet time matrix slow motion",
            Help = "Le monde tourne au tiers de sa vitesse, mais toi tu bouges normalement.",
            Needs = InGame,
            Tick = r =>
            {
                SetTime(r, 0.33);
                r.Patches.Set(r.Game.Me, "CustomTimeDilation", 3f);
                foreach (var i in r.Game.Inventory.List("InventoryItems")) r.Patches.Set(i, "CustomTimeDilation", 3f);
            },
            Off = r => SetTime(r, 1),
        };
        yield return new Mod
        {
            Id = "pause", Section = Section.World, Name = "Mettre la partie en pause", IntervalMs = 500, Keywords = "arrêter geler photo",
            Help = "Fige tout, y compris toi. Utile pour une pause ou une capture d'écran.",
            Needs = InGame,
            Tick = r => Pause(r.Game, true),
            Off = r => Pause(r.Game, false),
        };
        yield return new Mod
        {
            Id = "bright", Section = Section.World, Kind = ModKind.Slider, Preset = 3, Name = "Éclaircir la nuit", IntervalMs = 400, Keywords = "luminosité sombre exposition voir noir",
            Help = "Éclaire les zones sombres sans lampe ni vision nocturne.",
            Min = 0, Max = 6, Step = 0.5, Neutral = 0, Rest = "jeu", Unit = "", Needs = Needs.Player,
            Tick = Brighten,
        };
        yield return Render("nofog", "Sans brouillard", "Supprime la brume et les volumes de fumée du décor.", "fog brume",
            ("r.Fog", 0), ("r.VolumetricFog", 0));
        yield return Render("clear", "Image nette", "Retire flou de mouvement, grain, aberration chromatique et flou de profondeur.", "blur grain motion netteté",
            ("r.MotionBlurQuality", 0), ("r.FilmGrain", 0), ("r.SceneColorFringeQuality", 0), ("r.DepthOfFieldQuality", 0));
        yield return Render("nobloom", "Sans halo lumineux", "Coupe l'éblouissement autour des lampes et néons.", "bloom lumière reflet",
            ("r.BloomQuality", 0), ("r.LensFlareQuality", 0));
        yield return RenderSlider("sharpen", "Netteté", "Accentue les contours. Un peu suffit.", "sharpen", "r.Tonemapper.Sharpen", 0, 4, 0.2, 1.4, "");
        yield return RenderSlider("viewdist", "Distance d'affichage", "Affiche plus loin les détails du décor.", "lod view distance", "r.ViewDistanceScale", 0.5, 5, 0.5, 2, "×");
        yield return RenderSlider("fps", "Limite d'images par seconde", "Évite que la carte graphique tourne à fond pour rien.", "fps performance", "t.MaxFPS", 20, 360, 10, 60, "ips");
        yield return RenderSlider("renderscale", "Échelle de rendu", "Baisse-la pour gagner des images par seconde.", "résolution performance fps", "r.ScreenPercentage", 45, 200, 5, 70, "%");
        yield return new Mod
        {
            Id = "hud", Section = Section.World, Kind = ModKind.Action, Name = "Cacher ou montrer l'interface du jeu", Keywords = "hud capture écran photo",
            Help = "Pour des captures d'écran propres.",
            Needs = Needs.Player,
            Run = r => { r.Game.Do(r.Game.Me, "ToggleHUD"); return T("Interface du jeu basculée"); },
        };
        yield return new Mod
        {
            Id = "cleanbodies", Section = Section.World, Kind = ModKind.Action, Name = "Faire disparaître les corps", Keywords = "cadavres nettoyer performance",
            Help = "Retire les corps du niveau. Signale-les d'abord si tu veux les points.",
            Needs = InMission,
            Run = r => { r.Game.Do(r.Game.Controller, "FlushDeadBodies"); return T("Corps retirés"); },
        };
        yield return new Mod
        {
            Id = "nomusic", Section = Section.World, Name = "Couper la musique", IntervalMs = 1500, Keywords = "son audio silence",
            Help = "Garde les bruits et les voix, sans la musique. Ton réglage de volume n'est pas modifié.",
            Needs = Needs.Nothing,
            Tick = r => MusicVolume(r.Game, 0),
            Off = r => MusicVolume(r.Game, r.Game.First("ReadyOrNotGameUserSettings").Get<float>("MusicSoundVolume")),
        };
    }

    /// <summary>Même commande que le curseur « Musique » des options du jeu, sans l'enregistrer.</summary>
    static void MusicVolume(GameContext g, float volume)
    {
        var music = g.Scan("FMODVCA").FirstOrDefault(v => v.Name == "Music");
        if (music.Address != 0) g.Do(g.Default("FMODBlueprintStatics"), "VCASetVolume", k => k.Set("Vca", music.Address).Set("Volume", volume));
    }

    static void Pause(GameContext g, bool on) =>
        g.Do(g.Default("GameplayStatics"), "SetGamePaused", k => k.Set("WorldContextObject", g.World.Address).Set("bPaused", on));

    static void Brighten(ModRun r)
    {
        foreach (var v in r.Game.Scan("PostProcessVolume"))
        {
            r.Patches.SetBool(v, "Settings.bOverride_AutoExposureBias", true);
            r.Patches.Set(v, "Settings.AutoExposureBias", (float)(r.Patches.Original<float>(v, "Settings.AutoExposureBias") + r.Value));
        }
        var cam = r.Game.Me.Ref("FirstPersonCameraComponent");
        if (cam.GetBool("PostProcessSettings.bOverride_AutoExposureBias"))
            r.Patches.Set(cam, "PostProcessSettings.AutoExposureBias", (float)(r.Patches.Original<float>(cam, "PostProcessSettings.AutoExposureBias") + r.Value));
    }

    // =========================================================================
    //  Vision (dessinée par la surcouche de l'outil)
    // =========================================================================

    static Mod Sight(string id, string name, string help, string words) => new()
    {
        Id = id, Section = Section.Vision, Name = name, Help = help, Keywords = "esp wallhack murs voir " + words, Needs = Needs.Nothing,
    };

    static IEnumerable<Mod> Vision()
    {
        yield return Sight("esp_suspects", "Voir les suspects", "Encadre les suspects à travers les murs.", "ennemis");
        yield return Sight("esp_civilians", "Voir les civils", "Encadre les civils à travers les murs.", "otages");
        yield return Sight("esp_squad", "Voir l'escouade", "Encadre tes officiers à travers les murs.", "swat coéquipiers");
        yield return Sight("esp_traps", "Voir les pièges", "Signale les pièges posés sur les portes et leur type.", "bombe explosif");
        yield return Sight("esp_evidence", "Voir les preuves", "Signale les armes au sol et les indices à ramasser.", "indices armes");
        yield return Sight("esp_doors", "Voir les portes", "Montre les portes et celles qui sont verrouillées.", "serrure");
        yield return Sight("esp_done", "Montrer aussi les personnes déjà traitées", "Garde affichés les menottés et les corps.", "arrêtés morts");
        yield return Sight("esp_details", "Afficher nom, arme et santé", "Ajoute une étiquette sous chaque cadre.", "infos barre de vie");
        yield return Sight("esp_lines", "Tracer une ligne vers chaque suspect", "Pratique pour repérer la direction du dernier suspect.", "snapline traceur");
        yield return Sight("esp_alert", "M'avertir quand un suspect me repère", "Un repère indique d'où vient le danger.", "danger alerte repéré");
        yield return Sight("esp_radar", "Radar", "Petit plan tournant autour de toi dans un coin de l'écran.", "carte minimap");
        yield return Sight("esp_crosshair", "Point au centre de l'écran", "Un viseur discret, toujours visible.", "crosshair réticule");
        yield return new Mod
        {
            Id = "esp_range", Section = Section.Vision, Kind = ModKind.Slider, Name = "Portée de la vision", Keywords = "esp distance",
            Help = "Distance maximale des repères affichés à l'écran.",
            Min = 10, Max = 300, Step = 10, Neutral = 150, Unit = "m", Needs = Needs.Nothing,
        };
    }

    // =========================================================================
    //  Difficulté
    // =========================================================================

    static Mod Tune(string id, string name, string help, string words, double min, double max, double step, Action<ModRun> tick, Action<ModRun>? off = null) => new()
    {
        Id = id, Section = Section.Difficulty, Kind = ModKind.Slider, Name = name, Help = help, Keywords = "difficulté facile dur " + words,
        Min = min, Max = max, Step = step, Neutral = 1, Unit = "×", Needs = InMission, IntervalMs = 500, Tick = tick, Off = off,
    };

    /// <summary>Règle la vue d'un suspect à partir de celle que le jeu lui donne selon son humeur : tranquille, méfiant ou en alerte.</summary>
    static void SetSight(GameContext g, GameObject controller, double factor)
    {
        var sight = controller.Ref("SightConfig");
        if (sight.IsNull) return;
        (float far, float wide) = controller.Get<byte>("AwarenessState") switch { 2 => (10000f, 160f), 1 => (6000f, 160f), _ => (5000f, 110f) };
        float range = (float)(far * factor), angle = (float)Math.Clamp(wide * factor, 5, 180);
        if (Math.Abs(sight.Get<float>("SightRadius") - range) < 1 && Math.Abs(sight.Get<float>("PeripheralVisionAngleDegrees") - angle) < 0.1) return;
        sight.Set("SightRadius", range);
        sight.Set("LoseSightRadius", range * 2);
        sight.Set("PeripheralVisionAngleDegrees", angle);
        g.Do(controller.Ref("AIPerceptionComponent"), "RequestStimuliListenerUpdate");
    }

    static void EachSuspectWeapon(ModRun r, Action<GameObject> act)
    {
        foreach (var c in r.Game.Suspects())
            foreach (var w in Weapons(c)) act(w);
    }

    static IEnumerable<Mod> Difficulty()
    {
        yield return Tune("foe_damage", "Dégâts des suspects", "0 : leurs balles ne font rien. 3 : une balle suffit.", "tir ennemis", 0, 5, 0.25,
            r =>
            {
                EachSuspectWeapon(r, w => ScaleDamage(r, w));
                if (r.Value == 0) StopBleeding(r.Game);
            });
        yield return Tune("foe_rate", "Cadence de tir des suspects", "Plus bas, ils tirent moins souvent.", "vitesse tir ennemis", 0.25, 3, 0.25,
            // le délai entre deux tirs de l'IA vient des réglages du jeu, mais c'est l'arme qui le décompte : on change son horloge
            r => EachSuspectWeapon(r, w => r.Patches.Set(w, "CustomTimeDilation", (float)r.Value)));
        yield return Tune("foe_health", "Résistance des suspects", "Multiplie leurs points de vie.", "vie santé ennemis", 0.1, 5, 0.1,
            r =>
            {
                foreach (var c in r.Game.Suspects())
                {
                    var h = c.Ref("CharacterHealth");
                    string key = $"{h.Address}:{r.Value}";
                    if (r.Memo.ContainsKey(key) || GameContext.IsDown(c)) continue;
                    r.Memo[key] = true;
                    float before = h.Get<float>("MaxResource"), life = h.Get<float>("Resource");
                    r.Patches.Scale(h, "MaxResource", r.Value);
                    float after = h.Get<float>("MaxResource");
                    if (before > 0) h.Set("Resource", Math.Max(1, life * after / before));
                }
            },
            r => // le maximum va être remis : la vie restante doit suivre
            {
                foreach (var c in r.Game.Suspects())
                {
                    var h = c.Ref("CharacterHealth");
                    float max = h.Get<float>("MaxResource"), normal = r.Patches.Original<float>(h, "MaxResource");
                    if (max > 0 && normal > 0 && max != normal && !GameContext.IsDown(c)) h.Set("Resource", Math.Max(1, h.Get<float>("Resource") * normal / max));
                }
            });
        yield return Tune("foe_sight", "Vue des suspects", "Plus bas, ils te repèrent de moins loin et moins sur les côtés.", "vision détection furtif", 0.1, 2, 0.1,
            r =>
            {
                foreach (var c in r.Game.Suspects())
                {
                    var ctl = c.Ref("Controller");
                    var senses = ctl.Ref("AIPerceptionComponent");
                    // le jeu redonne une vue entière à chaque changement d'humeur, par le sens principal : sans lui, il laisse notre réglage
                    nint main = senses.AddressOf("DominantSense", out _);
                    if (main != 0 && r.Game.Ue.NameAt(main + 12).EndsWith("Sense_Sight", StringComparison.Ordinal)) r.Patches.SetByteAfter(senses, "DominantSense", 8, 0xFF);
                    SetSight(r.Game, ctl, r.Value);
                }
            },
            r => { foreach (var c in r.Game.Suspects()) SetSight(r.Game, c.Ref("Controller"), 1); });
        yield return Tune("foe_hearing", "Ouïe des suspects", "Plus bas, ils entendent moins tes pas, tes portes et tes tirs.", "bruit son furtif", 0, 2, 0.1,
            r =>
            {
                foreach (var c in r.Game.Suspects())
                {
                    var ctl = c.Ref("Controller");
                    var hear = ctl.Ref("HearingConfig");
                    if (Math.Abs(hear.Get<float>("HearingRange") - r.Patches.Original<float>(hear, "HearingRange") * r.Value) <= 1) continue;
                    r.Patches.Scale(hear, "HearingRange", r.Value);
                    r.Game.Do(ctl.Ref("AIPerceptionComponent"), "RequestStimuliListenerUpdate");
                }
            });
        yield return new Mod
        {
            Id = "foe_nervous", Section = Section.Difficulty, Group = "moral", Name = "Suspects prêts à se rendre", IntervalMs = 700, Keywords = "difficulté facile moral stress crier",
            Help = "Leur moral reste au plus bas : un cri suffit souvent à les faire lâcher leur arme.",
            Needs = InMission,
            Tick = r =>
            {
                foreach (var c in r.Game.Suspects())
                {
                    if (!GameContext.IsActive(c)) continue;
                    c.Ref("Controller").Ref("MoraleComponent").Set("Resource", 0f);
                }
            },
        };
        yield return new Mod
        {
            Id = "foe_brave", Section = Section.Difficulty, Group = "moral", Name = "Suspects qui ne se rendent jamais", IntervalMs = 700, Keywords = "difficulté dur moral",
            Help = "Leur moral reste au maximum : il faudra les neutraliser ou les étourdir.",
            Needs = InMission,
            Tick = r =>
            {
                foreach (var c in r.Game.Suspects())
                {
                    if (!GameContext.IsActive(c)) continue;
                    var m = c.Ref("Controller").Ref("MoraleComponent");
                    m.Set("Resource", m.Get<float>("MaxResource"));
                }
            },
        };
        yield return new Mod
        {
            Id = "reinforce", Section = Section.Difficulty, Kind = ModKind.Action, Name = "Ajouter 5 suspects au hasard", Keywords = "difficulté dur plus ennemis renforts spawn",
            Help = "Des suspects de ce niveau apparaissent un peu partout dans le bâtiment.",
            Needs = InMission,
            Run = r =>
            {
                var g = r.Game;
                var rows = Spawner.Rows(g).Where(x => x.IsSuspect).ToList();
                var points = Spawner.Points(g, GameContext.PositionOf(g.Me), 1200);
                if (rows.Count == 0 || points.Count == 0) return T("Ce niveau ne permet pas d'ajouter des suspects");
                int n = points.Take(5).Count(p => !Spawner.Spawn(g, rows[Random.Shared.Next(rows.Count)], p).IsNull);
                return Count(n, "Aucun suspect ajouté", "suspect ajouté", "suspects ajoutés");
            },
        };
    }
}
