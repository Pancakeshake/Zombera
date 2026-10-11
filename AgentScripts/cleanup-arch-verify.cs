// Remove the ARTKIT_VERIFY object from the active scene.
//
// It was placed in whatever scene happened to be open (the built world, in this
// session), so leaving it there would put three loose arch pieces in a city scene and
// keep the scene dirty for no reason. Destroyed explicitly rather than by saving or
// reloading the scene: this is an untouched built world that regenerates, and
// AGENTS.md records that saving one writes a ~1.7 GB file nobody wants.
//
// Reports whether the scene is still dirty afterwards, because that decides whether
// the user gets a save prompt - and if it was ALREADY dirty before this work, that is
// worth saying rather than leaving them to discover it.

var go = UnityEngine.GameObject.Find("ARTKIT_VERIFY");
string removed = "ARTKIT_VERIFY not present";

if (go != null)
{
    var count = go.GetComponentsInChildren<UnityEngine.Transform>().Length;
    UnityEngine.Object.DestroyImmediate(go);
    removed = "removed ARTKIT_VERIFY (" + count + " transforms)";
}

var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
return removed + "\nactive scene = " + scene.name + " (" + scene.path + ")"
    + "\nscene isDirty = " + scene.isDirty;
