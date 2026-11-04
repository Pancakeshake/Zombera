using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
namespace AgentScripts
{
    public sealed class AbJsonDiff { public string Arm; public bool Identical, FullIdentical; public int Over8Pixels, MaxChannelDiff; public float Over8Fraction, MeanDR, MeanDG, MeanDB, LumaRatio; }
    public sealed class AbJsonView { public string View, APath, DPath, BPath, SPath, MPath, APathKey; public int ForegroundPixels; public AbJsonDiff D, B, S, M; }
    public sealed class AbJsonSlot { public int Index; public string Material, Shader; }
    public sealed class AbJsonRendererList { public string Side, Path; public AbJsonSlot[] Slots = new AbJsonSlot[0]; }
    public sealed class AbJsonRenderer { public string LightProbeUsage, ReflectionProbeUsage, ShadowCastingMode, MotionVectorGenerationMode; public bool ReceiveShadows, HasPropertyBlock; public int RenderingLayerMask; public string[] EnabledKeywords = new string[0]; }
    public sealed class AbJsonTwin { public string TwinId, SwappedName; public bool Found; public int MatchedSlots; public AbJsonRenderer Renderer; public AbJsonRendererList[] Renderers = new AbJsonRendererList[0]; public AbJsonView[] Views = new AbJsonView[0]; }
    public sealed class AbJsonShader { public string Name; public bool HasError; public int MessageCount; public string[] Messages = new string[0]; }
    public sealed class AbJsonReport { public bool Ok, IdentityOk, MustDetectOk, SwappedOk, OursDiffers; public bool PreviewDone, ScenesDirtyChanged; public string Error, ShotsFolder, SheetPath, ScenesDirtyBefore, ScenesDirtyAfter; public string[] Arms = new string[0]; public AbJsonShader[] Shaders = new AbJsonShader[0]; public AbJsonTwin[] Twins = new AbJsonTwin[0]; }
    /// <summary>Pure P6l diff stats over packed 0xRRGGBB pixels; no Unity types.</summary>
    public static class AbStats
    {
        public const float MustDetectFraction = 0.01f, LumaDetect = 0.03f;
        public static int Pack(byte r, byte g, byte b) => (r << 16) | (g << 8) | b;
        public static bool[] Foreground(int[] grey, int[] key)
        {
            if (grey == null || key == null || grey.Length != key.Length) return new bool[0];
            var result = new bool[grey.Length];
            for (var i = 0; i < grey.Length; i++) result[i] = grey[i] == key[i];
            return result;
        }
        public static AbJsonDiff Compare(string arm, int[] a, int[] b, bool[] foreground)
        {
            var diff = new AbJsonDiff {Arm = arm};
            if (a == null || b == null || foreground == null || a.Length != b.Length || foreground.Length != a.Length) return diff;
            long dr = 0, dg = 0, db = 0, la = 0, lb = 0; var foregroundPixels = 0; var identical = 0; var full = true;
            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) full = false;
                if (!foreground[i]) continue;
                foregroundPixels++;
                var ar = (a[i] >> 16) & 255; var ag = (a[i] >> 8) & 255; var ab = a[i] & 255;
                var br = (b[i] >> 16) & 255; var bg = (b[i] >> 8) & 255; var bb = b[i] & 255;
                var rd = br - ar; var gd = bg - ag; var bd = bb - ab;
                dr += rd; dg += gd; db += bd;
                var channel = Math.Max(Math.Abs(rd), Math.Max(Math.Abs(gd), Math.Abs(bd)));
                if (channel > diff.MaxChannelDiff) diff.MaxChannelDiff = channel;
                if (channel > 8) diff.Over8Pixels++;
                if (channel == 0) identical++;
                la += (long)(2126 * ar + 7152 * ag + 722 * ab); lb += (long)(2126 * br + 7152 * bg + 722 * bb);
            }
            diff.FullIdentical = full; diff.Identical = foregroundPixels > 0 && identical == foregroundPixels;
            diff.Over8Fraction = foregroundPixels == 0 ? 0f : diff.Over8Pixels / (float)foregroundPixels;
            if (foregroundPixels > 0) { diff.MeanDR = dr / (float)foregroundPixels; diff.MeanDG = dg / (float)foregroundPixels; diff.MeanDB = db / (float)foregroundPixels; }
            diff.LumaRatio = la == 0 ? 0f : lb / (float)la; return diff;
        }
        public static bool MustDetect(AbJsonDiff diff) => diff != null && (diff.Over8Fraction > MustDetectFraction || Math.Abs(diff.LumaRatio - 1f) >= LumaDetect - 1e-6f);
    }
    /// <summary>Pure done.txt swapped= parsing and S-slot selection; no Unity types.</summary>
    public static class AbSwapped
    {
        public static string Parse(string text, string twinId, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(text)) { error = "done.txt is missing or empty"; return null; }
            var lines = text.Split(new[] {'\r', '\n'}, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < lines.Length; i++)
            {
                var tokens = lines[i].Split(new[] {' ', '\t'}, StringSplitOptions.RemoveEmptyEntries);
                if (!string.Equals(Token(tokens, "id="), twinId, StringComparison.Ordinal)) continue;
                var swapped = Token(tokens, "swapped=");
                if (string.IsNullOrEmpty(swapped)) { error = "twin " + twinId + ": done.txt line has no swapped= name"; return null; }
                return swapped;
            }
            error = "twin " + twinId + ": no id= line in done.txt"; return null;
        }
        public static bool[] Select(string[] names, string swapped, out string error)
        {
            error = null; var total = names == null ? 0 : names.Length; var flags = new bool[total];
            if (string.IsNullOrEmpty(swapped)) { error = "missing swapped= name"; return flags; }
            var matches = 0;
            for (var i = 0; i < total; i++) if (string.Equals(names[i], swapped, StringComparison.Ordinal)) { flags[i] = true; matches++; }
            if (matches == 0) error = "swapped= name matches no material slot: " + swapped;
            return flags;
        }
        private static string Token(string[] tokens, string prefix)
        {
            for (var i = 0; i < tokens.Length; i++) if (tokens[i].StartsWith(prefix, StringComparison.Ordinal)) return tokens[i].Substring(prefix.Length);
            return null;
        }
    }
    /// <summary>Pure P6l verdict: identity, must-detect and the S swap must all hold.</summary>
    public static class AbVerdict
    {
        public static void Apply(AbJsonReport report)
        {
            if (report == null) return;
            var twins = report.Twins; report.IdentityOk = twins != null && twins.Length == 6;
            report.MustDetectOk = report.IdentityOk; report.SwappedOk = report.IdentityOk; report.OursDiffers = false;
            if (!report.IdentityOk) { report.Ok = false; return; }
            for (var t = 0; t < twins.Length; t++)
            {
                var twin = twins[t];
                if (twin == null || !twin.Found || twin.Views == null || twin.Views.Length != 2 || twin.MatchedSlots <= 0)
                { report.IdentityOk = false; report.MustDetectOk = false; report.SwappedOk = false; continue; }
                for (var v = 0; v < twin.Views.Length; v++)
                {
                    var view = twin.Views[v];
                    if (view == null || view.ForegroundPixels <= 0 || view.D == null || view.B == null || view.S == null || view.M == null)
                    { report.IdentityOk = false; report.MustDetectOk = false; report.SwappedOk = false; continue; }
                    if (!view.D.FullIdentical) report.IdentityOk = false;
                    if (!AbStats.MustDetect(view.M)) report.MustDetectOk = false;
                    if (!view.B.FullIdentical && view.B.Over8Fraction > AbStats.MustDetectFraction) report.OursDiffers = true;
                }
            }
            report.Ok = string.IsNullOrEmpty(report.Error) && report.PreviewDone && !report.ScenesDirtyChanged && report.IdentityOk && report.MustDetectOk && report.SwappedOk;
        }
    }
    /// <summary>Hand-built StringBuilder JSON writer (nested run_script classes are not serialized).</summary>
    public static class AbJsonWriter
    {
        public static string Build(AbJsonReport report)
        { if (report == null) report = new AbJsonReport(); report.Error = report.Error ?? string.Empty; report.Arms = report.Arms ?? new string[0];
          AbVerdict.Apply(report); var sb = new StringBuilder(16384); WriteObject(sb, report); return sb.ToString(); }
        private static void WriteValue(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is string text) { WriteString(sb, text); return; }
            if (value is bool flag) { sb.Append(flag ? "true" : "false"); return; }
            if (value is float number) { sb.Append(Number(number)); return; }
            if (value is int integer) { sb.Append(integer.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is Array array) { WriteArray(sb, array); return; }
            WriteObject(sb, value);
        }
        private static void WriteArray(StringBuilder sb, Array values)
        { sb.Append('['); for (var i = 0; i < values.Length; i++) { if (i > 0) sb.Append(','); WriteValue(sb, values.GetValue(i)); } sb.Append(']'); }
        private static void WriteObject(StringBuilder sb, object value)
        {
            sb.Append('{'); var fields = value.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);
            for (var i = 0; i < fields.Length; i++) { if (i > 0) sb.Append(','); WriteString(sb, Camel(fields[i].Name)); sb.Append(':'); WriteValue(sb, fields[i].GetValue(value)); }
            sb.Append('}');
        }
        private static void WriteString(StringBuilder sb, string value)
        { if (value == null) { sb.Append("null"); return; } sb.Append('"'); for (var i = 0; i < value.Length; i++) sb.Append(Escape(value[i])); sb.Append('"'); }
        private static string Escape(char c)
        {
            switch (c)
            {
                case '"': return "\\\""; case '\\': return "\\\\"; case '\b': return "\\b"; case '\f': return "\\f";
                case '\n': return "\\n"; case '\r': return "\\r"; case '\t': return "\\t";
                default: return c < ' ' ? "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture) : c.ToString();
            }
        }
        private static string Camel(string name) => string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
        private static string Number(float value) => float.IsNaN(value) || float.IsInfinity(value) ? "0" : value.ToString("R", CultureInfo.InvariantCulture);
    }
}
#if !VFXP6_PURE_TEST
namespace AgentScripts
{
    using System.IO;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.SceneManagement;
    /// <summary>P6l read-only bake-matched control: only the swapped= slot becomes ours, mask black.</summary>
    public static class VfxSkinShaderAB
    {
        private const string PreviewRoot = "~InfectedPreview", CameraRoot = "~VfxSkinABCam", LightRoot = "~VfxSkinABLight";
        private const string ArtifactFolder = @"A:\Zombera\artifacts\vfx\p6", AbFolder = ArtifactFolder + @"\ab";
        private const string DonePath = @"A:\Zombera\artifacts\uma-zombies\infected-preview\done.txt";
        private const string UmaShaderName = "UMA/Cutout_Diffuse_Normal_Metallic", OursShaderName = "Zombera/Zombie/InfectedSkin";
        private const int Width = 1024, Height = 1024, Cell = 512;
        private static readonly string[] Twins = {
            "Zombie_HumanMale_20261027", "Zombie_HumanMale_20261028", "Zombie_HumanMale_20261029",
            "Zombie_HumanFemale_20262027", "Zombie_HumanFemale_20262028", "Zombie_HumanFemale_20262029"
        };
        private static readonly string[] Views = {"front", "close"}, Arms = {"A", "D", "B", "S", "M"}, SheetArms = {"A", "B", "S"};
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly int MaskId = Shader.PropertyToID("_InfectedMask"), ColorModId = Shader.PropertyToID("_ColorModulation");

        public static string Run()
        {
            var report = new AbJsonReport {Error = string.Empty, ShotsFolder = AbFolder, SheetPath = Path.Combine(AbFolder, "sheet-ab.png"), Arms = Arms, Twins = new AbJsonTwin[Twins.Length]};
            var doneText = ReadDone(); report.PreviewDone = DoneOk(doneText); report.ScenesDirtyBefore = SceneDirty();
            var guard = Guard(); if (guard != null) return Fail(report, guard);
            if (!report.PreviewDone) return Fail(report, "preview not done: run StartPreview, then poll for done.txt");
            var root = FindRoot(PreviewRoot); if (root == null) return Fail(report, "missing root " + PreviewRoot);
            if (!ReadShaders(report)) return Fail(report, "one or more shaders are missing: " + UmaShaderName + ", " + OursShaderName);
            RenderTexture rt = null; Texture2D shot = null; GameObject cameraRoot = null, lightRoot = null; var activeBefore = RenderTexture.active;
            var session = new Session {Report = report, Temps = new List<Material>(), Ours = Shader.Find(OursShaderName), DoneText = doneText ?? string.Empty};
            try
            {
                Directory.CreateDirectory(AbFolder); rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32); rt.Create();
                shot = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
                session.Camera = CreateRig(rt, out cameraRoot, out lightRoot); session.Rt = rt; session.Shot = shot; session.Root = root;
                session.Isolation = new Isolation(root);
                for (var t = 0; t < Twins.Length; t++) report.Twins[t] = RenderTwin(session, Child(root, Twins[t] + "_before"), Child(root, Twins[t] + "_after"), Twins[t]);
                if (string.IsNullOrEmpty(report.Error)) WriteSheet(report);
            }
            catch (Exception exception) { report.Error = Describe(exception); }
            finally
            {
                if (session.Isolation != null) session.Isolation.Restore();
                for (var i = 0; i < session.Temps.Count; i++) if (session.Temps[i] != null) Object.DestroyImmediate(session.Temps[i]);
                Destroy(lightRoot); Destroy(cameraRoot); RenderTexture.active = activeBefore;
                if (rt != null) { rt.Release(); Destroy(rt); } Destroy(shot);
            }
            report.ScenesDirtyAfter = SceneDirty(); report.ScenesDirtyChanged = !string.Equals(report.ScenesDirtyBefore, report.ScenesDirtyAfter, StringComparison.Ordinal);
            return Complete(report);
        }
        private static AbJsonTwin RenderTwin(Session session, GameObject before, GameObject after, string twinId)
        {
            var twin = new AbJsonTwin {TwinId = twinId, Found = before != null && after != null, Views = new AbJsonView[Views.Length], SwappedName = string.Empty};
            if (before == null || after == null) { if (string.IsNullOrEmpty(session.Report.Error)) session.Report.Error = "missing twin " + twinId + "_before/_after"; return twin; }
            var refused = Refuse(session.Root, before) ?? Refuse(session.Root, after); if (refused != null) { session.Report.Error = refused; return twin; }
            ForceLod0(before); var renderers = before.GetComponentsInChildren<Renderer>(true); var originals = Capture(renderers);
            twin.Renderers = ListRenderers(session.Root, before, after); twin.Renderer = RendererState(renderers);
            var swapped = AbSwapped.Parse(session.DoneText, twinId, out var swapError); twin.SwappedName = swapped ?? string.Empty; session.Selected = null;
            if (swapError != null) session.Report.Error = swapError;
            else { session.Selected = SelectSlots(originals, swapped, out var matched, out var selectError); twin.MatchedSlots = matched; if (selectError != null) session.Report.Error = selectError; }
            var anchor = AnchorOf(before); var front = FrontOf(before); session.Isolation.Only(before);
            try
            {
                for (var v = 0; v < Views.Length; v++)
                {
                    var position = FramePosition(Views[v], anchor, front, out var target);
                    session.Camera.transform.position = position; session.Camera.transform.LookAt(target, Vector3.up);
                    twin.Views[v] = RenderView(session, renderers, originals, twinId, Views[v]);
                }
            }
            finally { Restore(renderers, originals); session.Isolation.Restore(); }
            return twin;
        }
        private static AbJsonView RenderView(Session session, Renderer[] renderers, Material[][] originals, string twinId, string view)
        {
            var stem = Path.Combine(AbFolder, twinId + "_");
            var entry = new AbJsonView {View = view, APath = stem + "A_" + view + ".png", DPath = stem + "D_" + view + ".png",
                BPath = stem + "B_" + view + ".png", SPath = stem + "S_" + view + ".png", MPath = stem + "M_" + view + ".png"};
            entry.APathKey = KeyPath(entry.APath);
            var a = CaptureArm(session, renderers, originals, "A", entry.APath, out var key);
            var foreground = AbStats.Foreground(a, key); entry.ForegroundPixels = Count(foreground);
            entry.D = CaptureDiff(session, renderers, originals, "D", entry.DPath, a, foreground);
            entry.B = CaptureDiff(session, renderers, originals, "B", entry.BPath, a, foreground);
            entry.S = CaptureDiff(session, renderers, originals, "S", entry.SPath, a, foreground);
            entry.M = CaptureDiff(session, renderers, originals, "M", entry.MPath, a, foreground);
            return entry;
        }
        private static AbJsonDiff CaptureDiff(Session session, Renderer[] renderers, Material[][] originals, string arm, string path, int[] a, bool[] foreground)
        { var b = CaptureArm(session, renderers, originals, arm, path, out _); return AbStats.Compare(arm, a, b, foreground); }
        private static int[] CaptureArm(Session session, Renderer[] renderers, Material[][] originals, string arm, string path, out int[] keyPixels)
        {
            keyPixels = null;
            try
            {
                ApplyArm(session, renderers, originals, arm);
                var grey = Pack(Capture(session.Camera, session.Rt, session.Shot, Grey()));
                if (path != null) File.WriteAllBytes(path, session.Shot.EncodeToPNG());
                keyPixels = Pack(Capture(session.Camera, session.Rt, session.Shot, Magenta()));
                if (path != null) File.WriteAllBytes(KeyPath(path), session.Shot.EncodeToPNG());
                return grey;
            }
            finally { Restore(renderers, originals); }
        }
        private static void ApplyArm(Session session, Renderer[] renderers, Material[][] originals, string arm)
        {
            if (arm == "A") return;
            if (arm == "D") { Set(renderers, Copies(originals, session.Temps, null, false)); return; }
            if (arm == "B") { Set(renderers, Copies(originals, session.Temps, session.Ours, true)); return; }
            if (arm == "S") { if (session.Selected != null) Set(renderers, Selected(originals, session.Selected, session.Temps, session.Ours)); return; }
            Set(renderers, Modulated(originals, session.Temps));
        }
        private static Material[][] Copies(Material[][] originals, List<Material> temps, Shader shader, bool blackMask)
        {
            var result = new Material[originals.Length][];
            for (var r = 0; r < originals.Length; r++)
            {
                result[r] = new Material[originals[r].Length];
                for (var m = 0; m < originals[r].Length; m++)
                {
                    var source = originals[r][m]; if (source == null) continue;
                    var copy = new Material(source) {name = source.name + " (AB)"}; temps.Add(copy);
                    if (shader != null) copy.shader = shader;
                    if (blackMask) copy.SetTexture(MaskId, Texture2D.blackTexture);
                    result[r][m] = copy;
                }
            }
            return result;
        }
        private static Material[][] Selected(Material[][] originals, bool[][] selected, List<Material> temps, Shader shader)
        {
            var result = new Material[originals.Length][];
            for (var r = 0; r < originals.Length; r++)
            {
                result[r] = new Material[originals[r].Length];
                for (var m = 0; m < originals[r].Length; m++)
                {
                    var source = originals[r][m];
                    if (source == null || !selected[r][m]) { result[r][m] = source; continue; }
                    var copy = new Material(source) {name = source.name + " (AB S)"}; temps.Add(copy);
                    copy.shader = shader; copy.SetTexture(MaskId, Texture2D.blackTexture); result[r][m] = copy;
                }
            }
            return result;
        }
        private static bool[][] SelectSlots(Material[][] originals, string swapped, out int matched, out string error)
        {
            var names = new List<string>();
            for (var r = 0; r < originals.Length; r++) for (var m = 0; m < originals[r].Length; m++) names.Add(originals[r][m] == null ? null : originals[r][m].name);
            var flags = AbSwapped.Select(names.ToArray(), swapped, out error); var result = new bool[originals.Length][]; matched = 0; var k = 0;
            for (var r = 0; r < originals.Length; r++)
            { result[r] = new bool[originals[r].Length]; for (var m = 0; m < originals[r].Length; m++) { result[r][m] = flags[k++]; if (result[r][m]) matched++; } }
            return result;
        }
        private static Material[][] Modulated(Material[][] originals, List<Material> temps)
        {
            var result = new Material[originals.Length][];
            for (var r = 0; r < originals.Length; r++)
            {
                result[r] = new Material[originals[r].Length];
                for (var m = 0; m < originals[r].Length; m++)
                {
                    var source = originals[r][m]; if (source == null) continue;
                    if (!source.HasProperty(ColorModId)) throw new InvalidOperationException("material has no _ColorModulation: " + source.name);
                    var copy = new Material(source) {name = source.name + " (AB M)"}; temps.Add(copy);
                    copy.SetFloat(ColorModId, source.GetFloat(ColorModId) * 1.25f); result[r][m] = copy;
                }
            }
            return result;
        }
        private static void Set(Renderer[] renderers, Material[][] materials) { for (var r = 0; r < renderers.Length; r++) renderers[r].sharedMaterials = materials[r]; }
        private static Material[][] Capture(Renderer[] renderers)
        { var result = new Material[renderers.Length][]; for (var r = 0; r < renderers.Length; r++) result[r] = (Material[])renderers[r].sharedMaterials.Clone(); return result; }
        private static void Restore(Renderer[] renderers, Material[][] originals) { for (var r = 0; r < renderers.Length; r++) renderers[r].sharedMaterials = (Material[])originals[r].Clone(); }
        private static AbJsonRendererList[] ListRenderers(GameObject root, GameObject before, GameObject after)
        { var list = new List<AbJsonRendererList>(); AddRenderers(list, root, before, "before"); AddRenderers(list, root, after, "after"); return list.ToArray(); }
        private static void AddRenderers(List<AbJsonRendererList> list, GameObject root, GameObject twin, string side)
        {
            if (twin == null) return; var renderers = twin.GetComponentsInChildren<Renderer>(true);
            for (var r = 0; r < renderers.Length; r++)
            {
                var materials = renderers[r].sharedMaterials; var slots = new AbJsonSlot[materials.Length];
                for (var m = 0; m < materials.Length; m++) slots[m] = new AbJsonSlot {Index = m, Material = materials[m] == null ? string.Empty : materials[m].name, Shader = materials[m] == null ? string.Empty : materials[m].shader.name};
                list.Add(new AbJsonRendererList {Side = side, Path = RelativePath(root.transform, renderers[r].transform), Slots = slots});
            }
        }
        private static string RelativePath(Transform root, Transform target)
        { var parts = new List<string>(); for (var t = target; t != null && t != root; t = t.parent) parts.Add(t.name); parts.Reverse(); return string.Join("/", parts.ToArray()); }
        private static AbJsonRenderer RendererState(Renderer[] renderers)
        {
            var entry = new AbJsonRenderer {EnabledKeywords = new string[0]}; if (renderers.Length == 0) return entry;
            var renderer = renderers[0]; entry.LightProbeUsage = renderer.lightProbeUsage.ToString(); entry.ReflectionProbeUsage = renderer.reflectionProbeUsage.ToString();
            entry.ShadowCastingMode = renderer.shadowCastingMode.ToString(); entry.ReceiveShadows = renderer.receiveShadows;
            entry.RenderingLayerMask = (int)renderer.renderingLayerMask; entry.MotionVectorGenerationMode = renderer.motionVectorGenerationMode.ToString();
            entry.HasPropertyBlock = renderer.HasPropertyBlock(); var material = renderer.sharedMaterial;
            if (material != null)
            { var keywords = material.enabledKeywords; var list = new List<string>(); if (keywords != null) for (var i = 0; i < keywords.Length; i++) list.Add(keywords[i].name); entry.EnabledKeywords = list.ToArray(); }
            return entry;
        }
        private static bool ReadShaders(AbJsonReport report)
        {
            var names = new[] {UmaShaderName, OursShaderName}; var list = new List<AbJsonShader>(); var all = true;
            for (var i = 0; i < names.Length; i++)
            {
                var shader = Shader.Find(names[i]); var entry = new AbJsonShader {Name = names[i], Messages = new string[0]};
                if (shader == null) { entry.HasError = true; entry.Messages = new[] {"shader not found"}; all = false; }
                else
                {
                    entry.HasError = ShaderUtil.ShaderHasError(shader); entry.MessageCount = ShaderUtil.GetShaderMessageCount(shader);
                    var messages = ShaderUtil.GetShaderMessages(shader); var texts = new List<string>();
                    if (messages != null) for (var m = 0; m < messages.Length; m++) texts.Add(messages[m].message ?? string.Empty);
                    entry.Messages = texts.ToArray();
                }
                list.Add(entry);
            }
            report.Shaders = list.ToArray(); return all;
        }
        private static string ReadDone() { try { return File.Exists(DonePath) ? File.ReadAllText(DonePath) : null; } catch { return null; } }
        private static bool DoneOk(string text)
        {
            if (string.IsNullOrEmpty(text)) return false; var lines = text.Split(new[] {'\r', '\n'}, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < lines.Length; i++) if (string.Equals(lines[i].Trim(), "done=true", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        private static string KeyPath(string path) => path.Substring(0, path.Length - 4) + "_key.png";
        private static void WriteSheet(AbJsonReport report)
        {
            var sheet = new Color32[Twins.Length * Cell * SheetArms.Length * Cell];
            for (var row = 0; row < SheetArms.Length; row++) for (var t = 0; t < Twins.Length; t++)
                DownsampleTo(ReadShot(Path.Combine(AbFolder, Twins[t] + "_" + SheetArms[row] + "_close.png")), sheet, Twins.Length * Cell, t * Cell, row * Cell);
            var texture = new Texture2D(Twins.Length * Cell, SheetArms.Length * Cell, TextureFormat.RGBA32, false, false);
            try { texture.SetPixels32(sheet); texture.Apply(false, false); File.WriteAllBytes(report.SheetPath, texture.EncodeToPNG()); }
            finally { Object.DestroyImmediate(texture); }
        }
        private static Color32[] ReadShot(string path)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(path))) throw new InvalidOperationException("cannot read " + path);
                if (texture.width != Width || texture.height != Height) throw new InvalidOperationException("unexpected size " + path);
                return texture.GetPixels32();
            }
            finally { Object.DestroyImmediate(texture); }
        }
        private static void DownsampleTo(Color32[] source, Color32[] target, int targetWidth, int x0, int y0)
        {
            for (var y = 0; y < Cell; y++)
            { var sourceRow = y * 2 * Width; var targetRow = (y0 + y) * targetWidth + x0;
              for (var x = 0; x < Cell; x++) { var i = sourceRow + x * 2; target[targetRow + x] = Average(source[i], source[i + 1], source[i + Width], source[i + Width + 1]); } }
        }
        private static Color32 Average(Color32 a, Color32 b, Color32 c, Color32 d) => new Color32(
            (byte)((a.r + b.r + c.r + d.r) / 4), (byte)((a.g + b.g + c.g + d.g) / 4),
            (byte)((a.b + b.b + c.b + d.b) / 4), (byte)((a.a + b.a + c.a + d.a) / 4));
        private static Camera CreateRig(RenderTexture rt, out GameObject cameraRoot, out GameObject lightRoot)
        {
            cameraRoot = new GameObject(CameraRoot) {hideFlags = HideFlags.DontSave};
            var camera = cameraRoot.AddComponent<Camera>(); camera.fieldOfView = 30f; camera.nearClipPlane = 0.05f; camera.farClipPlane = 200f;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Grey(); camera.allowHDR = false; camera.allowMSAA = false;
            camera.enabled = false; camera.aspect = 1f; camera.targetTexture = rt;
            lightRoot = new GameObject(LightRoot) {hideFlags = HideFlags.DontSave}; lightRoot.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var light = lightRoot.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.1f; light.shadows = LightShadows.Soft;
            return camera;
        }
        private static Color32[] Capture(Camera camera, RenderTexture rt, Texture2D texture, Color background)
        { RenderTexture.active = rt; camera.backgroundColor = background; camera.Render(); texture.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0); texture.Apply(false, false); return texture.GetPixels32(); }
        private static int[] Pack(Color32[] pixels)
        { var result = new int[pixels.Length]; for (var i = 0; i < pixels.Length; i++) result[i] = AbStats.Pack(pixels[i].r, pixels[i].g, pixels[i].b); return result; }
        private static int Count(bool[] values) { var count = 0; for (var i = 0; i < values.Length; i++) if (values[i]) count++; return count; }
        private static string Refuse(GameObject root, GameObject twin)
        {
            if (root == null || twin == null) return "refusing A/B: missing preview object";
            if (!HasDontSave(root) || !HasDontSave(twin)) return "refusing A/B: preview object lacks HideFlags.DontSave";
            if (EditorUtility.IsPersistent(root) || EditorUtility.IsPersistent(twin)) return "refusing A/B: persistent preview object";
            if (!twin.transform.IsChildOf(root.transform)) return "refusing A/B: twin outside " + PreviewRoot;
            return null;
        }
        private static bool HasDontSave(GameObject target) => (target.hideFlags & HideFlags.DontSave) == HideFlags.DontSave;
        private static Vector3 FramePosition(string view, Vector3 anchor, Vector3 front, out Vector3 target)
        {
            var distance = string.Equals(view, "front", StringComparison.Ordinal) ? 4.5f : 1.6f;
            target = string.Equals(view, "close", StringComparison.Ordinal) ? anchor + Vector3.up * 0.25f : anchor; var radians = 5f * Mathf.Deg2Rad;
            return target + front * (Mathf.Cos(radians) * distance) + Vector3.up * (Mathf.Sin(radians) * distance);
        }
        private static Vector3 AnchorOf(GameObject target)
        {
            var animator = target.GetComponentInChildren<Animator>(true);
            if (animator != null && animator.isHuman)
            { try { var chest = animator.GetBoneTransform(HumanBodyBones.Chest); if (chest != null) return chest.position;
                    var hips = animator.GetBoneTransform(HumanBodyBones.Hips); if (hips != null) return hips.position; } catch { } }
            return target.transform.position + Vector3.up * 1.3f;
        }
        private static Vector3 FrontOf(GameObject target)
        { var forward = target.transform.forward; var flat = new Vector3(forward.x, 0f, forward.z); return flat.sqrMagnitude < 0.0001f ? Vector3.forward : flat.normalized; }
        private static void ForceLod0(GameObject target)
        { var groups = target.GetComponentsInChildren<LODGroup>(true); for (var i = 0; i < groups.Length; i++) groups[i].ForceLOD(0); }
        private static string Guard()
        {
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return "A/B probe requires edit mode (not playing)";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return "A/B probe requires a ready editor (not compiling)";
            return null;
        }
        private static string Fail(AbJsonReport report, string message)
        { report.Error = message; report.ScenesDirtyAfter = SceneDirty(); report.ScenesDirtyChanged = !string.Equals(report.ScenesDirtyBefore, report.ScenesDirtyAfter, StringComparison.Ordinal); return Complete(report); }
        private static string Complete(AbJsonReport report)
        { var json = AbJsonWriter.Build(report); Directory.CreateDirectory(AbFolder); File.WriteAllText(Path.Combine(AbFolder, "shader-ab.json"), json, Utf8); return json; }
        private static string SceneDirty()
        {
            var list = new List<string>();
            try { for (var s = 0; s < SceneManager.sceneCount; s++) { var scene = SceneManager.GetSceneAt(s); if (scene.isLoaded) list.Add(scene.path + "|" + (scene.isDirty ? "1" : "0")); } } catch { }
            return string.Join(";", list.ToArray());
        }
        private static GameObject Child(GameObject root, string name) { var child = root.transform.Find(name); return child == null ? null : child.gameObject; }
        private static GameObject FindRoot(string name)
        { var roots = RootObjects(); for (var i = 0; i < roots.Length; i++) if (string.Equals(roots[i].name, name, StringComparison.Ordinal)) return roots[i]; return null; }
        private static GameObject[] RootObjects()
        {
            var roots = new List<GameObject>(16);
            for (var s = 0; s < SceneManager.sceneCount; s++) { var scene = SceneManager.GetSceneAt(s); if (scene.isLoaded) roots.AddRange(scene.GetRootGameObjects()); }
            return roots.ToArray();
        }
        private static Color Grey() => new Color(0.42f, 0.44f, 0.46f, 1f);
        private static Color Magenta() => new Color(1f, 0f, 1f, 1f);
        private static void Destroy(Object target) { if (target != null) Object.DestroyImmediate(target); }
        private static string Describe(Exception exception)
        { if (exception is TargetInvocationException invocation && invocation.InnerException != null) exception = invocation.InnerException; return exception.GetType().Name + ": " + exception.Message; }
        private sealed class Isolation
        {
            private readonly Renderer[] _all; private readonly bool[] _enabled;
            public Isolation(GameObject root)
            { _all = root.GetComponentsInChildren<Renderer>(true); _enabled = new bool[_all.Length]; for (var i = 0; i < _all.Length; i++) _enabled[i] = _all[i].enabled; }
            public void Only(GameObject target)
            { for (var i = 0; i < _all.Length; i++) { var inside = _all[i].transform == target.transform || _all[i].transform.IsChildOf(target.transform); _all[i].enabled = inside && _enabled[i]; } }
            public void Restore() { for (var i = 0; i < _all.Length; i++) _all[i].enabled = _enabled[i]; }
        }
        private sealed class Session
        {
            public Camera Camera; public RenderTexture Rt; public Texture2D Shot; public Isolation Isolation; public AbJsonReport Report;
            public List<Material> Temps; public GameObject Root; public Shader Ours; public string DoneText; public bool[][] Selected;
        }
    }
}
#endif
