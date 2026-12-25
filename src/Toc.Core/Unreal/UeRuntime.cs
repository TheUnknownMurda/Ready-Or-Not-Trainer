using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Toc.Core.Memory;

namespace Toc.Core.Unreal;

/// <summary>
/// Lit le système de réflexion d'Unreal Engine 5 depuis l'extérieur du jeu.
/// Aucune adresse n'est codée en dur : tout est retrouvé par la forme des données
/// puis par le nom des classes, ce qui résiste aux mises à jour du jeu.
/// </summary>
public sealed unsafe class UeRuntime
{
    // ---- disposition fixe de UObject / UStruct (UE 5.x) --------------------
    const int UField_Next = 0x28;
    const int UStruct_Super = 0x40;
    const int UStruct_Children = 0x48;
    const int UStruct_ChildProperties = 0x50;
    const int UStruct_Size = 0x58;
    const int UFunction_Flags = 0xB0;
    const int UFunction_ParmsSize = 0xB6;
    const int UFunction_Func = 0xD8;
    const int FField_Class = 0x08;

    // ---- disposition détectée au démarrage ----------------------------------
    int _fieldNext, _fieldName, _propDim, _propSub;
    int _itemSize = 0x18;

    nint _objects;      // FChunkedFixedUObjectArray
    nint _nameBlocks;   // FNamePool.Entries.Blocks

    readonly ConcurrentDictionary<int, string> _names = new();
    readonly ConcurrentDictionary<nint, UeStruct> _structs = new();
    readonly ConcurrentDictionary<nint, UeFunction> _functions = new();
    readonly ConcurrentDictionary<string, nint> _classByName = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, nint> _structByName = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, nint> _enumByName = new(StringComparer.Ordinal);

    public GameProcess Mem { get; }

    /// <summary>Décalage (octets) de ProcessEvent dans la table virtuelle.</summary>
    public int ProcessEventOffset { get; private set; }

    public UeRuntime(GameProcess mem) => Mem = mem;

    // =========================================================================
    //  Initialisation
    // =========================================================================

    public void Initialize()
    {
        var (dataVa, dataSize) = FindSection(".data");
        var data = Mem.ReadBytes(dataVa, dataSize) ?? throw new InvalidOperationException("Section .data illisible.");
        _nameBlocks = FindNamePool(data, dataVa);
        if (_nameBlocks == 0) throw new InvalidOperationException("Table des noms introuvable (jeu en cours de démarrage ?).");
        _objects = FindObjectArray(data, dataVa);
        if (_objects == 0) throw new InvalidOperationException("Table des objets introuvable (jeu en cours de démarrage ?).");
        IndexTypes();
        DetectFieldLayout();
        ProcessEventOffset = FindProcessEvent();
        if (ProcessEventOffset == 0) throw new InvalidOperationException("ProcessEvent introuvable.");
    }

    (nint, int) FindSection(string name)
    {
        nint b = Mem.ModuleBase;
        int e = Mem.Read<int>(b + 0x3C);
        int n = Mem.Read<ushort>(b + e + 6);
        nint o = b + e + 24 + Mem.Read<ushort>(b + e + 20);
        for (int i = 0; i < n; i++, o += 40)
        {
            var s = Mem.ReadBytes(o, 8);
            if (s is null) break;
            if (Encoding.ASCII.GetString(s).TrimEnd('\0') == name)
                return (b + Mem.Read<int>(o + 12), Mem.Read<int>(o + 8));
        }
        throw new InvalidOperationException($"Section {name} absente.");
    }

    nint FindNamePool(byte[] data, nint va)
    {
        var q = MemoryMarshal.Cast<byte, nint>(data.AsSpan());
        Span<byte> head = stackalloc byte[24];
        for (int i = 2; i < q.Length; i++)
        {
            nint p = q[i];
            if (p < 0x10000 || p > 0x7FFF_FFFF_0000 || (p & 0xF) != 0) continue;
            // { verrou, (bloc courant, curseur) } juste avant Blocks[0]
            uint block = (uint)(q[i - 1] & 0xFFFF_FFFF);
            uint cursor = (uint)((ulong)q[i - 1] >> 32);
            if (block > 0x2000 || cursor > 0x40000) continue;
            if (!Mem.ReadBytes(p, head)) continue;
            if (head[2] == 'N' && head[3] == 'o' && head[4] == 'n' && head[5] == 'e' &&
                head[8] == 'B' && head[9] == 'y' && head[10] == 't' && head[11] == 'e')
                return va + i * 8;
        }
        return 0;
    }

    nint FindObjectArray(byte[] data, nint va)
    {
        var q = MemoryMarshal.Cast<byte, int>(data.AsSpan());
        for (int i = 0; i + 8 < q.Length; i += 2)
        {
            int max = q[i + 4], num = q[i + 5], maxChunks = q[i + 6], numChunks = q[i + 7];
            if (max < 0x10000 || max > 0x2000000 || num < 5000 || num > max) continue;
            if (numChunks < 1 || numChunks > maxChunks || maxChunks > 0x400) continue;
            if ((num + 0xFFFF) / 0x10000 != numChunks || (max + 0xFFFF) / 0x10000 != maxChunks) continue;
            nint chunks = MemoryMarshal.Cast<int, nint>(q.Slice(i, 2))[0];
            if (!GameProcess.IsPointer(chunks)) continue;
            nint first = Mem.ReadPtr(chunks);
            if (first == 0) continue;
            foreach (int size in (ReadOnlySpan<int>)[0x18, 0x20, 0x10])
            {
                int good = 0;
                for (int k = 0; k < 16; k++)
                {
                    nint obj = Mem.ReadPtr(first + k * size);
                    if (obj != 0 && Mem.Read<int>(obj + 0xC) == k) good++;
                }
                if (good < 14) continue;
                _itemSize = size;
                return va + i * 4;
            }
        }
        return 0;
    }

    /// <summary>Trouve la disposition de FField/FProperty à partir de types connus (Vector, Transform).</summary>
    void DetectFieldLayout()
    {
        nint vec = _structByName.GetValueOrDefault("Vector");
        nint x = Mem.ReadPtr(vec + UStruct_ChildProperties);
        foreach (var (next, name) in ((int, int)[])[(0x18, 0x20), (0x20, 0x28)])
        {
            nint y = Mem.ReadPtr(x + next);
            nint z = Mem.ReadPtr(y + next);
            if (NameAt(x + name) != "X" || NameAt(y + name) != "Y" || NameAt(z + name) != "Z") continue;
            _fieldNext = next;
            _fieldName = name;
            // FFlags suit le nom, puis ArrayDim (=1) et ElementSize (=8 pour un double)
            for (int o = name + 8; o < name + 0x20; o += 4)
                if (Mem.Read<int>(x + o) == 1 && Mem.Read<int>(x + o + 4) == 8 &&
                    Mem.Read<int>(y + o) == 1 && Mem.Read<int>(y + o + 4) == 8 && Mem.Read<int>(y + o + 0x14) == 8)
                { _propDim = o; break; }
            break;
        }
        if (_propDim == 0) throw new InvalidOperationException("Disposition de FProperty inconnue (moteur mis à jour ?).");

        nint rot = Mem.ReadPtr(_structByName.GetValueOrDefault("Transform") + UStruct_ChildProperties);
        for (int o = _propDim + 0x18; o < _propDim + 0x70; o += 8)
        {
            nint t = Mem.ReadPtr(rot + o);
            if (t != 0 && NameAt(t + 0x18) == "Quat") { _propSub = o; break; }
        }
        if (_propSub == 0) throw new InvalidOperationException("Disposition de FStructProperty inconnue.");
    }

    /// <summary>ProcessEvent se reconnaît aux tests FUNC_Native et FUNC_HasOutParms sur UFunction::FunctionFlags.</summary>
    int FindProcessEvent()
    {
        nint obj = ObjectAt(0);
        nint vt = Mem.ReadPtr(obj);
        for (int i = 0x30; i < 0x80; i++)
        {
            nint fn = Mem.Read<nint>(vt + i * 8);
            if (fn < Mem.ModuleBase || fn > Mem.ModuleBase + Mem.ModuleSize) break;
            for (int hop = 0; hop < 3 && Mem.Read<byte>(fn) == 0xE9; hop++) fn += 5 + Mem.Read<int>(fn + 1);
            var code = Mem.ReadBytes(fn, 0xF00);
            if (code is null) continue;
            if (HasTest(code, 0x400, 0x400) && HasTest(code, 0xF00, 0x400000)) return i * 8;
        }
        return 0;

        static bool HasTest(byte[] c, int limit, int imm)
        {
            for (int k = 0; k + 10 < limit; k++)
                if (c[k] == 0xF7 && BitConverter.ToInt32(c, k + 2) == UFunction_Flags && BitConverter.ToInt32(c, k + 6) == imm)
                    return true;
            return false;
        }
    }

    // =========================================================================
    //  Noms et objets
    // =========================================================================

    public string Name(int index, int number = 0)
    {
        if (!_names.TryGetValue(index, out var s))
        {
            nint block = Mem.Read<nint>(_nameBlocks + (index >> 16) * 8);
            if (block < 0x10000) return "";
            nint e = block + (index & 0xFFFF) * 2;
            ushort h = Mem.Read<ushort>(e);
            int len = h >> 6;
            if (len == 0) return "";
            bool wide = (h & 1) != 0;
            var b = Mem.ReadBytes(e + 2, wide ? len * 2 : len);
            if (b is null) return "";
            s = wide ? Encoding.Unicode.GetString(b) : Encoding.Latin1.GetString(b);
            _names[index] = s;
        }
        return number == 0 ? s : $"{s}_{number - 1}";
    }

    readonly ConcurrentDictionary<string, int> _nameIndex = new(StringComparer.Ordinal);

    /// <summary>Retrouve l'index d'un FName existant (balayage de la table, mis en cache). 0 si inconnu.</summary>
    public int FindNameIndex(string text)
    {
        if (text.Length == 0 || text == "None") return 0;
        if (_nameIndex.TryGetValue(text, out int hit)) return hit;
        byte[] want = Encoding.Latin1.GetBytes(text);
        int current = Mem.Read<int>(_nameBlocks - 8);
        int found = 0;
        Parallel.For(0, current + 1, (b, state) =>
        {
            nint block = Mem.Read<nint>(_nameBlocks + b * 8);
            if (block < 0x10000) return;
            var data = new byte[0x20000];
            int size = b == current ? Math.Min(data.Length, Mem.Read<int>(_nameBlocks - 4)) : data.Length;
            if (size <= 0 || !Mem.ReadBytes(block, data.AsSpan(0, size))) return;
            for (int o = 0; o + 2 < size;)
            {
                ushort h = BitConverter.ToUInt16(data, o);
                int len = h >> 6;
                if (len == 0) break;
                bool wide = (h & 1) != 0;
                if (!wide && len == want.Length && o + 2 + len <= size && data.AsSpan(o + 2, len).SequenceEqual(want))
                {
                    Interlocked.CompareExchange(ref found, (b << 16) | (o / 2), 0);
                    state.Stop();
                    return;
                }
                o += 2 + (wide ? len * 2 : len);
                o = (o + 1) & ~1;
            }
        });
        if (found != 0) _nameIndex[text] = found;
        return found;
    }

    public string NameAt(nint addr)
    {
        long v = Mem.Read<long>(addr);
        return Name((int)(v & 0xFFFF_FFFF), (int)(v >> 32));
    }

    /// <summary>Texte affiché d'une FText simple. Pour les autres formes, passer par GameContext.Text.</summary>
    public string ReadText(nint addr)
    {
        nint d = Mem.ReadPtr(addr);
        for (int o = 0x28; d != 0 && o <= 0x48; o += 8)
        {
            string s = Mem.ReadFString(d + o);
            // une adresse lue comme du texte donne trois caractères sans rapport entre eux
            if (s.Length > 0 && !(s.Length == 3 && s.Any(c => c > 0x24F))) return s;
        }
        return "";
    }

    public UObjectHeader Header(nint obj) => Mem.Read<UObjectHeader>(obj);

    public string ObjectName(nint obj)
    {
        if (obj == 0) return "";
        var h = Header(obj);
        return Name(h.NameIndex, h.NameNumber);
    }

    public string ObjectPath(nint obj)
    {
        var parts = new List<string>();
        for (int i = 0; obj != 0 && i < 8; i++)
        {
            var h = Header(obj);
            parts.Insert(0, Name(h.NameIndex, h.NameNumber));
            obj = h.Outer;
        }
        return string.Join(".", parts);
    }

    public int ObjectCount => Mem.Read<int>(_objects + 0x14);

    public nint ItemAddress(int index)
    {
        nint chunks = Mem.Read<nint>(_objects);
        nint chunk = Mem.Read<nint>(chunks + (index >> 16) * 8);
        return chunk == 0 ? 0 : chunk + (index & 0xFFFF) * _itemSize;
    }

    public nint ObjectAt(int index)
    {
        nint it = ItemAddress(index);
        return it == 0 ? 0 : Mem.ReadPtr(it);
    }

    /// <summary>L'objet est-il toujours enregistré dans la table du moteur ?</summary>
    public bool IsLive(nint obj)
    {
        if (!GameProcess.IsPointer(obj) || !Mem.TryRead<UObjectHeader>(obj, out var h)) return false;
        if (h.Index < 0 || h.Index >= ObjectCount) return false;
        return ObjectAt(h.Index) == obj;
    }

    /// <summary>Parcourt tous les objets en parallèle.</summary>
    public void ForEachObject(Action<nint, UObjectHeader> visit, int from = 0)
    {
        int count = ObjectCount;
        nint chunks = Mem.Read<nint>(_objects);
        const int Slice = 4096;
        Parallel.For(from / Slice, (count + Slice - 1) / Slice, s =>
        {
            int a = Math.Max(s * Slice, from), b = Math.Min((s + 1) * Slice, count);
            nint chunk = Mem.Read<nint>(chunks + (a >> 16) * 8);
            if (chunk == 0 || b <= a) return;
            var items = Mem.ReadBytes(chunk + (a & 0xFFFF) * _itemSize, (b - a) * _itemSize);
            if (items is null) return;
            for (int i = 0; i < b - a; i++)
            {
                nint obj = (nint)BitConverter.ToInt64(items, i * _itemSize);
                if (obj != 0 && Mem.TryRead<UObjectHeader>(obj, out var h) && h.Index == a + i) visit(obj, h);
            }
        });
    }

    void IndexTypes()
    {
        var gate = new object();
        ForEachObject((obj, h) =>
        {
            var target = NameAt(h.Class + 0x18) switch
            {
                "Class" or "BlueprintGeneratedClass" or "WidgetBlueprintGeneratedClass" => _classByName,
                "ScriptStruct" => _structByName,
                "Enum" => _enumByName,
                _ => null,
            };
            if (target is null) return;
            string n = Name(h.NameIndex, h.NameNumber);
            lock (gate) target.TryAdd(n, obj);
        });
    }

    /// <summary>
    /// Après un changement de niveau : oublie les classes Blueprint déchargées et indexe les nouvelles.
    /// </summary>
    public void ReindexTypes()
    {
        ForgetUnloadedTypes();
        foreach (var index in new[] { _classByName, _structByName, _enumByName })
            foreach (var (name, addr) in index.ToArray())
                if (!IsLive(addr) || ObjectName(addr) != name) index.TryRemove(name, out _);
        IndexTypes();
    }

    /// <summary>Oublie les types dont l'objet n'existe plus (ou a été remplacé à la même adresse).</summary>
    public void ForgetUnloadedTypes()
    {
        foreach (var (addr, s) in _structs.ToArray())
        {
            bool same = Mem.TryRead<UObjectHeader>(addr, out var h) && h.Index == s.Index && IsLive(addr) && Name(h.NameIndex, h.NameNumber) == s.Name;
            if (!same) _structs.TryRemove(addr, out _);
        }
        foreach (var (addr, f) in _functions.ToArray())
            if (!IsLive(addr) || ObjectName(addr) != f.Name) _functions.TryRemove(addr, out _);
    }

    /// <summary>Tous les objets dont la classe hérite de <paramref name="className"/> (hors modèles « Default__ »).</summary>
    public List<nint> FindObjects(string className, bool includeDefaults = false)
    {
        var res = new ConcurrentBag<nint>();
        var match = new ConcurrentDictionary<nint, bool>();
        ForEachObject((obj, h) =>
        {
            if (h.Class == 0) return;
            if (!match.GetOrAdd(h.Class, c => StructAt(c)?.IsA(className) ?? false)) return;
            if (!includeDefaults && (h.Flags & 0x10) != 0) return; // RF_ClassDefaultObject
            res.Add(obj);
        });
        return [.. res];
    }

    // =========================================================================
    //  Réflexion
    // =========================================================================

    public UeStruct? FindClass(string name) =>
        _classByName.TryGetValue(name, out nint a) ? StructAt(a) : null;

    int _classDefaultObject;

    /// <summary>Objet par défaut d'une classe (« Default__X ») : cible des fonctions statiques.</summary>
    public nint DefaultObject(string className)
    {
        var c = FindClass(className);
        return c is null ? 0 : DefaultObject(c.Address);
    }

    public nint DefaultObject(nint uclass)
    {
        if (_classDefaultObject == 0)
        {
            nint o = _classByName.GetValueOrDefault("Object");
            for (int off = 0xB0; off < 0x200 && _classDefaultObject == 0; off += 8)
            {
                nint d = Mem.ReadPtr(o + off);
                if (d != 0 && Mem.ReadPtr(d + 0x10) == o && ObjectName(d) == "Default__Object") _classDefaultObject = off;
            }
            if (_classDefaultObject == 0) return 0;
        }
        return Mem.ReadPtr(uclass + _classDefaultObject);
    }

    public UeStruct? FindStruct(string name) =>
        _structByName.TryGetValue(name, out nint a) ? StructAt(a) : null;

    public nint FindEnum(string name) => _enumByName.GetValueOrDefault(name);

    public IEnumerable<string> ClassNames => _classByName.Keys;

    public UeStruct? ClassOf(nint obj)
    {
        nint c = Mem.ReadPtr(obj + 0x10);
        return c == 0 ? null : StructAt(c);
    }

    public UeStruct? StructAt(nint addr)
    {
        if (addr == 0) return null;
        if (_structs.TryGetValue(addr, out var s)) return s;
        if (!Mem.TryRead<UObjectHeader>(addr, out var h)) return null;
        string name = Name(h.NameIndex, h.NameNumber);
        if (name.Length == 0) return null;
        nint super = Mem.ReadPtr(addr + UStruct_Super);
        var funcs = new Dictionary<string, nint>(StringComparer.Ordinal);
        nint f = Mem.ReadPtr(addr + UStruct_Children);
        for (int i = 0; f != 0 && i < 5000; i++, f = Mem.ReadPtr(f + UField_Next))
            funcs.TryAdd(NameAt(f + 0x18), f);
        s = new UeStruct
        {
            Name = name,
            Address = addr,
            Index = h.Index,
            Super = super == addr ? null : StructAt(super),
            Size = Mem.Read<int>(addr + UStruct_Size),
            Props = _propDim == 0 ? [] : ReadProps(addr).DistinctBy(p => p.Name).ToDictionary(p => p.Name, StringComparer.Ordinal),
            FuncAddresses = funcs,
        };
        if (_propDim != 0) _structs[addr] = s;
        return s;
    }

    List<UeProperty> ReadProps(nint owner)
    {
        var list = new List<UeProperty>();
        nint p = Mem.ReadPtr(owner + UStruct_ChildProperties);
        for (int i = 0; p != 0 && i < 5000; i++, p = Mem.ReadPtr(p + _fieldNext))
        {
            list.Add(ReadProp(p));
        }
        return list;
    }

    UeProperty ReadProp(nint p)
    {
        string type = NameAt(Mem.ReadPtr(p + FField_Class));
        nint target = 0;
        int byteOff = 0;
        byte mask = 0;
        switch (type)
        {
            case "BoolProperty":
                byteOff = Mem.Read<byte>(p + _propSub + 1);
                mask = Mem.Read<byte>(p + _propSub + 3);
                break;
            case "ArrayProperty":
                // {ArrayFlags, Inner} : Inner est le premier pointeur valide
                target = Mem.ReadPtr(p + _propSub + 8);
                if (target == 0) target = Mem.ReadPtr(p + _propSub);
                break;
            case "EnumProperty":
                target = Mem.ReadPtr(p + _propSub + 8);
                break;
            default:
                target = Mem.ReadPtr(p + _propSub);
                break;
        }
        return new UeProperty
        {
            Name = NameAt(p + _fieldName),
            Type = type,
            Address = p,
            ArrayDim = Mem.Read<int>(p + _propDim),
            ElementSize = Mem.Read<int>(p + _propDim + 4),
            Flags = Mem.Read<ulong>(p + _propDim + 8),
            Offset = Mem.Read<int>(p + _propDim + 0x14),
            ByteOffset = byteOff,
            FieldMask = mask,
            Target = target,
        };
    }

    public UeFunction? FunctionAt(nint addr)
    {
        if (addr == 0) return null;
        if (_functions.TryGetValue(addr, out var f)) return f;
        f = new UeFunction
        {
            Name = NameAt(addr + 0x18),
            Address = addr,
            Flags = Mem.Read<uint>(addr + UFunction_Flags),
            ParmsSize = Mem.Read<ushort>(addr + UFunction_ParmsSize),
            Params = ReadProps(addr).Where(p => p.IsParam).ToList(),
        };
        _functions[addr] = f;
        return f;
    }

    public UeFunction? FindFunction(UeStruct cls, string name) => FunctionAt(cls.FindFuncAddress(name));

    /// <summary>Code du jeu exécuté par une fonction native.</summary>
    public nint NativeCode(nint function) => Mem.ReadPtr(function + UFunction_Func);

    /// <summary>Nom lisible du type d'une propriété, pour le diagnostic.</summary>
    public string DescribeType(UeProperty p) => p.Type switch
    {
        "ObjectProperty" or "ClassProperty" or "StructProperty" or "SoftObjectProperty" or "SoftClassProperty"
            or "WeakObjectProperty" or "ByteProperty" or "EnumProperty" or "InterfaceProperty"
            => $"{p.Type.Replace("Property", "")}<{ObjectName(p.Target)}>",
        "ArrayProperty" when p.Target != 0 => $"Array<{NameAt(Mem.ReadPtr(p.Target + FField_Class)).Replace("Property", "")}:{ObjectName(Mem.ReadPtr(p.Target + _propSub))}>",
        _ => p.Type.Replace("Property", ""),
    };

    /// <summary>Taille d'un élément pour une propriété tableau.</summary>
    public int ArrayElementSize(UeProperty p) => p.Target == 0 ? 0 : Mem.Read<int>(p.Target + _propDim + 4);

    /// <summary>Struct contenue dans un tableau (TArray&lt;FStruct&gt;).</summary>
    public UeStruct? ArrayElementStruct(UeProperty p) => p.Target == 0 ? null : StructAt(Mem.ReadPtr(p.Target + _propSub));

    /// <summary>Lit les couples nom/valeur d'un UEnum.</summary>
    public List<(string Name, long Value)> EnumValues(nint uenum)
    {
        var list = new List<(string, long)>();
        if (uenum == 0) return list;
        // CppType (FString) @0x30, Names (TArray<TPair<FName,int64>>) @0x40
        var arr = Mem.Read<TArrayHeader>(uenum + 0x40);
        if (arr.Num is <= 0 or > 4096) return list;
        for (int i = 0; i < arr.Num; i++)
        {
            string n = NameAt(arr.Data + i * 16);
            int c = n.LastIndexOf(':');
            list.Add((c >= 0 ? n[(c + 1)..] : n, Mem.Read<long>(arr.Data + i * 16 + 8)));
        }
        return list;
    }

    /// <summary>Adresses des éléments occupés d'un TMap / TSet (paires de <paramref name="stride"/> octets).</summary>
    public List<nint> SetElements(nint addr, int stride)
    {
        var res = new List<nint>();
        var arr = Mem.Read<TArrayHeader>(addr);
        if (arr.Num is <= 0 or > 200_000 || !GameProcess.IsPointer(arr.Data)) return res;
        nint bits = Mem.Read<nint>(addr + 0x20);
        if (bits == 0) bits = addr + 0x10;
        var flags = Mem.ReadArray<uint>(bits, (arr.Num + 31) / 32);
        for (int i = 0; i < arr.Num && i / 32 < flags.Length; i++)
            if ((flags[i / 32] >> (i & 31) & 1) != 0) res.Add(arr.Data + i * stride);
        return res;
    }

    /// <summary>Clé, valeur et pas d'une FMapProperty (pour lire un TMap réfléchi).</summary>
    public (UeProperty Key, UeProperty Value, int Stride)? MapLayout(UeProperty p)
    {
        if (p.Type != "MapProperty") return null;
        nint k = Mem.ReadPtr(p.Address + _propSub), v = Mem.ReadPtr(p.Address + _propSub + 8);
        if (k == 0 || v == 0) return null;
        // FScriptMapLayout { ValueOffset, { HashNextIdOffset, HashIndexOffset, Size, ... } }
        int valueOffset = Mem.Read<int>(p.Address + _propSub + 0x10);
        int size = Mem.Read<int>(p.Address + _propSub + 0x1C);
        var key = ReadProp(k);
        var val = ReadProp(v);
        return (key, val with { Offset = valueOffset }, size);
    }

    /// <summary>Propriété décrivant les éléments d'un tableau.</summary>
    public UeProperty? ArrayInner(UeProperty p) => p.Target == 0 ? null : ReadProp(p.Target);

    /// <summary>Lignes d'une UDataTable : nom de ligne, adresse de la struct et nom tel que le jeu le range.</summary>
    public List<(string Name, nint Row, long Id)> TableRows(nint table)
    {
        var res = new List<(string, nint, long)>();
        foreach (nint e in SetElements(table + 0x30, 24))
            res.Add((NameAt(e), Mem.ReadPtr(e + 8), Mem.Read<long>(e)));
        return res;
    }
}
