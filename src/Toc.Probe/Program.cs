using System.Diagnostics;
using System.Globalization;
using System.Text;
using Toc.Core.Memory;
using Toc.Core.Unreal;

// Outil de diagnostic : inspecte le jeu en cours d'exécution.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;
if (args.Length > 2 && args[0] == "cost") return Toc.Probe.Live.Cost(int.Parse(args[1]), args[2]); // cost <secondes> <dossier>
if (args.Length > 2 && args[0] == "live") return Toc.Probe.Live.Run(args); // live <dossier> <essais…>
var sw = Stopwatch.StartNew();
using var mem = GameProcess.TryAttach();
if (mem is null) { Console.WriteLine("Le jeu ne tourne pas."); return 1; }
var ue = new UeRuntime(mem);
ue.Initialize();
if (args.Length == 0 || args[0] == "info")
{
    Console.WriteLine($"attaché pid={mem.Pid} base={mem.ModuleBase:X} objets={ue.ObjectCount} ProcessEvent=vt+{ue.ProcessEventOffset:X} en {sw.ElapsedMilliseconds} ms");
    return 0;
}
return Toc.Probe.Commands.Run(ue, args);
