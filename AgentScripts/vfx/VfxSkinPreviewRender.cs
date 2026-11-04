using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
namespace AgentScripts
{
    /// <summary>Plain P6f/P6i report rows; no Unity types, so the offline tests can build them.</summary>
    public sealed class SkinJsonCoverage
    {
        public int RendererIndex, MaterialIndex;
        public string MaterialName, SourceShader;
        public bool Swapped;
    }
    public sealed class SkinJsonView
    {
        public string View, BeforePath, AfterPath, AfterBlackPath;
        public bool EmptyFrame, SilhouetteMatch, BaselineUnchanged, NotBlack, BaselineUnchangedNonCutout, Deterministic;
        public int SilhouetteXor, ForegroundPixels, ChangedPixels, MaxChannelDiff, BodyPixelHeight;
        public float ChangedFraction, BaselineFraction;
        public float[] Anchor = new float[3], CameraPosition = new float[3];
    }
    public sealed class SkinJsonTwin
    {
        public string TwinId;
        public bool BeforeFound, AfterFound, HasNonCutoutSource, SamePosition;
        public int SwappedMaterials;
        public SkinJsonCoverage[] Coverage = new SkinJsonCoverage[0];
        public SkinJsonView[] Views = new SkinJsonView[0];
        public SkinJsonView Game, Front, Close;
        public float[] BodyFront = new float[3];
        public float[] BeforePosition = new float[3], AfterPosition = new float[3];
        public float[] BeforeRotation = new float[3], AfterRotation = new float[3];
        public float[] BeforeScale = new float[3], AfterScale = new float[3];
    }
    public sealed class SkinJsonReport
    {
        public bool Ok;
        public string Error, ShotsRoot, SheetGame, SheetFront, SheetClose;
        public string[] TwinOrder = new string[0], Missing = new string[0], TildeRoots = new string[0], DoneLines = new string[0];
        public bool PreviewDone, AllTwinsOk, BaselineUnchangedNonCutout, ScenesDirtyChanged;
        public string SceneDirtyBefore, SceneDirtyAfter;
        public int TildeRootsLeft, NonCutoutTwins;
        public SkinJsonTwin[] Twins = new SkinJsonTwin[0];
    }
    /// <summary>StringBuilder JSON writer; JsonUtility drops nested run_script classes, so this is hand-built.</summary>
    public static class SkinJsonWriter
    {
        public static string Build(SkinJsonReport report)
        {
            if (report == null) report = new SkinJsonReport(); report.Error = report.Error ?? string.Empty;
            report.Ok = Passes(report); var sb = new StringBuilder(4096); WriteObject(sb, report); return sb.ToString();
        }
        public static bool Passes(SkinJsonReport report)
        {
            if (report == null || report.Twins == null || report.Twins.Length != 6) return false;
            if (!string.IsNullOrEmpty(report.Error) || (report.Missing != null && report.Missing.Length > 0)) return false;
            if (report.ScenesDirtyChanged) return false;
            var found = 0; var closeChanged = 0;
            for (var i = 0; i < report.Twins.Length; i++)
            {
                var twin = report.Twins[i]; if (twin == null) return false;
                if (twin.BeforeFound) found++; if (twin.AfterFound) found++;
                if (!twin.SamePosition) return false;
                if (!ViewsPass(twin.Views)) return false;
                var close = CloseOf(twin); if (close == null) return false;
                if (close.ChangedFraction > 0.005f) closeChanged++;
            }
            return found == 12 && closeChanged >= 4;
        }
        private static bool ViewsPass(SkinJsonView[] views)
        {
            if (views == null || views.Length != 3) return false;
            for (var i = 0; i < views.Length; i++)
            { var v = views[i];
                if (v == null || !v.EmptyFrame || !v.SilhouetteMatch || !v.BaselineUnchanged || !v.NotBlack || !v.Deterministic) return false; }
            return true;
        }
        private static SkinJsonView CloseOf(SkinJsonTwin twin)
        {
            if (twin.Close != null) return twin.Close;
            if (twin.Views != null) for (var i = 0; i < twin.Views.Length; i++)
                if (twin.Views[i] != null && string.Equals(twin.Views[i].View, "close", StringComparison.Ordinal)) return twin.Views[i];
            return null;
        }
        private static void WriteValue(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is string text) { WriteString(sb, text); return; }
            if (value is bool flag) { sb.Append(flag ? "true" : "false"); return; }
            if (value is float number) { sb.Append(Number(number)); return; }
            if (value is int integer) { sb.Append(integer); return; }
            if (value is Array array) { WriteArray(sb, array); return; }
            WriteObject(sb, value);
        }
        private static void WriteArray(StringBuilder sb, Array values)
        {
            sb.Append('['); for (var i = 0; i < values.Length; i++)
            { if (i > 0) sb.Append(','); WriteValue(sb, values.GetValue(i)); } sb.Append(']');
        }
        private static void WriteObject(StringBuilder sb, object value)
        {
            sb.Append('{'); var fields = value.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);
            for (var i = 0; i < fields.Length; i++)
            { if (i > 0) sb.Append(','); WriteString(sb, Camel(fields[i].Name)); sb.Append(':'); WriteValue(sb, fields[i].GetValue(value)); } sb.Append('}');
        }
        private static void WriteString(StringBuilder sb, string value)
        {
            if (value == null) { sb.Append("null"); return; }
            sb.Append('"'); for (var i = 0; i < value.Length; i++) sb.Append(Escape(value[i])); sb.Append('"');
        }
        private static string Escape(char c)
        {
            switch (c)
            {
                case '"': return "\\\""; case '\\': return "\\\\"; case '\b': return "\\b"; case '\f': return "\\f";
                case '\n': return "\\n"; case '\r': return "\\r"; case '\t': return "\\t";
                default: return c < ' ' ? "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture) : c.ToString();
            }
        }
        private static string Camel(string name) =>
            string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
        private static string Number(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? "0" : value.ToString("R", CultureInfo.InvariantCulture);
    }
}
#if !VFXP6_PURE_TEST
namespace AgentScripts
{
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    /// <summary>P6i edit-mode render probe: same-spot before/after shots with determinism and scene-dirty controls.</summary>
    public static class VfxSkinPreviewRender
    {
        private const string PreviewTypeName = "Zombera.Editor.UmaZombieInfectedPreview, Zombera.Editor";
        private const string ClearMethodName = "Clear";
        private const string PreviewRoot = "~InfectedPreview", CameraRoot = "~VfxSkinPreviewCam", LightRoot = "~VfxSkinPreviewLight";
        private const string ArtifactFolder = @"A:\Zombera\artifacts\vfx\p6";
        private const string ShotFolder = ArtifactFolder + @"\shots", ReportPath = ArtifactFolder + @"\probe-skin.json";
        private const string DonePath = @"A:\Zombera\artifacts\uma-zombies\infected-preview\done.txt", DoneLine = "done=true";
        private const string InfectedShaderName = "Zombera/Zombie/InfectedSkin", SourcePlain = "UMA/Diffuse_Normal_Metallic";
        private const int Width = 1024, Height = 1024;
        private static readonly string[] Twins = {
            "Zombie_HumanMale_20261027", "Zombie_HumanMale_20261028", "Zombie_HumanMale_20261029",
            "Zombie_HumanFemale_20262027", "Zombie_HumanFemale_20262028", "Zombie_HumanFemale_20262029"
        };
        private static readonly string[] ViewNames = {"game", "front", "close"};
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly int MaskId = Shader.PropertyToID("_InfectedMask");
        public static string Render()
        {
            var report = NewReport(); ReadStatus(report); report.SceneDirtyBefore = SceneDirty();
            var guard = Guard();
            if (guard != null) return Fail(report, guard);
            if (!report.PreviewDone) return Fail(report, "preview not done: run StartPreview, then poll PreviewStatus");
            var type = FindType(); if (type == null) return Fail(report, "preview entry missing: " + PreviewTypeName);
            var clear = FindMethod(type, ClearMethodName, Type.EmptyTypes);
            if (clear == null) return Fail(report, "preview entry missing: " + PreviewTypeName + "." + ClearMethodName);
            return Execute(clear, report);
        }
        private static SkinJsonReport NewReport() => new SkinJsonReport {
            Error = string.Empty, ShotsRoot = ShotFolder, TwinOrder = Twins,
            SheetGame = Path.Combine(ArtifactFolder, "sheet-game.png"), SheetFront = Path.Combine(ArtifactFolder, "sheet-front.png"), SheetClose = Path.Combine(ArtifactFolder, "sheet-close.png")
        };
        private static string Complete(SkinJsonReport report)
        {
            report.SceneDirtyAfter = SceneDirty(); report.ScenesDirtyChanged = !string.Equals(report.SceneDirtyBefore, report.SceneDirtyAfter, StringComparison.Ordinal);
            var json = SkinJsonWriter.Build(report); WriteReport(json); return json;
        }
        private static string Execute(MethodInfo clear, SkinJsonReport report)
        {
            var activeBefore = RenderTexture.active;
            RenderTexture rt = null; Texture2D shot = null; GameObject cameraRoot = null, lightRoot = null; Session session = null;
            try
            {
                Directory.CreateDirectory(ShotFolder);
                rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32); rt.Create();
                shot = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
                var camera = CreateRig(rt, out cameraRoot, out lightRoot);
                session = new Session { Camera = camera, Rt = rt, Shot = shot, Block = new MaterialPropertyBlock(), Report = report,
                    AfterRenderers = new List<Renderer>(), Moved = new List<MoveRecord>() };
                CaptureTwins(session);
            }
            catch (Exception exception) { report.Error = Describe(exception); }
            finally
            {
                if (session != null) { if (session.Isolation != null) session.Isolation.Restore(); RestoreMoved(session);
                    for (var i = 0; i < session.AfterRenderers.Count; i++)
                        if (session.AfterRenderers[i] != null) session.AfterRenderers[i].SetPropertyBlock(null); }
                Destroy(lightRoot); Destroy(cameraRoot); RenderTexture.active = activeBefore;
                if (rt != null) { rt.Release(); Destroy(rt); } Destroy(shot);
                try { Invoke(clear, null); }
                catch (Exception exception) { if (string.IsNullOrEmpty(report.Error)) report.Error = "Clear: " + Describe(exception); }
                report.TildeRoots = TildeRoots(); report.TildeRootsLeft = report.TildeRoots.Length;
            }
            if (string.IsNullOrEmpty(report.Error) && report.Missing.Length > 0) report.Error = "missing objects: " + string.Join(", ", report.Missing);
            return Complete(report);
        }
        private static void CaptureTwins(Session session)
        {
            var root = FindRoot(PreviewRoot); if (root == null) throw new InvalidOperationException("missing root " + PreviewRoot);
            session.Root = root; session.Isolation = new Isolation(root); var missing = new List<string>();
            session.Report.Twins = new SkinJsonTwin[Twins.Length]; session.Report.BaselineUnchangedNonCutout = true;
            try
            {
                for (var i = 0; i < Twins.Length; i++)
                { var before = Child(root, Twins[i] + "_before", missing); var after = Child(root, Twins[i] + "_after", missing);
                    RenderTwin(session, before, after, Twins[i], i); }
                if (session.Report.NonCutoutTwins == 0) session.Report.BaselineUnchangedNonCutout = false;
            }
            finally { session.Isolation.Restore(); session.Report.Missing = missing.ToArray(); }
        }
        private static GameObject Child(GameObject root, string name, List<string> missing)
        { var child = root.transform.Find(name); if (child != null) return child.gameObject; missing.Add(name); return null; }
        private static void RenderTwin(Session session, GameObject before, GameObject after, string twinId, int column)
        {
            var twin = new SkinJsonTwin {TwinId = twinId, BodyFront = new float[3]}; session.Report.Twins[column] = twin;
            twin.BeforeFound = before != null; twin.AfterFound = after != null; if (before == null || after == null) return;
            var refused = MoveError(session.Root, before, after);
            if (refused != null) { if (string.IsNullOrEmpty(session.Report.Error)) session.Report.Error = refused; return; }
            ForceLod0(before); twin.Coverage = CoverageOf(before, after);
            for (var c = 0; c < twin.Coverage.Length; c++)
            { if (twin.Coverage[c].Swapped) twin.SwappedMaterials++;
                if (twin.Coverage[c].SourceShader == SourcePlain) twin.HasNonCutoutSource = true; }
            var renderers = after.GetComponentsInChildren<Renderer>(true); session.AfterRenderers.AddRange(renderers);
            var anchor = AnchorOf(before); var front = FrontOf(before); twin.BodyFront = ToArray(front);
            twin.BeforePosition = ToArray(before.transform.position); twin.BeforeRotation = ToArray(before.transform.eulerAngles); twin.BeforeScale = ToArray(before.transform.lossyScale);
            var context = new ViewContext { Before = before, After = after, Anchor = anchor, Front = front, BeforeBounds = BoundsOf(before) };
            twin.Views = new SkinJsonView[ViewNames.Length];
            for (var v = 0; v < ViewNames.Length; v++)
            { var metric = NewView(twinId, ViewNames[v]); twin.Views[v] = metric; RenderView(session, context, ViewNames[v], metric, twin); }
            twin.Game = twin.Views[0]; twin.Front = twin.Views[1]; twin.Close = twin.Views[2];
            if (!twin.HasNonCutoutSource) return;
            session.Report.NonCutoutTwins++;
            for (var v = 0; v < twin.Views.Length; v++)
            { twin.Views[v].BaselineUnchangedNonCutout = twin.Views[v].BaselineUnchanged;
                if (!twin.Views[v].BaselineUnchanged) session.Report.BaselineUnchangedNonCutout = false; }
        }
        private static SkinJsonView NewView(string twinId, string view) => new SkinJsonView {
            View = view, BeforePath = Path.Combine(ShotFolder, twinId + "_before_" + view + ".png"),
            AfterPath = Path.Combine(ShotFolder, twinId + "_after_" + view + ".png"), AfterBlackPath = Path.Combine(ShotFolder, twinId + "_afterblack_" + view + ".png") };
        private static void RenderView(Session session, ViewContext context, string view, SkinJsonView metric, SkinJsonTwin twin)
        {
            var position = FramePosition(view, context.Anchor, context.Front, out var target);
            session.Camera.transform.position = position; session.Camera.transform.LookAt(target, Vector3.up); metric.Anchor = ToArray(context.Anchor); metric.CameraPosition = ToArray(position);
            metric.BodyPixelHeight = BodyPixelHeight(session.Camera, context.BeforeBounds);
            var before = Shot(session, context.Before, false, metric.BeforePath, out var beforeKey);
            var again = Shot(session, context.Before, false, null, out var againKey);
            metric.Deterministic = Identical(before, again) && Identical(beforeKey, againKey);
            MoveAfter(session, context.Before, context.After, twin);
            var after = Shot(session, context.After, false, metric.AfterPath, out var afterKey);
            var black = Shot(session, context.After, true, metric.AfterBlackPath, out var blackKey);
            RestoreMoved(session); session.Isolation.None();
            var emptyGrey = Capture(session.Camera, session.Rt, session.Shot, Grey()); var emptyMagenta = Capture(session.Camera, session.Rt, session.Shot, Magenta());
            session.Isolation.Restore(); metric.EmptyFrame = ForegroundCount(emptyGrey, emptyMagenta) == 0;
            Measure(metric, before, beforeKey, after, afterKey, black, blackKey);
        }
        private static Color32[] Shot(Session session, GameObject target, bool black, string path, out Color32[] key)
        {
            session.Isolation.Only(target); if (black) SetMask(session.AfterRenderers, session.Block, true);
            var pixels = Capture(session.Camera, session.Rt, session.Shot, Grey());
            if (path != null) File.WriteAllBytes(path, session.Shot.EncodeToPNG());
            key = Capture(session.Camera, session.Rt, session.Shot, Magenta());
            if (black) SetMask(session.AfterRenderers, session.Block, false);
            session.Isolation.Restore(); return pixels;
        }
        private static Vector3 FramePosition(string view, Vector3 anchor, Vector3 front, out Vector3 target)
        {
            if (string.Equals(view, "game", StringComparison.Ordinal))
            { target = new Vector3(anchor.x, 1f, anchor.z); var gameRadians = 56f * Mathf.Deg2Rad;
                return target + new Vector3(0f, Mathf.Sin(gameRadians) * 12f, -Mathf.Cos(gameRadians) * 12f); }
            var distance = string.Equals(view, "front", StringComparison.Ordinal) ? 4.5f : 1.6f;
            target = string.Equals(view, "close", StringComparison.Ordinal) ? anchor + Vector3.up * 0.25f : anchor; var radians = 5f * Mathf.Deg2Rad;
            return target + front * (Mathf.Cos(radians) * distance) + Vector3.up * (Mathf.Sin(radians) * distance);
        }
        private static Vector3 AnchorOf(GameObject target)
        {
            var animator = target.GetComponentInChildren<Animator>(true);
            if (animator != null && animator.isHuman)
            {
                try { var chest = animator.GetBoneTransform(HumanBodyBones.Chest); if (chest != null) return chest.position;
                    var hips = animator.GetBoneTransform(HumanBodyBones.Hips); if (hips != null) return hips.position; } catch { }
            }
            return target.transform.position + Vector3.up * 1.3f;
        }
        private static Vector3 FrontOf(GameObject target)
        { var forward = target.transform.forward; var flat = new Vector3(forward.x, 0f, forward.z);
            return flat.sqrMagnitude < 0.0001f ? Vector3.forward : flat.normalized; }
        private static SkinJsonCoverage[] CoverageOf(GameObject before, GameObject after)
        {
            var br = before.GetComponentsInChildren<Renderer>(true); var ar = after.GetComponentsInChildren<Renderer>(true);
            var list = new List<SkinJsonCoverage>();
            for (var r = 0; r < ar.Length; r++)
            {
                var am = ar[r].sharedMaterials; var bm = r < br.Length ? br[r].sharedMaterials : new Material[0];
                for (var m = 0; m < am.Length; m++)
                { var mat = am[m]; if (mat == null || mat.shader == null || mat.shader.name != InfectedShaderName) continue;
                    var source = m < bm.Length && bm[m] != null && bm[m].shader != null ? bm[m].shader.name : string.Empty;
                    list.Add(new SkinJsonCoverage { RendererIndex = r, MaterialIndex = m, MaterialName = mat.name,
                        SourceShader = source, Swapped = source.Length > 0 && source != InfectedShaderName }); }
            }
            return list.ToArray();
        }
        private static void Measure(SkinJsonView metric, Color32[] before, Color32[] beforeKey,
            Color32[] after, Color32[] afterKey, Color32[] black, Color32[] blackKey)
        {
            int changed = 0, compared = 0, baseline = 0, identical = 0, maxDiff = 0, xor = 0, beforeFg = 0, afterFg = 0, blackFg = 0, beforePeak = 0, afterPeak = 0, blackPeak = 0;
            for (var i = 0; i < before.Length; i++)
            {
                var bo = MaxDiff(before[i], beforeKey[i]) == 0; var ao = MaxDiff(after[i], afterKey[i]) == 0;
                var ko = MaxDiff(black[i], blackKey[i]) == 0;
                if (bo) { beforeFg++; beforePeak = Math.Max(beforePeak, Peak(before[i])); }
                if (ao) { afterFg++; afterPeak = Math.Max(afterPeak, Peak(after[i])); }
                if (ko) { blackFg++; blackPeak = Math.Max(blackPeak, Peak(black[i])); }
                if (bo && ao) { compared++; if (MaxDiff(before[i], after[i]) != 0) changed++; }
                if (bo && ko) { baseline++; var diff = MaxDiff(before[i], black[i]);
                    if (diff > maxDiff) maxDiff = diff; if (diff == 0) identical++; }
                if (bo != ko) xor++;
            }
            metric.ChangedPixels = changed; metric.ForegroundPixels = compared; metric.ChangedFraction = compared == 0 ? 0f : changed / (float)compared;
            metric.BaselineFraction = baseline == 0 ? 0f : identical / (float)baseline; metric.MaxChannelDiff = maxDiff;
            metric.BaselineUnchanged = baseline > 0 && metric.BaselineFraction >= 0.995f && maxDiff <= 3;
            metric.SilhouetteXor = xor; metric.SilhouetteMatch = beforeFg > 0 && xor * 200 <= beforeFg;
            metric.NotBlack = beforeFg >= 1024 && beforePeak >= 16 && afterFg >= 1024 && afterPeak >= 16 && blackFg >= 1024 && blackPeak >= 16;
        }
        private static int ForegroundCount(Color32[] pixels, Color32[] key)
        { var count = 0; for (var i = 0; i < pixels.Length; i++) if (MaxDiff(pixels[i], key[i]) == 0) count++; return count; }
        private static int Peak(Color32 pixel) => Math.Max(pixel.r, Math.Max(pixel.g, pixel.b));
        private static int MaxDiff(Color32 a, Color32 b) =>
            Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));
        private static bool Identical(Color32[] a, Color32[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (var i = 0; i < a.Length; i++) if (MaxDiff(a[i], b[i]) != 0 || a[i].a != b[i].a) return false;
            return true;
        }
        private static int BodyPixelHeight(Camera camera, Bounds bounds)
        {
            var top = camera.WorldToViewportPoint(bounds.center + Vector3.up * bounds.extents.y); var bottom = camera.WorldToViewportPoint(bounds.center - Vector3.up * bounds.extents.y);
            return Mathf.Max(0, Mathf.RoundToInt(Mathf.Abs(top.y - bottom.y) * Height));
        }
        private static Camera CreateRig(RenderTexture rt, out GameObject cameraRoot, out GameObject lightRoot)
        {
            cameraRoot = new GameObject(CameraRoot) {hideFlags = HideFlags.DontSave};
            var camera = cameraRoot.AddComponent<Camera>();
            camera.fieldOfView = 30f; camera.nearClipPlane = 0.05f; camera.farClipPlane = 200f;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Grey();
            camera.allowHDR = false; camera.allowMSAA = false; camera.enabled = false; camera.aspect = 1f; camera.targetTexture = rt;
            lightRoot = new GameObject(LightRoot) {hideFlags = HideFlags.DontSave};
            lightRoot.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var light = lightRoot.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.1f; light.shadows = LightShadows.Soft;
            return camera;
        }
        private static Color32[] Capture(Camera camera, RenderTexture rt, Texture2D texture, Color background)
        {
            RenderTexture.active = rt; camera.backgroundColor = background; camera.Render();
            texture.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0); texture.Apply(false, false);
            return texture.GetPixels32();
        }
        private static void SetMask(List<Renderer> renderers, MaterialPropertyBlock block, bool black)
        {
            if (black) block.SetTexture(MaskId, Texture2D.blackTexture); else block.Clear();
            for (var i = 0; i < renderers.Count; i++) if (renderers[i] != null) renderers[i].SetPropertyBlock(black ? block : null);
        }
        private static string MoveError(GameObject root, GameObject before, GameObject after)
        {
            if (root == null || before == null || after == null) return "refusing move: missing preview object";
            if (!HasDontSave(root) || !HasDontSave(before) || !HasDontSave(after)) return "refusing move: preview object lacks HideFlags.DontSave";
            if (EditorUtility.IsPersistent(root) || EditorUtility.IsPersistent(before) || EditorUtility.IsPersistent(after)) return "refusing move: persistent preview object";
            if (!before.transform.IsChildOf(root.transform) || !after.transform.IsChildOf(root.transform)) return "refusing move: twin outside " + PreviewRoot;
            return null;
        }
        private static bool HasDontSave(GameObject target) => (target.hideFlags & HideFlags.DontSave) == HideFlags.DontSave;
        private static void MoveAfter(Session session, GameObject before, GameObject after, SkinJsonTwin twin)
        {
            var transform = after.transform; session.Moved.Add(new MoveRecord { Transform = transform, Position = transform.position, Rotation = transform.rotation, Scale = transform.localScale });
            transform.SetPositionAndRotation(before.transform.position, before.transform.rotation); transform.localScale = before.transform.localScale;
            twin.AfterPosition = ToArray(transform.position); twin.AfterRotation = ToArray(transform.eulerAngles); twin.AfterScale = ToArray(transform.lossyScale);
            twin.SamePosition = Vector3.Distance(before.transform.position, transform.position) < 0.00001f
                && Quaternion.Angle(before.transform.rotation, transform.rotation) < 0.001f && Vector3.Distance(before.transform.lossyScale, transform.lossyScale) < 0.0001f;
        }
        private static void RestoreMoved(Session session)
        {
            for (var i = 0; i < session.Moved.Count; i++)
            { var record = session.Moved[i]; if (record.Transform == null) continue;
                record.Transform.SetPositionAndRotation(record.Position, record.Rotation); record.Transform.localScale = record.Scale; }
            session.Moved.Clear();
        }
        private static Bounds BoundsOf(GameObject target)
        {
            var renderers = target.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return new Bounds(target.transform.position, Vector3.one);
            var bounds = renderers[0].bounds; for (var i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }
        private static void ForceLod0(GameObject target)
        { var groups = target.GetComponentsInChildren<LODGroup>(true); for (var i = 0; i < groups.Length; i++) groups[i].ForceLOD(0); }
        private static void ReadStatus(SkinJsonReport report)
        {
            try
            {
                if (!File.Exists(DonePath)) return;
                report.DoneLines = File.ReadAllLines(DonePath); var twins = 0; var ok = 0;
                for (var i = 0; i < report.DoneLines.Length; i++)
                { var line = (report.DoneLines[i] ?? string.Empty).Trim(); if (line.Length == 0) continue;
                    if (string.Equals(line, DoneLine, StringComparison.OrdinalIgnoreCase)) { report.PreviewDone = true; continue; }
                    twins++; if (TwinLineOk(line)) ok++; }
                report.AllTwinsOk = report.PreviewDone && twins > 0 && ok == twins;
            }
            catch { }
        }
        private static bool TwinLineOk(string line)
        {
            var tokens = line.Split(new[] {' ', '\t', ',', ';', '|'}, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < tokens.Length; i++) { var token = tokens[i].Trim(':').ToLowerInvariant(); if (token == "ok=true" || token == "ok=1" || token == "ok:true" || token == "ok:1") return true; }
            return false;
        }
        private static Type FindType()
        { try { return Type.GetType(PreviewTypeName, false); } catch { return null; } }
        private static MethodInfo FindMethod(Type type, string name, Type[] parameters)
        { try { return type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, parameters, null); } catch { return null; } }
        private static object Invoke(MethodInfo method, object[] args)
        { try { return method.Invoke(null, args); } catch (TargetInvocationException exception) { throw exception.InnerException ?? exception; } }
        private static string Guard()
        {
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return "probe requires edit mode (not playing)";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return "probe requires a ready editor (not compiling)";
            return null;
        }
        private static string Fail(SkinJsonReport report, string message)
        {
            report.Error = message; report.TildeRoots = TildeRoots(); report.TildeRootsLeft = report.TildeRoots.Length;
            return Complete(report);
        }
        private static void WriteReport(string json)
        { Directory.CreateDirectory(ArtifactFolder); File.WriteAllText(ReportPath, json, Utf8); }
        private static string SceneDirty()
        {
            var list = new List<string>();
            try { for (var s = 0; s < SceneManager.sceneCount; s++)
                { var scene = SceneManager.GetSceneAt(s); if (scene.isLoaded) list.Add(scene.path + "|" + (scene.isDirty ? "1" : "0")); } } catch { }
            return string.Join(";", list.ToArray());
        }
        private static GameObject FindRoot(string name)
        {
            var roots = RootObjects();
            for (var i = 0; i < roots.Length; i++) if (string.Equals(roots[i].name, name, StringComparison.Ordinal)) return roots[i];
            return null;
        }
        private static string[] TildeRoots()
        {
            var roots = RootObjects(); var names = new List<string>();
            for (var i = 0; i < roots.Length; i++)
            { var name = roots[i].name; if (name.StartsWith("~InfectedPreview", StringComparison.Ordinal) || name.StartsWith("~VfxSkinPreview", StringComparison.Ordinal)) names.Add(name); }
            return names.ToArray();
        }
        private static GameObject[] RootObjects()
        {
            var roots = new List<GameObject>(16);
            for (var s = 0; s < SceneManager.sceneCount; s++)
            { var scene = SceneManager.GetSceneAt(s); if (scene.isLoaded) roots.AddRange(scene.GetRootGameObjects()); }
            return roots.ToArray();
        }
        private static float[] ToArray(Vector3 value) => new[] {value.x, value.y, value.z};
        private static Color Grey() => new Color(0.42f, 0.44f, 0.46f, 1f);
        private static Color Magenta() => new Color(1f, 0f, 1f, 1f);
        private static void Destroy(UnityEngine.Object target)
        { if (target == null) return; if (Application.isPlaying) UnityEngine.Object.Destroy(target); else UnityEngine.Object.DestroyImmediate(target); }
        private static string Describe(Exception exception)
        { if (exception is TargetInvocationException invocation && invocation.InnerException != null) exception = invocation.InnerException;
            return exception.GetType().Name + ": " + exception.Message; }
        private sealed class Isolation
        {
            private readonly Renderer[] _all; private readonly bool[] _enabled;
            public Isolation(GameObject root)
            { _all = root.GetComponentsInChildren<Renderer>(true); _enabled = new bool[_all.Length];
                for (var i = 0; i < _all.Length; i++) _enabled[i] = _all[i].enabled; }
            public void Only(GameObject target)
            { for (var i = 0; i < _all.Length; i++)
                { var inside = _all[i].transform == target.transform || _all[i].transform.IsChildOf(target.transform);
                    _all[i].enabled = inside && _enabled[i]; } }
            public void None() { for (var i = 0; i < _all.Length; i++) _all[i].enabled = false; }
            public void Restore() { for (var i = 0; i < _all.Length; i++) _all[i].enabled = _enabled[i]; }
        }
        private sealed class Session
        {
            public Camera Camera; public RenderTexture Rt; public Texture2D Shot; public MaterialPropertyBlock Block;
            public Isolation Isolation; public SkinJsonReport Report; public List<Renderer> AfterRenderers;
            public List<MoveRecord> Moved; public GameObject Root;
        }
        private sealed class ViewContext
        { public GameObject Before, After; public Vector3 Anchor, Front; public Bounds BeforeBounds; }
        private sealed class MoveRecord
        { public Transform Transform; public Vector3 Position, Scale; public Quaternion Rotation; }
    }
}
#endif
