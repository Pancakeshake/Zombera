#if UNITY_EDITOR
// UmaCivilianBaker.Assets.cs
// The asset-writing half of UmaCivilianBaker: mesh, materials, atlas textures and the Humanoid avatar.
//
// Kept separate from the queue/orchestration file to stay under the repo's 500-line rule (AGENTS.md
// section 2) - this half is all "turn an in-memory generated object into a project asset".
//
// THE THREE OWNERSHIP TRAPS, all handled here:
//   1. UMAData destroys the meshes it generated, so a saved mesh is COPIED before it becomes an asset.
//      Saving the original leaves an asset that is a dead pointer the moment the avatar is destroyed.
//   2. Every generated atlas is a RenderTexture with no asset path, and AssetDatabase.CreateAsset on a
//      RenderTexture throws. ReadPixels is the only way back to the CPU.
//   3. UMA stores normals SWIZZLED for its own shaders. These materials keep those shaders, so the bytes
//      must survive untouched - see ConfigureImporter for why the importer type is NOT NormalMap.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        /// <summary>Bakes one renderer's mesh, materials and textures. False when the mesh is unusable.</summary>
        private static bool BakeRenderer(
            SkinnedMeshRenderer smr, int index, CivilianBakeRequest request, StringBuilder report)
        {
            var source = smr != null ? smr.sharedMesh : null;
            if (source == null)
            {
                report.AppendLine("  [" + index + "] FAILED: null mesh");
                return false;
            }

            if (!source.isReadable)
            {
                // Nothing below works on an unreadable mesh, and the failure would otherwise surface as
                // an exception naming neither this renderer nor this cause.
                report.AppendLine("  [" + index + "] FAILED: mesh not readable (markNotReadable was true at build)");
                return false;
            }

            report.AppendLine();
            report.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  [{0}] mesh verts={1} subMeshes={2} bones={3}",
                index, source.vertexCount, source.subMeshCount, smr.bones != null ? smr.bones.Length : 0));

            // (1) COPY before it becomes an asset - UMA owns the original and destroys it with the avatar.
            //
            // The RENDERER INDEX belongs in the name, exactly as it already is in the material
            // (`CivilianMat_<seed>_<r>_<m>`) and texture (`CivilianTex_<seed>_<r>_<m>_<prop>`) names: this
            // method runs once per SkinnedMeshRenderer, so two renderers sharing one name would have the
            // second DeleteAsset the first's just-created mesh and create its own in that slot, leaving
            // renderer 0 pointing at a deleted asset while the prefab saved cleanly.
            var meshName = "CivilianMesh_" + request.AssetId + "_" +
                           index.ToString(CultureInfo.InvariantCulture);
            var meshCopy = UnityEngine.Object.Instantiate(source);
            meshCopy.name = meshName;
            var meshPath = request.TargetFolder + "/" + meshName + ".asset";
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(meshCopy, meshPath);
            smr.sharedMesh = meshCopy;
            report.AppendLine("      meshAsset=" + meshPath);

            // Materials: clone each, repoint its textures at saved assets, then save the clone. The
            // originals are UMA-generated in-memory instances shared across characters.
            var sourceMaterials = smr.sharedMaterials;
            var bakedMaterials = new Material[sourceMaterials.Length];
            for (var m = 0; m < sourceMaterials.Length; m++)
                bakedMaterials[m] = BakeMaterial(sourceMaterials[m], index, m, request, report);

            smr.sharedMaterials = bakedMaterials;

            // A null rootBone still renders, but tooling tends to read it as a broken rig. The generated
            // UMA renderer was measured with rootBone == null, so this is the normal path, not an error.
            if (smr.rootBone == null)
            {
                var root = FindCommonRoot(smr.bones);
                if (root != null)
                {
                    smr.rootBone = root;
                    report.AppendLine("      rootBone was null -> set to '" + root.name + "'");
                }
            }

            return true;
        }

        private static Material BakeMaterial(
            Material source, int rendererIndex, int materialIndex, CivilianBakeRequest request, StringBuilder report)
        {
            if (source == null)
            {
                report.AppendLine("      mat[" + materialIndex + "]=null (left null)");
                return null;
            }

            var clone = new Material(source)
            {
                name = "CivilianMat_" + request.AssetId + "_" +
                       rendererIndex.ToString(CultureInfo.InvariantCulture) + "_" +
                       materialIndex.ToString(CultureInfo.InvariantCulture)
            };

            var shader = clone.shader;
            var propertyCount = shader.GetPropertyCount();
            for (var p = 0; p < propertyCount; p++)
            {
                if (shader.GetPropertyType(p) != UnityEngine.Rendering.ShaderPropertyType.Texture) continue;

                var propertyName = shader.GetPropertyName(p);
                var texture = clone.GetTexture(propertyName);
                if (texture == null) continue;

                var saved = SaveTextureAsset(texture, propertyName, rendererIndex, materialIndex, request, report);
                if (saved != null) clone.SetTexture(propertyName, saved);
            }

            var path = request.TargetFolder + "/" + clone.name + ".mat";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(clone, path);
            return clone;
        }

        /// <summary>
        ///     Returns an asset-backed texture. A texture that is already a project asset is reused
        ///     untouched - that is most of the point of baking, since every later character then shares
        ///     it instead of generating another one. A RenderTexture or in-memory Texture2D is read back.
        /// </summary>
        private static Texture SaveTextureAsset(
            Texture texture, string propertyName, int rendererIndex, int materialIndex,
            CivilianBakeRequest request, StringBuilder report)
        {
            var existingPath = AssetDatabase.GetAssetPath(texture);
            if (!string.IsNullOrEmpty(existingPath))
            {
                request.ReusedTextureCount++;
                report.AppendLine("      tex[" + propertyName + "] reused asset " + existingPath);
                return texture;
            }

            var name = "CivilianTex_" + request.AssetId + "_" +
                       rendererIndex.ToString(CultureInfo.InvariantCulture) + "_" +
                       materialIndex.ToString(CultureInfo.InvariantCulture) + "_" + Sanitise(propertyName);
            var path = request.TargetFolder + "/" + name + ".png";
            var isNormal = IsNormalProperty(propertyName);

            // A CROWD BAKE MAY NOT WRITE A TEXTURE BIGGER THAN ITS ATLAS. Legacy (cap 0) keeps the old
            // behaviour byte for byte: no resize, and an unreadable Texture2D still fails the same way.
            var writeCap = request.IsCrowd ? UmaCivilianAtlasPolicy.MaxTextureSize(request.AtlasSize) : 0;
            var sourceWidth = texture.width;
            var sourceHeight = texture.height;

            if (!TryWritePng(texture, path, writeCap, isNormal, out var writtenWidth, out var writtenHeight))
            {
                // Naming the property is the difference between "the model looks dark" and a one-line fix.
                report.AppendLine("      tex[" + propertyName + "] FAILED to read back (" + texture.GetType().Name + ")");
                return texture;
            }

            long pngBytes = 0;
            try
            {
                pngBytes = new FileInfo(path).Length;
            }
            catch (Exception)
            {
                // Size accounting must never fail a bake; the report simply loses the byte count.
            }

            request.TextureBudget.Add(pngBytes, writtenWidth, writtenHeight);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            ConfigureImporter(path, isNormal, request.AtlasSize);

            var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            report.AppendLine("      tex[" + propertyName + "] saved " + name + ".png " +
                              writtenWidth + "x" + writtenHeight +
                              (writtenWidth != sourceWidth || writtenHeight != sourceHeight
                                  ? " (capped from " + sourceWidth + "x" + sourceHeight + ")"
                                  : string.Empty) +
                              (isNormal ? " (normal)" : ""));

            return loaded != null ? loaded : texture;
        }

        /// <summary>
        ///     Applies import settings that preserve the generated bytes.
        /// </summary>
        /// <remarks>
        ///     DELIBERATELY <c>Default</c>, never <c>NormalMap</c>, even for <c>_BumpMap</c>. UMA stores
        ///     normals SWIZZLED for its own shaders and these materials keep those shaders, so the pixel
        ///     data must survive untouched; <c>TextureImporterType.NormalMap</c> re-encodes to BC5 and
        ///     mangles a swizzled normal into a subtly wrong one that no count would catch.
        ///     <c>sRGBTexture = false</c> is the part that actually matters - this is data, not colour.
        /// </remarks>
        private static void ConfigureImporter(string path, bool isNormal, int atlasSize)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;

            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = !isNormal;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            // A CROWD BAKE IS CAPPED AT ITS ATLAS; the old Max(2048, atlasSize) floor could not shrink a
            // 2048 source for a 1024 request. Legacy (atlasSize <= 0) still resolves to the same 2048.
            importer.maxTextureSize = UmaCivilianAtlasPolicy.MaxTextureSize(atlasSize);
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        /// <summary>
        ///     Reads a texture back to PNG, optionally downscaling it so neither dimension exceeds
        ///     <paramref name="maxDimension" />. A non-positive cap means "write it as-is" (legacy).
        /// </summary>
        private static bool TryWritePng(
            Texture texture, string path, int maxDimension, bool linearData, out int width, out int height)
        {
            width = texture.width;
            height = texture.height;
            Directory.CreateDirectory(Path.GetDirectoryName(path));

            var downscale = UmaCivilianAtlasPolicy.NeedsDownscale(width, height, maxDimension);
            if (downscale)
                UmaCivilianAtlasPolicy.FitWithin(width, height, maxDimension, out width, out height);

            // RenderTexture is the common case: every generated UMA atlas is one, and
            // AssetDatabase.CreateAsset on it throws rather than converting.
            if (texture is RenderTexture renderTexture)
            {
                var previous = RenderTexture.active;
                Texture2D readable = null;
                RenderTexture scaled = null;
                try
                {
                    var source = renderTexture;
                    if (downscale)
                    {
                        scaled = RenderTexture.GetTemporary(
                            width, height, 0, renderTexture.format, RenderTextureReadWrite.Linear);
                        Graphics.Blit(renderTexture, scaled);
                        source = scaled;
                    }

                    RenderTexture.active = source;
                    readable = new Texture2D(width, height, TextureFormat.RGBA32, false);
                    readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    readable.Apply();
                    File.WriteAllBytes(path, readable.EncodeToPNG());
                    return true;
                }
                finally
                {
                    RenderTexture.active = previous;
                    if (readable != null) UnityEngine.Object.DestroyImmediate(readable);
                    if (scaled != null) RenderTexture.ReleaseTemporary(scaled);
                }
            }

            if (texture is Texture2D texture2D)
            {
                if (!downscale)
                {
                    if (!texture2D.isReadable) return false;
                    File.WriteAllBytes(path, texture2D.EncodeToPNG());
                    return true;
                }

                // The capped path blits, so it also works for an unreadable source - which is the
                // ordinary case for a 2048 authored map. Normal/data maps stay linear; an albedo is
                // treated as colour, so neither is gamma-shifted by the resize.
                var readWrite = linearData ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.Default;
                return TryWriteDownscaled(texture, width, height, path, readWrite);
            }

            return false;
        }

        /// <summary>Blits a texture through a temporary RenderTexture at the computed size and writes it.</summary>
        private static bool TryWriteDownscaled(
            Texture texture, int width, int height, string path, RenderTextureReadWrite readWrite)
        {
            var previous = RenderTexture.active;
            RenderTexture scaled = null;
            Texture2D readable = null;
            try
            {
                scaled = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, readWrite);
                Graphics.Blit(texture, scaled);
                RenderTexture.active = scaled;

                readable = new Texture2D(width, height, TextureFormat.RGBA32, false);
                readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                readable.Apply();
                File.WriteAllBytes(path, readable.EncodeToPNG());
                return true;
            }
            finally
            {
                RenderTexture.active = previous;
                if (readable != null) UnityEngine.Object.DestroyImmediate(readable);
                if (scaled != null) RenderTexture.ReleaseTemporary(scaled);
            }
        }

        /// <summary>
        ///     Saves the generated Humanoid avatar as an asset and repoints the Animator at it.
        /// </summary>
        /// <remarks>
        ///     A missing avatar is the quietest failure in the whole bake: the prefab still instantiates
        ///     and still renders, but NOT ONE HUMANOID CLIP WILL PLAY on it. It is reported loudly rather
        ///     than skipped.
        /// </remarks>
        private static void BakeAvatar(Animator animator, CivilianBakeRequest request, StringBuilder report)
        {
            report.AppendLine();

            if (animator == null || animator.avatar == null)
            {
                report.AppendLine("  AVATAR: MISSING - animator=" + (animator != null) +
                                  " avatar=" + (animator != null && animator.avatar != null) +
                                  " (no Humanoid clip will play on this prefab)");
                return;
            }

            var source = animator.avatar;
            report.AppendLine("  avatar source isHuman=" + source.isHuman + " isValid=" + source.isValid);

            // THE ORIGINAL INSTANCE, NOT A CLONE. Measured: Object.Instantiate on an Avatar writes an
            // asset that loads back, but the saved prefab's Animator reports avatar=False with
            // isHuman=False isValid=False - so the prefab instantiates and renders and NOT ONE HUMANOID
            // CLIP WILL PLAY. Avatar is a native-backed object built by AvatarBuilder and does not
            // survive Instantiate. UMA's own ConvertToNonUMA saves the original for the same reason.
            var path = request.TargetFolder + "/CivilianAvatar_" + request.AssetId + ".asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(source, path);
            AssetDatabase.SaveAssets();

            // Read it back rather than trusting CreateAsset: a null or invalid reload is the difference
            // between a working character and one that silently T-poses forever.
            var saved = AssetDatabase.LoadAssetAtPath<Avatar>(path);
            if (saved != null && saved.isHuman && saved.isValid)
            {
                animator.avatar = saved;
                report.AppendLine("  avatarAsset=" + path + " VERIFIED isHuman=True isValid=True");
                return;
            }

            report.AppendLine("  AVATAR SAVE FAILED: reloaded=" + (saved != null) +
                              " isHuman=" + (saved != null && saved.isHuman) +
                              " isValid=" + (saved != null && saved.isValid) +
                              " (no Humanoid clip will play on this prefab)");
        }

        private static bool IsNormalProperty(string propertyName)
        {
            var lower = propertyName.ToLowerInvariant();
            return lower.Contains("bump") || lower.Contains("normal");
        }

        private static string Sanitise(string value)
        {
            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                builder.Append(char.IsLetterOrDigit(c) ? c : '_');
            }

            return builder.ToString();
        }

        // ------------------------------------------------------------------ assets / reports

        private static CivilianBakeSummary Summarise(
            GameObject prefab, CivilianBakeRequest request, StringBuilder report)
        {
            var smr = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var verts = 0;
            var tris = 0;
            var subMeshes = 0;
            var materials = 0;

            if (smr != null && smr.sharedMesh != null)
            {
                var mesh = smr.sharedMesh;
                verts = mesh.vertexCount;
                subMeshes = mesh.subMeshCount;
                materials = smr.sharedMaterials.Length;
                for (var s = 0; s < subMeshes; s++)
                    tris += (int)(mesh.GetIndexCount(s) / 3);
            }

            var atlasMb = EstimateAtlasMegabytes(prefab);
            report.AppendLine("atlasMB=" + atlasMb.ToString("F2", CultureInfo.InvariantCulture));

            if (request != null && request.IsCrowd)
            {
                // The VRAM estimate above counts every referenced texture, shared or not; these are the
                // bytes THIS bake wrote and the largest dimension it wrote them at.
                var budget = request.TextureBudget;
                report.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "writtenTextures={0} texMB={1:F2} maxTexDim={2} reusedTextures={3} textures={4} subMeshes={5}",
                    budget.Count, budget.Megabytes, budget.MaxDimension, request.ReusedTextureCount,
                    materials, subMeshes));
            }

            return new CivilianBakeSummary(
                true, null, report.ToString(), verts, tris, subMeshes, materials, atlasMb,
                request != null ? request.TextureBudget.Bytes : 0L,
                request != null ? request.TextureBudget.Count : 0,
                request != null ? request.TextureBudget.MaxDimension : 0);
        }

        /// <summary>
        ///     VRAM estimate for the unique textures the prefab references. Deliberately an ESTIMATE:
        ///     four bytes a pixel plus a third for mips, which is the uncompressed ceiling; the saved PNGs
        ///     are reimported CompressedHQ, so the real figure is lower.
        /// </summary>
        private static float EstimateAtlasMegabytes(GameObject prefab)
        {
            var seen = new HashSet<int>();
            long bytes = 0;
            var renderers = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);

            for (var r = 0; r < renderers.Length; r++)
            {
                var materials = renderers[r].sharedMaterials;
                for (var m = 0; m < materials.Length; m++)
                {
                    var material = materials[m];
                    if (material == null) continue;

                    var shader = material.shader;
                    if (shader == null) continue;
                    var propertyCount = shader.GetPropertyCount();
                    for (var p = 0; p < propertyCount; p++)
                    {
                        if (shader.GetPropertyType(p) != UnityEngine.Rendering.ShaderPropertyType.Texture)
                            continue;

                        var texture = material.GetTexture(shader.GetPropertyName(p));
                        if (texture == null || !seen.Add(texture.GetInstanceID())) continue;
                        bytes += (long)(texture.width * (long)texture.height * 4d * (4d / 3d));
                    }
                }
            }

            return (float)(bytes / 1048576d);
        }

        private static void WriteReport(CivilianBakeRequest request, StringBuilder report)
        {
            try
            {
                Directory.CreateDirectory(OutputDirectory);
                var lastPath = Path.Combine(OutputDirectory, "bake.txt");
                var path = string.IsNullOrEmpty(request.ReportPath) ? lastPath : request.ReportPath;
                var text = report.ToString();

                File.WriteAllText(path, text, new UTF8Encoding(false));
                if (!string.Equals(path, lastPath, StringComparison.OrdinalIgnoreCase))
                    File.WriteAllText(lastPath, text, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaCivilianBaker] could not write report: " + exception.Message);
            }
        }
    }
}
#endif
