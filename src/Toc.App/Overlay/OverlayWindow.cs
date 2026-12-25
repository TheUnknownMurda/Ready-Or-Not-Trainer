using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Toc.Core.Game;
using Toc.Core.Native;
using Toc.Core.Tools;

namespace Toc.App.Overlay;

/// <summary>
/// Fenêtre transparente posée sur le jeu : repères, radar, messages et menu rapide.
/// Les clics la traversent ; elle disparaît dès que le jeu n'est plus au premier plan.
/// </summary>
public sealed partial class OverlayWindow : Window
{
    readonly GameSession _session;
    readonly ToolSettings _settings;
    readonly OverlayCanvas _canvas;
    readonly QuickMenu _menu;
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(200) };
    nint _handle;
    bool _shown, _rendering;
    Win32.RECT _placed;

    public OverlayWindow(GameSession session, ToolSettings settings)
    {
        (_session, _settings) = (session, settings);
        Title = "TOC surcouche";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Background = Brushes.Transparent;
        (Left, Top, Width, Height) = (-4000, -4000, 200, 200);
        _menu = new QuickMenu(session);
        Content = _canvas = new OverlayCanvas(session, _menu);
        new WindowInteropHelper(this).EnsureHandle();
        session.Said += text => { if (_settings.OverlayToasts) Dispatcher.BeginInvoke(() => _canvas.Toast(text)); };
        _watch.Tick += (_, _) => Watch();
        _watch.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        // transparence par le compositeur de Windows : bien plus fluide que AllowsTransparency en 4K
        HwndSource.FromHwnd(_handle).CompositionTarget.BackgroundColor = Colors.Transparent;
        var all = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(_handle, ref all);
        HwndSource.FromHwnd(_handle).AddHook(OnMessage);
        SetWindowLongPtrW(_handle, -20, GetWindowLongPtrW(_handle, -20)); // OnMessage y ajoute ce qu'il faut
        SetLayeredWindowAttributes(_handle, 0, 255, 2);
    }

    // ---- présence -------------------------------------------------------------------------

    bool Wanted => _settings.OverlayEnabled && _session.Link == Link.Connected && _session.GameInFront;

    void Watch()
    {
        if (!Wanted)
        {
            _menu.Close();
            Keys(false);
            if (_shown) { Hide(); _shown = false; }
            Render(false);
            return;
        }
        Place();
        if (!_shown) { Show(); _shown = true; Place(true); }
        Render(true);
    }

    /// <summary>Se cale sur la fenêtre du jeu, en pixels réels de l'écran.</summary>
    void Place(bool force = false)
    {
        nint game = _session.GameWindow;
        if (DwmGetWindowAttribute(game, 9 /*limites réelles*/, out Win32.RECT r, Marshal.SizeOf<Win32.RECT>()) != 0) return;
        if ((GetWindowLongPtrW(game, -16) & 0x00C00000) == 0x00C00000) // barre de titre : on ne garde que la zone de jeu
        {
            var origin = new Win32.POINT();
            if (Win32.ClientToScreen(game, ref origin) && Win32.GetClientRect(game, out var c) && c.Right > 0)
                r = new() { Left = origin.X, Top = origin.Y, Right = Math.Min(origin.X + c.Right, r.Right), Bottom = Math.Min(origin.Y + c.Bottom, r.Bottom) };
        }
        if (!force && r.Left == _placed.Left && r.Top == _placed.Top && r.Right == _placed.Right && r.Bottom == _placed.Bottom) return;
        _placed = r;
        SetWindowPos(_handle, -1, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x10 /*sans activer*/);
    }

    void Render(bool on)
    {
        if (on == _rendering) return;
        _rendering = on;
        if (on) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object? sender, EventArgs e) => _canvas.Frame();

    // ---- commandes ---------------------------------------------------------------------------

    /// <summary>Raccourci d'un mod : agit et affiche ce qui s'est passé.</summary>
    public void Trigger(Mod m)
    {
        if (m.Kind == ModKind.Action) { _ = _session.Run(m); return; }
        m.Switch();
        _session.Say(m.Kind == ModKind.Slider ? $"{m.Name} : {(m.IsActive ? m.ValueText : "normal")}"
            : $"{m.Name} : {(m.Enabled ? "activé" : "coupé")}" + (m.Enabled && m.Blocked is { } why ? $" ({why.TrimEnd('.').ToLowerInvariant()})" : ""));
    }

    public void ToggleMenu() => Dispatcher.BeginInvoke(() =>
    {
        if (!_settings.OverlayEnabled) { _session.Say("Active la surcouche dans les réglages pour ouvrir le menu rapide"); return; }
        if (_menu.IsOpen) _menu.Close(); else _menu.Open();
        Keys(_menu.IsOpen);
    });

    public void SettingsChanged() => Dispatcher.BeginInvoke(Watch);

    // Pendant que le menu est ouvert, ses touches sont réservées à l'outil : le jeu ne les reçoit pas.
    static readonly int[] MenuKeys = [0x26, 0x28, 0x25, 0x27, 0x0D, 0x08, 0x1B];
    bool _keysHeld;

    void Keys(bool on)
    {
        if (on == _keysHeld) return;
        _keysHeld = on;
        for (int i = 0; i < MenuKeys.Length; i++)
            if (on) RegisterHotKey(_handle, 700 + i, 0, (uint)MenuKeys[i]); else UnregisterHotKey(_handle, 700 + i);
    }

    /// <summary>Les clics traversent la fenêtre, elle ne prend jamais le focus et n'apparaît pas dans Alt+Tab.</summary>
    const int ClickThrough = 0x20 | 0x80000 | 0x8000000 | 0x80;

    nint OnMessage(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x007C && w == -20) // WPF réécrit les options de la fenêtre et retire celle qui laisse passer les clics
        {
            Marshal.WriteInt32(l, 4, Marshal.ReadInt32(l, 4) | ClickThrough);
            handled = true;
            return 0;
        }
        if (msg != 0x0312 || w < 700 || w >= 700 + MenuKeys.Length) return 0;
        _menu.Key(MenuKeys[w - 700]);
        if (!_menu.IsOpen) Keys(false);
        handled = true;
        return 0;
    }

    protected override void OnClosed(EventArgs e)
    {
        _watch.Stop();
        Render(false);
        Keys(false);
        base.OnClosed(e);
    }

    // ---- Windows --------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(nint h, ref MARGINS m);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, int attribute, out Win32.RECT r, int size);
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32.dll")] static extern nint SetWindowLongPtrW(nint h, int index, nint value);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint h, int id);
}
