#if UNITY_EDITOR
// UmaFitTimelineScene.cs
// Builds the fit timeline INTO THE OPEN SCENE: one body per deformation pass, in a row, each captioned with the pass that
// produced it.
//
// WHY IN THE SCENE RATHER THAN AS A CONTACT SHEET. A sheet is a fixed viewpoint: every issue has to be described in words
// from one angle. In the scene the reviewer can orbit, zoom the armpit, look from underneath, and compare a step against
// the one beside it - which is what "point out issues" actually needs. It also costs no render step, so the line-up is
// available seconds after a fit instead of after a job that renders thirteen panels.
//
// The fit is re-run here rather than read from the item's assets, because the pass snapshots only exist while the fit is
// executing: the pipeline persists the SOURCE and the RESULT, never the twelve intermediate shapes. Capture is therefore
// switched on for this run only and switched off in a finally, so a static left set cannot make every later fit in the
// session copy its vertices.
//
// The row is rebuilt from scratch each time and can be cleared from the same menu. It is named with a "~" prefix so
// UmaSceneSweeper recognises it as temporary.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    /// <summary>Scene line-up of every pass the garment fitter applied.</summary>
    [InitializeOnLoad]
    public static class UmaFitTimelineScene
    {
        private const string RootName = "~UmaFitTimeline";

        private static GUIStyle _labelStyle;

        /// <summary>The Scene view pose and selection as they were before the row was framed.</summary>
        private struct ViewState
        {
            public Vector3 pivot;
            public Quaternion rotation;
            public float size;
            public bool orthographic;
            public GameObject selection;
        }

        private static ViewState _savedView;
        private static bool _hasSavedView;

        /// <summary>
        ///     Hooks the Scene view so the captions are drawn over the row. Drawn rather than authored as objects because a
        ///     MonoBehaviour in an EDITOR assembly cannot be attached to a GameObject at all - AddComponent returns null for
        ///     it, which is the null reference the first build of this tool died on - and a 3D text component would need a
        ///     font asset plus a material that survives URP.
        /// </summary>
        static UmaFitTimelineScene()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        private static void OnSceneGui(SceneView view)
        {
            var root = FindRoot();
            if (root == null) return;

            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 12
                };
                _labelStyle.normal.textColor = new Color(1f, 0.92f, 0.45f);
            }

            // The holder's NAME is the caption, so the label cannot drift from the body it belongs to.
            for (var i = 0; i < root.transform.childCount; i++)
            {
                var holder = root.transform.GetChild(i);
                var anchor = holder.position + Vector3.up * LabelHeight;
                Handles.Label(anchor, holder.name, _labelStyle);
                Handles.DrawLine(anchor, holder.position + Vector3.up * 2.02f);
            }
        }

        private static GameObject FindRoot()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.IsValid()) return null;

            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
                if (roots[i] != null && roots[i].name == RootName)
                    return roots[i];

            return null;
        }

        /// <summary>
        ///     Gap between bodies. The body reference is the BIND POSE, so its arms are out: a narrower gap overlaps them and
        ///     the comparison stops being readable.
        /// </summary>
        private const float BodySpacing = 1.9f;

        private const float LabelHeight = 2.18f;

        /// <summary>Bodies the initial view frames. The rest of the row is there to pan to.</summary>
        private const float VisibleBodies = 7f;

        private static readonly Quaternion BodyToWorld = Quaternion.Euler(-90f, 0f, 0f);

        [MenuItem("Tools/Items/UMA/Fit Timeline (In Scene)/Build From Selection", priority = 220)]
        public static void MenuBuildFromSelection()
        {
            var path = Selection.activeObject == null
                ? null
                : AssetDatabase.GetAssetPath(Selection.activeObject);

            if (!TryResolveMesh(path, out var meshPath, out var label))
            {
                Debug.LogWarning("[UmaFitTimelineScene] select an item folder, a model FBX, or a recipe/slot inside an " +
                                 "item and try again.");
                return;
            }

            // THE ITEM'S OWN RACE AND SLOT, from its recipe. A fixed HumanMale/Chest pair reported a different fit,
            // captioned as if it were the item's own passes; when the pair cannot be read, nothing is built.
            var recipe = FindItemRecipe(meshPath);
            if (recipe == null || recipe.compatibleRaces == null || recipe.compatibleRaces.Count == 0 ||
                string.IsNullOrEmpty(recipe.wardrobeSlot))
            {
                Debug.LogWarning("[UmaFitTimelineScene] not fitting '" + label + "': its item records no wardrobe " +
                                 "recipe with a compatible race and a wardrobe slot, so a guessed race/slot would " +
                                 "present a fit this item never had.");
                return;
            }

            var race = recipe.compatibleRaces[0];
            var category = recipe.wardrobeSlot;
            Debug.Log("[UmaFitTimelineScene] " + QueueBuild(meshPath, label, race, category) + " for '" + label +
                      "' (" + meshPath + ")  race=" + race + "  category=" + category);
        }

        [MenuItem("Tools/Items/UMA/Fit Timeline (In Scene)/Clear", priority = 221)]
        public static void MenuClear()
        {
            var removed = Clear();
            Debug.Log(removed > 0
                ? "[UmaFitTimelineScene] cleared " + removed + " timeline object(s)."
                : "[UmaFitTimelineScene] nothing to clear.");
        }

        /// <summary>Queues the build as an editor job - a scene write must never run inside a tool call.</summary>
        public static string QueueBuild(string meshAssetPath, string label, string race, string category)
        {
            var jobName = "uma-fit-timeline-scene-" + label;
            return EditorJobQueue.TryBegin(jobName, () => Run(meshAssetPath, label, race, category), out var error)
                ? "queued"
                : "refused: " + error;
        }

        /// <summary>Destroys the timeline root, if it exists. Returns how many objects went with it.</summary>
        public static int Clear()
        {
            var removed = 0;

            // Roots only: every timeline object lives under the one root, so a root scan cannot miss part of a row or
            // delete something a reviewer happened to parent under it by accident.
            var scene = SceneManager.GetActiveScene();
            var sceneWasDirty = scene.IsValid() && scene.isDirty;
            var roots = scene.GetRootGameObjects();

            for (var i = 0; i < roots.Length; i++)
            {
                // PREFIX, not equality. Unity renames a second object of the same name to "~UmaFitTimeline (1)", so an
                // exact match left every earlier row in the scene - which is what made the line-up double up around the
                // seventh body: the rebuilt row was drawn on top of the previous three.
                if (roots[i] == null || !roots[i].name.StartsWith(RootName, StringComparison.Ordinal)) continue;

                removed += roots[i].GetComponentsInChildren<Transform>(true).Length;
                UnityEngine.Object.DestroyImmediate(roots[i]);
            }

            // The row's view comes back with the row, and destroying objects dirties the scene - so clearing must
            // undo both, under the same "only if it was clean before" rule the build uses.
            RestoreSceneView();
            if (removed > 0) RestoreDirtiness(scene, sceneWasDirty);

            return removed;
        }

        private static EditorJobResult Run(string meshAssetPath, string label, string race, string category)
        {
            // ONE catch around the whole body, reporting ToString() rather than Message: EditorJobQueue logs only the
            // message, so a NullReferenceException from inside here would otherwise arrive with no line number at all -
            // which is exactly what the first run of this tool did.
            try
            {
                return RunUnsafe(meshAssetPath, label, race, category);
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure("timeline build failed: " + exception);
            }
        }

        private static EditorJobResult RunUnsafe(string meshAssetPath, string label, string race, string category)
        {
            // CLEAN-VS-DIRTY IS READ BEFORE THE ROW IS TOUCHED, exactly as UmaSceneSweeper does it: a scene that was
            // already dirty holds the user's unsaved work, and clearing its flag would hide that work. A scene that was
            // clean is put back to clean in memory afterwards - never by saving, because the open scene may be a world
            // scene of ~1.7 GB that is fully regenerated.
            var scene = SceneManager.GetActiveScene();
            var sceneWasDirty = scene.IsValid() && scene.isDirty;

            var mesh = LoadFirstMesh(meshAssetPath);
            if (mesh == null) return EditorJobResult.Failure("no Mesh under " + meshAssetPath);

            if (!UmaBodyReference.TryLoad(race, out var body, out var bodyReason))
                return EditorJobResult.Failure("no body: " + bodyReason);

            if (!UmaRaceBonePose.TryLoad(race, out var pose, out var poseReason))
                return EditorJobResult.Failure("no skeleton: " + poseReason);

            if (!UmaFitRegionCatalog.TryResolve(category, pose, body, out var region, out var regionReason))
                return EditorJobResult.Failure("no region for '" + category + "': " + regionReason);

            var clearance = float.IsNaN(UmaFitToBodyStage.ClearanceOverrideMetres)
                ? UmaFitToBodyStage.DefaultClearance(category)
                : UmaFitToBodyStage.ClearanceOverrideMetres;

            var passes = Capture(mesh, body, clearance, region, pose, out var triangles, out var fitReason);
            if (passes == null) return EditorJobResult.Failure("fit failed: " + fitReason);

            Clear();
            var root = new GameObject(RootName);

            // CLEAR OF THE SCENE'S OWN CONTENT. The row used to be built at the origin, which in Clothes Fitting is where
            // FittingRig's avatar stands: a timeline body and the scene's body ended up inside each other and read as
            // "duplicated around 7". The row is now placed beyond everything already in the scene.
            root.transform.position = FindFreeOrigin();

            BuildRow(root.transform, passes, triangles, body);
            AddLight(root.transform, passes.Count);

            // THE ROW IS NEVER PART OF A SAVED SCENE. Its meshes carry HideFlags.DontSave, so a save would serialise
            // MeshFilters whose meshes were never written and leave the row as empty GameObjects. DontSaveInEditor
            // (rather than DontSave) keeps the objects out of the file while a scene change still unloads them.
            var rowObjects = root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < rowObjects.Length; i++)
                rowObjects[i].gameObject.hideFlags |= HideFlags.DontSaveInEditor;

            SelectAndFrame(root, passes.Count);
            RestoreDirtiness(scene, sceneWasDirty);

            return EditorJobResult.Success("timeline: " + passes.Count + " body/bodies at " +
                                           clearance.ToString("F4") + " m shell  race=" + race + "  category=" +
                                           category + "\n" + string.Join(", ", LabelList(passes)));
        }

        private static List<UmaGarmentFit.PassSnapshot> Capture(
            Mesh mesh, UmaBodyReference body, float clearance, UmaFitRegion region, UmaRaceBonePose pose,
            out int[] triangles, out string reason)
        {
            triangles = Array.Empty<int>();
            UmaGarmentFit.CapturePasses = true;

            try
            {
                if (!UmaGarmentFit.TryFit(mesh.vertices, mesh.triangles, body, UmaBodySurfaceQuery.Build(body), clearance,
                        region, pose, false, out var fit, out reason))
                    return null;

                triangles = fit.Triangles != null && fit.Triangles.Length > 0 ? fit.Triangles : mesh.triangles;
                return UmaGarmentFit.Snapshots.Count > 0
                    ? new List<UmaGarmentFit.PassSnapshot>(UmaGarmentFit.Snapshots)
                    : null;
            }
            finally
            {
                UmaGarmentFit.CapturePasses = false;
            }
        }

        private static void BuildRow(
            Transform root, List<UmaGarmentFit.PassSnapshot> passes, int[] triangles, UmaBodyReference body)
        {
            // TWO materials, because one shared grey made the garment invisible against the body it is fitted to: the whole
            // row read as a queue of identical white figures. Skin under cloth is the distinction every panel is about.
            var bodyMaterial = MakeMaterial("fit-timeline-body", new Color(0.72f, 0.56f, 0.47f));
            var garmentMaterial = MakeMaterial("fit-timeline-garment", new Color(0.80f, 0.85f, 0.95f));

            // ONE ROW, LAID OUT FROM THE ROOT RIGHTWARDS. Wrapping it into two rows was tried and is wrong here: both rows
            // start at x = 0, so in a front view the second row stands directly behind the first and the bodies overlap.
            //
            // The row is NOT centred on the root: centring put its middle on the free point, so it reached back across the
            // scene's own avatar and the two overlapped around body 6 - which is what "doubled up around 7" was.
            for (var i = 0; i < passes.Count; i++)
            {
                var x = i * BodySpacing;
                const float z = 0f;

                var holder = new GameObject((i + 1).ToString("00") + "  " + passes[i].Label);
                holder.transform.SetParent(root, false);
                holder.transform.localPosition = new Vector3(x, 0f, z);

                AddMesh(holder.transform, "Body", body.Vertices, body.Triangles, bodyMaterial);
                AddMesh(holder.transform, "Garment", passes[i].Vertices, passes[i].Triangles ?? triangles, garmentMaterial);

                // The caption is DRAWN, not an object: a MonoBehaviour living in an editor assembly cannot be attached to
                // a GameObject at all (AddComponent returns null for it), and a 3D text component would need a font asset
                // plus a material that survives URP. Scene-view labels come free and always face the camera.
            }
        }

        /// <summary>
        ///     One mesh child. The vertices are rotated into world space here rather than on the transform, because the fit
        ///     works in UMA slot space (Z-up) and a transform rotation would also rotate the caption positions that are
        ///     placed in this object's local space.
        /// </summary>
        private static void AddMesh(Transform parent, string name, Vector3[] vertices, int[] triangles, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            var mesh = new Mesh { name = "fit-timeline-" + name, hideFlags = HideFlags.DontSave };
            if (vertices.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            var upright = new Vector3[vertices.Length];
            for (var i = 0; i < vertices.Length; i++) upright[i] = BodyToWorld * vertices[i];

            mesh.SetVertices(upright);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        /// <summary>
        ///     A light in the row's own hierarchy. The scene's ambient alone left every body flat white, which is exactly
        ///     the shading that hides a crease - and hiding creases is the one thing a pass review cannot afford.
        /// </summary>
        private static void AddLight(Transform root, int count)
        {
            var lightObject = new GameObject("Key Light");
            lightObject.transform.SetParent(root, false);

            // OFF THE ROW. A directional light lights from its rotation alone, so its position only decides where the gizmo
            // is drawn - and at the root origin that put a "Key Light" gizmo and its handle in the middle of the line-up.
            lightObject.transform.localPosition = new Vector3(0f, 4.5f, -9f);
            lightObject.transform.rotation = Quaternion.Euler(38f, -28f, 0f);

            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.color = new Color(1f, 0.97f, 0.93f);
            light.shadows = LightShadows.None;
        }

        /// <summary>
        ///     Frames the row and then forces a FRONT view. FrameSelected alone left the camera at whatever angle was last
        ///     used, so the row receded diagonally and the far bodies were clipped - the line-up is only comparable if every
        ///     body is seen the same way.
        /// </summary>
        /// <summary>
        ///     A point clear of every renderer already in the scene, so the row can never be built inside the scene's own
        ///     avatar. Placed to the +X side and kept at ground level, so the bodies still stand on Y = 0.
        /// </summary>
        private static Vector3 FindFreeOrigin()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var hasBounds = false;
            var bounds = new Bounds(Vector3.zero, Vector3.zero);

            if (scene.IsValid())
            {
                var roots = scene.GetRootGameObjects();
                for (var i = 0; i < roots.Length; i++)
                {
                    if (roots[i] == null || roots[i].name.StartsWith(RootName, StringComparison.Ordinal)) continue;

                    var renderers = roots[i].GetComponentsInChildren<Renderer>(true);
                    for (var r = 0; r < renderers.Length; r++)
                    {
                        if (!hasBounds)
                        {
                            bounds = renderers[r].bounds;
                            hasBounds = true;
                            continue;
                        }

                        bounds.Encapsulate(renderers[r].bounds);
                    }
                }
            }

            return hasBounds ? new Vector3(bounds.max.x + 2.5f, 0f, bounds.center.z) : Vector3.zero;
        }

        private static void SelectAndFrame(GameObject root, int count)
        {
            // BORROWED, NOT TAKEN: the pose is captured before the first write and put back by Clear(). The row exists
            // to be reviewed, so the view has to move while it exists - but the reviewer's own working view must come
            // back when the row does.
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView != null)
            {
                _savedView = new ViewState
                {
                    pivot = sceneView.pivot,
                    rotation = sceneView.rotation,
                    size = sceneView.size,
                    orthographic = sceneView.orthographic,
                    selection = Selection.activeGameObject
                };
                _hasSavedView = true;
            }

            Selection.activeGameObject = root;
            if (sceneView == null) return;

            sceneView.rotation = Quaternion.identity;

            // FRAMED FROM THE ROW'S OWN BOUNDS, not from the selection: Setting Selection and calling FrameSelected in the
            // same call framed nothing, because a selection change is applied at the end of the frame - the view kept
            // whatever zoom it had and the row came out at a quarter of the panel. An explicit LookAt was also wrong: its
            // third argument is not a camera distance. `size` is the half-height of the view in world units, so the
            // half-WIDTH the panel can show is size * aspect and the row has to be fitted against that.
            var renderers = root.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);

            var aspect = Mathf.Max(0.5f,
                sceneView.position.width / Mathf.Max(1f, sceneView.position.height));

            // FRAME ABOUT SEVEN BODIES, not the whole row. The row is 23 m long and 2 m tall, so fitting all of it makes each
            // body ~90 px high: a shape, not a garment. Framing the left end at a readable size and letting the reviewer pan
            // is the better trade.
            var framedHalfWidth = Mathf.Min(bounds.extents.x, VisibleBodies * BodySpacing * 0.5f);
            var halfHeight = Mathf.Max(bounds.extents.y, framedHalfWidth / aspect);

            // ORTHOGRAPHIC, because `size` is the orthographic half-height and a perspective view keeps its own camera
            // distance (cameraDistance is read-only), so writing size in perspective left the row at a quarter of the
            // panel. Ortho also removes perspective foreshortening, which is what makes a row of shapes comparable.
            sceneView.orthographic = true;
            sceneView.pivot = new Vector3(bounds.min.x + framedHalfWidth, bounds.center.y, bounds.center.z);
            sceneView.size = halfHeight * 1.12f;
            sceneView.Repaint();
        }

        /// <summary>
        ///     Puts the Scene view pose and selection back the way <see cref="SelectAndFrame" /> found them, when the row
        ///     is cleared. A rebuild calls <see cref="Clear" /> first, so a second build restores the ORIGINAL view rather
        ///     than the previous row's.
        /// </summary>
        private static void RestoreSceneView()
        {
            if (!_hasSavedView) return;
            _hasSavedView = false;

            Selection.activeGameObject = _savedView.selection;

            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null) return;

            sceneView.orthographic = _savedView.orthographic;
            sceneView.pivot = _savedView.pivot;
            sceneView.rotation = _savedView.rotation;
            sceneView.size = _savedView.size;
            sceneView.Repaint();
        }

        /// <summary>
        ///     Restores the active scene's dirty flag in memory. Only a scene that was CLEAN when the run found it is
        ///     cleared: if it was already dirty, that dirtiness is the user's unsaved work and clearing it would hide
        ///     their changes. Never saves and never unloads.
        /// </summary>
        private static void RestoreDirtiness(Scene scene, bool wasDirtyBefore)
        {
            if (wasDirtyBefore || !scene.IsValid() || !scene.isDirty) return;

            // SceneDirtiness.ClearAll is the only in-memory lever this project has, and it clears EVERY loaded scene,
            // so it is used only when this scene is the only dirty one. Otherwise the flag stays, which is the honest
            // outcome: the row did leave this scene dirty.
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var other = SceneManager.GetSceneAt(i);
                if (other != scene && other.isLoaded && other.isDirty) return;
            }

            var cleared = SceneDirtiness.ClearAll();
            if (cleared > 0)
                Debug.Log("[UmaFitTimelineScene] cleared " + cleared + " dirty scene flag(s) in memory in '" +
                          scene.name + "'; it was clean before, nothing was saved.");
        }

        private static Material MakeMaterial(string name, Color colour)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");

            var material = new Material(shader) { name = name, hideFlags = HideFlags.DontSave };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
            if (material.HasProperty("_Color")) material.SetColor("_Color", colour);
            return material;
        }

        private static string[] LabelList(List<UmaGarmentFit.PassSnapshot> passes)
        {
            var labels = new string[passes.Count];
            for (var i = 0; i < passes.Count; i++) labels[i] = passes[i].Label;
            return labels;
        }

        /// <summary>
        ///     Finds the mesh an item was fitted from, so the menu can be used with whatever is selected in the Project
        ///     window: the model FBX, the item folder, or a recipe/slot living inside it.
        /// </summary>
        private static bool TryResolveMesh(string assetPath, out string meshPath, out string label)
        {
            meshPath = null;
            label = null;

            if (string.IsNullOrEmpty(assetPath)) return false;

            if (IsModel(assetPath))
            {
                meshPath = assetPath;
                label = Path.GetFileNameWithoutExtension(assetPath);
                return true;
            }

            if (!AssetDatabase.IsValidFolder(assetPath)) assetPath = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');

            // Walk up a few levels: an item folder holds Model/, and a recipe or slot sits one or two folders below the
            // item. Three levels covers every layout this pipeline produces without inventing a rule for the rest.
            for (var depth = 0; depth < 3 && !string.IsNullOrEmpty(assetPath); depth++)
            {
                var modelFolder = assetPath + "/Model";
                if (AssetDatabase.IsValidFolder(modelFolder) && TryFirstModel(modelFolder, out meshPath))
                {
                    label = Path.GetFileName(assetPath);
                    return true;
                }

                if (TryFirstModel(assetPath, out meshPath))
                {
                    label = Path.GetFileName(assetPath);
                    return true;
                }

                assetPath = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            }

            return false;
        }

        /// <summary>The item's own recipe: it records the race its fit used and the category it was fitted to.</summary>
        private static UMA.CharacterSystem.UMAWardrobeRecipe FindItemRecipe(string meshPath)
        {
            var folder = Path.GetDirectoryName(meshPath)?.Replace('\\', '/');

            // The mesh normally sits in <Item>/Model/, whose parent is the item itself.
            if (string.Equals(Path.GetFileName(folder), "Model", StringComparison.OrdinalIgnoreCase))
                folder = Path.GetDirectoryName(folder)?.Replace('\\', '/');

            var guids = AssetDatabase.FindAssets("t:UMAWardrobeRecipe", new[] { folder });
            for (var i = 0; i < guids.Length; i++)
            {
                var recipe = AssetDatabase.LoadAssetAtPath<UMA.CharacterSystem.UMAWardrobeRecipe>(
                    AssetDatabase.GUIDToAssetPath(guids[i]));
                if (recipe != null) return recipe;
            }

            return null;
        }

        private static bool TryFirstModel(string folder, out string meshPath)
        {
            meshPath = null;
            var guids = AssetDatabase.FindAssets("t:Model", new[] { folder });

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!IsModel(path)) continue;

                meshPath = path;
                return true;
            }

            return false;
        }

        private static bool IsModel(string path) =>
            !string.IsNullOrEmpty(path) && path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);

        private static Mesh LoadFirstMesh(string assetPath)
        {
            var direct = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (direct != null) return direct;

            var assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            for (var i = 0; i < assets.Length; i++)
                if (assets[i] is Mesh mesh)
                    return mesh;

            return null;
        }
    }
}
#endif
