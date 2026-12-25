using Toc.Core.Unreal;

namespace Toc.Core.Game;

public enum TargetKind { Suspect, Civilian, Squad, Door, Trap, Evidence, Ground }

/// <summary>Ce que le joueur a choisi sur la carte.</summary>
public sealed record MapTarget(TargetKind Kind, nint Address, FVector Position);

/// <summary>Action proposée pour un élément choisi sur la carte.</summary>
public sealed record MapAction(string Label, Func<GameContext, MapTarget, string> Do, bool Main = false);

/// <summary>Actions disponibles d'un clic sur la carte, selon l'élément choisi.</summary>
public static class MapActions
{
    public static IReadOnlyList<MapAction> For(MapTarget t, WorldSnapshot s) => t.Kind switch
    {
        TargetKind.Suspect or TargetKind.Civilian => ForPerson(t, s),
        TargetKind.Squad =>
        [
            new("Soigner", On((g, c) => { ModCatalog.Heal(g, [c]); return "Officier soigné"; }), true),
            new("L'amener ici", On(Bring)),
            new("Le rejoindre", On(Join)),
        ],
        TargetKind.Door => ForDoor(t, s),
        TargetKind.Trap =>
        [
            new("Désamorcer", On((g, o) => g.Do(o, "OnTrapDisarmed", k => k.Set("DisarmedBy", g.Me.Address))?.Ok == true ? "Piège désamorcé" : "Impossible de désamorcer ce piège"), true),
            new("Y aller", Go),
        ],
        TargetKind.Evidence =>
        [
            new("Ramasser", On((g, o) => ModCatalog.Collect(g, [o]) > 0 ? "Preuve ramassée" : "Impossible de ramasser cette preuve"), true),
            new("Y aller", Go),
        ],
        _ =>
        [
            new("Me téléporter ici", Go, true),
            new("Y envoyer l'escouade", (g, p) => g.Do(g.First("SWATManager"), "GiveMoveCommand", k => k.Set("TeamType", (byte)5).Set("CommandLocation", p.Position))?.Ok == true
                ? "L'escouade se met en route" : "L'escouade ne répond pas"),
        ],
    };

    static IReadOnlyList<MapAction> ForPerson(MapTarget t, WorldSnapshot s)
    {
        var p = s.People.FirstOrDefault(x => x.Address == t.Address);
        var res = new List<MapAction>();
        if (p is null) return res;
        if (p.Active)
        {
            res.Add(new("Menotter", On((g, c) => { ModCatalog.Arrest(g, [c]); return $"{p.Label} menotté"; }), true));
            if (p.State == PersonState.Free) res.Add(new("Faire se rendre", On((g, c) => { g.Do(c, "Surrender"); return $"{p.Label} se rend"; })));
            if (p.State != PersonState.KnockedOut) res.Add(new("Assommer", On((g, c) => { ModCatalog.KnockOut(g, [c]); return $"{p.Label} assommé"; })));
            if (t.Kind == TargetKind.Suspect) res.Add(new("Neutraliser", On((g, c) => { ModCatalog.Neutralise(g, [c]); return $"{p.Label} neutralisé"; })));
        }
        else if (!p.Reported)
            res.Add(new("Signaler au TOC", On((g, c) => ModCatalog.Report(g, [c]) > 0 ? $"{p.Label} signalé" : "Signalement impossible"), true));
        res.Add(new("Aller derrière", On((g, c) => ModCatalog.Behind(g, c) ? $"Derrière {p.Label}" : "Pas assez de place derrière")));
        if (p.State is not (PersonState.Dead or PersonState.Down)) res.Add(new("L'amener ici", On(Bring)));
        return res;
    }

    static IReadOnlyList<MapAction> ForDoor(MapTarget t, WorldSnapshot s)
    {
        var d = s.Doors.FirstOrDefault(x => x.Address == t.Address);
        var res = new List<MapAction>();
        if (d is null) return res;
        if (d.Trapped)
            res.Add(new("Désamorcer le piège", On((g, o) => g.Do(o.Ref("AttachedTrap"), "OnTrapDisarmed", k => k.Set("DisarmedBy", g.Me.Address))?.Ok == true ? "Piège désamorcé" : "Impossible de désamorcer ce piège"), true));
        if (!d.Broken)
        {
            bool open = Math.Abs(d.OpenAngle) > 5;
            res.Add(new(open ? "Fermer" : "Ouvrir", On((g, o) => { ModCatalog.OpenDoor(g, [o], !open); return open ? "Porte fermée" : "Porte ouverte"; }), !d.Trapped));
            res.Add(d.Locked
                ? new("Déverrouiller", On((g, o) => { g.Do(o, "UnlockDoor", k => k.Set("bUnlockSubDoor", true)); return "Porte déverrouillée"; }))
                : new("Verrouiller", On((g, o) => { if (open) g.Do(o, "CloseDoor_Debug"); g.Do(o, "LockDoor", k => k.Set("bLockSubDoor", true)); return o.GetBool("bLocked") ? "Porte verrouillée" : "Cette porte n'a pas de serrure"; })));
            res.Add(new("Défoncer", On((g, o) => { g.Do(o, "BreakDoor", k => k.Set("bDestroyAllChunks", true).Set("DoorBreakerCharacter", g.Me.Address)); return "Porte défoncée"; })));
        }
        res.Add(new("Y aller", Go));
        return res;
    }

    static Func<GameContext, MapTarget, string> On(Func<GameContext, GameObject, string> act) => (g, t) =>
    {
        var o = g.O(t.Address);
        return o.IsLive ? act(g, o) : "Cet élément n'existe plus";
    };

    static string Bring(GameContext g, GameObject c) =>
        ModCatalog.Gather(g, [c], GameContext.PositionOf(g.Me), g.CameraRotation.Yaw, 200) > 0 ? "Déplacé devant toi" : "Pas assez de place devant toi";

    static string Join(GameContext g, GameObject c) => ModCatalog.Behind(g, c) ? "Tu l'as rejoint" : "Pas assez de place à côté de lui";

    static string Go(GameContext g, MapTarget t)
    {
        ModCatalog.Remember(g);
        var at = ModCatalog.FloorNear(g, t.Position, 250, 250) is { } f ? f + new FVector(0, 0, 95) : t.Position + new FVector(0, 0, 95);
        return g.Teleport(g.Me, at) ? "Téléporté" : "Pas assez de place à cet endroit";
    }
}
