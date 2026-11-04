// Offline reflection check for the P7 KO probe (no Unity, no play mode).
//
// It reads the ONE manifest in KoFlowProbe.Reflection.cs, then resolves every (Type, Member, Kind) against
// the assemblies that Build-Head.ps1 just compiled from the PATCHED tree. A renamed/absent member fails
// here instead of surfacing as a silent `false` in play mode.
//
// usage: ReflectionCheck <genRoot> [probeSource]
//   genRoot     A:\ZomberaTemp\melee-p7\headcompile\gen\p7f
//   probeSource ...\artifacts\melee\p7\AgentScripts\melee\KoFlowProbe.Reflection.cs
// exit 0 = every manifest entry resolved; 1 = at least one missing; 2 = harness/setup failure.
using System.Reflection;
using System.Text.RegularExpressions;

internal static class Program
{
    private const string RefsRoot = @"A:\Zombera\tools\offline-world\compile\refs";
    // Unity's own managed assemblies are referenced by the generated csproj, not copied into refs.
    private const string UnityManaged = @"C:\Program Files\Unity\Hub\Editor\6000.3.10f1-x86_64\Editor\Data\Managed\UnityEngine";
    private static string _genRoot = string.Empty;

    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: ReflectionCheck <genRoot> [probeSource]");
            return 2;
        }
        _genRoot = Path.GetFullPath(args[0]);
        var probe = args.Length > 1
            ? Path.GetFullPath(args[1])
            : @"A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee\p7\AgentScripts\melee\KoFlowProbe.Reflection.cs";
        if (!Directory.Exists(_genRoot)) { Console.Error.WriteLine("genRoot missing: " + _genRoot); return 2; }
        if (!File.Exists(probe)) { Console.Error.WriteLine("probe source missing: " + probe); return 2; }

        AppDomain.CurrentDomain.AssemblyResolve += Resolve;

        var pattern = new Regex("new\\(\"(?<type>[\\w\\.]+)\", \"(?<member>\\w+)\", MemberKind\\.(?<kind>\\w+)\\)");
        var entries = pattern.Matches(File.ReadAllText(probe))
            .Select(m => (Type: m.Groups["type"].Value, Member: m.Groups["member"].Value, Kind: m.Groups["kind"].Value))
            .ToList();
        if (entries.Count == 0) { Console.Error.WriteLine("no manifest entries found in " + probe); return 2; }

        var missing = 0;
        var probeType = FindType("KoFlowProbe");
        Console.WriteLine("probeType=" + (probeType != null ? probeType.Assembly.GetName().Name + ":KoFlowProbe" : "<missing>"));
        foreach (var entry in entries)
        {
            var type = FindType(entry.Type);
            var info = type == null ? null : ResolveMember(type, entry.Member, entry.Kind);
            var ok = info != null;
            if (!ok) missing++;
            Console.WriteLine((ok ? "ok   " : "MISS ") + entry.Type + "." + entry.Member + " (" + entry.Kind + ")" +
                              (type == null ? " [type not found]" : string.Empty));
        }
        Console.WriteLine($"checked={entries.Count} missing={missing}");
        return missing == 0 ? 0 : 1;
    }

    private static Type? FindType(string name)
    {
        foreach (var file in Directory.GetFiles(_genRoot, "*.dll", SearchOption.AllDirectories))
        {
            if (file.IndexOf(@"\bin\", StringComparison.OrdinalIgnoreCase) < 0) continue;
            try
            {
                var type = Assembly.LoadFrom(file).GetType(name, false);
                if (type != null) return type;
            }
            catch (BadImageFormatException) { }
            catch (FileLoadException) { }
        }
        return Type.GetType(name);
    }

    private static MemberInfo? ResolveMember(Type type, string member, string kind)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        return kind switch
        {
            "Method" => type.GetMethod(member, all),
            "Property" => type.GetProperty(member, all),
            "Field" => type.GetField(member, all),
            _ => null
        };
    }

    private static Assembly? Resolve(object sender, ResolveEventArgs args)
    {
        var leaf = new AssemblyName(args.Name).Name + ".dll";
        foreach (var root in new[] { _genRoot, RefsRoot, UnityManaged })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var file in Directory.GetFiles(root, leaf, SearchOption.AllDirectories))
            {
                try { return Assembly.LoadFrom(file); }
                catch (BadImageFormatException) { }
            }
        }
        return null;
    }
}
