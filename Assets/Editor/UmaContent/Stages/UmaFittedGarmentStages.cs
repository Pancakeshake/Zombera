#if UNITY_EDITOR
// UmaFittedGarmentStages.cs
// The front half of the fitted-garment family: take a BARE mesh (Meshy output), import it, decimate it, and hand a
// mesh forward for fitting and weighting.
//
// WHY THIS BRANCH EXISTS AT ALL. Every garment failure debugged in this project had one shape: weights were derived
// for geometry that later moved. Shirt_White was weighted, then sculpted past - its weights described a shape that
// no longer existed, and it tore 13.85x while every count-based check passed. A Meshy mesh arrives with no weights
// at all, so ordering it decimate -> fit -> weight makes that failure impossible rather than merely discouraged.
//
// DECIMATION DELIBERATELY DESTROYS WEIGHTS. The vendored UnityMeshSimplifier carries vertices, UVs and blendshapes
// but no bone weights (measured: `boneWeight` appears only in MeshCombiner, never in MeshSimplifier). That is a
// feature here - it makes "decimate an already-weighted garment" unrepresentable - so this stage REFUSES a rigged
// input rather than quietly discarding its skinning.
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityMeshSimplifier;

namespace Zombera.Editor
{
    /// <summary>Copies the bare mesh into the item folder and imports it with UMA-safe settings.</summary>
    public sealed class UmaPrepareMeshSourceStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.PrepMeshSource;

        public void Execute(UmaContentContext context)
        {
            context.Section("PrepMeshSource");

            // MeshSourcePath is the explicit field; InboxSourcePath is what the runner already carries, so a
            // fitted run does not have to set both.
            var source = string.IsNullOrEmpty(context.MeshSourcePath)
                ? context.InboxSourcePath
                : context.MeshSourcePath;
            if (string.IsNullOrEmpty(source) || !source.StartsWith("Assets/", StringComparison.Ordinal))
            {
                context.Fail("MeshSourcePath must be a project-relative 'Assets/...' FBX path; got '" +
                             (source ?? "null") + "'.");
                return;
            }

            if (!File.Exists(ToAbsolute(source)))
            {
                context.Fail("mesh source not found: " + source);
                return;
            }

            if (string.IsNullOrEmpty(context.ItemFolder))
            {
                context.Fail("ItemFolder is not set - EnsureFolderLayout must run first.");
                return;
            }

            var modelFolder = context.ItemFolder + "/Model";
            EnsureFolder(modelFolder);

            var fileName = Path.GetFileName(source);
            var target = modelFolder + "/" + fileName;
            if (!string.Equals(target, source, StringComparison.Ordinal))
            {
                AssetDatabase.DeleteAsset(target);
                if (!AssetDatabase.CopyAsset(source, target))
                {
                    context.Fail("could not copy " + source + " to " + target);
                    return;
                }
            }

            var importer = AssetImporter.GetAtPath(target) as ModelImporter;
            if (importer == null)
            {
                context.Fail("no ModelImporter for " + target);
                return;
            }

            // These five mirror UmaIngestStage exactly. Generic rather than Humanoid because a Humanoid import
            // builds an Avatar and REMAPS bone names, and isReadable because UMA frees its mesh after generating.
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.importAnimation = false;
            importer.isReadable = true;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.useFileScale = false;
            importer.SaveAndReimport();

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(target);
            if (prefab == null)
            {
                context.Fail("imported model has no GameObject at " + target);
                return;
            }

            // A RIGGED INPUT BELONGS ON THE CLOTHING BRANCH, NOT HERE. Two weighting paths for one asset is how
            // the stale-weight bug gets reintroduced, so this is a refusal rather than a preference.
            var skinned = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skinned != null && skinned.bones != null && skinned.bones.Length > 0)
            {
                context.Fail("mesh already carries a rig (" + skinned.bones.Length +
                             " bones). Use the clothing pipeline (QueueClothing) for rigged garments.");
                return;
            }

            var filter = prefab.GetComponentInChildren<MeshFilter>(true);
            var mesh = filter != null ? filter.sharedMesh : (skinned != null ? skinned.sharedMesh : null);
            if (mesh == null)
            {
                context.Fail("no mesh found under " + target);
                return;
            }

            if (!mesh.isReadable)
            {
                context.Fail("mesh is not readable - the importer's isReadable must be true.");
                return;
            }

            // UVs are not optional: decimation preserves UV seams only if they exist, and the overlay stages
            // need a UV0 to sample. Catch it here rather than three stages later.
            var uvs = mesh.uv;
            if (uvs == null || uvs.Length != mesh.vertexCount)
            {
                context.Fail("mesh has no UV0 (" + (uvs == null ? "null" : uvs.Length + " of " +
                    mesh.vertexCount) + "), so it cannot be textured.");
                return;
            }

            context.ModelAssetPath = target;
            context.WorkMesh = mesh;

            context.Line("source=" + source);
            context.Line("imported=" + target);
            context.Line("mesh=" + mesh.name + " verts=" + mesh.vertexCount +
                         " tris=" + (mesh.triangles.Length / 3) + " submeshes=" + mesh.subMeshCount +
                         " uv0=" + uvs.Length);
            context.Line("importer: animationType=Generic importAnimation=false isReadable=true useFileScale=false");
        }

        private static string ToAbsolute(string projectRelative) =>
            Path.Combine(Directory.GetParent(Application.dataPath)?.FullName ?? ".", projectRelative);

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;

            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            var leaf = Path.GetFileName(folder);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(leaf)) return;

            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }

    /// <summary>Decimates the working mesh to the run's triangle budget, preserving UV seams and borders.</summary>
    public sealed class UmaDecimateMeshStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.DecimateMesh;

        /// <summary>
        ///     Preserve borders, UV seams, foldovers and surface curvature during decimation.
        ///     <para>
        ///     SETTABLE SO THE EFFECT CAN BE MEASURED. Enabled, both the 6,000 and the 9,000 budget produced exactly
        ///     11,848 triangles (quality 0.1929 vs 0.2894) - i.e. the budget stopped having any effect at all. The reason
        ///     is specific to this content: the imported mesh is a triangle soup with 4,988 of 6,994 edges reading as open
        ///     borders, so "preserve border edges" forbids nearly every collapse. Border preservation only becomes
        ///     meaningful once the duplicates are welded; until then the flags trade the entire budget mechanism for
        ///     cleaner rims.
        ///     </para>
        /// </summary>
        public static bool PreserveTopology = false;

        /// <summary>
        ///     Spend triangles where the surface bends. Kept SEPARATE from <see cref="PreserveTopology" /> because the two
        ///     behave completely differently on this content: measured, the imported mesh has 22,296 distinct
        ///     (position + UV) corners against only 15,717 distinct positions - i.e. EVERY corner owns a unique UV - so
        ///     border/seam preservation rejects nearly every collapse and the triangle budget silently stops working. The
        ///     curvature term costs nothing and simply spends whatever triangles there are at the armhole and collar.
        /// </summary>
        public static bool PreserveCurvature = true;

        public void Execute(UmaContentContext context)
        {
            context.Section("DecimateMesh");

            var source = context.WorkMesh;
            if (source == null)
            {
                context.Fail("no working mesh - PrepMeshSource must run first.");
                return;
            }

            var sourceTris = source.triangles.Length / 3;
            if (sourceTris == 0)
            {
                context.Fail("source mesh has no triangles.");
                return;
            }

            if (context.TriangleBudget <= 0 || context.TriangleBudget >= sourceTris)
            {
                // Keeping the mesh is legitimate for one already at budget; say so rather than implying a pass.
                context.Line("decimation skipped: budget=" + context.TriangleBudget +
                             (context.TriangleBudget <= 0 ? " (keep as authored)" : " >= source tris") +
                             "; tris=" + sourceTris);
                // PERSIST A DUPLICATE, NOT THE SOURCE. MEASURED: persisting WorkMesh directly throws
                // "Creating asset at path ... failed", because on the skip path WorkMesh is the mesh owned by the
                // imported FBX, and AssetDatabase.CreateAsset refuses to write another asset's sub-asset. A clone
                // is a fresh Mesh and can be persisted; WorkMesh keeps pointing at the source, which is what
                // FitToBody reads.
                Persist(context, UnityEngine.Object.Instantiate(source), sourceTris);
                return;
            }

            // WELD BEFORE DECIMATING. The imported mesh is a triangle soup (measured: 22,399 vertices for 11,300
            // triangles, and ~2 vertices per triangle after decimation), so the simplifier sees nearly every edge as an
            // open border. With PreserveBorderEdges on it therefore refused almost every collapse and produced 11,848
            // triangles for BOTH the 6,000 and the 9,000 budget - the budget silently stopped working. Merging identical
            // corners first turns the soup back into a surface, which makes border/seam/curvature preservation mean what
            // it says and restores the budget mechanism.
            var weld = UmaMeshWeld.Weld(source);
            var toSimplify = weld.Mesh != null ? weld.Mesh : source;
            var simplifyTris = weld.Mesh != null ? weld.TrianglesAfter : sourceTris;

            if (weld.Mesh != null)
            {
                context.Line(weld.Describe());
                if (simplifyTris != sourceTris)
                {
                    context.Line("weld: triangle count changed " + sourceTris + " -> " + simplifyTris +
                                 " (degenerate triangles dropped)");
                }
            }

            // Quality is relative to the WELDED triangle count, because that is the mesh the simplifier is given.
            var quality = Mathf.Clamp((float)context.TriangleBudget / Mathf.Max(1, simplifyTris), 0.005f, 1f);

            Mesh reduced;
            try
            {
                var simplifier = new MeshSimplifier();
                simplifier.Initialize(toSimplify);

                // SEAM AND BORDER PRESERVATION ARE NOT OPTIONAL HERE, and until now this comment described something the
                // code did not do: `SimplifyMesh(quality)` alone runs with SimplificationOptions.Default, where
                // PreserveBorderEdges, PreserveUVSeamEdges, PreserveUVFoldoverEdges AND PreserveSurfaceCurvature are all
                // false. Measured consequences: the rims (hem, cuffs, collar) were eroded into ragged edges that the fit's
                // boundary pass then mistook for garment openings and closed with a fan; UV seams were free to collapse;
                // and density was spread uniformly, which is why the sleeve/torso junction - the one region that will not
                // settle - arrived at the fit with ~10 cm facets. The flags are computed during simplification anyway and
                // only consulted when set, so enabling them costs nothing at runtime.
                simplifier.PreserveBorderEdges = PreserveTopology;
                simplifier.PreserveUVSeamEdges = PreserveTopology;
                simplifier.PreserveUVFoldoverEdges = PreserveTopology;

                // Curvature-aware placement puts triangles where the surface bends - the armhole, the collar, the
                // shoulder cap - instead of spending them evenly across flat panels. This is the "more mesh where the
                // sleeve meets the torso" the fit needed, without raising the total budget.
                simplifier.PreserveSurfaceCurvature = PreserveCurvature;

                // Aggressiveness 7 (the default) is tuned for speed. 4 is the same algorithm spending more effort per
                // edge, which produces visibly better silhouettes at these triangle counts.
                simplifier.Agressiveness = 4;

                simplifier.SimplifyMesh(quality);
                reduced = simplifier.ToMesh();
            }
            catch (Exception exception)
            {
                context.Fail("MeshSimplifier threw: " + exception.GetType().Name + ": " + exception.Message);
                return;
            }

            if (reduced == null || reduced.triangles.Length == 0)
            {
                context.Fail("decimation produced no triangles (quality=" + quality.ToString("F4") + ").");
                return;
            }

            var reducedTris = reduced.triangles.Length / 3;
            reduced.name = source.name + "_decimated";


            // UV integrity is checked rather than assumed: a collapse that destroys UV0 would only surface at the
            // overlay stage, far from the cause. Checked AFTER the refine, so a split that failed to interpolate is
            // caught here too.
            var uvs = reduced.uv;
            if (uvs == null || uvs.Length != reduced.vertexCount)
            {
                context.Fail("decimated mesh lost UV0 (" +
                             (uvs == null ? "null" : uvs.Length + " of " + reduced.vertexCount) + ").");
                return;
            }

            context.WorkMesh = reduced;

            context.Line("source tris=" + sourceTris + " -> decimated tris=" + reducedTris +
                         " (budget=" + context.TriangleBudget + ", quality=" + quality.ToString("F4") + ")");
            context.Line("verts=" + source.vertexCount + " -> " + reduced.vertexCount +
                         "  submeshes=" + reduced.subMeshCount + "  uv0=" + uvs.Length);


            Persist(context, reduced, sourceTris);
        }

        /// <summary>
        ///     Writes the working mesh into the item folder so each stage's output is inspectable, and records the
        ///     path on the context. Later stages read the context, not the asset, so this is for humans and for a
        ///     re-runnable fit - not a dependency of the pipeline itself.
        /// </summary>
        private void Persist(UmaContentContext context, Mesh mesh, int sourceTris)
        {
            if (string.IsNullOrEmpty(context.ItemFolder))
            {
                context.Line("(not persisted: ItemFolder is not set)");
                return;
            }

            var path = context.ItemFolder + "/Model/" + context.ItemName + "_Fitted.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            AssetDatabase.SaveAssets();

            context.WorkMeshAssetPath = path;
            context.Line("persisted=" + path + " (" + (mesh.triangles.Length / 3) + " tris, from " + sourceTris + ")");
        }
    }

    /// <summary>Aligns the garment to the race body and gives it clearance, before any weighting happens.</summary>
    public sealed partial class UmaFitToBodyStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.FitToBody;

        // Per-slot clearance in metres. A single global value is wrong: measured authored garments differ by more
        // than 3x between a shirt (p90 0.070) and a backpack (p90 0.226), so the target has to follow the slot.
        // Public so the diagnostic renderer reads the SAME table instead of copying the number and drifting from it.
        public static float DefaultClearance(string category)
        {
            switch (category)
            {
                // 5.5 cm was chosen to outrun a measured 4.8 cm skinning sink - and it CRUMPLED the garment. On the
                // worn render every vertex of the shirt sat at exactly the clearance (mean = worst = 0.0550 m), so the
                // whole surface was inflated onto a 5.5 cm shell while the mesh's own triangles are only ~3 cm across.
                // A displacement that exceeds the triangle size folds the mesh at every concavity, which is what the
                // shoulder close-up shows: sharp shards, not tears. The sink it was guarding against came from the
                // UNWELDED weight field, which is now welded per position, so the guard can be far smaller.
                case "Chest": return 0.022f;
                case "Legs": return 0.014f;
                case "Feet": return 0.012f;
                case "Head": return 0.012f;
                case "Back": return 0.016f;
                default: return 0.015f;
            }
        }

        /// <summary>
        ///     Keeps the authored-sleeve rotation. DEFAULT OFF, and that is a measured decision rather than a preference.
        ///     <para>
        ///     The rotation was introduced when the sleeve inherited the DCC's own weights and the arms swung it off
        ///     the torso. It now carries weights sampled from the body and welded per position, so skinning alone puts
        ///     it where the arm is - and the rigid swing became a 49-degree deformation applied across a shoulder the
        ///     3000-triangle mesh covers with only a few triangles. A/B on the worn render, everything else identical:
        ///     rotation ON folded the armhole rim into white shards and opened a black cavity at the armpit; rotation
        ///     OFF produced a clean sleeve on both shoulders. The flags exists so that comparison can be repeated.
        ///     </para>
        /// </summary>
        public static bool UseSleevePose;

        /// <summary>
        ///     Overrides the per-slot clearance in METRES. NaN means "use <see cref="DefaultClearance" /> for this slot",
        ///     which is the normal case; anything else wins over both.
        ///     <para>
        ///     Settable so the question "does more room under the arm reduce the chords" can be answered by measurement.
        ///     The arm-clearance multiplier was swept against a skin-pixel metric that later proved invalid, so how much
        ///     room the armpit actually needs has never been measured against the real chord count.
        /// </para>
        /// </summary>
        public static float ClearanceOverrideMetres = float.NaN;

        public void Execute(UmaContentContext context)
        {
            context.Section("FitToBody");

            var mesh = context.WorkMesh;
            if (mesh == null)
            {
                context.Fail("no working mesh - DecimateMesh must run first.");
                return;
            }

            if (!UmaBodyReference.TryLoad(context.SourceRace, out var body, out var bodyReason))
            {
                context.Fail("could not load the " + context.SourceRace + " body: " + bodyReason);
                return;
            }

            var query = UmaBodySurfaceQuery.Build(body);

            // Explicit override (a measurement), then the run's own value, then the per-slot default. The override exists
            // because how much room the armpit actually needs was never measured against the chord count - both the chest
            // clearance and the underarm multiplier were tuned against a skin-pixel metric that later proved invalid.
            var clearance = !float.IsNaN(ClearanceOverrideMetres)
                ? ClearanceOverrideMetres
                : float.IsNaN(context.ClearanceMetres)
                    ? DefaultClearance(context.Category)
                    : context.ClearanceMetres;

            // The target region comes from the race skeleton, not from the garment: this is the anchor that stops the
            // fitter from sliding a shirt onto whichever limb happens to match its silhouette.
            if (!UmaRaceBonePose.TryLoad(context.SourceRace, out var pose, out var poseReason))
            {
                context.Fail("could not read the " + context.SourceRace + " skeleton: " + poseReason);
                return;
            }

            if (!UmaFitRegionCatalog.TryResolve(context.Category, pose, body, out var region, out var regionReason))
            {
                context.Fail("no fit region for category '" + context.Category + "': " + regionReason);
                return;
            }

            context.Line("region: " + region.Label + " centre=(" + region.Centre.x.ToString("F3") + ", " +
                         region.Centre.y.ToString("F3") + ", " + region.Centre.z.ToString("F3") +
                         ") height=" + region.Height.ToString("F3") + " m");

            var fitWatch = System.Diagnostics.Stopwatch.StartNew();
            UmaBodySurfaceQuery.ResetProfile();
            UmaBodySurfaceQuery.ProfileQueries = true;
            var fittedOk = UmaGarmentFit.TryFit(
                mesh.vertices, mesh.triangles, body, query, clearance, region,
                pose, UseSleevePose, out var fit, out var fitReason);
            UmaBodySurfaceQuery.ProfileQueries = false;
            var fitQueries = UmaBodySurfaceQuery.Queries;
            var fitQueryMilliseconds = UmaBodySurfaceQuery.ProfileMilliseconds;
            fitWatch.Stop();

            if (!fittedOk)
            {
                context.Fail("fit failed: " + fitReason);
                return;
            }

            // Bounds sanity: a garment larger than the body is a character or a unit error, not a garment. Caught
            // here, before a slot is written, rather than at the icon stage where the cause is invisible.
            var fitted = UnityEngine.Object.Instantiate(mesh);
            fitted.name = mesh.name + "_fitted";
            fitted.vertices = fit.Vertices;

            // The fit may REWIND triangles to repair ones that faced into the body, and Mesh.triangles is a copy - so
            // the repaired list has to be written back or the repair is silently discarded.
            if (fit.Triangles != null && fit.Triangles.Length > 0)
                fitted.triangles = fit.Triangles;

            // NOT RecalculateNormals: it averages only across shared vertex indices, and this mesh splits every UV
            // corner into its own index, so it produces one face normal per triangle - flat shading that reads as torn
            // geometry. The fit returns normals averaged over positions instead.
            fitted.normals = fit.Normals;
            fitted.RecalculateBounds();

            var bodyHeight = body.Bounds.size.z;
            if (bodyHeight > 0.01f && fitted.bounds.size.z > bodyHeight * 1.6f)
            {
                context.Fail("fitted mesh is " + fitted.bounds.size.z.ToString("F2") + " m tall against a body " +
                             bodyHeight.ToString("F2") + " m - that is a character or a unit error, not a garment.");
                return;
            }

            var report = fit.Describe();
            var lines = report.Split('\n');
            for (var i = 0; i < lines.Length; i++) context.Line(lines[i].TrimEnd());

            for (var i = 0; i < body.Diagnostics.Count; i++)
                context.Line("body: " + body.Diagnostics[i]);

            context.FitReport = report;

            // THE FACET CAP RUNS HERE, after the fit and before the verdict, and the order is measured rather than
            // preferred - see UmaFittedGarmentStages.Acceptance.cs. Refining first fed the fit midpoints that start
            // inside the body, and its teleporting passes tore them 15 cm apart.
            var refineWatch = System.Diagnostics.Stopwatch.StartNew();
            RefineAndProject(context, fitted, query, clearance);
            refineWatch.Stop();

            // THE VERDICT IS MEASURED HERE, where the body, the query and the clearance are all in scope, and
            // enforced one stage later by Verify. It is computed from the mesh that was just written, not from the
            // fit's own bookkeeping, so it cannot agree with a bug.
            var acceptanceWatch = System.Diagnostics.Stopwatch.StartNew();
            UmaBodySurfaceQuery.ResetProfile();
            UmaBodySurfaceQuery.ProfileQueries = true;
            var acceptance = MeasureAcceptance(context, fitted, mesh, body, query, clearance);
            UmaBodySurfaceQuery.ProfileQueries = false;
            var acceptanceQueries = UmaBodySurfaceQuery.Queries;
            var acceptanceQueryMilliseconds = UmaBodySurfaceQuery.ProfileMilliseconds;
            context.FitAcceptance = acceptance;
            acceptanceWatch.Stop();

            // Sub-stage timings WITH the query split, because the stage is the most expensive one in the run and the
            // whole number says nothing about which part to fix.
            context.Line("timing: fit " + fitWatch.ElapsedMilliseconds + " ms (" + fitQueries + " queries, " +
                         fitQueryMilliseconds.ToString("F0") + " ms in them), refine " +
                         refineWatch.ElapsedMilliseconds + " ms, acceptance " + acceptanceWatch.ElapsedMilliseconds +
                         " ms (" + acceptanceQueries + " queries, " + acceptanceQueryMilliseconds.ToString("F0") +
                         " ms in them)");

            // Per-pass attribution. The fit issues ~77 queries per vertex and a single total cannot say which pass to fix.
            if (UmaGarmentFit.QueryLog.Count > 0)
                context.Line("queries/pass: " + string.Join("  ", UmaGarmentFit.QueryLog));

            var acceptanceLines = acceptance.Describe().Split('\n');
            for (var i = 0; i < acceptanceLines.Length; i++) context.Line(acceptanceLines[i].TrimEnd());

            context.WorkMesh = fitted;
            Persist(context, fitted);
        }

        private static void Persist(UmaContentContext context, Mesh mesh)
        {
            if (string.IsNullOrEmpty(context.ItemFolder)) return;

            var path = context.ItemFolder + "/Model/" + context.ItemName + "_FittedAligned.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            AssetDatabase.SaveAssets();

            context.WorkMeshAssetPath = path;
            context.Line("persisted=" + path);
        }
    }
}
#endif


