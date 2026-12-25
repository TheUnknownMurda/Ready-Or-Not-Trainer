using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Toc.Core.Tools;

/// <summary>Retrouve l'installation du jeu à partir des bibliothèques Steam.</summary>
public static partial class GameInstall
{
    const string AppId = "1144200";

    /// <summary>Dossier du jeu (celui qui contient « ReadyOrNot\Content\Paks »), ou null.</summary>
    public static string? Find()
    {
        foreach (string library in Libraries())
        {
            string manifest = Path.Combine(library, "steamapps", $"appmanifest_{AppId}.acf");
            if (!File.Exists(manifest)) continue;
            string dir = InstallDir().Match(File.ReadAllText(manifest)) is { Success: true } m ? m.Groups[1].Value : "Ready Or Not";
            string full = Path.Combine(library, "steamapps", "common", dir);
            if (IsGame(full)) return full;
        }
        return null;
    }

    public static bool IsGame(string? folder) => folder is not null && Directory.Exists(Path.Combine(folder, "ReadyOrNot", "Content", "Paks"));

    static IEnumerable<string> Libraries()
    {
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steam) yield break;
        steam = steam.Replace('/', '\\');
        yield return steam;
        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        foreach (Match m in LibraryPath().Matches(File.ReadAllText(vdf))) yield return m.Groups[1].Value.Replace(@"\\", @"\");
    }

    /// <summary>Lance le jeu par Steam, comme un clic sur « Jouer ».</summary>
    public static void Launch() => Process.Start(new ProcessStartInfo($"steam://rungameid/{AppId}") { UseShellExecute = true });

    [GeneratedRegex("\"installdir\"\\s+\"([^\"]+)\"")]
    private static partial Regex InstallDir();
    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex LibraryPath();
}
