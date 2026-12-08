// LAB ONLY. Rewrites a copy of Multiplayer.dll. Every call of UnityEngine.SystemInfo.deviceUniqueIdentifier becomes the
// constant "mplab-device". Unity computes that value through WMI on Windows. When WMI hangs, the game hangs at the main menu.
// Never ship the patched DLL to players: their game must use the unmodified Multiplayer mod.
//
// Usage: MpWmiPatch <in Multiplayer.dll> <out Multiplayer.dll> [extra search dir ...]
// Search folders for referenced assemblies: the folder of the input, <input>\..\..\Assemblies, the extra folders, the game
// Managed folder from MPLAB_GAME (or MPLAB_ROOT\game), and the Harmony mod folder from MPLAB_WORKSHOP.
using Mono.Cecil;
using Mono.Cecil.Cil;

if (args.Length < 2) { Console.WriteLine("usage: MpWmiPatch <in Multiplayer.dll> <out Multiplayer.dll> [extra search dir ...]"); return 2; }
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
foreach (var dir in args.Skip(2)) resolver.AddSearchDirectory(dir);
// The same environment variables as the harness build (lab/harness/Directory.Build.props).
var game = Environment.GetEnvironmentVariable("MPLAB_GAME");
var labRoot = Environment.GetEnvironmentVariable("MPLAB_ROOT");
if (string.IsNullOrEmpty(game) && !string.IsNullOrEmpty(labRoot)) game = Path.Combine(labRoot, "game");
if (!string.IsNullOrEmpty(game)) resolver.AddSearchDirectory(Path.Combine(game, "RimWorldWin64_Data", "Managed"));
var workshop = Environment.GetEnvironmentVariable("MPLAB_WORKSHOP");
// 2009463077 is the Workshop id of the Harmony mod.
if (!string.IsNullOrEmpty(workshop)) resolver.AddSearchDirectory(Path.Combine(workshop, "2009463077", "1.6", "Assemblies"));
resolver.AddSearchDirectory(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(args[0]))), "Assemblies"));
var bytes = File.ReadAllBytes(args[0]);
using var stream = new MemoryStream(bytes);
var assembly = AssemblyDefinition.ReadAssembly(stream, new ReaderParameters { AssemblyResolver = resolver });
int replaced = 0;
foreach (var type in assembly.MainModule.GetTypes())
    foreach (var method in type.Methods)
        replaced += PatchMethod(method);
if (replaced == 0) { Console.WriteLine("nothing to patch"); return 1; }
assembly.Write(args[1]);
Console.WriteLine($"done: {replaced} call(s) replaced -> {args[1]}");
return 0;

// Replaces each deviceUniqueIdentifier call in the body of the method. Returns the number of replaced calls.
static int PatchMethod(MethodDefinition method)
{
    if (!method.HasBody) return 0;
    int replaced = 0;
    foreach (var instruction in method.Body.Instructions)
    {
        if ((instruction.OpCode != OpCodes.Call && instruction.OpCode != OpCodes.Callvirt) || !(instruction.Operand is MethodReference calledMethod)
            || calledMethod.Name != "get_deviceUniqueIdentifier" || calledMethod.DeclaringType.FullName != "UnityEngine.SystemInfo") continue;
        instruction.OpCode = OpCodes.Ldstr;
        instruction.Operand = "mplab-device";
        replaced++;
        Console.WriteLine($"patched {method.DeclaringType.FullName}::{method.Name}");
    }
    return replaced;
}
