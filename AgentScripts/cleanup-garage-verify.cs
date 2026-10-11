// Remove the GARAGE_VERIFY object from the active scene.
//
// Placed in whatever scene happened to be open (the built world, in this session), so
// leaving it would put a loose garage bay in a city scene and keep the scene dirty for
// no reason. Destroyed explicitly rather than by saving or reloading: this is an
// untouched built world that regenerates, and AGENTS.md records that saving one writes
// a ~1.7 GB file nobody wants.
//
// Reports whether the scene is still dirty afterwards, because that decides whether a
// save prompt appears - and if it was already dirty before this work, that is worth
// saying rather than leaving it to be discovered.

var go = UnityEngine.GameObject.Find("GARAGE_VERIFY");
string removed = "GARAGE_VERIFY not present";

if (go != null)
{
    var count = go.GetComponentsInChildren<UnityEngine.Transform>().Length;
    UnityEngine.Object.DestroyImmediate(go);
    removed = "removed GARAGE_VERIFY (" + count + " transforms)";
}

var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
return removed + "\nactive scene = " + scene.name + " (" + scene.path + ")"
    + "\nscene isDirty = " + scene.isDirty;
