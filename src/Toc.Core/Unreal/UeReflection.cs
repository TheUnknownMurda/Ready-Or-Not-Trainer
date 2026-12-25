namespace Toc.Core.Unreal;

/// <summary>Propriété réfléchie (FProperty) lue dans la mémoire du jeu.</summary>
public sealed record UeProperty
{
    public required string Name { get; init; }
    public required string Type { get; init; }
    public required int Offset { get; init; }
    public required int ElementSize { get; init; }
    public required int ArrayDim { get; init; }
    public required ulong Flags { get; init; }
    public required nint Address { get; init; }

    /// <summary>Pour un booléen : décalage de l'octet et masque du bit.</summary>
    public int ByteOffset { get; init; }
    public byte FieldMask { get; init; }

    /// <summary>Struct, classe ou énumération visée (adresse), sinon 0.</summary>
    public nint Target { get; init; }

    public int TotalSize => ElementSize * ArrayDim;
    public bool IsReturn => (Flags & 0x400) != 0;
    public bool IsParam => (Flags & 0x80) != 0;
    public bool IsOut => (Flags & 0x100) != 0;
}

/// <summary>Fonction réfléchie (UFunction).</summary>
public sealed class UeFunction
{
    public required string Name { get; init; }
    public required nint Address { get; init; }
    public required uint Flags { get; init; }
    public required int ParmsSize { get; init; }
    public required IReadOnlyList<UeProperty> Params { get; init; }

    public UeProperty? Param(string name)
    {
        foreach (var p in Params)
            if (p.Name == name) return p;
        return null;
    }
    public UeProperty? Return => Params.FirstOrDefault(p => p.IsReturn);
}

/// <summary>Classe ou structure réfléchie (UStruct), avec sa chaîne d'héritage.</summary>
public sealed class UeStruct
{
    public required string Name { get; init; }
    public required nint Address { get; init; }
    /// <summary>Numéro de l'objet dans la table du jeu : change si la classe a été déchargée puis rechargée.</summary>
    public required int Index { get; init; }
    public required UeStruct? Super { get; init; }
    public required int Size { get; init; }
    public required Dictionary<string, UeProperty> Props { get; init; }
    public required Dictionary<string, nint> FuncAddresses { get; init; }

    readonly Dictionary<string, UeProperty?> _propCache = [];

    public UeProperty? FindProp(string name)
    {
        lock (_propCache)
        {
            if (_propCache.TryGetValue(name, out var hit)) return hit;
            UeProperty? found = null;
            for (var s = this; s is not null && found is null; s = s.Super)
                s.Props.TryGetValue(name, out found);
            return _propCache[name] = found;
        }
    }

    public nint FindFuncAddress(string name)
    {
        for (var s = this; s is not null; s = s.Super)
            if (s.FuncAddresses.TryGetValue(name, out nint a)) return a;
        return 0;
    }

    /// <summary>Noms de toutes les fonctions, héritées comprises.</summary>
    public IEnumerable<string> AllFunctionNames()
    {
        for (var s = this; s is not null; s = s.Super)
            foreach (string n in s.FuncAddresses.Keys) yield return n;
    }

    public bool IsA(string name)
    {
        for (var s = this; s is not null; s = s.Super)
            if (s.Name == name) return true;
        return false;
    }

    public override string ToString() => Name;
}
