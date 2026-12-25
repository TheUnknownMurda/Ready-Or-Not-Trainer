using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Toc.Core.Native;

namespace Toc.Core.Memory;

/// <summary>Accès mémoire au processus du jeu. Toutes les lectures échouent en silence (valeur par défaut).</summary>
public sealed unsafe class GameProcess : IDisposable
{
    /// <summary>Noms d'exécutable connus (Steam, Epic, générique Unreal).</summary>
    public static readonly string[] ProcessNames =
    [
        "ReadyOrNotSteam-Win64-Shipping",
        "ReadyOrNotEpic-Win64-Shipping",
        "ReadyOrNotEOS-Win64-Shipping",
        "ReadyOrNot-Win64-Shipping",
    ];

    readonly Process _process;

    public nint Handle { get; private set; }
    public int Pid { get; }
    public nint ModuleBase { get; }
    public int ModuleSize { get; }
    public string ExePath { get; }

    GameProcess(Process p, nint handle)
    {
        _process = p;
        Handle = handle;
        Pid = p.Id;
        var m = p.MainModule!;
        ModuleBase = m.BaseAddress;
        ModuleSize = m.ModuleMemorySize;
        ExePath = m.FileName;
    }

    public static Process? FindProcess()
    {
        Process? found = null;
        foreach (var p in Process.GetProcesses()) // un seul inventaire : c'est la partie coûteuse
            if (found is null && ProcessNames.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase)) found = p;
            else p.Dispose();
        return found;
    }

    /// <summary>S'attache au jeu s'il tourne. Lève une exception si Windows refuse l'accès.</summary>
    public static GameProcess? TryAttach() => TryAttach(out _);

    public static GameProcess? TryAttach(out bool running)
    {
        var p = FindProcess();
        running = p is not null;
        if (p is null) return null;
        nint h = Win32.OpenProcess(Win32.PROCESS_ACCESS, false, p.Id);
        if (h == 0)
            throw new UnauthorizedAccessException(
                $"Windows refuse l'accès au jeu (erreur {Marshal.GetLastWin32Error()}). Le jeu tourne probablement en administrateur.");
        try { return new GameProcess(p, h); }
        catch
        {
            Win32.CloseHandle(h);
            return null; // le processus est en train de démarrer ou de se fermer
        }
    }

    public bool IsAlive
    {
        get
        {
            try { return Handle != 0 && !_process.HasExited; }
            catch { return false; }
        }
    }

    public static bool IsPointer(nint p) => p > 0x10000 && p < 0x7FFF_FFFF_0000 && (p & 7) == 0;

    public bool ReadBytes(nint addr, void* buf, int size)
    {
        if (addr < 0x10000 || Handle == 0) return false;
        nint read;
        return Win32.ReadProcessMemory(Handle, addr, buf, size, &read) && read == size;
    }

    public bool ReadBytes(nint addr, Span<byte> buf)
    {
        fixed (byte* p = buf) return ReadBytes(addr, p, buf.Length);
    }

    public byte[]? ReadBytes(nint addr, int size)
    {
        var b = new byte[size];
        return ReadBytes(addr, b.AsSpan()) ? b : null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Read<T>(nint addr) where T : unmanaged
    {
        T v;
        return ReadBytes(addr, &v, sizeof(T)) ? v : default;
    }

    public bool TryRead<T>(nint addr, out T value) where T : unmanaged
    {
        T v;
        bool ok = ReadBytes(addr, &v, sizeof(T));
        value = ok ? v : default;
        return ok;
    }

    public nint ReadPtr(nint addr)
    {
        nint p = Read<nint>(addr);
        return IsPointer(p) ? p : 0;
    }

    public T[] ReadArray<T>(nint addr, int count) where T : unmanaged
    {
        if (count <= 0) return [];
        var a = new T[count];
        fixed (T* p = a) return ReadBytes(addr, p, sizeof(T) * count) ? a : [];
    }

    public bool WriteBytes(nint addr, void* buf, int size)
    {
        if (addr < 0x10000 || Handle == 0) return false;
        nint w;
        return Win32.WriteProcessMemory(Handle, addr, buf, size, &w) && w == size;
    }

    public bool WriteBytes(nint addr, ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data) return WriteBytes(addr, p, data.Length);
    }

    public bool Write<T>(nint addr, T value) where T : unmanaged => WriteBytes(addr, &value, sizeof(T));

    public nint Alloc(int size, uint protect = Win32.PAGE_READWRITE) =>
        Win32.VirtualAllocEx(Handle, 0, size, Win32.MEM_COMMIT | Win32.MEM_RESERVE, protect);

    /// <summary>FString / TArray&lt;TCHAR&gt; à l'adresse donnée.</summary>
    public string ReadFString(nint addr, int max = 1024) => ReadChars(Read<nint>(addr), Read<int>(addr + 8), max);

    /// <summary>Caractères d'une FString : <paramref name="num"/> compte le zéro final, qui doit être le seul.</summary>
    public string ReadChars(nint data, int num, int max = 1024)
    {
        if (data < 0x10000 || num <= 1 || num > max || ReadBytes(data, num * 2) is not { } b) return "";
        string s = Encoding.Unicode.GetString(b);
        return s.IndexOf('\0') == num - 1 ? s[..^1] : "";
    }

    public void Dispose()
    {
        if (Handle != 0) Win32.CloseHandle(Handle);
        Handle = 0;
        _process.Dispose();
    }
}
