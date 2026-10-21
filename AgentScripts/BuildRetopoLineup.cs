// Build a Unity scene with all nine retopo zombies standing in a row, each on its OWN rig.
//
// WHY ITS OWN RIG. Measured, and it is the finding that decides this: a retopo FBX renders correctly on the
// armature that ships inside it, and collapses when its mesh is moved onto a zombie prefab's skeleton. The
// two skeletons are not interchangeable - the prefab rigs are centimetre rigs whose bindposes sit ~0.96 apart,
// the retopo rigs are authored so the same bones sit 100x closer - so the mesh's bindposes and the driving
// skeleton's transforms disagree by that factor and the character folds in on itself.
//
// So the scene instantiates the FBX assets directly. Each brings its own armature, its own bindposes and its
// own avatar, which is exactly the combination that renders correctly, and it needs no re-export and no edit
// to any shipping prefab.
//
// A light and a camera are placed too, so opening the scene shows the characters lit rather than unlit.
// Nothing existing is modified: this writes ONE new scene, and leaves the currently open scene untouched.
//
// Entry point: BuildRetopoLineup.Build
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.AgentScripts
{
    internal static class BuildRetopoLineup
    {
        private const string ScenePath = "Assets/00_Scenes/RetopoLineup.unity";

        private static readonly (string Name, string Fbx)[] Roster =
        {
            ("Civilian_Male", "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.fbx"),
            ("Construction", "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.fbx"),
            ("Farmer", "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.fbx"),
            ("Firefighter", "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.fbx"),
            ("Hazmat", "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.fbx"),
            ("Patient", "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx"),
            ("Mechanic", "Assets/01_Game/04_Zombies/Assets/Mechanic/Retopo/Mechanic_Retopo.fbx"),
            ("Soldier", "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.fbx"),
            ("Stripper", "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.fbx"),
        };

        internal static string Build()
        {
            var log = new StringBuilder();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Each rig is authored at a 0.01 object scale, so a unit-space spacing would stack them.
            const float spacing = 1.6f;
            float x = 0f;
            int placed = 0;

            foreach (var entry in Roster)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(entry.Fbx);
                if (asset == null) { log.AppendLine($"{entry.Name}: FBX NOT FOUND"); continue; }
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                if (inst == null) { log.AppendLine($"{entry.Name}: instantiate failed"); continue; }

                // Placed by RENDERED bounds, not by the transform: the armature's origin is not the
                // character's feet for these rigs, and a placement based on it buries them in the floor.
                var renderers = inst.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length > 0)
                {
                    var b = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                    // Shift so the lowest point sits on Y=0 and the figure centres on its slot.
                    inst.transform.position += new Vector3(x - b.center.x, -b.min.y, -b.center.z);
                }
                else
                {
                    inst.transform.position = new Vector3(x, 0f, 0f);
                }

                inst.name = $"{placed + 1:D2}_{entry.Name}_Retopo";
                // A label that does not need the Hierarchy open to read.
                //
                // NO rotation on the label. A TextMesh faces -Z by default, which is the direction the camera
                // at -Z looks toward, so a 180-degree turn - which `LookAt`-style thinking suggests - renders
                // the text MIRRORED. An earlier version of this scene did exactly that and every name came out
                // backwards.
                //
                // `characterSize` is in WORLD units per font unit, so at 0.05 a nine-character name is over
                // 2 m wide - wider than the 1.6 m slot, which made every label overlap its neighbours. 0.018
                // keeps a name inside its own slot.
                var label = new GameObject($"{entry.Name}_label");
                label.transform.position = new Vector3(x, 2.05f, 0f);
                var text = label.AddComponent<TextMesh>();
                text.text = entry.Name;
                text.characterSize = 0.018f;
                text.fontSize = 90;
                text.anchor = TextAnchor.MiddleCenter;
                text.color = new Color(1f, 0.95f, 0.8f, 1f);

                var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
                log.AppendLine($"{entry.Name}: at x={x:F2} tris={(smr != null && smr.sharedMesh != null ? smr.sharedMesh.triangles.Length / 3 : 0)} " +
                               $"armature={(smr != null && smr.rootBone != null && smr.rootBone.root != null ? smr.rootBone.root.name : "-")}");
                placed++;
                x += spacing;
            }

            // A ground plane so the figures read as standing rather than floating, and so their feet have
            // something to catch a shadow.
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.position = new Vector3((x - spacing) * 0.5f, 0f, 0f);
            ground.transform.localScale = new Vector3(8f, 1f, 4f);
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.color = new Color(0.22f, 0.23f, 0.25f);
            ground.GetComponent<Renderer>().sharedMaterial = mat;

            var lightGo = new GameObject("Key Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.35f;
            light.color = new Color(1f, 0.97f, 0.92f);
            // Angled from BEHIND the camera, which sits at -Z looking toward +Z, so the row is front-lit and
            // every character is lit from the same side.
            lightGo.transform.rotation = Quaternion.Euler(30f, -22f, 0f);

            var fillGo = new GameObject("Fill Light");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.75f, 0.82f, 1f);
            fillGo.transform.rotation = Quaternion.Euler(14f, 35f, 0f);

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var camera = camGo.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.13f, 0.14f, 0.17f, 1f);
            camera.fieldOfView = 30f;
            float centre = (x - spacing) * 0.5f;
            // Framed from the row's own extent. Both earlier attempts got this wrong in opposite directions:
            // a fixed -8.5 m cropped the two end characters, and a `halfSpan / tan(fov/2 * aspect)` formula
            // pushed the camera to 28 m and left the row a thin strip in the middle of the frame. The right
            // relation uses the horizontal half-angle, `atan(tan(vfov/2) * aspect)`, and the framing constant
            // is chosen so the row fills about 85% of the frame width at the 1800x760 render aspect.
            float aspect = 1800f / 760f;
            float halfSpan = (x - spacing) * 0.5f + 1.1f;
            float horizontalHalfAngle = Mathf.Atan(Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * aspect);
            float distance = halfSpan / Mathf.Tan(horizontalHalfAngle) / 0.85f;
            camGo.transform.position = new Vector3(centre, 1.05f, -distance);
            camGo.transform.LookAt(new Vector3(centre, 1.00f, 0f));

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath) ?? "Assets");
            bool ok = EditorSceneManager.SaveScene(scene, ScenePath);
            log.AppendLine($"placed {placed}/{Roster.Length}; scene saved={ok} -> {ScenePath}");
            log.AppendLine("Open it with File > Open Scene, or double-click the asset.");
            return log.ToString();
        }
    }
}
