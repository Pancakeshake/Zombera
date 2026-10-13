using System.Text;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Checks whether a generic AddComponent works at all from the CLI's in-memory script assembly. It
///     returning null would be a property of this execution context rather than of the tool, and that
///     distinction decides whether the save path has a real bug.
/// </summary>
public static class ProbeAddComponent
{
    public static string Run()
    {
        var sb = new StringBuilder(1024);
        var go = new GameObject("ProbeAddComponent");
        try
        {
            var typed = go.AddComponent<RoomPropLayoutAuthoring>();
            sb.AppendLine($"AddComponent<RoomPropLayoutAuthoring>() -> {(typed == null ? "NULL" : "ok")}");

            var untyped = go.AddComponent(typeof(RoomPropLayoutAuthoring));
            sb.AppendLine($"AddComponent(typeof(...))                    -> {(untyped == null ? "NULL" : "ok")}");

            var box = go.AddComponent<BoxCollider>();
            sb.AppendLine($"AddComponent<BoxCollider>()                  -> {(box == null ? "NULL" : "ok")}");

            sb.AppendLine($"GetComponent<RoomPropLayoutAuthoring>()      -> " +
                          $"{(go.GetComponent<RoomPropLayoutAuthoring>() == null ? "NULL" : "ok")}");
        }
        finally
        {
            Object.DestroyImmediate(go);
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
