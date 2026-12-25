using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Toc.Core.Memory;
using Toc.Core.Native;

namespace Toc.Core.Unreal;

public enum CallStatus { Pending = 0, Ok = 1, Stale = 2, Faulted = 3, Timeout = 4, Unavailable = 5 }

/// <summary>Un appel de UFunction : objet, fonction et paramètres nommés.</summary>
public sealed class GameCall
{
    internal readonly byte[] Buffer;
    internal readonly List<(int Offset, byte[] Data, int Count)> Blobs = [];

    public nint Object { get; }
    public UeFunction Function { get; }
    public CallStatus Status { get; internal set; }
    public bool Ok => Status == CallStatus.Ok;

    public GameCall(nint obj, UeFunction fn)
    {
        Object = obj;
        Function = fn;
        Buffer = new byte[Math.Max(fn.ParmsSize, 8)];
    }

    UeProperty P(string name) => Function.Param(name)
        ?? throw new ArgumentException(Lang.T($"{Function.Name} n'a pas de paramètre « {name} »."));

    public GameCall Set<T>(string name, T value) where T : unmanaged
    {
        var p = P(name);
        if (Marshal.SizeOf<T>() > p.TotalSize)
            throw new ArgumentException(Lang.T($"{Function.Name}.{name} : taille {p.TotalSize}, reçu {Marshal.SizeOf<T>()}."));
        MemoryMarshal.Write(Buffer.AsSpan(p.Offset), in value);
        return this;
    }

    public GameCall Set(string name, bool value)
    {
        var p = P(name);
        if (value) Buffer[p.Offset + p.ByteOffset] |= p.FieldMask;
        else Buffer[p.Offset + p.ByteOffset] &= (byte)~p.FieldMask;
        return this;
    }

    public GameCall Set(string name, string value)
    {
        Blobs.Add((P(name).Offset, Encoding.Unicode.GetBytes(value + "\0"), value.Length + 1));
        return this;
    }

    /// <summary>Octets bruts d'un paramètre struct (référence souple, transform…).</summary>
    public GameCall SetRaw(string name, ReadOnlySpan<byte> value)
    {
        var p = P(name);
        if (value.Length > p.TotalSize) throw new ArgumentException(Lang.T($"{Function.Name}.{name} : taille {p.TotalSize}, reçu {value.Length}."));
        value.CopyTo(Buffer.AsSpan(p.Offset));
        return this;
    }

    /// <summary>Adresse des paramètres dans le jeu juste après l'appel (réutilisée par les appels suivants).</summary>
    public nint ParamsAt { get; internal set; }

    public T Get<T>(string name) where T : unmanaged => MemoryMarshal.Read<T>(Buffer.AsSpan(P(name).Offset));

    /// <summary>Champ situé à un décalage donné à l'intérieur d'un paramètre struct (FHitResult…).</summary>
    public T GetAt<T>(string name, int offset) where T : unmanaged => MemoryMarshal.Read<T>(Buffer.AsSpan(P(name).Offset + offset));

    /// <summary>Octets d'un champ dans une struct passée ou retournée.</summary>
    public byte[] Bytes(string name, int offset, int count) => Buffer.AsSpan(P(name).Offset + offset, count).ToArray();

    public T Result<T>() where T : unmanaged
    {
        var r = Function.Return;
        return r is null ? default : MemoryMarshal.Read<T>(Buffer.AsSpan(r.Offset));
    }

    public bool ResultBool()
    {
        var r = Function.Return;
        return r is not null && (Buffer[r.Offset + r.ByteOffset] & r.FieldMask) != 0;
    }
}

/// <summary>
/// Exécute des UFunction sur le thread de jeu, via un message privé envoyé à la fenêtre du jeu.
/// Voir native/gate.asm pour le code installé.
/// </summary>
public sealed unsafe class GameGate(UeRuntime ue)
{
    const string PropName = "TOC.GameGate";
    const int DataPage = 0x1000;
    const int ArenaSize = 0x40000;
    const int HeaderSize = 0x20, EntrySize = 0x30;
    // EInternalObjectFlags : Garbage | Unreachable | PendingKill
    const uint DeadFlags = (1u << 21) | (1u << 28) | (1u << 29);

    readonly GameProcess _mem = ue.Mem;
    readonly Lock _lock = new();
    nint _code, _hwnd, _arena;
    ulong _cookie;
    uint _msg;
    int _cursor;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessageW(string name);

    public bool IsInstalled => _code != 0 && Win32.IsWindow(_hwnd);
    public nint Window => _hwnd;
    public string? LastError { get; private set; }

    /// <summary>Le jeu traite ses messages en ce moment (faux pendant un chargement).</summary>
    public bool Responsive(uint timeoutMs = 60) => Win32.SendMessageTimeoutW(_hwnd, 0, 0, 0, 2, timeoutMs, out _) != 0;

    /// <summary>Installe le portail, ou réutilise celui laissé par une exécution précédente.</summary>
    public bool Install()
    {
        lock (_lock)
        {
            if (IsInstalled) return true;
            _hwnd = Win32.FindUnrealWindow(_mem.Pid);
            if (_hwnd == 0) return Fail("La fenêtre du jeu n'est pas encore prête.");
            _msg = RegisterWindowMessageW(PropName);

            nint existing = Win32.GetPropW(_hwnd, PropName);
            if (existing != 0 && _mem.Read<int>(existing + DataPage + 0x5C) == 1 &&
                _mem.Read<nint>(existing + DataPage + 0x08) == _hwnd)
            {
                _code = existing;
                _cookie = _mem.Read<ulong>(existing + DataPage + 0x10);
                return EnsureArena();
            }

            byte[] blob = LoadBlob();
            nint code = _mem.Alloc(0x2000);
            if (code == 0) return Fail("Allocation refusée dans le jeu.");
            _cookie = BinaryPrimitives.ReadUInt64LittleEndian(RandomNumberGenerator.GetBytes(8)) >> 1 | 1;

            nint user32 = Win32.GetModuleHandleW("user32.dll"), k32 = Win32.GetModuleHandleW("kernel32.dll");
            void Q(int off, long v) => BinaryPrimitives.WriteInt64LittleEndian(blob.AsSpan(DataPage + off), v);
            Q(0x00, 0x43_4F_54);
            Q(0x08, _hwnd);
            Q(0x10, (long)_cookie);
            Q(0x20, Win32.GetProcAddress(user32, "CallWindowProcW"));
            Q(0x28, Win32.GetProcAddress(user32, "GetWindowLongPtrW"));
            Q(0x30, Win32.GetProcAddress(user32, "SetWindowLongPtrW"));
            Q(0x38, Win32.GetProcAddress(k32, "AddVectoredExceptionHandler"));
            BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(DataPage + 0x50), _msg);

            if (!_mem.WriteBytes(code, blob)) return Fail("Écriture refusée dans le jeu.");
            if (!Win32.VirtualProtectEx(_mem.Handle, code, 0x1000, Win32.PAGE_EXECUTE_READ, out _))
                return Fail("Protection mémoire refusée.");

            int install = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(0xF10));
            nint th = Win32.CreateRemoteThread(_mem.Handle, 0, 0, code + install, 0, 0, out _);
            if (th == 0) return Fail("Création de thread refusée (antivirus ?).");
            Win32.WaitForSingleObject(th, 5000);
            Win32.GetExitCodeThread(th, out uint exit);
            Win32.CloseHandle(th);
            if (exit != 0) return Fail($"Installation du portail échouée ({exit}).");

            Win32.SetPropW(_hwnd, PropName, code);
            _code = code;
            return EnsureArena();
        }
    }

    bool EnsureArena()
    {
        if (_arena != 0) return true;
        _arena = _mem.Alloc(ArenaSize);
        _cursor = 0;
        return _arena != 0 || Fail("Allocation refusée dans le jeu.");
    }

    bool Fail(string why)
    {
        LastError = why;
        return false;
    }

    static byte[] LoadBlob()
    {
        using var s = typeof(GameGate).Assembly.GetManifestResourceStream("gate.bin")!;
        var b = new byte[0x2000];
        s.ReadExactly(b.AsSpan(0, (int)s.Length));
        return b;
    }

    /// <summary>Exécute les appels dans l'ordre, en un seul message. Retourne vrai si tous ont réussi.</summary>
    public bool Execute(IReadOnlyList<GameCall> calls, uint timeoutMs = 3000)
    {
        if (calls.Count == 0) return true;
        lock (_lock)
        {
            if (!IsInstalled)
            {
                foreach (var c in calls) c.Status = CallStatus.Unavailable;
                return false;
            }
            bool all = true;
            for (int i = 0; i < calls.Count;)
            {
                // découpe les très gros lots pour rester dans l'arène
                int n = 0, size = HeaderSize;
                while (i + n < calls.Count && n < 256)
                {
                    int s = SizeOf(calls[i + n]);
                    if (n > 0 && size + s > ArenaSize / 4) break;
                    size += s;
                    n++;
                }
                all &= Send(calls, i, n, size, timeoutMs);
                i += n;
            }
            return all;
        }
    }

    static int Align(int v) => (v + 15) & ~15;
    static int SizeOf(GameCall c) => EntrySize + Align(c.Buffer.Length) + c.Blobs.Sum(b => Align(b.Data.Length));

    bool Send(IReadOnlyList<GameCall> calls, int first, int n, int size, uint timeoutMs)
    {
        size = Align(size + 16);
        if (_cursor + size > ArenaSize) _cursor = 0;
        nint remote = _arena + _cursor;
        _cursor += size;

        var buf = new byte[size];
        var span = buf.AsSpan();
        void Q(int o, long v) => BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(o), v);
        void D(int o, int v) => BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(o), v);
        D(0x00, n);
        D(0x08, ue.ProcessEventOffset);
        D(0x0C, unchecked((int)DeadFlags));

        int cur = Align(HeaderSize + n * EntrySize);
        var paramAt = new int[n];
        for (int k = 0; k < n; k++)
        {
            var c = calls[first + k];
            c.Status = CallStatus.Pending;
            int e = HeaderSize + k * EntrySize;
            var h = ue.Header(c.Object);
            Q(e, c.Object);
            Q(e + 0x08, h.Class);
            Q(e + 0x10, c.Function.Address);
            Q(e + 0x18, remote + cur);
            c.ParamsAt = remote + cur;
            Q(e + 0x20, h.Index >= 0 && c.Object != 0 ? ue.ItemAddress(h.Index) : 0);
            paramAt[k] = cur;
            c.Buffer.CopyTo(span[cur..]);
            int blob = cur + Align(c.Buffer.Length);
            foreach (var (off, data, count) in c.Blobs)
            {
                data.CopyTo(span[blob..]);
                Q(cur + off, remote + blob);
                D(cur + off + 8, count);
                D(cur + off + 12, count);
                blob += Align(data.Length);
            }
            cur = blob;
        }

        if (!_mem.WriteBytes(remote, buf))
        {
            for (int k = 0; k < n; k++) calls[first + k].Status = CallStatus.Unavailable;
            return false;
        }

        Win32.SendMessageTimeoutW(_hwnd, _msg, remote, (nint)_cookie, 2 /*SMTO_ABORTIFHUNG*/, timeoutMs, out _);
        if (_mem.Read<int>(remote + 4) != 2)
        {
            // le jeu est bloqué (chargement) : il traitera peut-être le message plus tard,
            // on abandonne donc cette arène au lieu de la réutiliser.
            for (int k = 0; k < n; k++) calls[first + k].Status = CallStatus.Timeout;
            _arena = 0;
            EnsureArena();
            return false;
        }

        _mem.ReadBytes(remote, span);
        bool ok = true;
        for (int k = 0; k < n; k++)
        {
            var c = calls[first + k];
            c.Status = (CallStatus)BinaryPrimitives.ReadInt32LittleEndian(span[(HeaderSize + k * EntrySize + 0x28)..]);
            span.Slice(paramAt[k], c.Buffer.Length).CopyTo(c.Buffer);
            ok &= c.Ok;
        }
        return ok;
    }
}
