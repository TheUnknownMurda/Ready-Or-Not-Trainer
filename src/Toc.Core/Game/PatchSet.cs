using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Toc.Core.Unreal;

namespace Toc.Core.Game;

/// <summary>
/// Valeurs d'origine de tout ce que l'outil a modifié. Partagé par tous les mods : si deux mods
/// touchent la même valeur, l'originale n'est remise que lorsque le dernier la relâche.
/// </summary>
public sealed class PatchBook
{
    internal sealed class Entry
    {
        public required byte[] Original;
        /// <summary>Dernière valeur écrite par <see cref="PatchSet.Rescale"/>.</summary>
        public float? Written;
        public required nint At;
        public required int Index, Name, Number;
        /// <summary>Masque du bit pour un booléen compacté, sinon 0.</summary>
        public byte Mask;
        /// <summary>Contenu de tableau : adresse du tableau, qui doit toujours désigner la même zone au moment de remettre.</summary>
        public nint Holder;
        public readonly HashSet<PatchSet> Owners = [];

        public bool Same(UObjectHeader h) => Index == h.Index && Name == h.NameIndex && Number == h.NameNumber;
    }

    internal readonly Dictionary<(nint Object, string Path), Entry> Entries = [];

    /// <summary>Oublie les objets disparus. Ceux qui survivent au changement de niveau gardent leur valeur d'origine.</summary>
    public void Prune(UeRuntime ue)
    {
        foreach (var (key, e) in Entries.ToArray())
            if (!ue.IsLive(key.Object) || !e.Same(ue.Header(key.Object))) Entries.Remove(key);
    }
}

/// <summary>Modifications d'un mod. Tout est remis comme avant quand le mod est coupé.</summary>
public sealed class PatchSet(PatchBook book)
{
    readonly HashSet<(nint Object, string Path)> _mine = [];

    PatchBook.Entry? Track(GameObject o, string path, out UeProperty? prop)
    {
        nint at = o.AddressOf(path, out prop);
        if (at == 0 || prop is null) return null;
        var h = o.Ue.Header(o.Address);
        if (h.VTable == 0) return null;
        var key = (o.Address, path);
        if (!book.Entries.TryGetValue(key, out var e) || !e.Same(h))
        {
            bool flag = prop.Type == "BoolProperty";
            if (flag) at += prop.ByteOffset;
            var bytes = o.Ue.Mem.ReadBytes(at, flag ? 1 : prop.TotalSize);
            if (bytes is null) return null;
            book.Entries[key] = e = new()
            {
                Original = bytes, At = at, Index = h.Index, Name = h.NameIndex, Number = h.NameNumber,
                Mask = flag ? prop.FieldMask : (byte)0,
            };
        }
        e.Owners.Add(this);
        _mine.Add(key);
        return e;
    }

    public bool Set<T>(GameObject o, string path, T value) where T : unmanaged
    {
        var e = Track(o, path, out var p);
        if (e is null || Unsafe.SizeOf<T>() > p!.TotalSize) return false;
        if (o.Ue.Mem.TryRead<T>(e.At, out var now) && EqualityComparer<T>.Default.Equals(now, value)) return true;
        return o.Ue.Mem.Write(e.At, value);
    }

    public bool SetBool(GameObject o, string path, bool value) => Track(o, path, out _) is not null && o.SetBool(path, value);

    /// <summary>Change un octet que le jeu ne décrit pas, placé <paramref name="beyond"/> octets après une valeur connue.</summary>
    public bool SetByteAfter(GameObject o, string path, int beyond, byte value)
    {
        nint at = o.AddressOf(path, out var prop);
        var h = o.Ue.Header(o.Address);
        if (at == 0 || prop is null || h.VTable == 0) return false;
        var key = (o.Address, $"{path}+{beyond}");
        if (!book.Entries.TryGetValue(key, out var e) || !e.Same(h))
        {
            if (o.Ue.Mem.ReadBytes(at + beyond, 1) is not { } bytes) return false;
            book.Entries[key] = e = new() { Original = bytes, At = at + beyond, Index = h.Index, Name = h.NameIndex, Number = h.NameNumber };
        }
        e.Owners.Add(this);
        _mine.Add(key);
        return o.Ue.Mem.Read<byte>(e.At) == value || o.Ue.Mem.Write(e.At, value);
    }

    /// <summary>Met à zéro le contenu d'un tableau de nombres (motif de recul…).</summary>
    public bool ZeroArray(GameObject o, string path)
    {
        nint holder = o.AddressOf(path, out var prop);
        if (holder == 0 || prop is null) return false;
        var arr = o.Ue.Mem.Read<TArrayHeader>(holder);
        int size = arr.Num * o.Ue.ArrayElementSize(prop);
        if (!Memory.GameProcess.IsPointer(arr.Data) || size is <= 0 or > 0x10000) return false;
        var h = o.Ue.Header(o.Address);
        var key = (o.Address, path + "[]");
        if (!book.Entries.TryGetValue(key, out var e) || !e.Same(h) || e.At != arr.Data || e.Original.Length != size)
        {
            if (o.Ue.Mem.ReadBytes(arr.Data, size) is not { } bytes) return false;
            book.Entries[key] = e = new() { Original = bytes, At = arr.Data, Holder = holder, Index = h.Index, Name = h.NameIndex, Number = h.NameNumber };
        }
        e.Owners.Add(this);
        _mine.Add(key);
        return o.Ue.Mem.ReadBytes(e.At, size) is { } now && now.All(b => b == 0) || o.Ue.Mem.WriteBytes(e.At, new byte[size]);
    }

    /// <summary>Valeur d'origine (avant toute modification).</summary>
    public T Original<T>(GameObject o, string path) where T : unmanaged
    {
        var e = Track(o, path, out _);
        return e is null || e.Original.Length < Unsafe.SizeOf<T>() ? default : MemoryMarshal.Read<T>(e.Original);
    }

    /// <summary>Multiplie la valeur d'origine d'un nombre à virgule.</summary>
    public bool Scale(GameObject o, string path, double factor) =>
        Track(o, path, out _) is not null && Set(o, path, (float)(Original<float>(o, path) * factor));

    /// <summary>
    /// Comme <see cref="Scale"/>, pour un nombre que le jeu recharge lui-même (fiche de munition) :
    /// ce qu'il vient d'écrire devient la nouvelle valeur d'origine.
    /// </summary>
    public bool Rescale(GameObject o, string path, double factor)
    {
        if (Track(o, path, out _) is not { } e || !o.Ue.Mem.TryRead<float>(e.At, out float now)) return false;
        if (e.Written is { } last && last != now) e.Original = BitConverter.GetBytes(now);
        float value = (float)(BitConverter.ToSingle(e.Original) * factor);
        e.Written = value;
        return now == value || o.Ue.Mem.Write(e.At, value);
    }

    /// <summary>Relâche tout et remet les valeurs d'origine sur les objets encore présents.</summary>
    public void Restore(UeRuntime ue)
    {
        foreach (var key in _mine)
        {
            if (!book.Entries.TryGetValue(key, out var e)) continue;
            e.Owners.Remove(this);
            if (e.Owners.Count > 0) continue;
            book.Entries.Remove(key);
            if (!ue.IsLive(key.Object) || !e.Same(ue.Header(key.Object))) continue;
            if (e.Holder != 0 && ue.Mem.Read<nint>(e.Holder) != e.At) continue;
            if (e.Written is { } last && ue.Mem.Read<float>(e.At) != last) continue; // le jeu a déjà remis la sienne
            if (e.Mask != 0)
            {
                byte now = ue.Mem.Read<byte>(e.At);
                ue.Mem.Write(e.At, (byte)((now & ~e.Mask) | (e.Original[0] & e.Mask)));
            }
            else ue.Mem.WriteBytes(e.At, e.Original);
        }
        _mine.Clear();
    }
}
