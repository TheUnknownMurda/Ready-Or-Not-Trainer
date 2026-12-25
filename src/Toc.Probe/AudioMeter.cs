using System.Runtime.InteropServices;

namespace Toc.Probe;

/// <summary>Niveau sonore d'un programme, lu dans le mélangeur de Windows. N'enregistre aucun son.</summary>
static class AudioMeter
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator;
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator { void EnumAudioEndpoints(int flow, int state, out IDevices devices); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { void GetCount(out int n); void Item(int i, out IDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice { void Activate(in Guid iid, int context, nint options, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IManager { void A(); void B(); void GetSessionEnumerator(out ISessions s); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions { void GetCount(out int n); void GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IControl { void A(); void B(); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void J(); void K(); void GetProcessId(out int pid); }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMeter { void GetPeakValue(out float peak); }

    static List<IMeter> Of(int pid)
    {
        var found = new List<IMeter>();
        ((IEnumerator)new Enumerator()).EnumAudioEndpoints(0, 1, out var devices);
        devices.GetCount(out int n);
        for (int i = 0; i < n; i++)
        {
            devices.Item(i, out var device);
            device.Activate(typeof(IManager).GUID, 23, 0, out object manager);
            ((IManager)manager).GetSessionEnumerator(out var sessions);
            sessions.GetCount(out int count);
            for (int k = 0; k < count; k++)
            {
                sessions.GetSession(k, out object s);
                ((IControl)s).GetProcessId(out int owner);
                if (owner == pid) found.Add((IMeter)s);
            }
        }
        return found;
    }

    /// <summary>Niveau moyen et maximal (0 à 1) pendant quelques secondes ; -1 si le programme n'a pas de son ouvert.</summary>
    public static (double Mean, double Max) Listen(int pid, double seconds, Action<int> sleep)
    {
        var meters = Of(pid);
        if (meters.Count == 0) return (-1, -1);
        double sum = 0, max = 0;
        int n = 0;
        for (var sw = System.Diagnostics.Stopwatch.StartNew(); sw.Elapsed.TotalSeconds < seconds; n++, sleep(15))
        {
            float now = 0;
            foreach (var m in meters) { m.GetPeakValue(out float p); now = Math.Max(now, p); }
            sum += now;
            max = Math.Max(max, now);
        }
        return (sum / n, max);
    }
}
