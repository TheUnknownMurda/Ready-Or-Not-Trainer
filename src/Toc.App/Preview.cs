using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Toc.App.Overlay;
using Toc.App.Pages;
using Toc.Core.Game;
using Toc.Core.Tools;
using Toc.Core.Unreal;

namespace Toc.App;

/// <summary>
/// « TOC.exe --apercu dossier » : enregistre chaque écran en image avec une partie inventée.
/// Permet de contrôler l'interface sans lancer le jeu. La variable TOC_LANGUE (fr ou en) choisit la langue.
/// </summary>
static class Preview
{
    public static async void Run(App app, string folder, string? photo)
    {
        var missing = new HashSet<string>();
        Lang.Asked = t => { if (!Lang.Translations.ContainsKey(t)) missing.Add(t); };
        try { await Shoot(folder, photo); }
        catch (Exception e) { File.WriteAllText(Path.Combine(folder, "erreur.txt"), e.ToString()); }
        File.WriteAllLines(Path.Combine(folder, "sans-traduction.txt"), missing);
        app.Shutdown();
    }

    static async Task Shoot(string folder, string? photo)
    {
        Directory.CreateDirectory(folder);
        string data = Path.Combine(folder, "donnees");
        var session = new GameSession(data);
        var settings = new ToolSettings { GameFolder = GameInstall.Find() ?? "" };
        settings.Hotkeys["god"] = "F1";
        settings.Hotkeys["arrest_suspects"] = "Ctrl+F2";
        settings.Apply(session.Mods);
        var window = new MainWindow(session, settings, new SaveBackups(Path.Combine(data, "sauvegardes")), () => { })
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = 0, ShowInTaskbar = false, ShowActivated = false,
        };
        window.Show();
        await Settle();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var times = new List<string>();
        HashSet<string> words = [], cut = [];
        void Shot(string name)
        {
            long ready = clock.ElapsedMilliseconds;
            Save((FrameworkElement)window.Content, Path.Combine(folder, name + ".png"));
            cut.UnionWith(Cut(window).Select(t => $"{name}\t{t}"));
            foreach (string t in Words(window)) if (words.Add(t)) File.AppendAllText(Path.Combine(folder, "textes.txt"), $"{name}\t{t.Replace("\n", " ")}\n");
            times.Add($"{name}: prêt en {ready} ms, image en {clock.ElapsedMilliseconds - ready} ms");
            clock.Restart();
        }

        Shot("01-carte-jeu-ferme");
        window.Open("operator");
        await Settle();
        Shot("02-operateur-jeu-ferme");

        var plan = Building();
        var snap = Raid();
        session.Simulate(Link.Connected, snap, plan);
        await PlanDrawing.Of(plan)!.Refresh();
        foreach (string id in new[] { "god", "ammo", "nostun", "esp_suspects", "esp_traps", "esp_details" }) session.Mods.Find(id)!.Enabled = true;
        session.Mods.Find("speed")?.Switch();
        session.Say(T($"{Who("Suspect 4")} menotté"));
        window.Open("map");
        session.Simulate(Link.Connected, snap, plan);
        await Settle();
        Shot("03-carte-mission");
        var map = Find<Controls.TacticalMap>(window)!;
        map.Select(new(TargetKind.Suspect, 0x1001, snap.People.First(p => p.Address == 0x1001).Position));
        await Settle();
        Shot("04-carte-suspect");
        map.Select(new(TargetKind.Door, 0x3006, snap.Doors.First(p => p.Address == 0x3006).Position));
        map.Zoom(2.4);
        await Settle();
        Shot("05-carte-porte");
        map.Select(null);
        map.ShowAll();
        map.PinFloor(1);
        await Settle();
        Shot("06-carte-etage");
        map.PinFloor(null);

        foreach (string key in new[] { "missions", "operator", "arsenal", "people", "squad", "doors", "vision", "world", "difficulty", "paks", "saves", "settings" })
        {
            window.Open(key);
            await Settle();
            Shot("10-" + key);
            if (Find<ScrollViewer>((DependencyObject)((ContentControl)window.FindName("Host")).Content, self: true) is { Content: FrameworkElement all })
                Save(all, Path.Combine(folder, $"20-{key}-entier.png"), 1);
        }
        ((TextBox)window.FindName("SearchBox")).Text = Say("porte", "door");
        await Settle();
        Shot("30-recherche");
        window.Open("map");
        (window.Width, window.Height) = (980, 620);
        await Settle();
        Shot("31-petite-fenetre");

        // changer de langue en cours de route, par le bouton des réglages : plus rien ne doit rester dans l'ancienne
        (window.Width, window.Height) = (1240, 800);
        string before = Lang.English ? "en" : "fr", after = Lang.English ? "fr" : "en";
        window.Open("settings");
        await Settle();
        Press(after);
        await Settle();
        Shot("32-autre-langue");
        var changed = new List<string>();
        foreach (string key in new[] { "map", "missions", "operator", "arsenal", "people", "squad", "doors", "vision", "world", "difficulty", "paks", "saves", "settings" })
        {
            window.Open(key);
            session.Simulate(Link.Connected, Raid(), plan);
            await Settle();
            changed.AddRange(Words(window).Select(t => $"{key}\t{t.Replace("\n", " ")}"));
        }
        File.WriteAllLines(Path.Combine(folder, "textes-apres-changement.txt"), changed.Distinct());
        Press(before);
        session.Simulate(Link.Connected, Raid(), plan);
        await Settle();

        void Press(string language) => All<Button>(window).First(b => language.Equals(b.Tag)).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        // surcouche, sur une photo du jeu si on en donne une
        var menu = new QuickMenu(session);
        var canvas = new OverlayCanvas(session, menu);
        var stage = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Left = -9000, Top = 0, Width = 1600, Height = 900,
            Background = photo is null ? Brushes.DimGray : new ImageBrush(new BitmapImage(new Uri(Path.GetFullPath(photo)))) { Stretch = Stretch.UniformToFill },
            Content = canvas,
        };
        stage.Show();
        foreach (var m in session.Mods.All.Where(m => m.Section == Section.Vision && m.Kind == ModKind.Toggle)) m.Enabled = true;
        await Settle();
        canvas.Toast(T($"{Who("Suspect 4")} menotté"));
        canvas.Toast(T($"{session.Mods.Find("god")!.Name} : {T("activé")}"));
        await Task.Delay(200);
        canvas.Frame();
        await Settle();
        Save(canvas, Path.Combine(folder, "40-surcouche.png"), 1.2, stage.Background);
        menu.Open();
        canvas.Frame();
        await Settle();
        Save(canvas, Path.Combine(folder, "41-menu-accueil.png"), 1.2, stage.Background);
        menu.Key(0x28);
        menu.Key(0x0D);
        menu.Key(0x28);
        canvas.Frame();
        await Settle();
        Save(canvas, Path.Combine(folder, "42-menu-section.png"), 1.2, stage.Background);
        stage.Close();
        window.Close();
        cut.UnionWith(CutInMenu(menu).Select(t => $"menu rapide\t{t}"));
        File.WriteAllLines(Path.Combine(folder, "textes-coupes.txt"), cut);
        File.WriteAllLines(Path.Combine(folder, "temps.txt"), times);
    }

    /// <summary>
    /// « --apercu-surcouche dossier [photo] » : pose la vraie surcouche sur une petite fenêtre d'essai et photographie
    /// cette seule zone. Vérifie la transparence, le passage des clics et le coût d'une image.
    /// </summary>
    public static async void RunOverlay(App app, string folder, string? photo)
    {
        var report = new List<string>();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            Directory.CreateDirectory(folder);
            var session = new GameSession(Path.Combine(folder, "donnees"));
            var settings = new ToolSettings();
            foreach (string id in new[] { "esp_suspects", "esp_civilians", "esp_squad", "esp_traps", "esp_evidence", "esp_doors", "esp_details", "esp_lines", "esp_alert", "esp_radar", "esp_crosshair" })
                session.Mods.Find(id)!.Enabled = true;
            var stage = new Window
            {
                Title = "TOC essai", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Width = 960, Height = 540,
                Background = photo is null ? Brushes.DimGray : new ImageBrush(new BitmapImage(new Uri(Path.GetFullPath(photo)))) { Stretch = Stretch.UniformToFill },
            };
            stage.Show();
            nint game = new System.Windows.Interop.WindowInteropHelper(stage).Handle;
            var plan = Building();
            session.Simulate(Link.Connected, Raid(), plan, game);
            await PlanDrawing.Of(plan)!.Refresh();
            var overlay = new OverlayWindow(session, settings);
            int frames = 0;
            CompositionTarget.Rendering += (_, _) => frames++;
            await Task.Delay(900);
            session.Say(T($"{Who("Suspect 4")} menotté"));
            overlay.ToggleMenu();
            await Task.Delay(300);
            frames = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(1000);
            report.Add($"cadence : {frames / clock.Elapsed.TotalSeconds:0} images par seconde");

            GetWindowRect(game, out var r);
            nint over = new System.Windows.Interop.WindowInteropHelper(overlay).Handle;
            GetWindowRect(over, out var o);
            report.Add($"placement : jeu {r.Left},{r.Top} {r.Right - r.Left}x{r.Bottom - r.Top}, surcouche {o.Left},{o.Top} {o.Right - o.Left}x{o.Bottom - o.Top}");
            int mine = 0, self = 0, all = 0;
            for (int i = 1; i < 20; i++)
                for (int j = 1; j < 12; j++, all++)
                {
                    nint hit = WindowFromPoint(new() { X = r.Left + (r.Right - r.Left) * i / 20, Y = r.Top + (r.Bottom - r.Top) * j / 12 });
                    if (hit == game) mine++;
                    if (hit == over) self++;
                }
            report.Add($"clics traversants : {mine} points sur {all}, retenus par la surcouche : {self}");
            report.Add($"options de la fenêtre : {GetWindowLongPtrW(over, -20):X8}");
            report.Add($"focus : {(GetForegroundWindow() == over || GetForegroundWindow() == game ? "volé" : "laissé à l'autre fenêtre")}");
            if (mine == all) Capture(r, Path.Combine(folder, "50-surcouche-ecran.png"));
            else report.Add("zone en partie couverte par une autre fenêtre : pas de photo");
            overlay.Close();
            stage.Close();

            // coût d'une image en 4K, hors écran
            var menu = new QuickMenu(session);
            var canvas = new OverlayCanvas(session, menu);
            var big = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Left = -9000, Top = 0, Width = 2560, Height = 1440, Content = canvas };
            big.Show();
            await Settle();
            menu.Open();
            for (int i = 0; i < 20; i++) canvas.Frame();
            clock.Restart();
            for (int i = 0; i < 300; i++) canvas.Frame();
            report.Add($"préparation d'une image : {clock.Elapsed.TotalMilliseconds / 300:0.00} ms");
            big.Close();
        }
        catch (Exception e) { report.Add(e.ToString()); }
        File.WriteAllLines(Path.Combine(folder, "surcouche.txt"), report);
        app.Shutdown();
    }

    /// <summary>
    /// « --apercu-reel dossier [mods…] » : photographie les écrans de l'outil branché sur la vraie partie, puis la surcouche
    /// posée sur une photo du jeu prise au même instant. Ne change rien dans la partie et n'affiche rien à l'écran.
    /// </summary>
    public static async void RunReal(App app, GameSession session, MainWindow window, string folder, string[] mods)
    {
        var report = new List<string>();
        var said = new List<string>();
        session.Said += t => { lock (said) said.Add(t); };
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (session.Link != Link.Connected && clock.Elapsed.TotalSeconds < 15) await Task.Delay(50);
            report.Add($"liaison : {session.Link} après {clock.ElapsedMilliseconds} ms");
            await Task.Delay(6000); // plan du niveau, liste des missions, copie des sauvegardes
            var s = session.Snapshot;
            report.Add($"{s.Scene} « {s.Title} » joué={s.Playing} hôte={s.IsHost} personnes={s.People.Count} portes={s.Doors.Count} preuves={s.Evidence.Count} pièges={s.Traps.Count}");
            foreach (string key in new[] { "map", "missions", "operator", "squad", "saves" })
            {
                window.Open(key);
                await Settle();
                await Task.Delay(400);
                Save((FrameworkElement)window.Content, Path.Combine(folder, $"60-reel-{key}.png"));
                report.AddRange(Cut(window).Select(t => $"coupé, page {key} : {t}"));
            }
            foreach (var m in session.Mods.All) if (mods.Contains(m.Id) || mods.Contains("esp") && m.Id.StartsWith("esp_") && m.Kind == ModKind.Toggle) m.Enabled = true;
            await Task.Delay(400);
            int pid = System.Diagnostics.Process.GetProcesses().First(p => p.ProcessName.StartsWith("ReadyOrNotSteam", StringComparison.OrdinalIgnoreCase)).Id;
            var menu = new QuickMenu(session);
            var canvas = new OverlayCanvas(session, menu);
            var stage = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Left = -9000, Top = 0, Width = 1600, Height = 900, Content = canvas };
            stage.Show();
            await Settle();
            for (int i = 0; i < 3; i++)
            {
                string photo = Path.Combine(folder, $"70-jeu-{i}.png");
                canvas.Frame();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if (!Toc.Probe.Shot.Save(pid, photo, 1920)) { report.Add("photo du jeu impossible"); break; }
                var image = new BitmapImage();
                image.BeginInit();
                (image.CacheOption, image.UriSource) = (BitmapCacheOption.OnLoad, new Uri(photo));
                image.EndInit();
                Save(canvas, Path.Combine(folder, $"71-surcouche-{i}.png"), 1.2, new ImageBrush(image) { Stretch = Stretch.UniformToFill });
                await Task.Delay(700);
            }
            stage.Close();
            var me = System.Diagnostics.Process.GetCurrentProcess();
            foreach (string key in new[] { "map", "operator", "missions" })
            {
                window.Open(key);
                await Task.Delay(1200);
                var costs = new List<string>();
                for (int i = 0; i < 4; i++)
                {
                    me.Refresh();
                    double before = me.TotalProcessorTime.TotalMilliseconds;
                    var t = System.Diagnostics.Stopwatch.StartNew();
                    await Task.Delay(1000);
                    me.Refresh();
                    costs.Add($"{(me.TotalProcessorTime.TotalMilliseconds - before) / t.Elapsed.TotalMilliseconds * 100:0}");
                }
                report.Add($"processeur, page {key} : {string.Join(" ", costs)} % d'un cœur");
            }
        }
        catch (Exception e) { report.Add(e.ToString()); }
        lock (said) report.AddRange(said.Select(t => $"message : {t}"));
        File.WriteAllLines(Path.Combine(folder, "reel.txt"), report);
        app.Shutdown();
    }

    static void Capture(Toc.Core.Native.Win32.RECT r, string file)
    {
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        nint screen = GetDC(0), dc = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h), old = SelectObject(dc, bmp);
        BitBlt(dc, 0, 0, w, h, screen, r.Left, r.Top, 0x00CC0020 | 0x40000000 /*avec les fenêtres superposées*/);
        SelectObject(dc, old);
        var image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(bmp, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        DeleteObject(bmp);
        DeleteDC(dc);
        ReleaseDC(0, screen);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var f = File.Create(file);
        png.Save(f);
    }

    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out Toc.Core.Native.Win32.RECT r);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Toc.Core.Native.Win32.POINT p);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32.dll")] static extern nint GetDC(nint h);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int sx, int sy, uint op);

    static async Task Settle()
    {
        for (int i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(120);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Tout ce qui est écrit à l'écran, dans les infobulles et pour les lecteurs d'écran.</summary>
    static IEnumerable<string> Words(DependencyObject root)
    {
        if (root is TextBlock { Text.Length: > 0 } text) yield return text.Text;
        if (root is FrameworkElement { ToolTip: string tip }) yield return tip;
        if (root is TextBox { Tag: string hint }) yield return hint;
        if (System.Windows.Automation.AutomationProperties.GetName(root) is { Length: > 0 } name) yield return name;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (string t in Words(VisualTreeHelper.GetChild(root, i))) yield return t;
    }

    /// <summary>Textes d'une fenêtre qui n'ont pas la place de s'afficher en entier.</summary>
    static IEnumerable<string> Cut(DependencyObject root)
    {
        foreach (var t in All<TextBlock>(root).Where(t => t.IsVisible && t.Text.Length > 0))
        {
            var free = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight, TextWrapping = t.TextWrapping };
            TextOptions.SetTextFormattingMode(free, TextOptions.GetTextFormattingMode(t));
            free.Measure(new(t.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : t.ActualWidth + 0.5, double.PositiveInfinity));
            if (free.DesiredSize.Width > t.ActualWidth + 1 || free.DesiredSize.Height > t.ActualHeight + 1 || System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(t) is not null)
                yield return $"{t.Text} ({t.ActualWidth:0}x{t.ActualHeight:0} au lieu de {free.DesiredSize.Width:0}x{free.DesiredSize.Height:0})";
        }
    }

    /// <summary>Même contrôle dans chaque page du menu rapide, dessiné sans mise en page automatique.</summary>
    static IEnumerable<string> CutInMenu(QuickMenu menu)
    {
        const double w = OverlayCanvas.MenuWidth;
        for (int page = 0; page <= Enum.GetValues<Section>().Length; page++)
        {
            menu.Open();
            while (menu.Index != page) menu.Key(0x28);
            menu.Key(0x0D);
            var lines = menu.Lines();
            foreach (var line in lines)
                if (Ui.Text(line.Text, 14.5, Ui.Paper, 1).Width > w - 60 - Ui.Text(line.Value, 13, Ui.Paper, 1).Width) yield return line.Text;
            for (int i = 0; i < lines.Count; i++, menu.Key(0x28))
            {
                if (Ui.Text(menu.Help, 12.5, Ui.Paper, 1, wrap: w - 40, lines: 99).Height > Ui.Text(menu.Help, 12.5, Ui.Paper, 1, wrap: w - 40, lines: OverlayCanvas.HelpLines).Height) yield return menu.Help;
                if (Ui.Text(menu.Hint, 11.5, Ui.Paper, 1).Width > w - 40) yield return menu.Hint;
            }
        }
    }

    static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T me) yield return me;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var t in All<T>(VisualTreeHelper.GetChild(root, i))) yield return t;
    }

    static T? Find<T>(DependencyObject root, bool self = false) where T : DependencyObject
    {
        if (self && root is T me) return me;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) return t;
            if (Find<T>(c) is { } deep) return deep;
        }
        return null;
    }

    static void Save(FrameworkElement e, string file, double scale = 1.25, Brush? back = null)
    {
        var area = new Rect(0, 0, e.ActualWidth + e.Margin.Left + e.Margin.Right, e.ActualHeight + e.Margin.Top + e.Margin.Bottom);
        var v = new DrawingVisual();
        using (var d = v.RenderOpen())
        {
            d.DrawRectangle(back ?? Ui.Ink, null, area);
            d.DrawRectangle(new VisualBrush(e) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area, ViewportUnits = BrushMappingMode.Absolute, Viewport = area, Stretch = Stretch.None }, null, area);
        }
        var bmp = new RenderTargetBitmap((int)(area.Width * scale), (int)(area.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(v);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
        using var f = File.Create(file);
        png.Save(f);
    }

    // ---- partie inventée -----------------------------------------------------------------

    static string Say(string french, string english) => Lang.English ? english : french;
    /// <summary>« Civil 3 » dans la langue choisie.</summary>
    static string Who(string label) => label.Split(' ') is [var word, var n] ? $"{T(word)} {n}" : T(label);

    static readonly (int X0, int Y0, int X1, int Y1)[] Ground =
    [
        (-8, 46, 78, 57), (-8, -4, 0, 46), (71, -4, 78, 46), // rue et ruelles
        (3, 22, 33, 43), (3, 16, 67, 20), (3, 3, 19, 14), (22, 3, 35, 14), (38, 3, 46, 14), (49, 3, 67, 14), (36, 23, 50, 43), (53, 23, 67, 43),
        (10, 20, 12, 22), (26, 20, 28, 22), (8, 14, 10, 16), (28, 14, 30, 16), (41, 14, 43, 16), (56, 14, 58, 16), (42, 20, 44, 23), (59, 20, 61, 23),
        (12, 43, 15, 46), (50, 32, 53, 34), (33, 34, 36, 36), (67, 7, 71, 9),
    ], Furniture =
    [
        (8, 27, 10, 38), (15, 27, 17, 38), (22, 27, 24, 38), (28, 30, 30, 40), (6, 5, 16, 7), (6, 10, 16, 12), (26, 6, 31, 8), (38, 8, 42, 9),
        (53, 5, 63, 11), (40, 28, 46, 31), (57, 30, 63, 32), (64, 36, 67, 40), (20, 50, 32, 54), (46, 49, 57, 53),
    ], Upstairs =
    [
        (3, 3, 30, 14), (33, 3, 50, 14), (3, 16, 52, 20), (3, 22, 24, 40), (27, 22, 50, 40), (14, 14, 16, 16), (40, 14, 42, 16), (12, 20, 14, 22), (36, 20, 38, 22),
    ];

    static MapPlan Building()
    {
        var cells = new Dictionary<(int, int, int), FloorCell>();
        void Fill((int X0, int Y0, int X1, int Y1) r, int z, bool on)
        {
            for (int x = r.X0; x < r.X1; x++)
                for (int y = r.Y0; y < r.Y1; y++)
                    if (on) cells[(x, y, z)] = new((short)(-y - 1), (short)x, (short)z); else cells.Remove((x, y, z));
        }
        foreach (var r in Ground) Fill(r, 0, true);
        foreach (var r in Furniture) Fill(r, 0, false);
        foreach (var r in Upstairs) Fill(r, 330, true);
        for (int i = 0; i < 12; i++) Fill((52 + i, 16, 53 + i, 18), 330 - (i + 1) * 25, true); // escalier
        var plan = new MapPlan("apercu") { Complete = true };
        plan.Add([.. cells.Values]);
        return plan;
    }

    static FVector At(double x, double y, double z = 0) => new(-y * MapPlan.Cell, x * MapPlan.Cell, z);

    static WorldSnapshot Raid()
    {
        Person P(int id, CharacterKind k, string label, double x, double y, double yaw, string weapon = "", PersonState state = PersonState.Free, double health = 1, bool alert = false, double z = 0, bool reported = false) =>
            new(id, k, Who(label), weapon, At(x, y, z + 90), yaw, 90, 36, health, state, alert, reported);
        DoorInfo D(int id, double x, double y, double yaw, bool locked = false, double open = 0, bool trapped = false, bool broken = false) => new(id, At(x, y), yaw, open, locked, broken, trapped);
        const CharacterKind S = CharacterKind.Suspect, C = CharacterKind.Civilian, Q = CharacterKind.Squad;
        var me = P(1, CharacterKind.Player, "Toi", 19.5, 41, 8, "SR-16");
        return new()
        {
            Scene = Scene.Mission, Map = "apercu", Title = "Gas Station", Generation = 1, IsHost = true, Playing = true, Elapsed = 754, Me = me,
            Camera = new(At(19.5, 41, 165), new() { Pitch = -4, Yaw = 8 }, 90, 16 / 9.0, false),
            People =
            [
                P(0x1001, S, "Suspect 1", 29, 11, 200, "AK-47"), P(0x1002, S, "Suspect 2", 44, 36, 250, "Glock 19", PersonState.Surrendered, 0.8),
                P(0x1003, S, "Suspect 3", 21, 24.5, 165, "MAC-10", alert: true, health: 0.3), P(0x1004, S, "Suspect 4", 13, 24, 90, state: PersonState.Arrested, reported: true),
                P(0x1005, S, "Suspect 5", 16, 30, 40, "M870", z: 330), P(0x1006, S, "Suspect 6", 65, 9, 0, state: PersonState.Dead, health: 0),
                P(0x2001, C, "Civil 1", 44, 11, 120), P(0x2002, C, "Civil 2", 47, 40, 300), P(0x2003, C, "Civil 3", 64, 27, 210), P(0x2004, C, "Civil 4", 26, 26, 20, state: PersonState.Arrested),
                P(0x4001, Q, "Rouge 1", 12, 40.5, -20, "MP5A3"), P(0x4002, Q, "Rouge 2", 26, 36, 30, "ARN-180"), P(0x4003, Q, "Bleu 1", 11, 18, 90, "SBR", health: 0.7), P(0x4004, Q, "Bleu 2", 8, 18.4, 90, "M4A1"),
            ],
            Doors =
            [
                D(0x3001, 11, 21, 0, open: 90), D(0x3002, 27, 21, 0), D(0x3003, 9, 15, 0, trapped: true), D(0x3004, 29, 15, 0), D(0x3005, 42, 15, 0, locked: true), D(0x3006, 57, 15, 0, locked: true),
                D(0x3007, 43, 21.5, 0, broken: true), D(0x3008, 60, 21.5, 0, locked: true, trapped: true), D(0x3009, 13.5, 44.5, 0, open: -90), D(0x300A, 51.5, 33, 90), D(0x300B, 34.5, 35, 90), D(0x300C, 69, 8, 90, locked: true),
                D(0x300D, 15, 15, 0) with { Position = At(15, 15, 330) }, D(0x300E, 37, 21, 0) with { Position = At(37, 21, 330) },
            ],
            Traps = [new(0x5001, At(9, 14.4, 100), T("Flashbang"), true), new(0x5002, At(60, 22.4, 100), T("Explosif"), true)],
            Evidence = [new(0x6001, At(23.5, 21, 5), "AK-47", true), new(0x6002, At(32, 12, 80), Say("Téléphone", "Phone"), false), new(0x6003, At(18.6, 25, 5), "Taurus Judge", true)],
            Objectives = [new(Say("Maîtriser tous les suspects", "Bring order to chaos"), 0), new(Say("Mettre tous les civils en sécurité", "Rescue all of the civilians"), 0), new(Say("Arrêter le gérant du garage", "Arrest the garage manager"), 1)],
        };
    }
}
