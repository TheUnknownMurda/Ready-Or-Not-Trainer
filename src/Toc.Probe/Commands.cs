using System.Globalization;
using System.Text;
using Toc.Core.Memory;
using Toc.Core.Unreal;

namespace Toc.Probe;

static class Commands
{
    public static int Run(UeRuntime ue, string[] a)
    {
        switch (a[0])
        {
            case "run": // run "cmd args" "cmd args" ... : plusieurs commandes en un seul lancement
                foreach (string line in a.Skip(1))
                {
                    Console.WriteLine($"> {line}");
                    try { Run(ue, line.Split(' ', StringSplitOptions.RemoveEmptyEntries)); }
                    catch (Exception e) { Console.WriteLine($"!! {e.Message}"); }
                }
                break;
            case "wait": Thread.Sleep(int.Parse(a[1])); break;
            case "class": Dump(ue, ue.FindClass(a[1]) ?? ue.FindStruct(a[1]), a.Length > 2 ? a[2] : null); break;
            case "objs": Objs(ue, a[1], a.Length > 2 ? int.Parse(a[2]) : 40); break;
            case "obj": Obj(ue, Resolve(ue, a[1]), a.Length > 2 ? a[2] : null); break;
            case "full": MaxItems = 5000; Obj(ue, Resolve(ue, a[1]), a.Length > 2 ? a[2] : null); break;
            case "enum": foreach (var (n, v) in ue.EnumValues(ue.FindEnum(a[1]))) Console.WriteLine($"{v,4} {n}"); break;
            case "call": Call(ue, a); break;
            case "script": // script Classe Fonction [filtre] : objets cités par une fonction Blueprint, dans l'ordre
            {
                nint fn = (ue.FindClass(a[1]) ?? throw new("classe ?")).FindFuncAddress(a[2]), at = ue.Mem.ReadPtr(fn + 0x60);
                int len = ue.Mem.Read<int>(fn + 0x68); byte[] code = ue.Mem.ReadBytes(at, len) ?? [];
                Console.WriteLine($"{a[1]}.{a[2]} : {len} octets");
                for (int i = 0; i + 8 <= len; i++)
                {
                    nint o = (nint)BitConverter.ToInt64(code, i);
                    if (o < 0x10000 || (o & 7) != 0 || (long)o >> 47 != 0 || !ue.IsLive(o)) continue;
                    string text = $"{i:x5} {ue.ObjectName(ue.Header(o).Class)} {ue.ObjectName(ue.Header(o).Outer)}.{ue.ObjectName(o)}";
                    if (a.Length < 4 || System.Text.RegularExpressions.Regex.IsMatch(text, a[3])) Console.WriteLine(text);
                    i += 7;
                }
                break;
            }
            case "vt": // vt objet[@décalage] décalage… : fonctions virtuelles, en adresses de l'exe sur le disque ; sans décalage, liste les tables de l'objet
            {
                string[] from = a[1].Split('@');
                nint o = Resolve(ue, from[0]) + (from.Length > 1 ? nint.Parse(from[1], NumberStyles.HexNumber) : 0);
                long File(nint x) => x - ue.Mem.ModuleBase + 0x140000000;
                if (a.Length == 2)
                    for (int i = 0; i < 0x800; i += 8)
                        if (File(ue.Mem.ReadPtr(o + i)) is > 0x146000000 and < 0x149000000 and var t && File(ue.Mem.ReadPtr(ue.Mem.ReadPtr(o + i))) is > 0x140001000 and < 0x147000000) Console.WriteLine($"table en +{i:x} : {t:x}");
                foreach (string at in a.Skip(2)) Console.WriteLine($"{at} -> {File(ue.Mem.ReadPtr(ue.Mem.ReadPtr(o) + nint.Parse(at, NumberStyles.HexNumber))):x}");
                break;
            }
            case "native": // native Classe Fonction… : code natif de ces fonctions, en adresses de l'exe sur le disque
                foreach (string n in a.Skip(2)) Console.WriteLine($"{n} -> {ue.NativeCode((ue.FindClass(a[1]) ?? throw new("classe ?")).FindFuncAddress(n)) - ue.Mem.ModuleBase + 0x140000000:x}");
                break;
            case "set": Set(ue, Resolve(ue, a[1]), a[2], a[3]); break;
            case "dumpall": DumpAll(ue, a[1]); break;
            case "guard": Guard(ue); break;
            case "tables": Tables(ue); break;
            case "table": Table(ue, a[1], a.Length > 2 ? a[2] : null, a.Length > 3 ? a[3] : null); break;
            case "shot": Shot.Save(ue.Mem.Pid, a[1], a.Length > 2 ? int.Parse(a[2]) : 1280); break;
            default: Console.WriteLine("class|objs|obj|enum|call|set|dumpall"); return 1;
        }
        return 0;
    }

    /// <summary>« Classe » (première instance), « Classe#n », « 0xADRESSE », suivi de .Prop.Prop[n]</summary>
    public static nint Resolve(UeRuntime ue, string path)
    {
        var parts = path.Split('.');
        nint o;
        if (parts[0].StartsWith("0x")) o = nint.Parse(parts[0][2..], NumberStyles.HexNumber);
        else if (parts[0].StartsWith("cdo:")) o = ue.DefaultObject(parts[0][4..]);
        else
        {
            var s = parts[0].Split('#');
            var l = ue.FindObjects(s[0]);
            l.Sort((x, y) => ue.Header(x).Index.CompareTo(ue.Header(y).Index));
            int i = s.Length > 1 ? int.Parse(s[1]) : 0;
            o = i < l.Count ? l[i] : 0;
        }
        foreach (var raw in parts.Skip(1))
        {
            if (o == 0) return 0;
            var m = raw.Split('[');
            var p = ue.ClassOf(o)?.FindProp(m[0]);
            if (p is null) { Console.WriteLine($"? {raw}"); return 0; }
            nint at = o + p.Offset;
            if (p.Type == "ArrayProperty") at = ue.Mem.Read<nint>(at) + (m.Length > 1 ? int.Parse(m[1].TrimEnd(']')) * 8 : 0);
            o = ue.Mem.ReadPtr(at);
        }
        return o;
    }

    static void Dump(UeRuntime ue, UeStruct? s, string? filter)
    {
        for (; s is not null; s = s.Super)
        {
            Console.WriteLine($"-- {s.Name} (0x{s.Size:X})");
            foreach (var p in s.Props.Values.OrderBy(p => p.Offset))
                if (filter is null || p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine($"  {p.Offset + p.ByteOffset:X4} {ue.DescribeType(p),-40} {p.Name}{(p.ArrayDim > 1 ? $"[{p.ArrayDim}]" : "")}{(p.FieldMask is not (0 or 0xFF) ? $" &{p.FieldMask}" : "")}");
            foreach (var (n, f) in s.FuncAddresses)
                if (filter is null || n.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine($"  fn {Sig(ue, ue.FunctionAt(f)!)}");
            if (filter is null) break;
        }
    }

    static string Sig(UeRuntime ue, UeFunction f) =>
        $"{f.Name}({string.Join(", ", f.Params.Select(p => $"{(p.IsReturn ? "ret " : p.IsOut ? "out " : "")}{ue.DescribeType(p)} {p.Name}"))}) [{f.Flags:X}] size={f.ParmsSize}";

    static void Objs(UeRuntime ue, string cls, int max)
    {
        var l = ue.FindObjects(cls);
        Console.WriteLine($"{l.Count} objet(s)");
        foreach (nint o in l.OrderBy(o => ue.Header(o).Index).Take(max))
            Console.WriteLine($"0x{o:X} {ue.ClassOf(o)?.Name} {ue.ObjectPath(o)}");
    }

    public static int MaxItems = 3;

    public static string Format(UeRuntime ue, nint at, UeProperty p, int depth = 0)
    {
        var m = ue.Mem;
        switch (p.Type)
        {
            case "BoolProperty": return (m.Read<byte>(at + p.ByteOffset) & p.FieldMask) != 0 ? "true" : "false";
            case "FloatProperty": return m.Read<float>(at).ToString("0.####");
            case "DoubleProperty": return m.Read<double>(at).ToString("0.####");
            case "IntProperty": return m.Read<int>(at).ToString();
            case "UInt32Property": return m.Read<uint>(at).ToString();
            case "Int64Property": return m.Read<long>(at).ToString();
            case "ByteProperty": return m.Read<byte>(at).ToString();
            case "EnumProperty":
                {
                    byte v = m.Read<byte>(at);
                    var n = ue.EnumValues(p.Target).FirstOrDefault(e => e.Value == v).Name;
                    return $"{v} {n}";
                }
            case "NameProperty": return ue.NameAt(at);
            case "StrProperty": return '"' + m.ReadFString(at) + '"';
            case "TextProperty":
                {
                    nint d = m.ReadPtr(at);
                    for (int o = 0x28; d != 0 && o <= 0x48; o += 8)
                    {
                        string s = m.ReadFString(d + o);
                        if (s.Length > 0) return "T\"" + s + '"';
                    }
                    return "T\"\"";
                }
            case "ObjectProperty" or "ClassProperty":
                {
                    nint o = m.ReadPtr(at);
                    return o == 0 ? "null" : $"0x{o:X} {ue.ClassOf(o)?.Name} '{ue.ObjectName(o)}'";
                }
            case "ArrayProperty":
                {
                    int n = m.Read<int>(at + 8);
                    var inner = ue.ArrayInner(p);
                    if (n == 0 || inner is null || depth > 3) return $"[{n}] {ue.DescribeType(p)}";
                    nint d = m.ReadPtr(at);
                    return $"[{n}] " + string.Join("; ", Enumerable.Range(0, Math.Min(n, MaxItems)).Select(i => Format(ue, d + i * inner.ElementSize, inner, depth + 1)));
                }
            case "MapProperty":
                {
                    if (ue.MapLayout(p) is not var (k, v, stride)) return "Map ?";
                    var e = ue.SetElements(at, stride);
                    return $"{{{e.Count}}} " + string.Join("; ", e.Take(MaxItems).Select(x => $"{Format(ue, x, k, depth + 1)} => {Format(ue, x + v.Offset, v, depth + 1)}"));
                }
            case "SoftObjectProperty" or "SoftClassProperty":
                return $"~{ue.NameAt(at + 0x10)}.{ue.NameAt(at + 0x18)}";
            case "StructProperty":
                {
                    var s = ue.StructAt(p.Target);
                    if (s is null || depth > 4 || (s.Size > 0x80 && MaxItems <= 3)) return $"{{{s?.Name}}}";
                    var fields = new List<UeProperty>();
                    for (var x = s; x is not null; x = x.Super) fields.AddRange(x.Props.Values);
                    return $"{{{string.Join(", ", fields.OrderBy(f => f.Offset).Select(f => $"{f.Name}={Format(ue, at + f.Offset, f, depth + 1)}"))}}}";
                }
            default: return p.Type;
        }
    }

    static void Obj(UeRuntime ue, nint o, string? filter)
    {
        if (o == 0) { Console.WriteLine("objet nul"); return; }
        Console.WriteLine($"0x{o:X} {ue.ObjectPath(o)}");
        for (var s = ue.ClassOf(o); s is not null; s = s.Super)
        {
            Console.WriteLine($"-- {s.Name}");
            foreach (var p in s.Props.Values.OrderBy(p => p.Offset))
                if (filter is null || filter.Split('|').Any(f => p.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
                    Console.WriteLine($"  {p.Offset + p.ByteOffset:X4} {p.Name,-38} = {Format(ue, o + p.Offset, p)}");
        }
    }

    static void Set(UeRuntime ue, nint o, string prop, string val)
    {
        var p = ue.ClassOf(o)?.FindProp(prop);
        if (p is null) { Console.WriteLine("propriété inconnue"); return; }
        nint at = o + p.Offset;
        Console.WriteLine($"avant : {Format(ue, at, p)}");
        switch (p.Type)
        {
            case "BoolProperty":
                byte b = ue.Mem.Read<byte>(at + p.ByteOffset);
                ue.Mem.Write(at + p.ByteOffset, (byte)(val is "1" or "true" ? b | p.FieldMask : b & ~p.FieldMask));
                break;
            case "FloatProperty": ue.Mem.Write(at, float.Parse(val)); break;
            case "DoubleProperty": ue.Mem.Write(at, double.Parse(val)); break;
            case "IntProperty": ue.Mem.Write(at, int.Parse(val)); break;
            case "ByteProperty" or "EnumProperty": ue.Mem.Write(at, byte.Parse(val)); break;
            case "ObjectProperty": ue.Mem.Write(at, Resolve(ue, val)); break;
            default: Console.WriteLine("type non géré"); return;
        }
        Console.WriteLine($"après : {Format(ue, at, p)}");
    }

    static void Call(UeRuntime ue, string[] a)
    {
        var gate = new GameGate(ue);
        if (!gate.Install()) { Console.WriteLine(gate.LastError); return; }
        nint o = Resolve(ue, a[1]);
        if (o == 0) { Console.WriteLine("objet nul"); return; }
        var f = ue.FindFunction(ue.ClassOf(o)!, a[2]);
        if (f is null) { Console.WriteLine("fonction inconnue"); return; }
        var c = new GameCall(o, f);
        foreach (var kv in a.Skip(3))
        {
            int i = kv.IndexOf('=');
            string k = kv[..i], v = kv[(i + 1)..];
            var p = f.Param(k) ?? throw new ArgumentException($"{k} ? {Sig(ue, f)}");
            switch (p.Type)
            {
                case "BoolProperty": c.Set(k, v is "1" or "true"); break;
                case "FloatProperty": c.Set(k, float.Parse(v)); break;
                case "DoubleProperty": c.Set(k, double.Parse(v)); break;
                case "IntProperty": c.Set(k, int.Parse(v)); break;
                case "ByteProperty" or "EnumProperty": c.Set(k, byte.Parse(v)); break;
                case "StrProperty": c.Set(k, v); break;
                case "ObjectProperty": c.Set(k, Resolve(ue, v)); break;
                case "ClassProperty": c.Set(k, ue.FindClass(v)?.Address ?? nint.Parse(v[2..], NumberStyles.HexNumber)); break;
                case "StructProperty" when v.Split(',').Length == 3:
                    var d = v.Split(',').Select(double.Parse).ToArray();
                    c.Set(k, new FVector(d[0], d[1], d[2]));
                    break;
                default: Console.WriteLine($"type non géré : {p.Type}"); return;
            }
        }
        gate.Execute([c]);
        Console.WriteLine($"{Sig(ue, f)}\n  -> {c.Status}");
        foreach (var p in f.Params.Where(p => p.IsReturn || p.IsOut))
        {
            // les valeurs de retour simples sont affichées directement
            string r = p.Type switch
            {
                "BoolProperty" => (c.Get<byte>(p.Name) & p.FieldMask) != 0 ? "true" : "false",
                "FloatProperty" => c.Get<float>(p.Name).ToString("0.###"),
                "DoubleProperty" => c.Get<double>(p.Name).ToString("0.###"),
                "IntProperty" => c.Get<int>(p.Name).ToString(),
                "ByteProperty" or "EnumProperty" => c.Get<byte>(p.Name).ToString(),
                "NameProperty" => ue.Name(c.Get<int>(p.Name)),
                "ObjectProperty" => $"0x{c.Get<nint>(p.Name):X} {ue.ObjectName(c.Get<nint>(p.Name))}",
                "StrProperty" => Encoding.Unicode.GetString(ue.Mem.ReadBytes(c.Get<nint>(p.Name), Math.Max(0, (c.Get<TArrayHeader>(p.Name).Num - 1) * 2)) ?? []),
                "ArrayProperty" => $"[{c.Get<TArrayHeader>(p.Name).Num}] @0x{c.Get<TArrayHeader>(p.Name).Data:X}",
                _ => ue.DescribeType(p),
            };
            Console.WriteLine($"  {p.Name} = {r}");
        }
    }

    static void Tables(UeRuntime ue)
    {
        foreach (nint t in ue.FindObjects("DataTable").OrderBy(ue.ObjectName))
            Console.WriteLine($"0x{t:X} {ue.ObjectName(t),-50} {ue.ObjectName(ue.Mem.ReadPtr(t + 0x28)),-40} {ue.TableRows(t).Count} lignes");
    }

    static void Table(UeRuntime ue, string name, string? row, string? field)
    {
        MaxItems = 60;
        foreach (nint t in ue.FindObjects("DataTable").Where(t => ue.ObjectName(t) == name))
        {
            var st = ue.StructAt(ue.Mem.ReadPtr(t + 0x28))!;
            var fields = new List<UeProperty>();
            for (var x = st; x is not null; x = x.Super) fields.AddRange(x.Props.Values);
            foreach (var (n, r, _) in ue.TableRows(t))
            {
                if (row is not (null or "*") && !n.Contains(row, StringComparison.OrdinalIgnoreCase)) continue;
                if (field is null && row is null) { Console.WriteLine(n); continue; }
                Console.WriteLine($"## {n}");
                foreach (var f in fields.OrderBy(f => f.Offset))
                    if (field is null || field.Split('|').Any(k => f.Name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                        Console.WriteLine($"   {f.Name} = {Format(ue, r + f.Offset, f)}");
            }
        }
    }

    /// <summary>Provoque une faute volontaire (UFunction invalide) pour vérifier le filet anti-crash du portail.</summary>
    static void Guard(UeRuntime ue)
    {
        var gate = new GameGate(ue);
        if (!gate.Install()) { Console.WriteLine(gate.LastError); return; }
        nint o = Resolve(ue, "ReadyOrNotGameState");
        var bad = new UeFunction { Name = "Faute", Address = 0x10, Flags = 0, ParmsSize = 8, Params = [] };
        var good = ue.FindFunction(ue.ClassOf(o)!, "GetServerWorldTimeSeconds")!;
        GameCall[] calls = [new(o, good), new(o, bad), new(o, good)];
        gate.Execute(calls);
        Console.WriteLine(string.Join(" / ", calls.Select(c => c.Status)));
    }

    static void DumpAll(UeRuntime ue, string file)
    {
        using var w = new StreamWriter(file);
        var types = new HashSet<nint>();
        var gate = new object();
        ue.ForEachObject((o, h) =>
        {
            string k = ue.NameAt(h.Class + 0x18);
            if (k is "Class" or "ScriptStruct" or "Enum" || k.EndsWith("GeneratedClass") || k.StartsWith("UserDefined"))
                lock (gate) types.Add(o);
        });
        foreach (nint t in types.OrderBy(t => ue.ObjectName(t), StringComparer.Ordinal))
        {
            string k = ue.NameAt(ue.Header(t).Class + 0x18);
            if (k.Contains("Enum"))
            {
                w.WriteLine($"enum {ue.ObjectName(t)} {{ {string.Join(", ", ue.EnumValues(t).Select(e => $"{e.Name}={e.Value}"))} }}\n");
                continue;
            }
            var s = ue.StructAt(t);
            if (s is null) continue;
            w.WriteLine($"{(k.Contains("Struct") ? "struct" : "class")} {s.Name} : {s.Super?.Name}  size=0x{s.Size:X}  {ue.ObjectPath(t)}");
            foreach (var p in s.Props.Values.OrderBy(p => p.Offset))
                w.WriteLine($"    {p.Offset + p.ByteOffset:X4} {ue.DescribeType(p),-46} {p.Name}{(p.ArrayDim > 1 ? $"[{p.ArrayDim}]" : "")}{(p.FieldMask is not (0 or 0xFF) ? $" &{p.FieldMask}" : "")}");
            foreach (var (_, f) in s.FuncAddresses) w.WriteLine($"    fn {Sig(ue, ue.FunctionAt(f)!)}");
            w.WriteLine();
        }
        Console.WriteLine($"{types.Count} types -> {file}");
    }
}
