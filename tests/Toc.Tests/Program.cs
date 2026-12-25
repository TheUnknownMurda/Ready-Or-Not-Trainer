// Contrôle de tout ce qui ne demande pas le jeu : dotnet run --project tests/Toc.Tests
using System.IO.Compression;
using Toc.Core;
using Toc.Core.Game;
using Toc.Core.Tools;
using Toc.Core.Unreal;

Console.OutputEncoding = System.Text.Encoding.UTF8;
string source = AppContext.BaseDirectory;
while (!Directory.Exists(Path.Combine(source, "src", "Toc.Core"))) source = Path.GetDirectoryName(source)!;
var written = Texts.Read(source);
if (args is ["--textes"]) // les textes qui n'ont pas encore de traduction, à ajouter dans Langues/en.json
{
    var plain = new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    foreach (string t in Texts.Needed(written).Where(t => !Lang.Translations.ContainsKey(t))) Console.WriteLine($"  {System.Text.Json.JsonSerializer.Serialize(t, plain)}: \"\",");
    return 0;
}
if (args is ["--liste"]) // la liste des mods, pour la documentation
{
    foreach (var m in ModCatalog.Build()) Console.WriteLine($"{m.Section}\t{m.Id}\t{m.Kind}\t{m.Name}\t{m.Help}");
    return 0;
}

int ok = 0, bad = 0;
void Check(string what, bool good, string detail = "")
{
    if (good) ok++;
    else { bad++; Console.WriteLine($"ÉCHEC  {what}{(detail.Length > 0 ? $" : {detail}" : "")}"); }
}
void Same<T>(string what, T got, T want) => Check(what, EqualityComparer<T>.Default.Equals(got, want), $"obtenu {got}, attendu {want}");
void Near(string what, double got, double want, double tolerance = 1e-6) => Check(what, Math.Abs(got - want) <= tolerance, $"obtenu {got}, attendu {want}");

string root = Path.Combine(AppContext.BaseDirectory, "essai");
if (Directory.Exists(root)) Directory.Delete(root, true);
Directory.CreateDirectory(root);

// ---- catalogue ---------------------------------------------------------------------------
var engine = new ModEngine(ModCatalog.Build());
Check("catalogue rempli", engine.All.Count > 80, $"{engine.All.Count}");
Same("identifiants uniques", engine.All.Select(m => m.Id).Distinct().Count(), engine.All.Count);
Same("noms uniques", engine.All.Select(m => m.Name).Distinct().Count(), engine.All.Count);
foreach (var m in engine.All)
{
    Check($"{m.Id} : a un groupe", m.Part.Length > 0);
    Check($"{m.Id} : aide en phrase", m.Help.EndsWith('.') && char.IsUpper(m.Help[0]) || char.IsDigit(m.Help[0]), m.Help);
    Check($"{m.Id} : pas de tiret long", !(m.Name + m.Help + m.Warning).Contains('—'));
    if (m.Kind == ModKind.Slider)
    {
        Check($"{m.Id} : bornes", m.Min <= m.Neutral && m.Neutral <= m.Max && m.Step > 0 && m.Min < m.Max);
        Check($"{m.Id} : valeur du raccourci", double.IsNaN(m.Preset) || m.Preset >= m.Min && m.Preset <= m.Max && m.Preset != m.Neutral);
        m.Switch();
        Check($"{m.Id} : le raccourci l'active", m.IsActive);
        double on = m.Value;
        m.Switch();
        Check($"{m.Id} : le raccourci le coupe", !m.IsActive);
        m.Switch();
        Near($"{m.Id} : retrouve sa valeur", m.Value, on);
        m.Reset();
        for (double v = m.Min; v <= m.Max; v += m.Step) { m.Value = v; Near($"{m.Id} : pas de {m.Step}", m.Value, v, 1e-3); }
        m.Reset();
    }
}
var sections = engine.All.Select(m => m.Section).ToList();
foreach (var g in engine.All.GroupBy(m => (m.Section, m.Part)))
{
    var at = engine.All.Select((m, i) => (m, i)).Where(p => (p.m.Section, p.m.Part) == g.Key).Select(p => p.i).ToList();
    Same($"« {g.Key.Part} » d'un seul tenant", at[^1] - at[0] + 1, at.Count);
}
foreach (var g in engine.All.Where(m => m.Group is not null).GroupBy(m => m.Group))
{
    var list = g.ToList();
    Check($"groupe {g.Key} : plusieurs mods", list.Count > 1);
    foreach (var m in list) { if (!m.IsActive) m.Switch(); Same($"groupe {g.Key} : seul {m.Id} actif", list.Count(x => x.IsActive), 1); }
    foreach (var m in list) m.Reset();
}
Check("favoris de départ connus", new ToolSettings().Favorites.All(id => engine.Find(id) is not null), string.Join(" ", new ToolSettings().Favorites.Where(id => engine.Find(id) is null)));

// ---- raccourcis ----------------------------------------------------------------------------
int keys = 0;
for (int vk = 1; vk < 256; vk++)
{
    if (!KeyChord.Supported(vk)) continue;
    keys++;
    for (int mask = 0; mask < 8; mask++)
    {
        var c = new KeyChord(vk, (mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0);
        Same($"touche {vk:X2}/{mask}", KeyChord.Parse(c.ToString()), c);
    }
}
Check("touches prises en charge", keys > 90, $"{keys}");
Same("touche inconnue", KeyChord.Parse("n'importe quoi"), null);
Same("casse ignorée", KeyChord.Parse("ctrl+f3"), new KeyChord(0x72, true, false, false));
var defaults = new ToolSettings();
Check("touches par défaut", KeyChord.Parse(defaults.MenuKey) is not null && KeyChord.Parse(defaults.PanicKey) is not null);

// ---- plan --------------------------------------------------------------------------------------
static List<FloorCell> Rect(int x0, int y0, int x1, int y1, int z = 0)
{
    var l = new List<FloorCell>();
    for (int x = x0; x < x1; x++) for (int y = y0; y < y1; y++) l.Add(new((short)x, (short)y, (short)z));
    return l;
}
static double Area(IReadOnlyList<(double X, double Y)> p)
{
    double a = 0;
    for (int i = 0; i < p.Count; i++) { var q = p[(i + 1) % p.Count]; a += p[i].X * q.Y - q.X * p[i].Y; }
    return a / 2;
}
var one = PlanShape.Build(Rect(0, 0, 12, 7));
Same("rectangle : un étage", one.Count, 1);
Same("rectangle : un contour", one[0].Loops.Count, 1);
Same("rectangle : quatre coins", one[0].Loops[0].Count, 4);
Near("rectangle : surface", Math.Abs(Area(one[0].Loops[0])), 84);
var ring = Rect(0, 0, 20, 20).Where(c => !(c.X is >= 5 and < 12 && c.Y is >= 6 and < 10)).ToList();
var holed = PlanShape.Build(ring)[0].Loops;
Same("trou : deux contours", holed.Count, 2);
Near("trou : surface", holed.Sum(Area) * Math.Sign(holed.MaxBy(l => Math.Abs(Area(l)))!.Aggregate(0.0, (s, _) => s) + Area(holed.MaxBy(l => Math.Abs(Area(l)))!)), 400 - 28);
var touch = PlanShape.Contours([.. Rect(0, 0, 4, 4).Concat(Rect(4, 4, 8, 8)).Select(c => ((int)c.X, (int)c.Y))]);
Same("coins qui se touchent : contours séparés", touch.Count, 2);
var stairs = Rect(0, 0, 30, 10).Concat(Rect(0, 0, 30, 10, 320)).Concat(Enumerable.Range(0, 10).SelectMany(i => Rect(30 + i, 0, 31 + i, 2, 32 * i))).ToList();
var two = PlanShape.Build(stairs);
Same("escalier : deux étages", two.Count, 2);
Near("escalier : hauteur basse", two[0].Z, 10, 25);
Near("escalier : hauteur haute", two[1].Z, 325, 25);
Same("étage le plus proche", PlanShape.Nearest([0, 300, 600], 420), 1);
Same("plan vide", PlanShape.Build([]).Count, 0);
var slope = PlanShape.Contours([.. Enumerable.Range(0, 40).SelectMany(i => Enumerable.Range(0, i + 1).Select(j => (i, j)))]);
Check("diagonale redressée", slope.Count == 1 && slope[0].Count <= 5, $"{slope[0].Count} points");

string planFile = Path.Combine(root, "cartes", "essai.plan");
var plan = new MapPlan("essai") { Complete = true };
plan.Add(stairs);
plan.Save(planFile);
var back = MapPlan.Load(planFile, "essai");
Check("plan relu à l'identique", back is { Complete: true } && back.Since(0).SequenceEqual(stairs));
Same("cases ajoutées ensuite", plan.Since(stairs.Count - 5).Length, 5);
File.WriteAllText(planFile, "abîmé");
Check("plan abîmé ignoré", MapPlan.Load(planFile, "essai") is null);

// ---- repères à l'écran -----------------------------------------------------------------------------
double Px(CameraView c, double x, double y, double z, double aspect, bool vertical = false)
{
    c.Project(new(x, y, z), aspect, out double sx, out double sy, out _);
    return vertical ? sy : sx;
}
var cam = new CameraView(new(0, 0, 0), new(), 90, 16 / 9.0, false);
Near("droit devant : centre x", Px(cam, 1000, 0, 0, 16 / 9.0), 0.5);
Near("droit devant : centre y", Px(cam, 1000, 0, 0, 16 / 9.0, true), 0.5);
Near("bord droit à 45°", Px(cam, 1000, 1000, 0, 16 / 9.0), 1);
Near("bord haut", Px(cam, 1000, 0, 1000 * 9 / 16.0, 16 / 9.0, true), 0);
Check("derrière la caméra", !cam.Project(new(-500, 0, 0), 16 / 9.0, out _, out _, out _));
var turned = cam with { Rotation = new() { Yaw = 90 } };
Near("tourné à droite", Px(turned, 0, 800, 0, 16 / 9.0), 0.5);
var lifted = cam with { Rotation = new() { Pitch = 45 } };
Near("regard levé", Px(lifted, 500, 0, 500, 16 / 9.0, true), 0.5);
var wide = cam with { KeepVertical = true };
Near("écran large : le champ s'étend", Px(wide, 1000, 1000 * (21 / 9.0) / (16 / 9.0), 0, 21 / 9.0), 1);
Near("écran large : hauteur gardée", Px(wide, 1000, 0, 1000 * 9 / 16.0, 21 / 9.0, true), 0);

// ---- réglages --------------------------------------------------------------------------------------------
string file = Path.Combine(root, "toc-reglages.json");
var s = ToolSettings.Load(file);
s.Apply(engine);
engine.Find("god")!.Enabled = true;
engine.Find("god")!.Hotkey = "F1";
engine.Find("speed")!.Value = 2.5;
engine.Find("noclip")!.Favorite = true;
engine.Find("ammo")!.Favorite = false;
s.MenuKey = "F10";
s.Missions = [.. MissionLauncher.Defaults];
s.Capture(engine);
s.Save();
var again = new ModEngine(ModCatalog.Build());
var s2 = ToolSettings.Load(file);
s2.Apply(again);
Check("réglages : interrupteur", again.Find("god")!.Enabled && !again.Find("ammo")!.Enabled);
Same("réglages : raccourci", again.Find("god")!.Hotkey, "F1");
Near("réglages : curseur", again.Find("speed")!.Value, 2.5);
Check("réglages : favoris", again.Find("noclip")!.Favorite && !again.Find("ammo")!.Favorite);
Same("réglages : touche du menu", s2.MenuKey, "F10");
Check("réglages : missions", s2.Missions.SequenceEqual(MissionLauncher.Defaults));
s2.RestoreMods = false;
var fresh = new ModEngine(ModCatalog.Build());
s2.Apply(fresh);
Check("réglages : mods non rallumés si on le demande", fresh.All.All(m => !m.IsActive) && fresh.Find("god")!.Hotkey == "F1");
File.WriteAllText(file, "{ pas du json");
var broken = ToolSettings.Load(file);
Check("réglages abîmés : départ à neuf, copie gardée", broken.MenuKey == "Inser" && File.Exists(file + ".illisible"));

// ---- missions ------------------------------------------------------------------------------------------------
Same("missions de base", MissionLauncher.Defaults.Count, 18);
Same("missions : adresses uniques", MissionLauncher.Defaults.Select(m => m.Url).Distinct().Count(), 18);
Same("nom court", MissionLauncher.IdOf("RoN_Gas_BarricadedSuspects_Core"), "Gas");
Same("nom lisible", MissionLauncher.Fallback("RoN_Port_Core"), "Hide and Seek");
Same("titre en capitales", MissionLauncher.Readable("BUY CHEAP, BUY TWICE AT THE FARM"), "Buy Cheap, Buy Twice at the Farm");
Same("titre déjà lisible", MissionLauncher.Readable("Hide and Seek"), "Hide and Seek");

// ---- mods .pak ----------------------------------------------------------------------------------------------------
string game = Path.Combine(root, "jeu"), paks = Path.Combine(game, "ReadyOrNot", "Content", "Paks"), src = Path.Combine(root, "telechargements");
Directory.CreateDirectory(paks);
Directory.CreateDirectory(src);
foreach (string f in new[] { "pakchunk0-Windows.pak", "pakchunk0-Windows.sig", "pakchunk12optional-Windows.pak", "global.utoc" }) File.WriteAllText(Path.Combine(paks, f), "jeu");
var pm = new PakManager(game);
Same("paks officiels ignorés", pm.List().Count, 0);
File.WriteAllText(Path.Combine(src, "Skin.pak"), "a");
File.WriteAllText(Path.Combine(src, "Skin.ucas"), "bb");
File.WriteAllText(Path.Combine(src, "Skin.utoc"), "ccc");
string work = Path.Combine(root, "zip");
Directory.CreateDirectory(Path.Combine(work, "sous dossier"));
File.WriteAllText(Path.Combine(work, "sous dossier", "Son.pak"), "dddd");
File.WriteAllText(Path.Combine(work, "lisez-moi.txt"), "x");
ZipFile.CreateFromDirectory(work, Path.Combine(src, "Son.zip"));
File.WriteAllText(Path.Combine(src, "photo.png"), "x");
var (n, problems) = pm.Install([Path.Combine(src, "Skin.pak"), Path.Combine(src, "Son.zip"), Path.Combine(src, "photo.png")]);
Same("deux mods installés", n, 2);
Same("un fichier refusé", problems.Count, 1);
var list1 = pm.List();
Check("liste des mods", list1.Count == 2 && list1[0].Name == "Skin" && list1[0].Files.Count == 3 && list1[0].Size == 6 && list1.All(m => m.Enabled), string.Join(", ", list1.Select(m => m.Name)));
pm.SetEnabled(list1[0], false);
var off = pm.List()[0];
Check("mod désactivé", !off.Enabled && off.Files.Count == 3 && off.Files.All(f => f.EndsWith(".off")));
Same("déjà installé, même désactivé", pm.Install([Path.Combine(src, "Skin.pak")]).Installed, 0);
pm.SetEnabled(off, true);
Check("mod réactivé", pm.List()[0].Enabled && File.ReadAllText(Path.Combine(pm.ModsFolder, "Skin.ucas")) == "bb");
Same("paks du jeu intacts", Directory.GetFiles(paks).Length, 4);

// ---- sauvegardes -------------------------------------------------------------------------------------------------------
string saves = Path.Combine(root, "SaveGames");
Directory.CreateDirectory(Path.Combine(saves, "sous"));
File.WriteAllText(Path.Combine(saves, "Campagne.sav"), "avant");
File.WriteAllText(Path.Combine(saves, "sous", "Tenues.sav"), "tenues");
var backups = new SaveBackups(Path.Combine(root, "copies"), saves);
Same("aucune copie au départ", backups.List().Count, 0);
var copy = backups.Create();
Check("copie complète", copy.Files == 2 && copy.Label == "Copie manuelle");
File.WriteAllText(Path.Combine(saves, "Campagne.sav"), "après");
Thread.Sleep(1100); // les copies sont nommées à la seconde
if (Toc.Core.Memory.GameProcess.FindProcess() is null)
{
    backups.Restore(copy);
    Same("sauvegarde restaurée", File.ReadAllText(Path.Combine(saves, "Campagne.sav")), "avant");
    var all = backups.List();
    Check("l'état remplacé est gardé", all.Count == 2 && all.Any(b => b.Label == "Avant restauration" && File.ReadAllText(Path.Combine(b.Folder, "Campagne.sav")) == "après"));
}
else
{
    bool refused = false;
    try { backups.Restore(copy); } catch (IOException) { refused = true; }
    Check("restauration refusée quand le jeu tourne", refused);
}

Thread.Sleep(1100);
int before = backups.List().Count;
File.WriteAllText(Path.Combine(saves, "Campagne.sav"), "partie suivante");
var auto = backups.Auto();
Check("copie automatique après un changement", auto is { Files: 2, Label: SaveBackups.AutoLabel } && File.ReadAllText(Path.Combine(auto.Folder, "Campagne.sav")) == "partie suivante");
Check("pas de copie automatique sans changement", backups.Auto() is null && backups.List().Count == before + 1);
Thread.Sleep(1100);
File.WriteAllText(Path.Combine(saves, "sous", "Tenues.sav"), "autre tenue");
var dropped = new List<SaveBackup>();
Check("seules les copies automatiques les plus récentes restent", backups.Auto(1, dropped.Add) is not null && dropped.Count == 1 && dropped[0].Folder == auto!.Folder);
Check("aucune sauvegarde, aucune copie", new SaveBackups(Path.Combine(root, "copies2"), Path.Combine(root, "rien")).Auto() is null);

// ---- raccourcis clavier -----------------------------------------------------------------------------------------------------
var held = new HashSet<int>();
var fired = new List<string>();
var watcher = new HotkeyWatcher(held.Contains);
watcher.Bind([("F1", () => fired.Add("dieu")), ("Ctrl+F2", () => fired.Add("menotter")), ("F2", () => fired.Add("soin")), ("Fin", () => fired.Add("arrêt")), ("", () => fired.Add("rien"))]);
string Press(bool active, params int[] down)
{
    held.Clear(); watcher.Poll(active);
    held.UnionWith(down); fired.Clear();
    for (int i = 0; i < 5; i++) watcher.Poll(active); // touche gardée enfoncée
    return string.Join(",", fired);
}
Same("raccourci : une fois par appui", Press(true, 0x70), "dieu");
Same("raccourci : muet hors du jeu", Press(false, 0x70), "");
Same("raccourci : combinaison exacte", Press(true, 0x11, 0x71), "menotter");
Same("raccourci : sans Ctrl", Press(true, 0x71), "soin");
Same("raccourci : marche en courant (Maj)", Press(true, 0x10, 0x70), "dieu");
Same("raccourci : arrêt d'urgence", Press(true, 0x23), "arrêt");
Same("raccourci : touche libre", Press(true, 0x72), "");
held.Clear(); watcher.Poll(true); held.Add(0x70); fired.Clear(); watcher.Poll(true); held.Clear(); watcher.Poll(true); held.Add(0x70); watcher.Poll(true);
Same("raccourci : deux appuis", fired.Count, 2);

// ---- protection des succès -------------------------------------------------------------------------------------------------
byte[] body = [0x48, 0x83, 0xEC, 0x28, 0x66, 0xC7, 0x83, 0xF0, 0, 0, 0, 1, 0, 0x48, 0x8B, 0xCB, 0xC3];
Same("octet « prêt » retrouvé dans le code", AchievementGuard.ReadyOffset(body), 0xF0);
body[11] = 2;
Same("autre valeur écrite : ignorée", AchievementGuard.ReadyOffset(body), 0);
Same("code sans cette écriture", AchievementGuard.ReadyOffset([0xC3, 0xCC, 0xCC]), 0);

// ---- traduction anglaise --------------------------------------------------------------------------------------------------
var texts = Lang.Translations;
var needed = Texts.Needed(written);
Check("textes trouvés dans le code", needed.Count > 700, $"{needed.Count}");
foreach (string t in needed) Check($"traduit : {t}", texts.ContainsKey(t));
foreach (string t in texts.Keys.Except(needed)) Check($"traduction qui ne sert plus : {t}", false);
using (var table = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(source, "src", "Toc.Core", "Langues", "en.json"))))
    Same("aucun texte traduit deux fois", table.RootElement.EnumerateObject().Count(), texts.Count);
foreach (var (fr, en) in texts)
{
    Same($"mêmes valeurs : {fr}", Texts.Values(en), Texts.Values(fr));
    Check($"en anglais : {en}", en.Trim().Length > 0 && !Texts.French().IsMatch(en));
    Check($"même ponctuation : {en}", ".…?".All(c => fr.EndsWith(c) == en.EndsWith(c)) && !en.Contains(" :") && !en.Contains('—'));
}
// un texte français écrit sans T(…) resterait en français ; Unreal et Memory n'écrivent que pour le développeur
foreach (var t in written.Where(t => !t.Shown && Texts.French().IsMatch(t.Key) && !t.File.Contains("Unreal") && !t.File.Contains("Memory") && !t.File.EndsWith("Preview.cs")
    && t.Key is not ("échange" or "Français") && !t.Key.StartsWith("Pavé")))
    Check($"passe par T(…) : {t.File}:{t.Line} {t.Key}", !t.File.EndsWith(".xaml") && texts.Keys.Any(k => k.Contains(t.Key)));

int changes = 0;
void Changed() => changes++;
Lang.Changed += Changed;
Lang.Use("en");
Lang.Use("en");
Same("langue : un seul signal par changement", changes, 1);
Same("anglais : texte", Lang.T("Fermer"), "Close");
Same("anglais : phrase avec valeurs", Lang.T($"{2} mods pour « {"door"} »"), "2 mods for “door”");
Same("anglais : accolades", Lang.T($"{{x}} {1}"), "{x} 1");
Same("anglais : date", Lang.T($"{new DateTime(2026, 12, 24, 9, 5, 0):dddd d MMMM yyyy, HH:mm}"), "Thursday, December 24, 2026, 09:05");
Same("anglais : texte inconnu laissé tel quel", Lang.T("4U Gas Station"), "4U Gas Station");
Same("anglais : touches", KeyChord.Show("Ctrl+Maj+Inser"), "Ctrl+Shift+Insert");
Same("anglais : pavé numérique", KeyChord.Show("Pavé 7"), "Num 7");
Same("anglais : touches gardées en français", KeyChord.Parse("Ctrl+Maj+Inser")!.Value.ToString(), "Ctrl+Maj+Inser");
var english = new ModEngine(ModCatalog.Build());
Same("anglais : noms uniques", english.All.Select(m => m.Name).Distinct().Count(), english.All.Count);
foreach (var m in english.All)
    Check($"{m.Id} : aide en anglais", m.Help.EndsWith('.') && (char.IsUpper(m.Help[0]) || char.IsDigit(m.Help[0])) && m.Blocked == "The game is not running.", m.Help);
english.Find("speed")!.Value = 1.5;
Same("anglais : valeur", english.Find("speed")!.ValueText, "×1.5");
Lang.Use("fr");
Same("français : valeur", english.Find("speed")!.ValueText, "×1,5");
Same("français : nom", english.Find("god")!.Name, "Invincible");
Same("français : phrase avec valeurs", Lang.T($"{2} mods pour « {"porte"} »"), "2 mods pour « porte »");
Same("français : touches", KeyChord.Show("Ctrl+Maj+Inser"), "Ctrl+Maj+Inser");
Lang.Changed -= Changed;

Directory.Delete(root, true);
Console.WriteLine($"{ok} contrôles réussis, {bad} échecs, {engine.All.Count} mods");
return bad == 0 ? 0 : 1;
