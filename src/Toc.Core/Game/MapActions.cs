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
            new(T("Soigner"), On((g, c) => { ModCatalog.Heal(g, [c]); return T("Officier soigné"); }), true),
            new(T("L'amener ici"), On(Bring)),
            new(T("Le rejoindre"), On(Join)),
        ],
        TargetKind.Door => ForDoor(t, s),
        TargetKind.Trap =>
        [
            new(T("Désamorcer"), On((g, o) => g.Do(o, "OnTrapDisarmed", k => k.Set("DisarmedBy", g.Me.Address))?.Ok == true ? T("Piège désamorcé") : T("Impossible de désamorcer ce piège")), true),
            new(T("Y aller"), Go),
        ],
        TargetKind.Evidence =>
        [
            new(T("Ramasser"), On((g, o) => ModCatalog.Collect(g, [o]) > 0 ? T("Preuve ramassée") : T("Impossible de ramasser cette preuve")), true),
            new(T("Y aller"), Go),
        ],
        _ =>
        [
            new(T("Me téléporter ici"), Go, true),
            new(T("Y envoyer l'escouade"), (g, p) => g.Do(g.First("SWATManager"), "GiveMoveCommand", k => k.Set("TeamType", (byte)5).Set("CommandLocation", p.Position))?.Ok == true
                ? T("L'escouade se met en route") : T("L'escouade ne répond pas")),
        ],
    };

    static IReadOnlyList<MapAction> ForPerson(MapTarget t, WorldSnapshot s)
    {
        var p = s.People.FirstOrDefault(x => x.Address == t.Address);
        var res = new List<MapAction>();
        if (p is null) return res;
        if (p.Active)
        {
            res.Add(new(T("Menotter"), On((g, c) => { ModCatalog.Arrest(g, [c]); return T($"{p.Label} menotté"); }), true));
            if (p.State == PersonState.Free) res.Add(new(T("Faire se rendre"), On((g, c) => { g.Do(c, "Surrender"); return T($"{p.Label} se rend"); })));
            if (p.State != PersonState.KnockedOut) res.Add(new(T("Assommer"), On((g, c) => { ModCatalog.KnockOut(g, [c]); return T($"{p.Label} assommé"); })));
            if (t.Kind == TargetKind.Suspect) res.Add(new(T("Neutraliser"), On((g, c) => { ModCatalog.Neutralise(g, [c]); return T($"{p.Label} neutralisé"); })));
        }
        else if (!p.Reported)
            res.Add(new(T("Signaler au TOC"), On((g, c) => ModCatalog.Report(g, [c]) > 0 ? T($"{p.Label} signalé") : T("Signalement impossible")), true));
        res.Add(new(T("Aller derrière"), On((g, c) => ModCatalog.Behind(g, c) ? T($"Derrière {p.Label}") : T("Pas assez de place derrière"))));
        if (p.State is not (PersonState.Dead or PersonState.Down)) res.Add(new(T("L'amener ici"), On(Bring)));
        return res;
    }

    static IReadOnlyList<MapAction> ForDoor(MapTarget t, WorldSnapshot s)
    {
        var d = s.Doors.FirstOrDefault(x => x.Address == t.Address);
        var res = new List<MapAction>();
        if (d is null) return res;
        if (d.Trapped)
            res.Add(new(T("Désamorcer le piège"), On((g, o) => g.Do(o.Ref("AttachedTrap"), "OnTrapDisarmed", k => k.Set("DisarmedBy", g.Me.Address))?.Ok == true ? T("Piège désamorcé") : T("Impossible de désamorcer ce piège")), true));
        if (!d.Broken)
        {
            bool open = Math.Abs(d.OpenAngle) > 5;
            res.Add(new(T(open ? "Fermer" : "Ouvrir"), On((g, o) => { ModCatalog.OpenDoor(g, [o], !open); return T(open ? "Porte fermée" : "Porte ouverte"); }), !d.Trapped));
            res.Add(d.Locked
                ? new(T("Déverrouiller"), On((g, o) => { g.Do(o, "UnlockDoor", k => k.Set("bUnlockSubDoor", true)); return T("Porte déverrouillée"); }))
                : new(T("Verrouiller"), On((g, o) => { if (open) g.Do(o, "CloseDoor_Debug"); g.Do(o, "LockDoor", k => k.Set("bLockSubDoor", true)); return T(o.GetBool("bLocked") ? "Porte verrouillée" : "Cette porte n'a pas de serrure"); })));
            res.Add(new(T("Défoncer"), On((g, o) => { g.Do(o, "BreakDoor", k => k.Set("bDestroyAllChunks", true).Set("DoorBreakerCharacter", g.Me.Address)); return T("Porte défoncée"); })));
        }
        res.Add(new(T("Y aller"), Go));
        return res;
    }

    static Func<GameContext, MapTarget, string> On(Func<GameContext, GameObject, string> act) => (g, t) =>
    {
        var o = g.O(t.Address);
        return o.IsLive ? act(g, o) : T("Cet élément n'existe plus");
    };

    static string Bring(GameContext g, GameObject c) =>
        ModCatalog.Gather(g, [c], GameContext.PositionOf(g.Me), g.CameraRotation.Yaw, 200) > 0 ? T("Déplacé devant toi") : T("Pas assez de place devant toi");

    static string Join(GameContext g, GameObject c) => ModCatalog.Behind(g, c) ? T("Tu l'as rejoint") : T("Pas assez de place à côté de lui");

    static string Go(GameContext g, MapTarget t)
    {
        ModCatalog.Remember(g);
        var at = ModCatalog.FloorNear(g, t.Position, 250, 250) is { } f ? f + new FVector(0, 0, 95) : t.Position + new FVector(0, 0, 95);
        return g.Teleport(g.Me, at) ? T("Téléporté") : T("Pas assez de place à cet endroit");
    }
}
