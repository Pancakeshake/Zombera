// Pre-arm hygiene asked for by the Unity queue owner: count and destroy hidden ~PopulationService / ~SquadAutoEngageSweep
// roots left in the edit-mode scene by earlier play sessions. Edit mode only.
if (UnityEditor.EditorApplication.isPlaying) return "refused: playing";
var names = new[] { "~PopulationService", "~SquadAutoEngageSweep" };
var counts = new int[names.Length];
foreach (var go in UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.GameObject>())
{
    if (go == null || go.transform.parent != null || UnityEditor.EditorUtility.IsPersistent(go)) continue;
    for (var i = 0; i < names.Length; i++)
    {
        if (go.name != names[i]) continue;
        counts[i]++;
        UnityEngine.Object.DestroyImmediate(go);
        break;
    }
}
return names[0] + "=" + counts[0] + " " + names[1] + "=" + counts[1] + " (destroyed)";
