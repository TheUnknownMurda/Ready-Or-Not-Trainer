using Toc.Core.Unreal;

namespace Toc.Core.Game;

/// <summary>
/// Fait apparaître suspects et civils par les points d'apparition du niveau, comme le jeu au début d'une mission.
/// Ne jamais passer par sa commande de développeur « SpawnAIAtLocation » : elle confie au personnage un déplacement
/// sans données d'équipe, et le jeu plante dès qu'un officier en formation les lit.
/// </summary>
public static class Spawner
{
    /// <param name="Team">Camp du personnage : 3 suspect, 4 civil.</param>
    public sealed record Row(string Name, byte Team, nint Table, long Id)
    {
        public bool IsSuspect => Team == 3;
        public string Label => Name.Replace("Civilian", T("Civil"), StringComparison.Ordinal).Replace('_', ' ');
    }

    static (int Generation, long At, List<GameObject> Points, List<Row> Rows) _level = (-1, 0, [], []);

    /// <summary>Suspects et civils prévus pour ce niveau.</summary>
    public static IReadOnlyList<Row> Rows(GameContext g)
    {
        Load(g);
        return _level.Rows;
    }

    /// <summary>Points du niveau au-delà d'une distance, dans le désordre, les points encore libres d'abord.</summary>
    public static List<GameObject> Points(GameContext g, FVector from, double beyond)
    {
        Load(g);
        return [.. _level.Points.Where(p => p.IsLive && (GameContext.PositionOf(p) - from).Length > beyond)
            .OrderBy(p => p.Ref("SpawnedCharacter").IsNull ? 0 : 1).ThenBy(_ => Random.Shared.Next())];
    }

    static void Load(GameContext g)
    {
        long now = Environment.TickCount64;
        if (_level.Generation == g.Generation && (_level.Rows.Count > 0 || now - _level.At < 5000)) return;
        var points = g.Scan("AISpawn", fresh: true);
        var rows = new List<Row>();
        var team = g.Ue.FindStruct("AIDataLookupTable")?.FindProp("SpawningTeamType");
        if (team is not null)
            foreach (nint table in points.Select(p => Choice(g, p)).Where(a => a != 0).Select(a => g.Ue.Mem.ReadPtr(a)).Distinct())
            {
                if (!IsTable(g, table)) continue;
                foreach (var (name, row, id) in g.Ue.TableRows(table))
                {
                    byte side = g.Ue.Mem.Read<byte>(row + team.Offset);
                    if (side is 3 or 4 && rows.All(r => r.Name != name)) rows.Add(new(name, side, table, id));
                }
            }
        _level = (g.Generation, now, points, [.. rows.OrderBy(r => r.Team).ThenBy(r => r.Name)]);
    }

    static bool IsTable(GameContext g, nint address) => Memory.GameProcess.IsPointer(address) && g.O(address).IsA("DataTable");

    /// <summary>
    /// Adresse de la ligne retenue par le jeu pour un point : un champ privé, copie d'une entrée
    /// de « SpawnArray » rangée juste avant cette liste.
    /// </summary>
    static nint Choice(GameContext g, GameObject point) =>
        point.Class?.FindProp("SpawnArray") is { } list && g.Ue.FindStruct("SpawnData") is { } data && data.FindProp("SpawnedAI") is { } who
            ? point.Address + list.Offset - data.Size + who.Offset : 0;

    /// <summary>Crée un personnage à un point du niveau. Retourne un objet nul si le jeu a refusé.</summary>
    public static GameObject Spawn(GameContext g, Row row, GameObject point)
    {
        var mem = g.Ue.Mem;
        nint choice = Choice(g, point);
        if (choice == 0 || !point.IsLive || !IsTable(g, row.Table)) return g.O(0);
        var (table, id, enabled) = (mem.ReadPtr(choice), mem.Read<long>(choice + 8), point.GetBool("bEnabled"));
        if (table != 0 && !IsTable(g, table)) return g.O(0); // le jeu a changé : ne rien écrire
        nint before = point.Ref("SpawnedCharacter").Address;
        mem.Write(choice, row.Table);
        mem.Write(choice + 8, row.Id);
        point.SetBool("bEnabled", true);
        point.Set<nint>("SpawnedCharacter", 0); // sinon le jeu supprime celui qui est né ici
        var call = g.Do(point, "DoSpawn");
        var born = call is { Ok: true } && call.ResultBool() ? point.Ref("SpawnedCharacter") : g.O(0);
        mem.Write(choice, table);
        mem.Write(choice + 8, id);
        point.SetBool("bEnabled", enabled);
        if (before != 0) point.Set("SpawnedCharacter", before);
        return born;
    }
}
