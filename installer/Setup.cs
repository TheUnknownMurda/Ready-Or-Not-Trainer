using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

[assembly: AssemblyTitle("Ready or Not Trainer (TOC) Setup")]
[assembly: AssemblyProduct("Ready or Not Trainer (TOC)")]
[assembly: AssemblyDescription("Per-user installer, no administrator rights needed")]
[assembly: AssemblyVersion(Build.Version)]
[assembly: AssemblyFileVersion(Build.Version)]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

/// <summary>
/// Installateur et désinstallateur de TOC, pour .NET Framework 4.8, présent d'office dans Windows 10 et 11.
/// Avec les fichiers de l'outil à l'intérieur, il installe ; sans eux, c'est Uninstall.exe.
///
///   /S            sans fenêtre        /D=dossier    autre dossier       /NODESKTOP   pas de raccourci sur le bureau
///   /DATA         désinstaller aussi les réglages et les copies de sauvegardes      /LANG=fr|en
/// </summary>
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var o = new Options(args);
        try
        {
            if (!Package.IsInstaller && o.From is null) return Package.MoveToTemp(args);
            if (o.Silent) return Silent(o);
            new Application().Run(new Screen(o).Window);
            return 0;
        }
        catch (Exception e)
        {
            if (o.Silent) Console.Error.WriteLine(e.Message);
            else MessageBox.Show(e.Message, Package.Product, MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    static int Silent(Options o)
    {
        if (Package.IsRunning(o.Folder)) { Console.Error.WriteLine("TOC is running."); return 2; }
        if (Package.IsInstaller) Package.Install(o.Folder, o.Desktop && Package.WantsDesktopLink, null);
        else Package.Uninstall(o.Folder, o.Data, null);
        return 0;
    }
}

sealed class Options
{
    public readonly bool Silent, Desktop = true, Data;
    public readonly string From;
    public string Folder;

    public Options(string[] args)
    {
        foreach (string a in args)
        {
            if (a.Equals("/S", StringComparison.OrdinalIgnoreCase)) Silent = true;
            else if (a.Equals("/NODESKTOP", StringComparison.OrdinalIgnoreCase)) Desktop = false;
            else if (a.Equals("/DATA", StringComparison.OrdinalIgnoreCase)) Data = true;
            else if (a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase)) Folder = Path.GetFullPath(a.Substring(3).Trim('"'));
            else if (a.StartsWith("/FROM=", StringComparison.OrdinalIgnoreCase)) From = Path.GetFullPath(a.Substring(6).Trim('"'));
            else if (a.StartsWith("/LANG=", StringComparison.OrdinalIgnoreCase)) Text.French = a.EndsWith("fr", StringComparison.OrdinalIgnoreCase);
        }
        Folder = Folder ?? From ?? (Package.IsInstaller ? Package.Installed() ?? Package.DefaultFolder : AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
    }
}

/// <summary>Français si Windows est en français, anglais sinon.</summary>
static class Text
{
    public static bool French = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
    public static string Of(string fr, string en) => French ? fr : en;
}

static class Package
{
    public const string Product = "Ready or Not Trainer (TOC)";
    const string RegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ReadyOrNotTrainer";
    const string Uninstaller = "Uninstall.exe", FileList = "files.txt", Payload = "app.zip";

    static readonly Assembly Me = Assembly.GetExecutingAssembly();
    static readonly string LocalData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static bool IsInstaller => Me.GetManifestResourceNames().Contains(Payload);
    public static string DefaultFolder => Path.Combine(LocalData, "Programs", "Ready or Not Trainer");
    static string DataFolder => Path.Combine(LocalData, "TOC");
    static string StartMenu => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Product + ".lnk");
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Product + ".lnk");
    public static string Exe(string folder) => Path.Combine(folder, "TOC.exe");

    /// <summary>Dossier d'une installation existante, ou rien.</summary>
    public static string Installed()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(RegistryKey))
            return key?.GetValue("InstallLocation") is string at && File.Exists(Exe(at)) ? at : null;
    }

    /// <summary>Oui pour une première installation ; une mise à jour ne remet pas un raccourci que le joueur a retiré.</summary>
    public static bool WantsDesktopLink => Installed() is null || File.Exists(DesktopLink);

    /// <summary>L'outil installé dans ce dossier est-il ouvert ? Ses fichiers ne pourraient pas être remplacés.</summary>
    public static bool IsRunning(string folder)
    {
        foreach (var p in Process.GetProcessesByName("TOC"))
            using (p)
                try { if (string.Equals(p.MainModule.FileName, Exe(folder), StringComparison.OrdinalIgnoreCase)) return true; }
                catch (System.ComponentModel.Win32Exception) { return File.Exists(Exe(folder)); } // ouvert en administrateur
                catch (InvalidOperationException) { /* il vient de se fermer */ }
        return false;
    }

    /// <summary>Un dossier choisi à la main peut contenir autre chose : on s'installe alors dans un sous-dossier.</summary>
    public static string Own(string folder) =>
        !Directory.Exists(folder) || File.Exists(Path.Combine(folder, FileList)) || !Directory.EnumerateFileSystemEntries(folder).Any() ? folder : Path.Combine(folder, "Ready or Not Trainer");

    public static void Install(string folder, bool desktop, Action<double> progress)
    {
        string root = Path.GetFullPath(folder).TrimEnd('\\');
        Directory.CreateDirectory(root);
        string list = Path.Combine(root, FileList);
        var before = File.Exists(list) ? File.ReadAllLines(list) : new string[0];
        var now = new List<string>();
        long size = 0;

        using (var stream = Me.GetManifestResourceStream(Payload))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            double total = zip.Entries.Sum(e => e.Length);
            foreach (var entry in zip.Entries)
            {
                string to = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!to.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(entry.FullName);
                if (entry.Name.Length == 0) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                entry.ExtractToFile(to, true);
                now.Add(to.Substring(root.Length + 1));
                size += entry.Length;
                progress?.Invoke(size / total);
            }
        }
        var gone = Inside(root, before).Except(now, StringComparer.OrdinalIgnoreCase).ToArray(); // restes de la version d'avant
        foreach (string old in gone) Delete(Path.Combine(root, old));
        RemoveEmptyFolders(root, gone);
        File.WriteAllLines(list, now);

        Link(StartMenu, Exe(root));
        if (desktop) Link(DesktopLink, Exe(root));
        using (var key = Registry.CurrentUser.CreateSubKey(RegistryKey))
        {
            key.SetValue("DisplayName", Product);
            key.SetValue("DisplayVersion", Build.Version);
            key.SetValue("DisplayIcon", Exe(root));
            key.SetValue("Publisher", Build.Publisher);
            key.SetValue("URLInfoAbout", Build.Home);
            key.SetValue("InstallLocation", root);
            key.SetValue("UninstallString", "\"" + Path.Combine(root, Uninstaller) + "\"");
            key.SetValue("QuietUninstallString", "\"" + Path.Combine(root, Uninstaller) + "\" /S");
            key.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    /// <summary>N'efface que les fichiers installés : un fichier ajouté par le joueur dans ce dossier y reste.</summary>
    public static void Uninstall(string folder, bool data, Action<double> progress)
    {
        string list = Path.Combine(folder, FileList);
        if (!File.Exists(list)) throw new FileNotFoundException(Text.Of("Aucune installation de TOC dans ce dossier : ", "TOC is not installed in this folder: ") + folder);
        var files = Inside(folder, File.ReadAllLines(list)).ToArray();
        string known = Installed(); // une autre copie, installée ailleurs, garde ses raccourcis
        for (int i = 0; i < files.Length; i++)
        {
            Delete(Path.Combine(folder, files[i]));
            progress?.Invoke((i + 1.0) / files.Length);
        }
        Delete(list);
        RemoveEmptyFolders(folder, files);
        RemoveIfEmpty(folder);
        if (known is null || string.Equals(Path.GetFullPath(known).TrimEnd('\\'), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            Delete(StartMenu);
            Delete(DesktopLink);
            Registry.CurrentUser.DeleteSubKeyTree(RegistryKey, false);
        }
        if (data && Directory.Exists(DataFolder)) // vers la corbeille : il y a des copies de sauvegardes dedans
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(DataFolder, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }

    /// <summary>Un programme ne peut pas effacer son propre fichier : la désinstallation se fait depuis une copie temporaire.</summary>
    public static int MoveToTemp(string[] args)
    {
        string copy = Path.Combine(Path.GetTempPath(), "toc-uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
        File.Copy(Me.Location, copy);
        string from = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        Process.Start(new ProcessStartInfo(copy, string.Join(" ", args.Concat(new[] { "/FROM=\"" + from + "\"" }))) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        return 0;
    }

    /// <summary>Écarte de la liste ce qui mènerait hors du dossier de l'outil.</summary>
    static IEnumerable<string> Inside(string root, IEnumerable<string> files)
    {
        string start = Path.GetFullPath(root).TrimEnd('\\') + "\\";
        return files.Where(f => f.Length > 0 && Path.GetFullPath(Path.Combine(start, f)).StartsWith(start, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Insiste un peu : le désinstallateur d'origine se ferme à peine, et un antivirus peut relire un fichier.</summary>
    static void Delete(string file)
    {
        for (int left = 20; ; left--)
            try { File.Delete(file); return; }
            catch (DirectoryNotFoundException) { return; }
            catch (Exception e) when (left > 0 && (e is IOException || e is UnauthorizedAccessException)) { Thread.Sleep(100); }
    }

    static void RemoveEmptyFolders(string root, IEnumerable<string> files)
    {
        foreach (string dir in files.Select(Path.GetDirectoryName).Where(d => d.Length > 0).Distinct().OrderByDescending(d => d.Length)) RemoveIfEmpty(Path.Combine(root, dir));
    }

    static void RemoveIfEmpty(string dir)
    {
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
        catch (IOException) { }
    }

    static void Link(string at, string target)
    {
        var link = (IShellLink)new ShellLink();
        link.SetPath(target);
        link.SetWorkingDirectory(Path.GetDirectoryName(target));
        link.SetIconLocation(target, 0);
        link.SetDescription("Ready or Not Trainer");
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(at, true);
        Marshal.FinalReleaseComObject(link);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLink
    {
        void GetPath(IntPtr a, int b, IntPtr c, uint d);
        void GetIDList(out IntPtr a);
        void SetIDList(IntPtr a);
        void GetDescription(IntPtr a, int b);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory(IntPtr a, int b);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(IntPtr a, int b);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short a);
        void SetHotkey(short a);
        void GetShowCmd(out int a);
        void SetShowCmd(int a);
        void GetIconLocation(IntPtr a, int b, out int c);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint a);
        void Resolve(IntPtr a, uint b);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}

/// <summary>L'unique fenêtre : un titre, deux choix, un bouton.</summary>
sealed class Screen
{
    public readonly Window Window;
    readonly Options _o;
    readonly TextBlock _head, _sub, _folder, _note;
    readonly CheckBox _first, _second;
    readonly Button _go, _change;
    readonly ProgressBar _progress;
    readonly FrameworkElement _choices;
    readonly bool _install = Package.IsInstaller;
    bool _busy, _done;

    public Screen(Options o)
    {
        _o = o;
        using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("setup.xaml")) Window = (Window)XamlReader.Load(xaml);
        T Get<T>(string name) => (T)Window.FindName(name);
        _head = Get<TextBlock>("Head"); _sub = Get<TextBlock>("Sub"); _folder = Get<TextBlock>("Folder"); _note = Get<TextBlock>("Note");
        _first = Get<CheckBox>("First"); _second = Get<CheckBox>("Second"); _go = Get<Button>("Go"); _change = Get<Button>("Change");
        _progress = Get<ProgressBar>("Progress"); _choices = Get<FrameworkElement>("Choices");
        using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("toc.ico")) Window.Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Window.Title = _install ? Text.Of("Installation de Ready or Not Trainer", "Ready or Not Trainer Setup") : Text.Of("Désinstallation de Ready or Not Trainer", "Uninstall Ready or Not Trainer");

        bool update = _install && Package.Installed() != null;
        if (_install)
        {
            _head.Text = update ? Text.Of("Mettre à jour TOC", "Update TOC") : Text.Of("Installer TOC", "Install TOC");
            _sub.Text = update ? Text.Of("Tes réglages et tes copies de sauvegardes sont conservés.", "Your settings and save backups are kept.")
                : Text.Of("Le trainer pour Ready or Not. Tout est inclus, rien d'autre à installer.", "The Ready or Not trainer. Everything is included, nothing else to install.");
            _first.Content = Text.Of("Ajouter un raccourci sur le bureau", "Add a desktop shortcut");
            _second.Content = Text.Of("Ouvrir TOC à la fin", "Open TOC when finished");
            _change.Content = Text.Of("Changer", "Change");
            _go.Content = update ? Text.Of("Mettre à jour", "Update") : Text.Of("Installer", "Install");
            _first.IsChecked = o.Desktop && Package.WantsDesktopLink;
            _folder.Text = o.Folder;
            _change.Visibility = update ? Visibility.Collapsed : Visibility.Visible;
            _change.Click += (_, __) => { if (FolderPicker.Ask(new WindowInteropHelper(Window).Handle, _o.Folder) is string dir) _folder.Text = _o.Folder = Package.Own(dir); };
        }
        else
        {
            _head.Text = Text.Of("Désinstaller TOC", "Uninstall TOC");
            _sub.Text = Text.Of("Le jeu et ta progression ne sont pas touchés.", "The game and your progress are left untouched.");
            _first.Content = Text.Of("Supprimer aussi mes réglages et mes copies de sauvegardes", "Also delete my settings and save backups");
            _first.IsChecked = o.Data;
            _second.Visibility = _change.Visibility = Visibility.Collapsed;
            _folder.Text = o.Folder;
            _go.Content = Text.Of("Désinstaller", "Uninstall");
        }
        _folder.ToolTip = _folder.Text;
        _go.Click += async (_, __) => await Next();
        Window.Closing += (_, e) => e.Cancel = _busy; // pas d'installation à moitié faite
        Window.SourceInitialized += (_, __) =>
        {
            var h = new WindowInteropHelper(Window).Handle;
            int dark = 1, color = 0x241A10; // barre de titre assortie, quand Windows sait le faire
            DwmSetWindowAttribute(h, 20, ref dark, 4);
            DwmSetWindowAttribute(h, 35, ref color, 4);
        };
    }

    async Task Next()
    {
        if (_done) { Window.Close(); return; }
        _note.Text = "";
        if (Package.IsRunning(_o.Folder)) { _note.Text = Text.Of("TOC est ouvert. Ferme-le, puis recommence.", "TOC is open. Close it, then try again."); return; }

        bool first = _first.IsChecked == true, launch = _install && _second.IsChecked == true;
        (_busy, _go.IsEnabled) = (true, false);
        _go.Visibility = _choices.Visibility = Visibility.Collapsed;
        _progress.Visibility = Visibility.Visible;
        (string head, string sub) = (_head.Text, _sub.Text);
        (_head.Text, _sub.Text) = (_install ? Text.Of("Installation en cours", "Installing") : Text.Of("Désinstallation en cours", "Uninstalling"), "");
        void Step(double p) => Window.Dispatcher.BeginInvoke(new Action(() => _progress.Value = p));
        try
        {
            await Task.Run(() => { if (_install) Package.Install(_o.Folder, first, Step); else Package.Uninstall(_o.Folder, first, Step); });
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is COMException)
        {
            (_head.Text, _sub.Text, _busy) = (head, sub, false);
            _progress.Visibility = Visibility.Collapsed;
            _go.Visibility = _choices.Visibility = Visibility.Visible;
            _go.IsEnabled = true;
            _go.Content = Text.Of("Réessayer", "Try again");
            _note.Text = e is InvalidDataException ? Text.Of("Le fichier d'installation est abîmé. Télécharge-le à nouveau.", "The setup file is damaged. Download it again.") : e.Message;
            return;
        }
        (_busy, _done) = (false, true);
        if (launch)
        {
            Process.Start(new ProcessStartInfo(Package.Exe(_o.Folder)) { WorkingDirectory = _o.Folder, UseShellExecute = true });
            Window.Close();
            return;
        }
        _progress.Visibility = Visibility.Collapsed;
        _head.Text = _install ? Text.Of("TOC est installé", "TOC is installed") : Text.Of("TOC est désinstallé", "TOC has been uninstalled");
        _sub.Text = _install ? Text.Of("Il est dans le menu Démarrer sous « " + Package.Product + " ».", "Find it in the Start menu as “" + Package.Product + "”.") : "";
        _go.Content = Text.Of("Fermer", "Close");
        _go.Visibility = Visibility.Visible;
        _go.IsEnabled = true;
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
}

/// <summary>La fenêtre « Choisir un dossier » de Windows.</summary>
static class FolderPicker
{
    public static string Ask(IntPtr owner, string start)
    {
        var d = (IFileOpenDialog)new FileOpenDialog();
        try
        {
            d.GetOptions(out uint options);
            d.SetOptions(options | 0x20 /*dossiers*/ | 0x40 /*du disque*/);
            if (d.Show(owner) != 0) return null;
            d.GetResult(out IShellItem item);
            item.GetDisplayName(0x80058000, out string path);
            return path;
        }
        finally { Marshal.FinalReleaseComObject(d); }
    }

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")] class FileOpenDialog { }
    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(); void SetFolder(); void GetFolder(); void GetCurrentSelection(); void SetFileName(); void GetFileName(); void SetTitle(); void SetOkButtonLabel(); void SetFileNameLabel();
        void GetResult(out IShellItem item);
    }
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(); void GetParent();
        void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }
}
