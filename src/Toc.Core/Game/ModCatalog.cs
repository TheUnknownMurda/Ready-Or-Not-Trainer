using Toc.Core.Native;
using Toc.Core.Unreal;

namespace Toc.Core.Game;

/// <summary>Tous les mods de l'outil. Une section par fichier.</summary>
public static partial class ModCatalog
{
    const Needs InGame = Needs.Player | Needs.Host;
    const Needs InMission = Needs.Player | Needs.Mission | Needs.Host;

    /// <summary>Rubriques de chaque page, dans l'ordre d'affichage.</summary>
    static readonly (string Part, string Ids)[] Parts =
    [
        ("Survie", "god heal nostun clearview unseen"),
        ("Déplacement", "speed noclip flyspeed jump gravity size unstick"),
        ("Téléportation", "tp_aim tp_save tp_load tp_back"),
        ("Vue et combat rapproché", "third thirddist nvg melee"),
        ("Munitions", "ammo gear refill give"),
        ("Tir", "norecoil nospread damage firerate auto pierce pellets"),
        ("Maniement", "reload quickswap ads cuffs weight ready"),
        ("Tout le monde", "surrender freeze ai_speed ai_size spawn"),
        ("Suspects", "arrest_suspects kill_suspects ko_suspects disarm weaken passive gather_suspects tp_suspect"),
        ("Civils", "arrest_civilians gather_civilians tp_civilian"),
        ("Officiers", "squad_god squad_ammo squad_heal squad_here squad_speed"),
        ("Ordres à distance", "order_fallin order_hold order_search order_move"),
        ("Campagne Commandant", "roster_calm roster_ready roster_traits"),
        ("Portes", "doors_unlock doors_open doors_close doors_lock doors_wedges doors_reveal ghostdoors"),
        ("Pièges", "traps_off traps_auto"),
        ("Finir la mission", "objectives evidence report win"),
        ("Déroulement", "notime stay respawn restart station"),
        ("Temps", "time bullettime pause"),
        ("Image", "bright nofog clear nobloom sharpen viewdist"),
        ("Performances et confort", "fps renderscale hud cleanbodies nomusic"),
        ("À travers les murs", "esp_suspects esp_civilians esp_squad esp_traps esp_evidence esp_doors"),
        ("Affichage", "esp_details esp_lines esp_done esp_range"),
        ("Aides à l'écran", "esp_alert esp_radar esp_crosshair"),
        ("Leur tir et leur résistance", "foe_damage foe_rate foe_health"),
        ("Leurs sens", "foe_sight foe_hearing"),
        ("Leur comportement", "foe_nervous foe_brave reinforce"),
    ];

    public static List<Mod> Build()
    {
        List<Mod> all = [.. Operator(), .. Arsenal(), .. People(), .. Squad(), .. Doors(), .. Mission(), .. World(), .. Vision(), .. Difficulty()];
        var byId = all.ToDictionary(m => m.Id);
        var sorted = new List<Mod>(all.Count);
        foreach (var (part, ids) in Parts)
            foreach (string id in ids.Split(' '))
            {
                byId[id].Part = part;
                sorted.Add(byId[id]);
            }
        // un mod oublié dans la liste des rubriques reste visible, en fin de page
        sorted.AddRange(all.Where(m => m.Part.Length == 0));
        return sorted;
    }

    static string Count(int n, string none, string one, string many) => n switch
    {
        0 => T(none),
        1 => $"1 {T(one)}",
        _ => $"{n} {T(many)}",
    };

    /// <summary>Une balle peut faire saigner même quand elle ne retire aucun point de vie.</summary>
    static void StopBleeding(GameContext g)
    {
        var bleed = g.Me.Ref("BleedComponent");
        if (bleed.IsLive && g.Do(bleed, "IsBleeding") is { Ok: true } k && k.ResultBool()) g.Do(bleed, "StopBleeding");
    }

    // =========================================================================
    //  Opérateur
    // =========================================================================

    static IEnumerable<Mod> Operator()
    {
        yield return new Mod
        {
            Id = "god", Section = Section.Operator, Name = "Invincible", Keywords = "god mode vie santé dégâts immortel",
            Help = "Balles, explosions, pièges et chutes ne te font plus rien.",
            Needs = InGame,
            Tick = r =>
            {
                r.Patches.SetBool(r.Game.Me, "bGodMode", true);
                r.Patches.SetBool(r.Game.Me, "bCanBeDamaged", false);
                r.Patches.SetBool(r.Game.Health, "bUnlimited", true);
            },
        };
        yield return new Mod
        {
            Id = "heal", Section = Section.Operator, Kind = ModKind.Action, Name = "Me soigner", Keywords = "vie santé bandage",
            Help = "Remet ta santé et tes membres au maximum et arrête le saignement.",
            Needs = InGame,
            Run = r =>
            {
                r.Game.Do(r.Game.Me, "ResetHealth");
                r.Game.Do(r.Game.Health, "ResetAllLimbHealth");
                StopBleeding(r.Game);
                return T("Santé au maximum");
            },
        };
        yield return new Mod
        {
            Id = "nostun", Section = Section.Operator, Name = "Insensible aux grenades", IntervalMs = 40,
            Keywords = "flash gaz cs taser étourdi stun poivre stinger",
            Help = "Flash, gaz, taser, stinger et poivre n'ont plus d'effet sur toi.",
            Needs = InGame,
            Tick = r =>
            {
                r.Patches.Set(r.Game.Me, "StunMovementSpeedMultiplier", 1f);
                var calls = StopEffects(r, "Flashbang", "Gas", "ToxicGas", "Taser", "Stinger", "Pepperspray");
                if (r.Game.Me.GetBool("bRepStunned") || r.Game.Me.GetBool("bStunAimLocked"))
                    for (byte t = 1; t <= 9; t++)
                        if (r.Game.Make(r.Game.Me, "EndStun", k => k.Set("StunType", t)) is { } c) calls.Add(c);
                r.Game.Execute(calls);
            },
        };
        yield return new Mod
        {
            Id = "clearview", Section = Section.Operator, Name = "Vue toujours claire", IntervalMs = 80,
            Keywords = "sang flou suppression blessure écran rouge",
            Help = "Ni sang sur l'écran, ni flou quand on te tire dessus, ni voile quand tu es blessé.",
            Needs = InGame,
            Tick = r => r.Game.Execute(StopEffects(r, "Suppression", "Injury", "Blood", "Bleed", "Heartbeat")),
        };
        yield return new Mod
        {
            Id = "unseen", Section = Section.Operator, Name = "Invisible pour l'IA", IntervalMs = 500, Keywords = "fantôme no target furtif voir repérer",
            Help = "Suspects et civils ne te voient plus. Ils entendent encore tes tirs et peuvent viser ton équipe.",
            Needs = InGame,
            Tick = r => InSight(r.Game, false),
            Off = r => InSight(r.Game, true),
        };
        yield return new Mod
        {
            Id = "speed", Section = Section.Operator, Kind = ModKind.Slider, Preset = 1.8, Name = "Vitesse de déplacement", Keywords = "courir sprint rapide",
            Help = "Multiplie ta vitesse de marche et de course.",
            Min = 0.5, Max = 5, Step = 0.1, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r =>
            {
                r.Patches.Scale(r.Game.Me, "RunSpeed", r.Value);
                // sans élan ni freinage à la même échelle, il faudrait deux secondes pour prendre de la vitesse et autant pour s'arrêter
                double push = Math.Max(1, r.Value * r.Value);
                r.Patches.Scale(r.Game.Movement, "MaxAcceleration", push);
                r.Patches.Scale(r.Game.Movement, "BrakingDecelerationWalking", push);
            },
        };
        yield return new Mod
        {
            Id = "noclip", Section = Section.Operator, Name = "Vol libre", IntervalMs = 0, Keywords = "noclip fly traverser murs voler",
            Help = "Vole à travers les murs avec tes touches de déplacement. Espace pour monter, Ctrl pour descendre, Maj pour accélérer.",
            Needs = InGame,
            Tick = Fly, Off = StopFlying,
        };
        yield return new Mod
        {
            Id = "flyspeed", Section = Section.Operator, Kind = ModKind.Slider, Name = "Vitesse de vol",
            Help = "Vitesse utilisée par le vol libre.",
            Min = 0.25, Max = 6, Step = 0.25, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r => FlySpeed = r.Value,
            Off = _ => FlySpeed = 1,
        };
        yield return new Mod
        {
            Id = "jump", Section = Section.Operator, Kind = ModKind.Action, Name = "Sauter", Keywords = "jump saut",
            Help = "Ready or Not n'a pas de saut : donne un raccourci à cette action et tu en as un.",
            Needs = InGame,
            Run = r =>
            {
                r.Game.Do(r.Game.Me, "LaunchCharacter", k => k.Set("LaunchVelocity", new FVector(0, 0, 780)).Set("bXYOverride", false).Set("bZOverride", true));
                return "Hop";
            },
        };
        yield return new Mod
        {
            Id = "gravity", Section = Section.Operator, Kind = ModKind.Slider, Preset = 0.3, Name = "Gravité", Keywords = "lune planer",
            Help = "Basse, tu retombes comme sur la Lune.",
            Min = 0.1, Max = 2, Step = 0.05, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r => r.Patches.Scale(r.Game.Movement, "GravityScale", r.Value),
        };
        yield return new Mod
        {
            Id = "third", Section = Section.Operator, Name = "Vue à la 3ᵉ personne", IntervalMs = 400, Keywords = "third person caméra épaule",
            Help = "Place la caméra derrière ton opérateur.",
            Needs = Needs.Player,
            Tick = r => { SetCameraStyle(r, "ThirdPerson"); ShowBody(r); },
            Off = r => { HideBody(r); SetCameraStyle(r, "Default"); },
        };
        yield return new Mod
        {
            Id = "thirddist", Section = Section.Operator, Kind = ModKind.Slider, Name = "Recul de la caméra",
            Help = "Distance de la caméra en vue à la 3ᵉ personne.",
            Min = 80, Max = 600, Step = 10, Neutral = 260, Unit = "cm", Needs = Needs.Player,
            Tick = r => r.Patches.Set(r.Game.Camera, "FreeCamDistance", (float)r.Value),
        };
        yield return new Mod
        {
            Id = "size", Section = Section.Operator, Kind = ModKind.Slider, Name = "Taille du personnage", IntervalMs = 500, Keywords = "géant nain petit grand",
            Help = "Passe sous les meubles ou regarde par-dessus les murs.",
            Min = 0.3, Max = 2.5, Step = 0.1, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r => Resize(r, [r.Game.Me], r.Value),
            Off = r => Resize(r, [r.Game.Me], 1),
        };
        yield return new Mod
        {
            Id = "melee", Section = Section.Operator, Name = "Coup de crosse assommant", IntervalMs = 40, Keywords = "mêlée frapper poing fatal ko",
            Help = "Ton coup au corps à corps porte à 4 m et assomme deux minutes.",
            Needs = InGame,
            Tick = r =>
            {
                var g = r.Game;
                r.Patches.Set(g.Me, "MeleeRange", 400f);
                if (r.Memo.TryAdd("prêt", true)) { g.Me.Set("LastMeleeTarget", (nint)0); return; } // un coup donné avant ne compte pas
                // le jeu ne lit jamais MeleeDamage : on assomme nous-mêmes celui qu'il vient de noter comme touché, quand le coup arrive
                if (r.Memo.Remove("cible", out var waiting))
                {
                    var (target, at) = ((GameObject, long))waiting;
                    if (Environment.TickCount64 < at) r.Memo["cible"] = waiting;
                    else if (target.IsLive && GameContext.IsActive(target)) KnockOut(g, [target]);
                    return;
                }
                var hit = g.Me.Ref("LastMeleeTarget");
                if (hit.IsNull) return;
                g.Me.Set("LastMeleeTarget", (nint)0);
                if (GameContext.KindOf(hit) is CharacterKind.Suspect or CharacterKind.Civilian) r.Memo["cible"] = (hit, Environment.TickCount64 + 180);
            },
        };
        yield return new Mod
        {
            Id = "nvg", Section = Section.Operator, Kind = ModKind.Action, Name = "Vision nocturne", Keywords = "nvg jumelles nuit",
            Help = "Allume ou éteint la vision nocturne, même sans jumelles dans l'équipement.",
            Needs = Needs.Player,
            Run = r =>
            {
                bool on = r.Game.Me.GetBool("bNVGOn");
                r.Game.Do(r.Game.Me, on ? "DisableNightVisionGoggles" : "EnableNightVisionGoggles");
                return on ? T("Vision nocturne éteinte") : T("Vision nocturne allumée");
            },
        };
        yield return new Mod
        {
            Id = "unstick", Section = Section.Operator, Kind = ModKind.Action, Name = "Débloquer mon personnage", Keywords = "bug coincé",
            Help = "Libère les commandes si une animation t'a figé, et te repose sur le sol le plus proche.",
            Needs = InGame,
            Run = r =>
            {
                r.Game.Do(r.Game.Me, "UnlockAllActions");
                if (FloorNear(r.Game, GameContext.PositionOf(r.Game.Me)) is { } p) r.Game.Teleport(r.Game.Me, p + new FVector(0, 0, 95));
                return T("Personnage débloqué");
            },
        };

        // ---- téléportation
        yield return new Mod
        {
            Id = "tp_aim", Section = Section.Operator, Kind = ModKind.Action, Name = "Me téléporter au viseur", Keywords = "teleport viser",
            Help = "T'envoie à l'endroit que tu regardes.",
            Needs = InGame,
            Run = r =>
            {
                var from = r.Game.CameraPosition;
                var dir = r.Game.CameraRotation.Forward;
                if (Trace(r.Game, from, from + dir * 30000) is not { } hit) return T("Rien dans le viseur");
                Remember(r.Game);
                var to = hit.Point + hit.Normal * 45 + new FVector(0, 0, hit.Normal.Z > 0.5 ? 60 : 0);
                return r.Game.Teleport(r.Game.Me, to) ? T("Téléporté") : T("Pas assez de place à cet endroit");
            },
        };
        yield return new Mod
        {
            Id = "tp_save", Section = Section.Operator, Kind = ModKind.Action, Name = "Mémoriser ma position", Keywords = "teleport point sauvegarder",
            Help = "Garde ta position actuelle pour y revenir plus tard.",
            Needs = InGame,
            Run = r =>
            {
                Saved = (r.Game.Generation, GameContext.PositionOf(r.Game.Me));
                return T("Position mémorisée");
            },
        };
        yield return new Mod
        {
            Id = "tp_load", Section = Section.Operator, Kind = ModKind.Action, Name = "Revenir à la position mémorisée", Keywords = "teleport point charger",
            Help = "Te ramène à la position mémorisée dans ce niveau.",
            Needs = InGame,
            Run = r =>
            {
                if (Saved.Generation != r.Game.Generation) return T("Aucune position mémorisée dans ce niveau");
                Remember(r.Game);
                r.Game.Teleport(r.Game.Me, Saved.Position);
                return T("De retour à la position mémorisée");
            },
        };
        yield return new Mod
        {
            Id = "tp_back", Section = Section.Operator, Kind = ModKind.Action, Name = "Annuler la téléportation", Keywords = "teleport retour",
            Help = "Te remet là où tu étais avant ta dernière téléportation.",
            Needs = InGame,
            Run = r =>
            {
                if (Previous.Generation != r.Game.Generation) return T("Aucune téléportation à annuler");
                var p = Previous.Position;
                Remember(r.Game);
                r.Game.Teleport(r.Game.Me, p);
                return T("De retour au point de départ");
            },
        };
    }

    /// <summary>Effets d'écran et fonction du jeu qui les coupe.</summary>
    static readonly Dictionary<string, string> EffectStops = new()
    {
        ["Flashbang"] = "StopFlashbangEffect", ["Gas"] = "StopGasEffect", ["ToxicGas"] = "StopToxicGasEffect", ["Taser"] = "StopTaserEffect",
        ["Stinger"] = "StopStingerEffect", ["Pepperspray"] = "StopPeppersprayEffect", ["Suppression"] = "StopSuppressionEffects",
        ["Injury"] = "StopInjuryEffects", ["Bleed"] = "StopBleedingEffect", ["Heartbeat"] = "StopHeartbeatEffect", ["Blood"] = "",
    };

    /// <summary>Prépare l'arrêt des effets d'écran cités qui sont en cours sur le joueur.</summary>
    static List<GameCall> StopEffects(ModRun r, params string[] names)
    {
        var g = r.Game;
        var calls = new List<GameCall>();
        var screen = r.Memo.TryGetValue("écran", out var s) ? (GameObject)s : default;
        if (screen.Ue is null || !screen.IsLive || screen.Ref("OwningCharacter") != g.Me)
        {
            screen = g.Scan("PlayerPostProcessing").FirstOrDefault(p => p.Ref("OwningCharacter") == g.Me);
            if (screen.Ue is null) return calls;
            r.Memo["écran"] = screen;
        }
        nint list = screen.AddressOf("PostProcessEffects", out var prop);
        if (list == 0 || prop is null || g.Ue.FindStruct("PostProcessEffect") is not { } effect) return calls;
        int size = g.Ue.ArrayElementSize(prop), started = effect.FindProp("bStarted")?.Offset ?? -1, name = effect.FindProp("EffectName")?.Offset ?? -1;
        var arr = g.Ue.Mem.Read<TArrayHeader>(list);
        if (size <= 0 || started < 0 || name < 0 || arr.Num is <= 0 or > 64) return calls;
        for (int i = 0; i < arr.Num; i++)
        {
            nint e = arr.Data + i * size;
            if ((g.Ue.Mem.Read<byte>(e + started) & 1) == 0) continue;
            string which = g.Ue.NameAt(e + name);
            if (!names.Contains(which)) continue;
            string stop = EffectStops[which];
            var c = stop.Length > 0 ? g.Make(screen, stop) : g.Make(screen, "StopPostProcessEffect_Name", k => k.Set("EffectName", g.Ue.Mem.Read<long>(e + name)));
            if (c is not null) calls.Add(c);
        }
        return calls;
    }

    static (int Generation, FVector Position) Saved = (-1, default), Previous = (-1, default);

    /// <summary>Note la position du joueur avant de le déplacer.</summary>
    public static void Remember(GameContext g) => Previous = (g.Generation, GameContext.PositionOf(g.Me));

    static void SetCameraStyle(ModRun r, string style)
    {
        int id = r.Game.Ue.FindNameIndex(style);
        if (id == 0 || (r.Memo.TryGetValue("style", out var s) && (string)s == style)) return;
        r.Game.Do(r.Game.Controller, "Camera", k => k.Set("NewMode", (long)id));
        r.Memo["style"] = style;
    }

    /// <summary>
    /// Retire mon personnage des cibles que la vue des IA examine, ou l'y remet. (Le bNoTarget du jeu n'est lu nulle part.)
    /// Rappelé en boucle : le jeu réinscrit chaque nouveau personnage.
    /// </summary>
    static void InSight(GameContext g, bool seen)
    {
        var me = g.Me.Ref("PerceptionStimuliComp");
        foreach (string sense in new[] { "ReadyOrNotAISense_Sight", "AISense_Sight" })
            if (g.ClassAddress(sense) is not 0 and var cls)
                g.Do(me, seen ? "RegisterForSense" : "UnregisterFromSense", k => k.Set("SenseClass", cls));
    }

    /// <summary>
    /// Le jeu dessine pour le joueur des bras et des jambes à part, et lui cache son vrai corps (tête, gilet, arme en main) :
    /// vu de dos, on échange les deux. Refait régulièrement, car changer d'arme crée de nouvelles pièces.
    /// </summary>
    static void ShowBody(ModRun r)
    {
        var g = r.Game;
        if (!r.Memo.TryGetValue("corps", out var kept)) r.Memo["corps"] = kept = new Dictionary<nint, bool>();
        var original = (Dictionary<nint, bool>)kept;
        var change = new List<(GameObject Part, bool Hide)>();
        int seen = 0;
        Walk(g.Me.Ref("RootComponent"), false, 0);
        Apply(g, change);

        void Walk(GameObject part, bool inner, int depth)
        {
            if (part.IsNull || depth > 8 || ++seen > 400) return;
            if (part.IsA("PrimitiveComponent"))
            {
                inner |= part.GetBool("bOnlyOwnerSee"); // bras et jambes de la vue à la première personne, et tout ce qu'ils portent
                bool hidden = part.GetBool("bOwnerNoSee");
                if (hidden != inner && (inner || hidden))
                {
                    original.TryAdd(part.Address, hidden);
                    change.Add((part, inner));
                }
            }
            foreach (var child in part.List("AttachChildren")) Walk(child, inner, depth + 1);
        }
    }

    static void HideBody(ModRun r)
    {
        if (r.Memo.TryGetValue("corps", out var kept))
            Apply(r.Game, [.. ((Dictionary<nint, bool>)kept).Select(p => (Part: r.Game.O(p.Key), Hide: p.Value)).Where(p => p.Part.IsLive && p.Part.IsA("PrimitiveComponent"))]);
        r.Memo.Remove("corps");
    }

    static void Apply(GameContext g, List<(GameObject Part, bool Hide)> parts)
    {
        var calls = new List<GameCall>();
        foreach (var (part, hide) in parts)
            if (g.Make(part, "SetOwnerNoSee", k => k.Set("bNewOwnerNoSee", hide)) is { } c) calls.Add(c);
        g.Execute(calls);
    }

    static void Resize(ModRun r, IEnumerable<GameObject> actors, double scale)
    {
        var v = new FVector(scale, scale, scale);
        var todo = actors.Where(a => Math.Abs(a.Ref("RootComponent").Get<FVector>("RelativeScale3D").Z - scale) > 0.01).ToList();
        r.Game.DoAll(todo, "SetActorScale3D", (k, _) => k.Set("NewScale3D", v));
    }

    // ---- lancer de rayon et sol --------------------------------------------

    public readonly record struct RayHit(FVector Point, FVector Normal);

    public static RayHit? Trace(GameContext g, FVector from, FVector to)
    {
        var hitType = g.Ue.FindStruct("HitResult");
        if (hitType is null) return null;
        var c = g.Do(g.Default("KismetSystemLibrary"), "LineTraceSingle", k => k
            .Set("WorldContextObject", (g.Me.IsNull ? g.World : g.Me).Address)
            .Set("Start", from).Set("End", to).Set("TraceChannel", (byte)0).Set("bTraceComplex", false).Set("bIgnoreSelf", true));
        if (c is null || !c.Ok || !c.ResultBool()) return null;
        return new(c.GetAt<FVector>("OutHit", hitType.FindProp("ImpactPoint")!.Offset),
                   c.GetAt<FVector>("OutHit", hitType.FindProp("ImpactNormal")!.Offset));
    }

    /// <summary>Point de sol praticable le plus proche (maillage de navigation du jeu).</summary>
    public static FVector? FloorNear(GameContext g, FVector at, double radius = 400, double height = 400)
    {
        var c = g.Do(g.Default("NavigationSystemV1"), "K2_ProjectPointToNavigation", k => k
            .Set("WorldContextObject", g.World.Address).Set("Point", at).Set("QueryExtent", new FVector(radius, radius, height)));
        return c is { Ok: true } && c.ResultBool() ? c.Get<FVector>("ProjectedLocation") : null;
    }

    // ---- vol libre ----------------------------------------------------------

    static void Fly(ModRun r)
    {
        var g = r.Game;
        var mv = g.Movement;
        if (!r.Memo.ContainsKey("from"))
        {
            r.Memo["from"] = GameContext.PositionOf(g.Me);
            g.Do(g.Me, "SetActorEnableCollision", k => k.Set("bNewActorEnableCollision", false));
        }
        if (mv.Get<byte>("MovementMode") != 5) g.Do(mv, "SetMovementMode", k => k.Set("NewMovementMode", (byte)5));
        r.Patches.Set(mv, "MaxFlySpeed", 20000f);
        r.Patches.Set(mv, "BrakingDecelerationFlying", 0f);

        var v = new FVector(0, 0, 0);
        nint window = g.Gate.Window;
        if (TestKeys is not null || Win32.GetForegroundWindow() == window)
        {
            nint layout = Win32.GetKeyboardLayout(Win32.GetWindowThreadProcessId(window, out _));
            bool Down(uint scan) => TestKeys?.Invoke(scan) ?? Win32.IsScanCodeDown(scan, layout);
            var rot = g.CameraRotation;
            var fwd = rot.Forward;
            var right = new FRotator(0, rot.Yaw + 90, 0).Forward;
            if (Down(0x11)) v += fwd;
            if (Down(0x1F)) v -= fwd;
            if (Down(0x20)) v += right;
            if (Down(0x1E)) v -= right;
            if (Down(0x39)) v += new FVector(0, 0, 1);
            if (Down(0x1D)) v -= new FVector(0, 0, 1);
            if (v.Length > 0.01)
                v = v * (900 * FlySpeed * (Down(0x2A) ? 3 : 1) / v.Length);
        }
        mv.Set("Velocity", v);
    }

    /// <summary>Réglé par le curseur « Vitesse de vol ».</summary>
    static double FlySpeed = 1;

    /// <summary>Remplace le clavier pendant les essais en jeu.</summary>
    public static Func<uint, bool>? TestKeys;

    static void StopFlying(ModRun r)
    {
        var g = r.Game;
        g.Movement.Set("Velocity", new FVector(0, 0, 0));
        g.Do(g.Me, "SetActorEnableCollision", k => k.Set("bNewActorEnableCollision", true));
        var here = GameContext.PositionOf(g.Me);
        // retombe sur le sol le plus proche ; sinon retour au point de départ du vol
        var floor = FloorNear(g, here, 300, 600);
        if (floor is { } f) g.Teleport(g.Me, f + new FVector(0, 0, 95));
        else if (r.Memo.TryGetValue("from", out var from)) g.Teleport(g.Me, (FVector)from);
        g.Do(g.Movement, "SetMovementMode", k => k.Set("NewMovementMode", (byte)3));
    }
}
