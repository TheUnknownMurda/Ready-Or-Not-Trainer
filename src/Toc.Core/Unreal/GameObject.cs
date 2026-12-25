using System.Runtime.CompilerServices;

namespace Toc.Core.Unreal;

/// <summary>
/// Poignée légère sur un UObject : propriétés lues et écrites par leur nom.
/// Une propriété absente (jeu mis à jour) renvoie la valeur par défaut au lieu de planter.
/// </summary>
public readonly record struct GameObject(UeRuntime Ue, nint Address)
{
    public bool IsNull => Address == 0;
    public bool IsLive => Address != 0 && Ue.IsLive(Address);
    public UeStruct? Class => Address == 0 ? null : Ue.ClassOf(Address);
    public string ClassName => Class?.Name ?? "";
    public string Name => Ue.ObjectName(Address);
    public bool IsA(string cls) => Class?.IsA(cls) ?? false;

    UeProperty? P(string name) => Class?.FindProp(name);
    public bool Has(string prop) => P(prop) is not null;

    /// <summary>Adresse d'une propriété, éventuellement imbriquée dans des structs (« Head.Health »).</summary>
    public nint AddressOf(string path, out UeProperty? prop)
    {
        prop = null;
        if (Address == 0) return 0;
        int dot = path.IndexOf('.');
        if (dot < 0)
        {
            prop = P(path);
            return prop is null ? 0 : Address + prop.Offset;
        }
        nint at = Address;
        UeStruct? s = Class;
        foreach (var part in path.Split('.'))
        {
            prop = s?.FindProp(part);
            if (prop is null) return 0;
            at += prop.Offset;
            s = prop.Type == "StructProperty" ? Ue.StructAt(prop.Target) : null;
        }
        return at;
    }

    public T Get<T>(string path) where T : unmanaged
    {
        nint a = AddressOf(path, out _);
        return a == 0 ? default : Ue.Mem.Read<T>(a);
    }

    public bool TryGet<T>(string path, out T value) where T : unmanaged
    {
        nint a = AddressOf(path, out _);
        if (a != 0) return Ue.Mem.TryRead(a, out value);
        value = default;
        return false;
    }

    public bool Set<T>(string path, T value) where T : unmanaged
    {
        nint a = AddressOf(path, out var p);
        if (a == 0 || p is null || p.TotalSize < Unsafe.SizeOf<T>()) return false;
        return Ue.Mem.Write(a, value);
    }

    public bool GetBool(string path)
    {
        nint a = AddressOf(path, out var p);
        return a != 0 && (Ue.Mem.Read<byte>(a + p!.ByteOffset) & p.FieldMask) != 0;
    }

    public bool SetBool(string path, bool value)
    {
        nint a = AddressOf(path, out var p);
        if (a == 0) return false;
        a += p!.ByteOffset;
        if (!Ue.Mem.TryRead<byte>(a, out byte b)) return false;
        byte n = (byte)(value ? b | p.FieldMask : b & ~p.FieldMask);
        return n == b || Ue.Mem.Write(a, n);
    }

    public GameObject Ref(string path)
    {
        nint a = AddressOf(path, out _);
        return new(Ue, a == 0 ? 0 : Ue.Mem.ReadPtr(a));
    }

    public string Str(string path)
    {
        nint a = AddressOf(path, out var p);
        if (a == 0) return "";
        return p!.Type switch
        {
            "StrProperty" => Ue.Mem.ReadFString(a),
            "NameProperty" => Ue.NameAt(a),
            "TextProperty" => Ue.ReadText(a),
            _ => "",
        };
    }

    /// <summary>Contenu d'un TArray d'objets.</summary>
    public List<GameObject> List(string path)
    {
        var res = new List<GameObject>();
        nint a = AddressOf(path, out _);
        if (a == 0) return res;
        var h = Ue.Mem.Read<TArrayHeader>(a);
        if (h.Num is <= 0 or > 20000) return res;
        foreach (nint p in Ue.Mem.ReadArray<nint>(h.Data, h.Num))
            if (Memory.GameProcess.IsPointer(p)) res.Add(new(Ue, p));
        return res;
    }

    public GameCall? Call(string function)
    {
        var c = Class;
        var f = c is null ? null : Ue.FindFunction(c, function);
        return f is null ? null : new GameCall(Address, f);
    }
}
