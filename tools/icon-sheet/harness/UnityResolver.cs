using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace IconSheetHarness
{
    /// <summary>
    ///     Resolves Unity's managed assemblies from the editor install at run time, so the harness
    ///     output does not carry a ~40 MB copy of Unity's DLLs.
    /// </summary>
    /// <remarks>
    ///     Runs as a module initializer, before Main, because Main's IL already mentions
    ///     UnityEngine.Color32. Run-Slicer.ps1 sets ICON_SHEET_UNITY_MANAGED to the same
    ///     &lt;Editor&gt;\Data\Managed directory it passes to the build.
    /// </remarks>
    internal static class UnityResolver
    {
        [ModuleInitializer]
        internal static void Install()
        {
            var managed = Environment.GetEnvironmentVariable("ICON_SHEET_UNITY_MANAGED");
            if (string.IsNullOrEmpty(managed)) return;

            AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
            {
                var simpleName = new AssemblyName(args.Name).Name;
                if (string.IsNullOrEmpty(simpleName)) return null;

                foreach (var candidate in new[]
                         {
                             Path.Combine(managed, simpleName + ".dll"),
                             Path.Combine(managed, "UnityEngine", simpleName + ".dll")
                         })
                {
                    if (File.Exists(candidate)) return Assembly.LoadFrom(candidate);
                }

                return null;
            };
        }
    }
}
