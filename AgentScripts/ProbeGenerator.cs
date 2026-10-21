// ProbeGenerator.cs
// Answers one blocking question for the Clothes Fitting scene: is a UMAGeneratorBuiltin reachable right now,
// and from which scene? Every UMA editor path (icons, worn preview, Verify) refuses without one:
//   UmaIconRegenerator.cs:52  "no UMAGeneratorBuiltin in the open scene; icons need one to dress an avatar."
// Yet no scene and no prefab in this project contains the component, and UmaGlobalLibraryService only FINDS
// generators - it never creates one. So the generator's home has to be identified before a scene is built
// that assumes it.
// Writes artifacts/uma-fit/generator-probe.txt.
using System;
using System.IO;
using System.Text;
using UMA;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ProbeGenerator
{
    private const string OutFile = "artifacts/uma-fit/generator-probe.txt";

    public static string Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var outPath = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));
        var summary = "unknown";

        try
        {
            sb.AppendLine("=== open scenes (" + SceneManager.sceneCount + ") ===");
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                sb.AppendLine("  [" + i + "] '" + scene.name + "' path='" + scene.path + "'" +
                              " loaded=" + scene.isLoaded + " dirty=" + scene.isDirty +
                              " roots=" + scene.rootCount);
            }

            var generators = UnityEngine.Object.FindObjectsByType<UMAGeneratorBase>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            sb.AppendLine();
            sb.AppendLine("=== UMAGeneratorBase found: " + generators.Length + " ===");
            for (var i = 0; i < generators.Length; i++)
            {
                var generator = generators[i];
                if (generator == null) continue;
                sb.AppendLine("  " + generator.GetType().FullName + " on '" + generator.name +
                              "' scene='" + generator.gameObject.scene.name + "'" +
                              " activeInHierarchy=" + generator.gameObject.activeInHierarchy);
            }

            var context = UMAContextBase.Instance;
            sb.AppendLine();
            sb.AppendLine("=== UMAContextBase.Instance === " +
                          (context == null ? "NULL" : "'" + context.name + "' in scene '" +
                                                        context.gameObject.scene.name + "'"));

            sb.AppendLine();
            if (generators.Length == 0)
            {
                sb.AppendLine("VERDICT: no generator. Each UMA editor path will refuse, so the Clothes Fitting");
                sb.AppendLine("         scene must OWN a generator rather than borrow one.");
                summary = "NO generator anywhere (scenes=" + SceneManager.sceneCount + ")";
            }
            else
            {
                summary = generators.Length + " generator(s); first in scene '" +
                          generators[0].gameObject.scene.name + "'";
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            summary = "EXCEPTION: " + ex.GetType().Name + ": " + ex.Message;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? ".");
        File.WriteAllText(outPath, sb.ToString());
        return summary + " -> wrote " + OutFile;
    }
}
