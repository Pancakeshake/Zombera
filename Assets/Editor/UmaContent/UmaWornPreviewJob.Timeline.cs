#if UNITY_EDITOR
// UmaWornPreviewJob.Timeline.cs
// Partial of UmaWornPreviewJob: the fit TIMELINE - one panel per deformation pass, base first, so a reviewer can point at
// the step that broke rather than at the finished mesh.
//
// WHY THIS IS A SEPARATE VIEW. Judging the fitted garment from its final state says what is wrong but never WHERE it went
// wrong. This pipeline's worst defects have all been produced mid-sequence: a pass that teleported a vertex into the arm,
// a chord push that stretched the longest edge by 80 mm, a stitch that pinched a rim. All of them are visible as a step
// change in a line-up and invisible in the result.
//
// The panels share a frame SIZE and differ only in centre, which is what makes them comparable: a later pass that inflates
// the garment has to show it against a fixed scale rather than against a re-fitted camera.
//
// It reuses this class's renderer rather than starting a second one - a camera, a light, the layer-31 culling mask and the
// bitmap glyphs are all already solved here, and a second implementation would be a second thing to get wrong.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaWornPreviewJob
    {
        /// <summary>Panels per sheet. Seven keeps a sheet near 3,000 px wide, which is still readable when downscaled.</summary>
        private const int TimelinePanelsPerSheet = 7;

        /// <summary>
        ///     Maps the BODY SPACE the fit works in onto the world the camera looks at. UMA slot space is Z-up (the body
        ///     reference is a bind-pose slot mesh), and the camera's up is Y, so without this every panel came back with the
        ///     character lying on its back - the first timeline sheet did exactly that.
        /// </summary>
        private static readonly Quaternion BodyToWorld = Quaternion.Euler(-90f, 0f, 0f);

        /// <summary>Queues a job that re-runs the fit on <paramref name="meshAssetPath" /> and renders one panel per pass.</summary>
        public static string QueueTimeline(string meshAssetPath, string label, string race = "HumanMale",
            string category = "Chest")
        {
            var jobName = "uma-fit-timeline-" + label;
            return EditorJobQueue.TryBegin(jobName, () => RunTimeline(meshAssetPath, label, race, category), out var error)
                ? "queued: " + jobName
                : "refused: " + error;
        }

        private static EditorJobResult RunTimeline(string meshAssetPath, string label, string race, string category)
        {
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

            var query = UmaBodySurfaceQuery.Build(body);

            var passes = CaptureFitPasses(mesh, body, query, clearance, region, pose, out var triangles,
                out var fitReason);
            if (passes == null) return EditorJobResult.Failure("fit failed: " + fitReason);

            var root = new GameObject("~UmaFitTimeline");
            root.hideFlags = HideFlags.DontSave;

            var cameraObject = new GameObject("~UmaFitTimelineCamera");
            cameraObject.hideFlags = HideFlags.DontSave;

            var lightObject = new GameObject("~UmaFitTimelineLight");
            lightObject.hideFlags = HideFlags.DontSave;

            try
            {
                var written = RenderTimeline(passes, triangles, body, root.transform, cameraObject, lightObject, label);
                return EditorJobResult.Success(
                    "timeline: " + passes.Count + " panel(s), " + clearance.ToString("F4") + " m shell\n" +
                    string.Join("\n", written));
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure(exception.GetType().Name + ": " + exception.Message);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
            }
        }

        /// <summary>
        ///     Runs the fit with pass capture on and returns the snapshots, or null with a reason. Capture is switched off
        ///     again in a finally: a static left true would make every later fit in the session copy its vertices 13 times.
        /// </summary>
        private static List<UmaGarmentFit.PassSnapshot> CaptureFitPasses(
            Mesh mesh, UmaBodyReference body, UmaBodySurfaceQuery query, float clearance, UmaFitRegion region,
            UmaRaceBonePose pose, out int[] triangles, out string reason)
        {
            triangles = Array.Empty<int>();
            UmaGarmentFit.CapturePasses = true;

            try
            {
                if (!UmaGarmentFit.TryFit(mesh.vertices, mesh.triangles, body, query, clearance, region, pose, false,
                        out var fit, out reason))
                    return null;

                triangles = fit.Triangles != null && fit.Triangles.Length > 0 ? fit.Triangles : mesh.triangles;
                return UmaGarmentFit.Snapshots.Count > 0 ? new List<UmaGarmentFit.PassSnapshot>(UmaGarmentFit.Snapshots) : null;
            }
            finally
            {
                UmaGarmentFit.CapturePasses = false;
            }
        }

        private static List<string> RenderTimeline(
            List<UmaGarmentFit.PassSnapshot> passes, int[] triangles, UmaBodyReference body, Transform parent,
            GameObject cameraObject, GameObject lightObject, string label)
        {
            Material garmentMaterial = null;
            Material bodyMaterial = null;

            var subjects = new List<Built>(passes.Count);
            try
            {
                garmentMaterial = MakeMaterial("garment", new Color(0.84f, 0.86f, 0.90f));
                bodyMaterial = MakeMaterial("body", new Color(0.78f, 0.62f, 0.52f));

                for (var i = 0; i < passes.Count; i++)
                {
                    var subject = BuildPassSubject(parent, passes[i], triangles, body, garmentMaterial, bodyMaterial, i);
                    if (subject != null) subjects.Add(subject);
                }

                if (subjects.Count == 0) throw new InvalidOperationException("no pass produced a renderable subject");

                var sharedSize = SharedFrameSize(subjects);
                var written = new List<string>();

                // The FULL subject list, not this chunk: ShowOnly can only deactivate the subjects it is handed, so a
                // chunk-scoped call leaves the previous chunk's last panel ACTIVE inside every later sheet.
                for (var start = 0; start < subjects.Count; start += TimelinePanelsPerSheet)
                {
                    var panels = new List<Panel>();

                    for (var i = start; i < subjects.Count && i < start + TimelinePanelsPerSheet; i++)
                    {
                        panels.Add(new Panel
                        {
                            subject = subjects[i],
                            yaw = 0f,
                            caption = passes[i].Label
                        });
                    }

                    var sheetLabel = label + "-timeline-" + (start / TimelinePanelsPerSheet + 1);
                    var sheet = WriteSheet(subjects, panels, sharedSize, cameraObject, lightObject, sheetLabel,
                        label + " — fit pass " + (start + 1) + ".." + (start + panels.Count) + " of " +
                        subjects.Count, out var renderedPanels);
                    written.Add(sheet);
                    if (renderedPanels < panels.Count)
                        written.Add("  INCOMPLETE: " + renderedPanels + " of " + panels.Count + " panels");
                }

                return written;
            }
            finally
            {
                // A failed render must not leak what this method allocated: the meshes and materials carry no
                // hideFlags and belong to no asset, so nothing in the editor can find a leaked one again.
                ReleaseSubjectMeshes(subjects);
                if (garmentMaterial != null) UnityEngine.Object.DestroyImmediate(garmentMaterial);
                if (bodyMaterial != null) UnityEngine.Object.DestroyImmediate(bodyMaterial);
            }
        }

        /// <summary>Destroys each subject's mesh and root; the two materials are released by the caller.</summary>
        private static void ReleaseSubjectMeshes(List<Built> subjects)
        {
            for (var i = 0; i < subjects.Count; i++)
            {
                if (subjects[i].root == null) continue;
                var root = subjects[i].root.gameObject;
                var filters = root.GetComponentsInChildren<MeshFilter>(true);
                for (var f = 0; f < filters.Length; f++)
                    if (filters[f].sharedMesh != null) UnityEngine.Object.DestroyImmediate(filters[f].sharedMesh);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        ///     One panel subject: the bare body plus the garment as it stood after one pass. Both are plain meshes on the
        ///     preview layer, so nothing in the open scene can leak into the frame.
        /// </summary>
        private static Built BuildPassSubject(
            Transform parent, UmaGarmentFit.PassSnapshot pass, int[] triangles, UmaBodyReference body,
            Material garmentMaterial, Material bodyMaterial, int index)
        {
            if (pass?.Vertices == null || pass.Vertices.Length == 0) return null;

            var go = new GameObject("Pass_" + index + "_" + pass.Label);
            go.layer = PreviewLayer;
            go.transform.SetParent(parent, false);

            AddMeshChild(go.transform, "Body", body.Vertices, body.Triangles, bodyMaterial);
            AddMeshChild(go.transform, "Garment", pass.Vertices, pass.Triangles ?? triangles, garmentMaterial);

            // FRAMED ON THE GARMENT, not the body. The body reference is the bind pose, so its bounds are 1.6 m wide with
            // the arms out; fitting that into a portrait panel is what shrank the shirt to a sliver on the first sheet.
            // The garment's own bounds are what a pass review is looking at.
            return new Built { root = go.transform, bounds = GarmentBounds(pass.Vertices) };
        }

        private static void AddMeshChild(
            Transform parent, string name, Vector3[] vertices, int[] triangles, Material material)
        {
            var go = new GameObject(name);
            go.layer = PreviewLayer;
            go.transform.SetParent(parent, false);

            var mesh = new Mesh { name = "timeline-" + name };
            if (vertices.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            // Rotated into world space at the vertex, not on the transform: the panel framing below is computed from these
            // bounds and treats them as world space, so a transform rotation would move the mesh out of its own frame.
            var upright = new Vector3[vertices.Length];
            for (var i = 0; i < vertices.Length; i++) upright[i] = BodyToWorld * vertices[i];

            mesh.SetVertices(upright);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        /// <summary></summary>
        /// <remarks>
        ///     A fresh material rather than the item's, so the timeline shows FORM: the authored albedo is warm white and
        ///     its shading hides exactly the creases a pass review is looking for.
        /// </remarks>
        private static Material MakeMaterial(string name, Color colour)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");

            var material = new Material(shader) { name = "timeline-" + name };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
            if (material.HasProperty("_Color")) material.SetColor("_Color", colour);
            return material;
        }

        /// <summary>One size for every panel: the largest garment step, plus a margin, so an inflation has to show.</summary>
        private static Vector3 SharedFrameSize(List<Built> subjects)
        {
            var size = subjects[0].bounds.size;
            for (var i = 1; i < subjects.Count; i++)
            {
                var other = subjects[i].bounds.size;
                size = new Vector3(Mathf.Max(size.x, other.x), Mathf.Max(size.y, other.y),
                    Mathf.Max(size.z, other.z));
            }

            // The panel is portrait and the shirt is not: a box that only just fits the shirt clips the sleeves at the
            // silhouette, so widen the narrow axis against the same vertical extent and add 12%.
            var height = Mathf.Max(size.y, size.z);
            return new Vector3(Mathf.Max(size.x, height * 0.55f), height, height) * 1.12f;
        }

        /// <summary>World-space bounds of one pass's garment, which is what each panel is centred on.</summary>
        private static Bounds GarmentBounds(Vector3[] vertices)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (var i = 0; i < vertices.Length; i++)
            {
                var point = BodyToWorld * vertices[i];
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }

            return new Bounds((min + max) * 0.5f, max - min);
        }

        /// <summary>The first Mesh under an asset path - an FBX holds its mesh as a sub-asset, so a plain Load does not find it.</summary>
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
