using System.Globalization;
using Toc.Core.Memory;

namespace Toc.Core.Tools;

/// <param name="Label">Vient du nom du dossier, donc toujours en français pour les copies faites par l'outil.</param>
public sealed record SaveBackup(string Folder, DateTime When, string Label, int Files, long Size);

/// <summary>Copies de sécurité des sauvegardes du jeu (campagne Commandant, progression, équipements).</summary>
/// <param name="folder">Où ranger les copies.</param>
/// <param name="saves">Dossier des sauvegardes du jeu ; celui du joueur par défaut.</param>
public sealed class SaveBackups(string folder, string? saves = null)
{
    const string Stamp = "yyyy-MM-dd_HH-mm-ss";
    public const string AutoLabel = "Copie automatique";

    readonly string _saves = saves ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReadyOrNot", "Saved", "SaveGames");

    public string Folder => folder;

    public List<SaveBackup> List()
    {
        if (!Directory.Exists(folder)) return [];
        var res = new List<SaveBackup>();
        foreach (string dir in Directory.EnumerateDirectories(folder))
        {
            string name = Path.GetFileName(dir);
            if (name.Length < Stamp.Length || !DateTime.TryParseExact(name[..Stamp.Length], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) continue;
            var files = new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories);
            res.Add(new(dir, when, name.Length > Stamp.Length + 1 ? name[(Stamp.Length + 1)..] : N("Copie manuelle"), files.Length, files.Sum(f => f.Length)));
        }
        return [.. res.OrderByDescending(b => b.When)];
    }

    public SaveBackup Create(string label = "")
    {
        if (!Directory.Exists(_saves)) throw new IOException(T("Le jeu n'a encore aucune sauvegarde sur ce PC."));
        string name = DateTime.Now.ToString(Stamp, CultureInfo.InvariantCulture) + (label.Length > 0 ? " " + label : "");
        string to = Path.Combine(folder, name);
        Copy(_saves, to);
        return List().First(b => b.Folder == to);
    }

    /// <summary>
    /// Copie faite toute seule quand l'outil trouve le jeu. Rien si les sauvegardes n'ont pas bougé depuis la dernière copie.
    /// Seules les plus récentes de ces copies sont gardées ; celles faites à la main ne sont jamais touchées.
    /// </summary>
    public SaveBackup? Auto(int keep = 10, Action<SaveBackup>? remove = null)
    {
        if (!Directory.Exists(_saves) || List().FirstOrDefault() is { } last && Same(last.Folder, _saves)) return null;
        var made = Create(AutoLabel);
        foreach (var old in List().Where(b => b.Label == AutoLabel).Skip(keep)) (remove ?? Remove)(old);
        return made;
    }

    static bool Same(string a, string b)
    {
        static HashSet<(string, long, DateTime)> Files(string dir) =>
            [.. new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Select(f => (Path.GetRelativePath(dir, f.FullName), f.Length, f.LastWriteTimeUtc))];
        return Files(a).SetEquals(Files(b));
    }

    /// <summary>Remet une copie en place, après avoir mis de côté les sauvegardes actuelles.</summary>
    public void Restore(SaveBackup backup)
    {
        if (GameProcess.FindProcess() is not null) throw new IOException(T("Ferme d'abord le jeu : il réécrirait ses sauvegardes par-dessus."));
        if (Directory.Exists(_saves)) Create(N("Avant restauration"));
        Copy(backup.Folder, _saves);
    }

    public static void Remove(SaveBackup backup) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(backup.Folder, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

    static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, true);
        }
    }
}
