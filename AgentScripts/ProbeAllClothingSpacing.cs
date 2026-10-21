using System.Text;
using UnityEngine;
public static class ProbeAllClothingSpacing
{
    public static string Run()
    {
        var root = GameObject.Find("~AllClothing");
        if (root == null) return "~AllClothing not in scene";
        var report = new StringBuilder();
        report.AppendLine("children=" + root.transform.childCount);
        for (var i = 0; i < Mathf.Min(root.transform.childCount, 5); i++)
        {
            var t = root.transform.GetChild(i);
            report.AppendLine("  " + t.name + " local=" + t.localPosition.ToString("F2")
                              + " world=" + t.position.ToString("F2"));
        }
        if (root.transform.childCount > 1)
        {
            var a = root.transform.GetChild(0).position;
            var b = root.transform.GetChild(1).position;
            report.AppendLine("spacing between #0 and #1 = " + Vector3.Distance(a, b).ToString("F2") + " m");
        }
        return report.ToString();
    }
}