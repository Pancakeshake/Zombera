var sb = new System.Text.StringBuilder();
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
var rig = GameObject.Find("NursePair");
if (rig != null) UnityEngine.Object.DestroyImmediate(rig);

// Positions and scale are the ones measured in this scene before the comparison run
// (FrameNursesInSceneView: Nurse_Zombie at -0.74,-0.50 and Nurse_Retopo at 0.47,-0.45, both scale 1).
rig = new GameObject("NursePair");
var a = GameObject.Find("Nurse_Zombie");
if (a == null)
{
    a = new GameObject("Nurse_Zombie");
    a.transform.SetParent(rig.transform, false);
    a.transform.position = new Vector3(-0.74f, 0f, -0.50f);
    a.transform.rotation = Quaternion.identity;
    a.transform.localScale = Vector3.one;
    sb.Append("recreated 'Nurse_Zombie' at (-0.74, 0, -0.50) - MESH NOT RESTORED\n");
}
var b = GameObject.Find("Nurse_Retopo");
if (b == null)
{
    b = new GameObject("Nurse_Retopo");
    b.transform.SetParent(rig.transform, false);
    b.transform.position = new Vector3(0.47f, 0f, -0.45f);
    b.transform.rotation = Quaternion.identity;
    b.transform.localScale = Vector3.one;
    sb.Append("recreated 'Nurse_Retopo' at (0.47, 0, -0.45) - MESH NOT RESTORED\n");
}
sb.Append("\nscene roots now: ");
foreach (var r in scene.GetRootGameObjects()) sb.Append(r.name).Append(", ");
return sb.ToString();
