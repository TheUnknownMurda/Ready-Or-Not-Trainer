using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Toc.Core.Tools;

/// <summary>Un mod du jeu installé : un .pak et ses fichiers associés (.ucas, .utoc, .sig).</summary>
public sealed record PakMod(string Name, string Folder, long Size, DateTime Added, bool Enabled, IReadOnlyList<string> Files);

/// <summary>Installe, active et désactive les mods .pak dans le dossier « ~mods » du jeu.</summary>
public sealed partial class PakManager(string gameFolder)
{
    static readonly string[] Parts = [".pak", ".ucas", ".utoc", ".sig"];
    const string OffSuffix = ".off";

    public string PaksFolder => Path.Combine(gameFolder, "ReadyOrNot", "Content", "Paks");
    public string ModsFolder => Path.Combine(PaksFolder, "~mods");

    public List<PakMod> List()
    {
        var files = new List<string>();
        if (Directory.Exists(PaksFolder)) files.AddRange(Directory.EnumerateFiles(PaksFolder).Where(f => !Official().IsMatch(Path.GetFileName(f))));
        if (Directory.Exists(ModsFolder)) files.AddRange(Directory.EnumerateFiles(ModsFolder, "*", SearchOption.AllDirectories));
        return [.. files.Where(IsPart).GroupBy(Key, StringComparer.OrdinalIgnoreCase).Select(Describe)
            .Where(m => m is not null).Select(m => m!).OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    static string Strip(string file) => file.EndsWith(OffSuffix, StringComparison.OrdinalIgnoreCase) ? file[..^OffSuffix.Length] : file;
    static bool IsPart(string file) => Parts.Contains(Path.GetExtension(Strip(file)).ToLowerInvariant());
    static string Key(string file) => Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(Strip(file)));

    static PakMod? Describe(IGrouping<string, string> g)
    {
        string? pak = g.FirstOrDefault(f => Strip(f).EndsWith(".pak", StringComparison.OrdinalIgnoreCase));
        if (pak is null) return null;
        var info = g.Select(f => new FileInfo(f)).ToList();
        return new(Path.GetFileName(g.Key), Path.GetDirectoryName(g.Key)!, info.Sum(f => f.Length), info.Max(f => f.CreationTime),
            !pak.EndsWith(OffSuffix, StringComparison.OrdinalIgnoreCase), [.. g]);
    }

    /// <summary>Active ou désactive un mod en renommant ses fichiers. Le jeu doit être fermé.</summary>
    public void SetEnabled(PakMod mod, bool on)
    {
        foreach (string f in mod.Files)
        {
            string target = on ? Strip(f) : Strip(f) + OffSuffix;
            if (!target.Equals(f, StringComparison.OrdinalIgnoreCase)) File.Move(f, target);
        }
    }

    /// <summary>Envoie les fichiers d'un mod à la corbeille.</summary>
    public static void Remove(PakMod mod)
    {
        foreach (string f in mod.Files)
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }

    /// <summary>
    /// Installe des .pak ou des archives (.zip, .7z, .rar). Retourne le nombre de mods installés ;
    /// un mod déjà présent n'est jamais écrasé.
    /// </summary>
    public (int Installed, List<string> Problems) Install(IEnumerable<string> sources)
    {
        int count = 0;
        var problems = new List<string>();
        foreach (string source in sources)
        {
            string ext = Path.GetExtension(source).ToLowerInvariant();
            string? temp = null;
            try
            {
                IEnumerable<string> files;
                if (ext == ".pak")
                {
                    string stem = Path.Combine(Path.GetDirectoryName(source)!, Path.GetFileNameWithoutExtension(source));
                    files = Parts.Select(p => stem + p).Where(File.Exists);
                }
                else if (ext is ".zip" or ".7z" or ".rar")
                {
                    temp = Path.Combine(Path.GetTempPath(), "toc-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(temp);
                    Extract(source, temp, ext);
                    files = Directory.EnumerateFiles(temp, "*", SearchOption.AllDirectories).Where(IsPart);
                }
                else
                {
                    problems.Add(T($"{Path.GetFileName(source)} n'est pas un mod (.pak, .zip, .7z ou .rar)."));
                    continue;
                }
                var list = files.ToList();
                int paks = list.Count(f => f.EndsWith(".pak", StringComparison.OrdinalIgnoreCase));
                if (paks == 0) { problems.Add(T($"{Path.GetFileName(source)} ne contient aucun fichier .pak.")); continue; }
                Directory.CreateDirectory(ModsFolder);
                var clash = list.Select(f => Path.Combine(ModsFolder, Path.GetFileName(f))).FirstOrDefault(t => File.Exists(t) || File.Exists(t + OffSuffix));
                if (clash is not null) { problems.Add(T($"{Path.GetFileNameWithoutExtension(clash)} est déjà installé.")); continue; }
                foreach (string f in list) File.Copy(f, Path.Combine(ModsFolder, Path.GetFileName(f)));
                count += paks;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
            {
                problems.Add(T($"{Path.GetFileName(source)} : {e.Message}"));
            }
            finally
            {
                if (temp is not null) try { Directory.Delete(temp, true); } catch (IOException) { }
            }
        }
        return (count, problems);
    }

    static void Extract(string archive, string to, string ext)
    {
        if (ext == ".zip")
        {
            ZipFile.ExtractToDirectory(archive, to);
            return;
        }
        // Windows 11 sait lire les .7z et .rar avec son propre outil « tar »
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe")) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true };
        foreach (string a in new[] { "-xf", archive, "-C", to }) start.ArgumentList.Add(a);
        using var p = Process.Start(start) ?? throw new InvalidOperationException(T("extraction impossible."));
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException(T("Windows n'a pas pu ouvrir cette archive. Extrais-la à la main puis dépose le .pak."));
    }

    [GeneratedRegex(@"^pakchunk\d+(optional)?-Windows(_\d+_P)?\.(pak|ucas|utoc|sig)$|^global\.(ucas|utoc)$", RegexOptions.IgnoreCase)]
    private static partial Regex Official();
}
