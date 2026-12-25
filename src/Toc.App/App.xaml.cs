using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Toc.App.Overlay;
using Toc.Core.Game;
using Toc.Core.Tools;

namespace Toc.App;

public partial class App : Application
{
    static Mutex? _single;
    GameSession? _session;
    ToolSettings? _settings;
    OverlayWindow? _overlay;
    readonly HotkeyWatcher _keys = new();
    DispatcherTimer? _save;

    /// <summary>Dossier des données : à côté de l'exe, ou dans AppData si l'outil a été installé ou si ce dossier est protégé.</summary>
    static string DataFolder()
    {
        string here = Path.GetDirectoryName(Environment.ProcessPath)!;
        bool installed = File.Exists(Path.Combine(here, "Uninstall.exe")); // une mise à jour remplace ce dossier
        if (!installed && Writable(here)) return here;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TOC");
        Directory.CreateDirectory(app);
        return app;
    }

    static bool Writable(string folder)
    {
        try
        {
            string probe = Path.Combine(folder, $".toc-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) =>
        {
            x.Handled = true;
            _session?.Say(T($"Erreur de l'interface : {x.Exception.Message}"));
            try { File.AppendAllText(Path.Combine(DataFolder(), "toc-erreurs.txt"), $"{DateTime.Now:s}\n{x.Exception}\n\n"); } catch (IOException) { }
        };

#if APERCU
        Lang.Use(Environment.GetEnvironmentVariable("TOC_LANGUE"));
        if (e.Args is ["--apercu", var output, .. var photo])
        {
            Preview.Run(this, output, photo.FirstOrDefault());
            return;
        }
        if (e.Args is ["--apercu-surcouche", var output2, .. var photo2])
        {
            Preview.RunOverlay(this, output2, photo2.FirstOrDefault());
            return;
        }
        // « --apercu-reel dossier [mods…] » : le vrai outil, branché sur le vrai jeu, mais avec sa fenêtre hors de l'écran
        if (e.Args is ["--apercu-reel", var output3, .. var mods]) _hidden = (output3, mods);
#endif

        string data = _hidden is { } h ? Path.Combine(h.Folder, "donnees") : DataFolder();
        Directory.CreateDirectory(data);
        _settings = ToolSettings.Load(Path.Combine(data, "toc-reglages.json"));
        Lang.Use(_settings.Language);

        _single = new Mutex(true, "TOC.ReadyOrNot", out bool first);
        if (!first && !e.Args.Contains("--admin"))
        {
            MessageBox.Show(T("TOC est déjà ouvert."), "TOC", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        if (_hidden is not null) _settings.ProtectAchievements = false; // simple lecture : le joueur est peut-être en train de jouer
        if (!GameInstall.IsGame(_settings.GameFolder)) _settings.GameFolder = GameInstall.Find() ?? "";
        _session = new GameSession(data) { ProtectAchievements = _settings.ProtectAchievements };
        _settings.Apply(_session.Mods);

        _save = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _save.Tick += (_, _) => { _save.Stop(); Store(); };
        foreach (var m in _session.Mods.All)
            m.PropertyChanged += (_, x) => { if (x.PropertyName is nameof(Mod.IsActive) or nameof(Mod.Value)) Dispatcher.BeginInvoke(() => { _save.Stop(); _save.Start(); }); };

        var backups = new SaveBackups(Path.Combine(data, "sauvegardes"));
        _session.LinkChanged += () => { if (_session.Link == Link.Connected && _settings.AutoBackup) Task.Run(() => CopySaves(backups)); };
        var window = new MainWindow(_session, _settings, backups, Changed);
        MainWindow = window;
#if APERCU
        if (_hidden is not null)
        {
            _settings.OverlayEnabled = false; // jamais rien sur l'écran du joueur
            (window.WindowStartupLocation, window.Left, window.Top, window.ShowInTaskbar, window.ShowActivated) = (WindowStartupLocation.Manual, -9000, 0, false, false);
        }
#endif
        window.Show();
        _overlay = new OverlayWindow(_session, _settings);
        Bind();
        _session.Polled += () => _keys.Poll(_session.GameInFront);
        _session.Start();
#if APERCU
        if (_hidden is { } shoot) Preview.RunReal(this, _session, window, shoot.Folder, shoot.Mods);
#endif
    }

    (string Folder, string[] Mods)? _hidden = null;

    /// <summary>Une mission terminée avec l'outil est enregistrée par le jeu : on garde de quoi revenir en arrière.</summary>
    void CopySaves(SaveBackups backups)
    {
        try { if (backups.Auto() is not null) _session?.Say(T("Sauvegardes copiées")); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or OperationCanceledException) { _session?.Say(T($"Sauvegardes non copiées : {x.Message}")); }
    }

    void Store()
    {
        if (_settings is null || _session is null) return;
        _settings.Capture(_session.Mods);
        _settings.Save();
    }

    void Changed()
    {
        Store();
        if (_session is not null && _settings is not null) _session.ProtectAchievements = _settings.ProtectAchievements;
        Bind();
        _overlay?.SettingsChanged();
    }

    /// <summary>Attribue les raccourcis : mods, menu rapide et arrêt d'urgence.</summary>
    void Bind()
    {
        if (_session is null || _settings is null || _overlay is null) return;
        var keys = _session.Mods.All.Where(m => m.Hotkey.Length > 0).Select(m => (m.Hotkey, (Action)(() => _overlay.Trigger(m)))).ToList();
        keys.Add((_settings.PanicKey, () => StopEverything(_session)));
        keys.Add((_settings.MenuKey, () => _overlay.ToggleMenu()));
        _keys.Bind(keys);
    }

    public static void StopEverything(GameSession session)
    {
        foreach (var m in session.Mods.All) m.Reset();
        session.Say(T("Tous les mods sont coupés"));
    }

    public static void RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--admin") { UseShellExecute = true, Verb = "runas" });
            Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception) { /* le joueur a refusé */ }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Store();
        _overlay?.Close();
        _session?.Dispose(); // remet les valeurs du jeu avant de partir
        base.OnExit(e);
    }
}
