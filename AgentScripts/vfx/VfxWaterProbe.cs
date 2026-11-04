using System;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Vfx.Runtime;

namespace AgentScripts
{
    /// <summary>P5 water probe: deterministic near and far ripple renders.</summary>
    public static class VfxWaterProbe
    {
        private const string ArtifactFolder = @"A:\Zombera\artifacts\vfx\p5";
        private const string ShaderName = "Zombera/Water/URP Water";
        private const string FarPlaneName = "~VfxWaterProbeFar";
        internal const int Width = 1280;
        internal const int Height = 720;
        internal const int SourceCount = 16;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly int RainId = Shader.PropertyToID("_ZomberaRain01"),
            RainStrengthId = Shader.PropertyToID("_ZomberaRainRippleStrength"),
            InteractionStrengthId = Shader.PropertyToID("_ZomberaInteractionRippleStrength"),
            ClockId = Shader.PropertyToID("_ZomberaRippleClock"),
            RipplesId = Shader.PropertyToID("_ZomberaRipples"),
            QualityId = Shader.PropertyToID("_QualityTier");
        private static readonly ShotSpec[] Shots =
        {
            new ShotSpec {name = "control", tier = 0f, y = 3.5f, z = -5f},
            new ShotSpec {name = "control2", tier = 0f, y = 3.5f, z = -5f},
            new ShotSpec {name = "rain", rain = 1f, rainStrength = 1f, tier = 1f, y = 3.5f, z = -5f},
            new ShotSpec {name = "interaction", interaction = 1f, sources = true, tier = 1f, y = 3.5f, z = -5f},
            new ShotSpec {name = "both", rain = 1f, rainStrength = 1f, interaction = 1f, sources = true, tier = 1f, y = 3.5f, z = -5f},
            new ShotSpec {name = "tier0-all-on", rain = 1f, rainStrength = 1f, interaction = 1f, sources = true, tier = 0f, y = 3.5f, z = -5f},
            new ShotSpec {name = "both-mid", rain = 1f, rainStrength = 1f, interaction = 1f, sources = true, tier = 1f, y = 12f, z = -18f},
            new ShotSpec {name = "far-control", tier = 1f, y = 3.5f, z = -5f, far = true},
            new ShotSpec {name = "far-rain", rain = 1f, rainStrength = 1f, tier = 1f, y = 3.5f, z = -5f, far = true}
        };

        public static string Renders()
        {
            try { return RenderCore(); }
            catch (Exception exception) { return WriteRenderError(exception); }
        }

        private static string RenderCore()
        {
            if (!Application.isPlaying) throw new InvalidOperationException("Renders requires play mode");
            var renderer = FindWaterRenderer(out var reason);
            if (renderer == null) throw new InvalidOperationException(reason);
            var bounds = renderer.bounds;
            var target = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            var farTarget = FindFarTarget(out var farRenderer);
            var farIsPlane = farRenderer == null;
            var originalRain = Shader.GetGlobalFloat(RainId);
            var originalRainStrength = Shader.GetGlobalFloat(RainStrengthId);
            var originalInteraction = Shader.GetGlobalFloat(InteractionStrengthId);
            var originalClock = Shader.GetGlobalVector(ClockId);
            var originalSources = Shader.GetGlobalVectorArray(RipplesId);
            var activeBefore = RenderTexture.active;
            GameObject root = null; GameObject farRoot = null; RenderTexture rt = null; Texture2D texture = null;
            Material farMaterial = null;
            var block = new MaterialPropertyBlock();
            try
            {
                Directory.CreateDirectory(ArtifactFolder);
                rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32); rt.Create();
                texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
                root = new GameObject("~VfxWaterProbe"); root.hideFlags = HideFlags.DontSave;
                var camera = CreateCamera(root.transform, target); camera.targetTexture = rt;
                if (farIsPlane)
                {
                    farTarget = new Vector3(2600f, target.y, 2600f);
                    farRenderer = CreateFarPlane(farTarget, renderer, out farRoot, out farMaterial);
                }
                var noSources = new Vector4[SourceCount]; var sources = new Vector4[SourceCount];
                FillSources(sources, target, Time.time);
                var pixels = new Color32[Shots.Length][];
                var shots = new ProbeShot[Shots.Length];
                for (var i = 0; i < Shots.Length; i++)
                {
                    var spec = Shots[i];
                    var shotTarget = spec.far ? farTarget : target;
                    var shotRenderer = spec.far ? farRenderer : renderer;
                    RenderShot(shotRenderer, block, camera, rt, texture, shotTarget,
                        shotTarget + new Vector3(0f, spec.y, spec.z),
                        spec.rain, spec.rainStrength, spec.interaction,
                        spec.sources ? sources : noSources, spec.sources ? SourceCount : 0,
                        spec.tier, spec.name, out pixels[i], out shots[i]);
                }
                var changedRain = ChangedPixels(pixels[0], pixels[2]);
                var changedInteraction = ChangedPixels(pixels[0], pixels[3]);
                var changedFarRain = ChangedPixels(pixels[7], pixels[8]);
                var pixelCount = Width * Height;
                var report = new RenderReport
                {
                    ok = true, renderer = renderer.name, material = renderer.sharedMaterial.name,
                    shader = renderer.sharedMaterial.shader != null ? renderer.sharedMaterial.shader.name : string.Empty,
                    bounds = bounds.center.ToString("F3") + " size " + bounds.size.ToString("F3"),
                    target = target.ToString("F3"), shots = shots,
                    farTarget = farTarget.ToString("F3"),
                    farSource = farIsPlane ? "probe-plane" : "renderer:" + farRenderer.name,
                    deterministic = SamePixels(pixels[0], pixels[1]), tier0Identical = SamePixels(pixels[0], pixels[5]),
                    rainDiffers = changedRain > pixelCount / 100,
                    interactionDiffers = changedInteraction > pixelCount / 100,
                    farRainDiffers = changedFarRain > pixelCount / 100,
                    changedRainPixels = changedRain, changedInteractionPixels = changedInteraction,
                    changedFarRainPixels = changedFarRain, pixelCount = pixelCount,
                    rainChangedFraction = changedRain / (float)pixelCount,
                    farRainChangedFraction = changedFarRain / (float)pixelCount
                };
                report.notBlack = AllNotBlack(pixels);
                report.ok = report.deterministic && report.tier0Identical && report.rainDiffers
                            && report.interactionDiffers && report.farRainDiffers && report.notBlack;
                var json = JsonUtility.ToJson(report);
                File.WriteAllText(Path.Combine(ArtifactFolder, "probe-renders.json"), json, Utf8);
                return json;
            }
            finally
            {
                Shader.SetGlobalFloat(RainId, originalRain);
                Shader.SetGlobalFloat(RainStrengthId, originalRainStrength);
                Shader.SetGlobalFloat(InteractionStrengthId, originalInteraction);
                Shader.SetGlobalVector(ClockId, originalClock);
                if (originalSources != null) RestoreSources(originalSources);
                renderer.SetPropertyBlock(null);
                if (farRenderer != null) farRenderer.SetPropertyBlock(null);
                RenderTexture.active = activeBefore;
                if (farMaterial != null) UnityEngine.Object.Destroy(farMaterial);
                if (farRoot != null) UnityEngine.Object.Destroy(farRoot);
                if (root != null) UnityEngine.Object.Destroy(root);
                if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
                if (texture != null) UnityEngine.Object.Destroy(texture);
            }
        }

        private static void RenderShot(
            MeshRenderer renderer, MaterialPropertyBlock block, Camera camera, RenderTexture rt,
            Texture2D texture, Vector3 target, Vector3 position, float rain, float rainStrength, float interaction,
            Vector4[] sources, int sourceCount, float tier, string name, out Color32[] pixels, out ProbeShot shot)
        {
            if (sources == null || sources.Length != SourceCount)
                throw new ArgumentException("the ripple array passed to the shader must have 16 entries");
            Shader.SetGlobalFloat(RainId, rain); Shader.SetGlobalFloat(RainStrengthId, rainStrength);
            Shader.SetGlobalFloat(InteractionStrengthId, interaction);
            Shader.SetGlobalVector(ClockId, new Vector4(Time.time, VfxRippleRules.Lifetime, VfxRippleRules.Speed, sourceCount));
            Shader.SetGlobalVectorArray(RipplesId, sources);
            block.SetFloat(QualityId, tier); renderer.SetPropertyBlock(block);
            camera.transform.position = position; camera.transform.LookAt(target);
            RenderTexture.active = rt; camera.Render();
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0); texture.Apply(false, false);
            pixels = texture.GetPixels32();
            shot = new ProbeShot {name = name, path = Path.Combine(ArtifactFolder, name + ".png"), notBlack = !IsBlack(pixels)};
            File.WriteAllBytes(shot.path, texture.EncodeToPNG());
        }

        private static Camera CreateCamera(Transform parent, Vector3 target)
        {
            var go = new GameObject("ProbeCamera");
            go.transform.SetParent(parent, false);
            go.transform.position = target + new Vector3(0f, 3.5f, -5f);
            go.transform.LookAt(target);
            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = 55f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 1f);
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.enabled = false;
            return camera;
        }

        private static void FillSources(Vector4[] sources, Vector3 target, float now)
        {
            for (var i = 0; i < SourceCount; i++)
            {
                var angle = i * 0.3926991f; var radius = 1.2f + (i & 3) * 0.9f;
                var position = target + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                sources[i] = new Vector4(position.x, position.z,
                    now - (0.2f + i * (2f / (SourceCount - 1))), 1f);
            }
        }

        private static void RestoreSources(Vector4[] original)
        {
            var restore = new Vector4[SourceCount];
            Array.Copy(original, restore, Math.Min(original.Length, SourceCount));
            Shader.SetGlobalVectorArray(RipplesId, restore);
        }

        /// <summary>Farthest real water surface point beyond 2 km; a null renderer means a probe plane is needed.</summary>
        private static Vector3 FindFarTarget(out MeshRenderer far)
        {
            far = null;
            var best = 2000f;
            var point = Vector3.zero;
            var all = UnityEngine.Object.FindObjectsByType<MeshRenderer>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (var i = 0; i < all.Length; i++)
            {
                var candidate = all[i];
                var material = candidate.sharedMaterial;
                if (material == null || material.shader == null || material.shader.name != ShaderName) continue;
                var b = candidate.bounds;
                var y = b.max.y;
                var z = Mathf.Clamp(b.center.z, b.min.z, b.max.z);
                var x = Mathf.Clamp(b.center.x, b.min.x, b.max.x);
                ConsiderFar(new Vector3(b.min.x, y, z), candidate, ref best, ref point, ref far);
                ConsiderFar(new Vector3(b.max.x, y, z), candidate, ref best, ref point, ref far);
                ConsiderFar(new Vector3(x, y, b.min.z), candidate, ref best, ref point, ref far);
                ConsiderFar(new Vector3(x, y, b.max.z), candidate, ref best, ref point, ref far);
            }
            return point;
        }

        private static void ConsiderFar(Vector3 candidate, MeshRenderer renderer, ref float best,
            ref Vector3 point, ref MeshRenderer far)
        {
            var extent = Mathf.Max(Mathf.Abs(candidate.x), Mathf.Abs(candidate.z));
            if (extent <= best) return;
            best = extent; point = candidate; far = renderer;
        }

        private static MeshRenderer CreateFarPlane(Vector3 position, MeshRenderer near, out GameObject plane,
            out Material material)
        {
            plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            plane.name = FarPlaneName; plane.hideFlags = HideFlags.DontSave;
            plane.transform.position = position;
            plane.transform.localScale = new Vector3(2f, 2f, 2f);
            var collider = plane.GetComponent<Collider>();
            if (collider != null) UnityEngine.Object.Destroy(collider);
            material = new Material(near.sharedMaterial);
            var renderer = plane.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static bool SamePixels(Color32[] a, Color32[] b) { return ChangedPixels(a, b) == 0; }

        private static int ChangedPixels(Color32[] a, Color32[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return int.MaxValue;
            var changed = 0;
            for (var i = 0; i < a.Length; i++)
                if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b || a[i].a != b[i].a) changed++;
            return changed;
        }

        private static bool IsBlack(Color32[] pixels)
        {
            for (var i = 0; i < pixels.Length; i++)
                if (pixels[i].r + pixels[i].g + pixels[i].b > 6) return false;
            return true;
        }

        private static bool AllNotBlack(Color32[][] pixels)
        {
            for (var i = 0; i < pixels.Length; i++) if (IsBlack(pixels[i])) return false;
            return true;
        }

        private static MeshRenderer FindWaterRenderer(out string reason)
        {
            reason = "no water renderer with shader " + ShaderName;
            var all = UnityEngine.Object.FindObjectsByType<MeshRenderer>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            MeshRenderer lake = null;
            MeshRenderer nearest = null;
            var nearestDistance = float.MaxValue;
            var camera = Camera.main;
            for (var i = 0; i < all.Length; i++)
            {
                var material = all[i].sharedMaterial;
                if (material == null || material.shader == null || material.shader.name != ShaderName) continue;
                if (material.name.IndexOf("Lake", StringComparison.OrdinalIgnoreCase) >= 0) lake = all[i];
                if (camera == null) continue;
                var distance = (all[i].bounds.center - camera.transform.position).sqrMagnitude;
                if (distance < nearestDistance) { nearestDistance = distance; nearest = all[i]; }
            }
            if (lake != null) return lake;
            if (nearest != null) return nearest;
            if (camera == null) reason = "no Camera.main for nearest water selection";
            return null;
        }

        private static string WriteRenderError(Exception exception)
        {
            var json = JsonUtility.ToJson(new RenderReport {ok = false, error = Describe(exception)});
            Directory.CreateDirectory(ArtifactFolder);
            File.WriteAllText(Path.Combine(ArtifactFolder, "probe-renders.json"), json, Utf8);
            return json;
        }

        private static string Describe(Exception exception)
        {
            return exception.GetType().Name + ": " + exception.Message;
        }

        private sealed class ShotSpec
        {
            public string name; public float rain, rainStrength, interaction, tier, y, z; public bool sources, far;
        }

        [Serializable] public sealed class ProbeShot { public string name, path; public bool notBlack; }

        [Serializable] public sealed class RenderReport
        {
            public bool ok;
            public string error, renderer, material, shader, bounds, target, farTarget, farSource;
            public ProbeShot[] shots;
            public bool deterministic, tier0Identical, rainDiffers, interactionDiffers, farRainDiffers, notBlack;
            public int changedRainPixels, changedInteractionPixels, changedFarRainPixels, pixelCount;
            public float rainChangedFraction, farRainChangedFraction;
        }
    }
}
