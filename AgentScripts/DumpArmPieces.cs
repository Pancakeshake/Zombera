// Dumps the per-piece world positions of the base and wall arms down wall B, side by side.
//
// This is the check that should have come before the last two diagnoses. Both published causes were wrong - the
// corners proved byte-identical (0.0 mm on all seven sockets) and the chaining direction only flipped the run
// rather than offsetting it. Summary numbers agreed while the geometry disagreed, which is the same shape of
// failure as Sink04's trapezoid: min/max hid a skewed corner and only the raw per-piece positions exposed it.
//
// So: print where each piece ACTUALLY IS, and the offset between the arms accumulates visibly per piece instead of
// arriving as one unexplained 1501.7 mm at the end.
//
// Read-only. Writes artifacts/arm-piece-dump.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class DumpArmPieces
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/KitchenOneFamily.unity";
    private const string OutFile = "artifacts/arm-piece-dump.txt";

    public static string Run()
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (!open.isDirty) continue;
            if (!open.path.Contains("03_Tooling Scenes")) return $"!! '{open.name}' is dirty.";
            Zombera.Editor.SceneDirtiness.ClearForTests("dumping arm pieces");
        }

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var report = new StringBuilder(8192);

        Transform baseArm = null;
        Transform wallArm = null;

        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.name != "Kitchen") continue;
            for (var i = 0; i < root.transform.childCount; i++)
            {
                var child = root.transform.GetChild(i);
                if (child.name == "Base_ArmB_hob") baseArm = child;
                if (child.name == "Wall_ArmB") wallArm = child;
            }
        }

        if (baseArm == null || wallArm == null) return "!! arms not found";

        report.AppendLine("══ BASE arm down wall B ══");
        Dump(baseArm, report);

        report.AppendLine();
        report.AppendLine("══ WALL arm down wall B ══");
        Dump(wallArm, report);

        report.AppendLine();
        report.AppendLine("══ PAIRWISE, index by index ══");
        report.AppendLine("  i   base Z     wall Z     delta Z     base width  wall width");

        var count = Mathf.Min(baseArm.childCount, wallArm.childCount);
        for (var i = 0; i < count; i++)
        {
            var b = baseArm.GetChild(i).gameObject;
            var w = wallArm.GetChild(i).gameObject;
            var zb = Centre(b).z;
            var zw = Centre(w).z;
            var widthB = Width(b);
            var widthW = Width(w);

            report.AppendLine($"  {i}  {zb,9:F4}  {zw,9:F4}  {(zw - zb) * 1000f,9:F1}   " +
                              $"{widthB,9:F4}  {widthW,9:F4}   {b.name} / {w.name}");

            // The wall arm is chained from the SAME anchor as the base arm, so any drift here is pitch, not anchor.
            if (i > 0)
            {
                var stepB = zb - Centre(baseArm.GetChild(i - 1).gameObject).z;
                var stepW = zw - Centre(wallArm.GetChild(i - 1).gameObject).z;
                report.AppendLine($"      step: base {stepB:F4}   wall {stepW:F4}   " +
                                  $"difference {(stepW - stepB) * 1000f:+0.0;-0.0;0.0} mm");
            }
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static void Dump(Transform arm, StringBuilder report)
    {
        for (var i = 0; i < arm.childCount; i++)
        {
            var go = arm.GetChild(i).gameObject;
            var c = Centre(go);
            report.AppendLine($"  {i}  {go.name,-24} centre ({c.x,8:F4}, {c.y,8:F4}, {c.z,8:F4})  " +
                              $"width {Width(go):F4}  rot Y {go.transform.eulerAngles.y:F1}");
        }
    }

    private static Vector3 Centre(GameObject go)
    {
        var b = new Bounds();
        var first = true;
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            if (first) { b = renderer.bounds; first = false; }
            else b.Encapsulate(renderer.bounds);
        }

        return first ? Vector3.zero : b.center;
    }

    private static float Width(GameObject go)
    {
        var b = new Bounds();
        var first = true;
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            if (first) { b = renderer.bounds; first = false; }
            else b.Encapsulate(renderer.bounds);
        }

        return first ? 0f : b.size.x;
    }
}
