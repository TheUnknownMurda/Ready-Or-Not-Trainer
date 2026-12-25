using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Toc.Core.Native;

namespace Toc.Probe;

/// <summary>Capture de la fenêtre du jeu (et d'elle seule), même recouverte.</summary>
static class Shot
{
    [DllImport("user32.dll")] static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);

    public static bool Save(int pid, string file, int width = 1280)
    {
        nint h = Win32.FindUnrealWindow(pid);
        if (h == 0 || Win32.IsIconic(h)) { Console.WriteLine("fenêtre absente ou réduite"); return false; }
        Win32.GetClientRect(h, out var r);
        // un jeu qui laisse Windows agrandir son image se dessine à sa taille d'origine, dans le coin de la photo
        if (GetDpiForMonitor(MonitorFromWindow(h, 2), 0, out uint real, out _) == 0 && GetDpiForWindow(h) is > 0 and var own && own < real)
        {
            (r.Right, r.Bottom) = ((int)(r.Right * own / real), (int)(r.Bottom * own / real));
        }
        using var full = new Bitmap(r.Right, r.Bottom);
        using (var g = Graphics.FromImage(full))
        {
            nint dc = g.GetHdc();
            bool ok = PrintWindow(h, dc, 3); // CLIENTONLY | RENDERFULLCONTENT
            g.ReleaseHdc(dc);
            if (!ok) { Console.WriteLine("capture refusée"); return false; }
        }
        int w = Math.Min(width, r.Right), hgt = (int)((long)r.Bottom * w / r.Right);
        using var small = new Bitmap(w, hgt);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(full, 0, 0, w, hgt);
        }
        small.Save(file, file.EndsWith(".jpg") ? ImageFormat.Jpeg : ImageFormat.Png);
        Console.WriteLine($"{r.Right}x{r.Bottom} -> {file}");
        return true;
    }
}
