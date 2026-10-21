var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
foreach (var n in new[] { "SideBySide", "RetopoNine", "PrefabLineup", "GlossCheck" })
{ var o = GameObject.Find(n); if (o != null) UnityEngine.Object.DestroyImmediate(o); }
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{ var g = GameObject.Find(n); if (g != null) g.SetActive(false); }

var root = new GameObject("Pair");
var po = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab");
var pr = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx");
var a = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(po, scene);
var b = (GameObject)UnityEngine.Object.Instantiate(pr);
a.transform.SetParent(root.transform, false); b.transform.SetParent(root.transform, false);
a.transform.position = new Vector3(-0.62f, 0f, 0f);
b.transform.position = new Vector3(0.62f, 0f, 0f);
foreach (var an in a.GetComponentsInChildren<Animator>(true)) an.enabled = false;
foreach (var an in b.GetComponentsInChildren<Animator>(true)) an.enabled = false;
var v = UnityEditor.SceneView.lastActiveSceneView;
v.pivot = new Vector3(0f, 0.88f, 0f);
var eye = new Vector3(0f, 0.88f, -3.2f);
v.rotation = Quaternion.LookRotation(v.pivot - eye, Vector3.up);
v.orthographic = true;
v.size = 1.05f;
v.Repaint();
var sa = a.GetComponentInChildren<SkinnedMeshRenderer>(true);
var sm = b.GetComponentInChildren<SkinnedMeshRenderer>(true);
return "L=original verts=" + sa.sharedMesh.vertexCount + " mat=" + sa.sharedMaterial.name
     + " smooth=" + sa.sharedMaterial.GetFloat("_Smoothness").ToString("F3")
     + " | R=retopo verts=" + sm.sharedMesh.vertexCount + " mat=" + sm.sharedMaterial.name
     + " smooth=" + sm.sharedMaterial.GetFloat("_Smoothness").ToString("F3");
