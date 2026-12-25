using Toc.Core.Unreal;

namespace Toc.Core.Game;

public static partial class ModCatalog
{
    static List<GameObject> Weapons(GameObject character) =>
        [.. character.Ref("InventoryComp").List("InventoryItems").Where(i => i.IsA("BaseWeapon"))];

    static readonly string[] BodyZones = ["Head", "UpperBody", "LowerBody", "Arm", "Hand", "Leg", "Foot"];

    /// <summary>
    /// La puissance vient de la fiche de munition, commune à toute la carte : seules les zones du corps sont propres à chaque arme.
    /// </summary>
    static void ScaleDamage(ModRun r, GameObject weapon)
    {
        foreach (string zone in BodyZones) r.Patches.Rescale(weapon, $"CurrentAmmoType.{zone}DamageMultiplier", r.Value);
    }

    static void EachWeapon(ModRun r, Action<GameObject> act)
    {
        foreach (var w in Weapons(r.Game.Me)) act(w);
    }

    public static GameObject EquippedItem(GameContext g, GameObject character)
    {
        var c = g.Do(character.Ref("InventoryComp"), "GetEquippedItem");
        return g.O(c?.Result<nint>() ?? 0);
    }

    static IEnumerable<Mod> Arsenal()
    {
        yield return new Mod
        {
            Id = "ammo", Section = Section.Arsenal, Name = "Munitions infinies", IntervalMs = 250, Keywords = "balles chargeur ammo cartouches",
            Help = "Tes chargeurs ne se vident plus, sur toutes tes armes.",
            Needs = InGame,
            Tick = r => EachWeapon(r, w => r.Patches.SetBool(w, "bInfiniteAmmo", true)),
        };
        yield return new Mod
        {
            Id = "gear", Section = Section.Arsenal, Name = "Grenades et équipement infinis", IntervalMs = 400, Keywords = "flash gaz stinger grenades c2 cale spray bâton lumineux",
            Help = "Grenades, C2, cales, bâtons lumineux et spray sont remplacés dès que tu reprends ton arme.",
            Needs = InGame,
            Tick = Restock,
        };
        yield return new Mod
        {
            Id = "refill", Section = Section.Arsenal, Kind = ModKind.Action, Name = "Recharger tout l'équipement", Keywords = "munitions grenades plein",
            Help = "Remplit chargeurs, cartouches et grenades.",
            Needs = InGame,
            Run = r =>
            {
                r.Game.Do(r.Game.Me, "ReplenishAllMagazineAmmo");
                var bag = r.Game.Inventory.List("InventoryItems");
                TopUp(bag);
                RefillGrenades(r.Game, bag);
                return T("Équipement rechargé");
            },
        };
        yield return new Mod
        {
            Id = "norecoil", Section = Section.Arsenal, Name = "Sans recul", IntervalMs = 200, Keywords = "recoil stable",
            Help = "L'arme ne monte plus quand tu tires.",
            Needs = InGame,
            Tick = r => EachWeapon(r, w =>
            {
                foreach (string f in RecoilFields) r.Patches.Set(w, f, 0f);
                r.Patches.ZeroArray(w, "RecoilPattern"); // poussée ajoutée à chaque balle par les armes automatiques
                r.Patches.SetBool(w, "bCalculateProcRecoil", false);
            }),
        };
        yield return new Mod
        {
            Id = "nospread", Section = Section.Arsenal, Name = "Tir parfaitement précis", IntervalMs = 60, Keywords = "spread dispersion laser",
            Help = "Toutes les balles partent exactement au centre du viseur.",
            Needs = InGame,
            Tick = r => EachWeapon(r, w =>
            {
                r.Patches.Set(w, "SpreadPattern", default(FRotator));
                r.Patches.Set(w, "FirstShotSpread", 0f);
                r.Patches.Set(w, "VelocitySpreadMultiplier", 0f);
                r.Patches.Set(w, "ADSSpreadMultiplier", 0f);
                r.Patches.SetBool(w, "bIgnoreAmmoTypeSpread", true); // gerbe des cartouches à plombs
                w.Set("PendingSpread", default(FRotator));
            }),
        };
        yield return new Mod
        {
            Id = "damage", Section = Section.Arsenal, Kind = ModKind.Slider, Preset = 10, Name = "Dégâts de tes armes", IntervalMs = 250, Keywords = "puissance one shot",
            Help = "Multiplie les dégâts de chaque balle que tu tires.",
            Min = 0, Max = 20, Step = 0.5, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r => EachWeapon(r, w => ScaleDamage(r, w)),
        };
        yield return new Mod
        {
            Id = "firerate", Section = Section.Arsenal, Kind = ModKind.Slider, Preset = 2, Name = "Cadence de tir", IntervalMs = 250, Keywords = "rapid fire vitesse",
            Help = "Accélère ou ralentit le tir de tes armes.",
            Min = 0.25, Max = 6, Step = 0.25, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r => EachWeapon(r, w =>
            {
                r.Patches.Scale(w, "FireRate", 1 / r.Value);
                r.Patches.Scale(w, "RefireDelay", 1 / r.Value);
            }),
        };
        yield return new Mod
        {
            Id = "auto", Section = Section.Arsenal, Name = "Tout en automatique", IntervalMs = 250, Keywords = "full auto rafale pistolet",
            Help = "Pistolets, fusils à pompe et semi-autos tirent en rafale continue.",
            Needs = InGame,
            Tick = r => EachWeapon(r, w => r.Patches.Set(w, "CurrentFireMode", (byte)1)),
        };
        yield return new Mod
        {
            Id = "pierce", Section = Section.Arsenal, Name = "Balles perforantes", IntervalMs = 250, Keywords = "ap blindage murs pénétration",
            Help = "Tes balles traversent gilets, portes et cloisons.",
            Needs = InGame,
            Tick = r => EachWeapon(r, w =>
            {
                r.Patches.SetBool(w, "bArmorPiercing", true);
                r.Patches.Set(w, "PenetrationDistance", 600f);
                r.Patches.Set(w, "CurrentAmmoType.PenetrationDistance", 20000f); // sinon la balle ressort sans force
                r.Patches.SetBool(w, "CurrentAmmoType.bIgnoresArmour", true);
            }),
        };
        yield return new Mod
        {
            Id = "pellets", Section = Section.Arsenal, Kind = ModKind.Slider, Name = "Projectiles par tir", IntervalMs = 250, Keywords = "multishot plombs",
            Help = "Nombre de balles qui sortent à chaque pression.",
            Min = 1, Max = 30, Step = 1, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r => EachWeapon(r, w => r.Patches.Set(w, "SpawnProjectileCount",
                Math.Clamp((int)(r.Patches.Original<int>(w, "SpawnProjectileCount") * r.Value), 1, 90))),
        };
        yield return new Mod
        {
            Id = "quickswap", Section = Section.Arsenal, Name = "Changement d'arme instantané", IntervalMs = 15, Keywords = "dégainer ranger rapide swap maniement",
            Help = "L'arme ou l'objet que tu choisis arrive tout de suite dans tes mains.",
            Needs = InGame,
            Tick = r =>
            {
                var bag = r.Game.Inventory;
                if (bag.IsNull || bag.GetBool("LatestItemChangeRequest.bIsComplete") || bag.GetBool("LatestItemChangeRequest.bInstant")) return;
                var to = bag.Ref("LatestItemChangeRequest.ToItem");
                object id = bag.Get<Guid>("LatestItemChangeRequest.ChangeId");
                if (to.IsNull || r.Memo.TryGetValue("échange", out var last) && last.Equals(id)) return;
                r.Memo["échange"] = id;
                r.Game.Do(bag, "PutItemInHands", k => k.Set("Item", to.Address).Set("bInstant", true).Set("bForce", true));
                // le geste de rangement interrompu resterait figé et empêcherait de tirer
                r.Game.DoAll(new[] { "Mesh1P", "MeshBody1P", "Mesh" }.Select(m => r.Game.Me.Ref(m).Ref("AnimScriptInstance")).Where(a => !a.IsNull),
                    "Montage_Stop", (k, _) => k.Set("InBlendOutTime", 0.1f));
            },
        };
        yield return new Mod
        {
            Id = "ads", Section = Section.Arsenal, Kind = ModKind.Slider, Preset = 2.5, Name = "Vitesse de visée", IntervalMs = 250,
            Keywords = "viser ads épauler rapide maniement",
            Help = "Mets en joue plus vite.",
            Min = 0.5, Max = 5, Step = 0.25, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r => EachWeapon(r, w =>
            {
                r.Patches.Scale(w, "ADSZoomInSpeed", r.Value);
                r.Patches.Scale(w, "ADSZoomOutSpeed", r.Value);
                var scope = w.Ref("ScopeAttachment"); // un viseur monté impose ses propres vitesses de zoom
                if (!scope.IsNull)
                {
                    r.Patches.Scale(scope, "ZoomInSpeed", r.Value);
                    r.Patches.Scale(scope, "ZoomOutSpeed", r.Value);
                }
                // le geste dépend des accessoires, dont les vitesses se multiplient entre elles : en changer un seul suffit
                foreach (string slot in new[] { "ScopeAttachment", "UnderbarrelAttachment", "IlluminatorAttachment", "OverbarrelAttachment" })
                    if (w.Ref(slot) is { IsNull: false } part) { r.Patches.Scale(part, "ADS_Speed_Multiplier", r.Value); break; }
            }),
        };
        yield return new Mod
        {
            Id = "reload", Section = Section.Arsenal, Kind = ModKind.Slider, Preset = 2, Name = "Vitesse de rechargement", IntervalMs = 15,
            Keywords = "reload rapide chargeur",
            Help = "Accélère l'animation de rechargement.",
            Min = 1, Max = 6, Step = 0.5, Neutral = 1, Unit = "×", Needs = InGame,
            Tick = r => Hasten(r, r.Game.Inventory.Ref("LatestItemChangeRequest.ToItem").GetBool("bReloading")),
        };
        yield return new Mod
        {
            Id = "cuffs", Section = Section.Arsenal, Name = "Menottage instantané", IntervalMs = 500, Keywords = "zipcuffs arrêter serflex",
            Help = "Passer les menottes ne prend plus de temps.",
            Needs = InGame,
            Tick = r =>
            {
                foreach (var i in r.Game.Inventory.List("InventoryItems"))
                    if (i.IsA("Zipcuffs")) r.Patches.Set(i, "ArrestTime", 0.05f);
            },
        };
        yield return new Mod
        {
            Id = "weight", Section = Section.Arsenal, Name = "Jamais ralenti", IntervalMs = 250, Keywords = "lourd poids armure vitesse viser accroupi bouclier",
            Help = "Pleine vitesse en visant, accroupi, à reculons, blessé, un corps sur l'épaule ou un bouclier au bras.",
            Needs = InGame,
            Tick = r =>
            {
                foreach (string f in SlowingFields) r.Patches.Set(r.Game.Me, f, 1f);
                r.Patches.Set(r.Game.Me, "SpeedPercentLossPerLegInjury", 0f);
                r.Patches.Set(r.Game.Me, "SpeedPercentLossWhenCarrying", 0f);
                foreach (var i in r.Game.Inventory.List("InventoryItems"))
                {
                    r.Patches.Set(i, "ItemWeight", 0f);
                    r.Patches.Set(i, "MovementSpeedMultiplier", 1f);
                }
            },
        };
        yield return new Mod
        {
            Id = "ready", Section = Section.Arsenal, Name = "Arme toujours levée", IntervalMs = 250, Keywords = "low ready baisser mur",
            Help = "Ton opérateur ne baisse plus son arme près des murs et des coéquipiers.",
            Needs = InGame,
            Tick = r =>
            {
                foreach (var i in r.Game.Inventory.List("InventoryItems"))
                    r.Patches.SetBool(i, "bUseLowReady", false);
            },
        };
        yield return new Mod
        {
            Id = "give", Section = Section.Arsenal, Kind = ModKind.Action, Name = "Recevoir une arme ou un objet", Keywords = "donner spawn arme objet équiper",
            Help = "Mets dans tes mains une arme ou un objet chargé dans le niveau, y compris les armes des suspects.",
            Needs = InGame,
            Options = GiveOptions,
            Run = Give,
        };
    }

    static readonly string[] SlowingFields =
    [
        "BackwardStrafeSpeedMultiplier", "SideStrafeSpeedMultiplier", "LeanSpeedMultiplier", "StunMovementSpeedMultiplier",
        "SpeedModifier_AimFocus", "SpeedModifier_Aim", "SpeedModifier_Crouch", "MaxCrouchRunSpeedPercent", "DeployableWalkSpeedMultiplier",
    ];

    static readonly string[] RecoilFields =
    [
        "RecoilMultiplierPitch", "RecoilMultiplierYaw", "FirstShotRecoil", "VelocityRecoilMultiplier",
        "RecoilFireStrength", "RecoilFireStrengthFirst", "RecoilAngleStrength", "RecoilRandomness", "ADSRecoilMultiplier",
    ];

    /// <summary>
    /// Accélère le rechargement en cours, sur les mains et sur l'arme.
    /// Un geste commencé garde son allure jusqu'au bout, même quand le jeu le considère déjà comme fini.
    /// </summary>
    static void Hasten(ModRun r, bool busy)
    {
        var seen = r.Memo.TryGetValue("gestes", out var m) ? (HashSet<nint>)m : null;
        if (!busy && seen is null) return;
        var g = r.Game;
        var item = g.Inventory.Ref("LatestItemChangeRequest.ToItem");
        GameObject[] meshes = [g.Me.Ref("Mesh1P"), g.Me.Ref("Mesh"), item.Ref("ItemMesh")];
        var asked = meshes.Select(x => x.Ref("AnimScriptInstance")).Where(a => !a.IsNull).Distinct()
            .Select(a => (Anim: a, Call: g.Make(a, "GetCurrentActiveMontage"))).Where(x => x.Call is not null).ToList();
        g.Execute([.. asked.Select(x => x.Call!)]);
        seen ??= [];
        var calls = new List<GameCall>();
        foreach (var (anim, call) in asked)
        {
            nint montage = call!.Ok ? call.Result<nint>() : 0;
            if (montage == 0 || (!busy && !seen.Contains(montage))) continue;
            seen.Add(montage);
            if (g.Make(anim, "Montage_SetPlayRate", k => k.Set("Montage", montage).Set("NewPlayRate", (float)r.Value)) is { } c) calls.Add(c);
        }
        g.Execute(calls);
        if (busy || calls.Count > 0) r.Memo["gestes"] = seen;
        else r.Memo.Remove("gestes");
    }

    // ---- don d'objets -------------------------------------------------------

    static readonly string[] ItemPrefixes = ["Primary_", "Secondary_", "Grenade_", "Tactical_", "LongTactical_", "Gadget_", "BP_", "Item_"];

    /// <summary>« Primary_Superbnova_C » devient « Superbnova ».</summary>
    public static string Pretty(string className)
    {
        string n = className;
        if (n.EndsWith("_C", StringComparison.Ordinal)) n = n[..^2];
        foreach (string p in ItemPrefixes)
            if (n.StartsWith(p, StringComparison.Ordinal)) { n = n[p.Length..]; break; }
        n = n.Replace("_V2", "").Replace('_', ' ').Trim();
        return n.Length == 0 ? className : n;
    }

    static IReadOnlyList<Option> GiveOptions(GameContext? g)
    {
        if (g is null) return [];
        var list = new List<Option>();
        foreach (string name in g.Ue.ClassNames)
        {
            if (!name.EndsWith("_C", StringComparison.Ordinal) || name.StartsWith("SKEL_") || name.StartsWith("REINST_")) continue;
            var c = g.Ue.FindClass(name);
            if (c is null || !c.IsA("BaseItem") || c.IsA("BaseArmour") || c.IsA("Headwear")) continue;
            string kind = T(c.IsA("BaseGrenade") ? "Grenade" : c.IsA("BaseWeapon") ? "Arme" : "Objet");
            list.Add(new(name, $"{Pretty(name)}  ·  {kind}"));
        }
        return [.. list.OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Remplace ce qui a été utilisé, sans toucher à l'objet tenu en main.</summary>
    static void Restock(ModRun r)
    {
        var g = r.Game;
        var bag = g.Inventory.List("InventoryItems");
        TopUp(bag);

        // un C2 ou une cale quitte le sac une fois posé : on retient combien il y en avait
        if (!r.Memo.TryGetValue("sac", out var kept)) r.Memo["sac"] = kept = new Dictionary<nint, int>();
        var full = (Dictionary<nint, int>)kept;
        var have = bag.Where(Single).GroupBy(i => g.Ue.Header(i.Address).Class).ToDictionary(x => x.Key, x => x.Count());
        foreach (var (cls, n) in have) full[cls] = Math.Max(n, full.GetValueOrDefault(cls));

        var held = EquippedItem(g, g.Me);
        if (held.IsNull || held.IsA("BaseGrenade") || Single(held) || g.Me.GetBool("bQuickThrowing")) return;
        RefillGrenades(g, bag);
        foreach (var (cls, n) in full)
            for (int k = have.GetValueOrDefault(cls); k < n; k++) Pack(g, cls);

        static bool Single(GameObject i) => i.IsA("C2Explosive") || i.IsA("DoorJam");
    }

    /// <summary>Bâtons lumineux et spray : un seul objet, avec son propre compteur.</summary>
    static void TopUp(List<GameObject> bag)
    {
        foreach (var i in bag)
        {
            string? counter = i.IsA("Chemlight") ? "Ammo" : i.IsA("Pepperspray") ? "AmmoComponent" : null;
            if (counter is null) continue;
            var c = i.Ref(counter);
            float max = c.Get<float>("MaxResource");
            if (c.Get<float>("Resource") < max) c.Set("Resource", max);
        }
    }

    /// <summary>Le jeu remplace alors toutes les grenades d'un coup : ne le demander que s'il en manque.</summary>
    static void RefillGrenades(GameContext g, List<GameObject> bag)
    {
        int full = g.Inventory.Get<TArrayHeader>("SpawnedGear.Grenades").Num;
        if (bag.Count(i => i.IsA("BaseGrenade")) < full) g.Do(g.Me, "ReplenishAllGrenadeAmmo");
    }

    /// <summary>Crée un objet et le range dans le sac.</summary>
    static nint Pack(GameContext g, nint cls)
    {
        var at = new FTransform { Rotation = new(0, 0, 0, 1), Translation = GameContext.PositionOf(g.Me), Scale = new(1, 1, 1) };
        var statics = g.Default("GameplayStatics");
        nint made = g.Do(statics, "BeginDeferredActorSpawnFromClass", k => k
            .Set("WorldContextObject", g.World.Address).Set("ActorClass", cls).Set("SpawnTransform", at)
            .Set("CollisionHandlingOverride", (byte)1).Set("Owner", g.Me.Address))?.Result<nint>() ?? 0;
        if (made == 0) return 0;
        g.Do(statics, "FinishSpawningActor", k => k.Set("Actor", made).Set("SpawnTransform", at));
        g.Do(g.Inventory, "AddInventoryItem", k => k.Set("Item", made));
        return made;
    }

    static string? Give(ModRun r)
    {
        var g = r.Game;
        nint cls = g.ClassAddress(r.Choice);
        if (cls == 0) return T("Choisis d'abord un objet dans la liste");
        nint made = Pack(g, cls);
        if (made == 0) return T("Le jeu a refusé de créer cet objet");
        g.Do(g.Inventory, "PutItemInHands", k => k.Set("Item", made).Set("bInstant", false).Set("bForce", true));
        return T($"{Pretty(r.Choice)} en main");
    }
}
