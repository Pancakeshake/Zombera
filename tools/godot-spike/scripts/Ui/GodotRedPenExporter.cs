// GodotRedPenExporter.cs — Pure-C# Red-Pen QA issue serializer & PNG bounding-box
// pixel burn-in renderer (raw.png + annotated.png + issue.json schema zombera-user-redpen-issue/1)
// with 3D world telemetry capture and deterministic headless self-test (zero leaks).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class RedPenAnnotation
    {
        public int Id { get; set; }
        public string Severity { get; set; } = "CRITICAL";
        public string Lane { get; set; } = "AUTO";
        public List<string> Tags { get; set; } = new();
        public string Note { get; set; } = "";
        public int[] Bbox { get; set; } = { 0, 0, 100, 100 };
    }

    public sealed class RedPenWorldContext
    {
        public float[] CameraPos { get; set; } = new float[3];
        public float CameraYawDeg { get; set; }
        public float CameraPitchDeg { get; set; }
        public float Fov { get; set; } = 60f;
        public float[] PlayerPos { get; set; } = new float[3];
        public int NearestBuildingIndex { get; set; } = -1;
        public string NearestBuildingUse { get; set; } = "";
        public float NearestBuildingDistM { get; set; } = -1f;
        public string Seed { get; set; } = "";
        public float SimHours { get; set; }
        public string Weather { get; set; } = "clear";
        public double Fps { get; set; }
        public int DrawCalls { get; set; }
        public string ActiveScenario { get; set; } = "";
        public string ActiveTown { get; set; } = "";
    }

    public sealed class RedPenIssueDocument
    {
        public string Schema { get; set; } = GodotRedPenExporter.SchemaVersion;
        public string Status { get; set; } = "new";
        public string IssueId { get; set; } = "";
        public string CreatedUtc { get; set; } = "";
        public string RawImage { get; set; } = "raw.png";
        public string AnnotatedImage { get; set; } = "annotated.png";
        public int ViewportWidth { get; set; }
        public int ViewportHeight { get; set; }
        public RedPenWorldContext WorldContext { get; set; } = new();
        public List<RedPenAnnotation> Annotations { get; set; } = new();
    }

    public sealed record RedPenSaveResult(
        bool Ok, string IssueId, string FolderPath, string RawPath, string AnnotatedPath, string JsonPath, int AnnotationCount, string Error = "");

    public sealed record RedPenSelfTestResult(bool Ok, long RawBytes, long AnnotatedBytes, int Annotations)
    {
        public string FormatSmokeLine() =>
            $"[RedPenInbox] SelfTest={(Ok ? "PASS" : "FAIL")} RawBytes={RawBytes} AnnotatedBytes={AnnotatedBytes} Annotations={Annotations}";
    }

    public static class GodotRedPenExporter
    {
        public const string SchemaVersion = "zombera-user-redpen-issue/1";
        public const string DefaultInboxDir = @"A:\Zombera\artifacts\godot-factory\user-redpen-inbox";
        private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true };
        private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };
        private static readonly ushort[] DigitGlyphs = { 0b111_101_101_101_111, 0b010_110_010_010_111, 0b111_001_111_100_111, 0b111_001_111_001_111, 0b101_101_111_001_001, 0b111_100_111_001_111, 0b111_100_111_101_111, 0b111_001_001_010_010, 0b111_101_111_101_111, 0b111_101_111_001_111 };

        public static RedPenWorldContext CaptureWorldContext(ZomberaMain host)
        {
            var ctx = new RedPenWorldContext();
            if (host == null) return ctx;
            var cam = host.CameraController?.Camera;
            if (cam != null && GodotObject.IsInstanceValid(cam))
            {
                var p = cam.GlobalPosition;
                ctx.CameraPos = new[] { R2(p.X), R2(p.Y), R2(p.Z) };
                ctx.CameraYawDeg = R2(Mathf.RadToDeg(host.CameraController.YawRad));
                ctx.CameraPitchDeg = R2(-cam.GlobalRotationDegrees.X);
                ctx.Fov = R2(cam.Fov);
            }
            var pr = host.Subsystems?.ActorSystem?.PlayerRoot;
            var px = pr != null ? pr.GlobalPosition.X : (host.CameraController?.TargetXZ.X ?? 0f);
            var py = pr != null ? pr.GlobalPosition.Y : 0f;
            var pz = pr != null ? pr.GlobalPosition.Z : (host.CameraController?.TargetXZ.Y ?? 0f);
            ctx.PlayerPos = new[] { R2(px), R2(py), R2(pz) };
            FindNearestBuilding(host.WorldScene?.Buildings, px, pz, ctx);

            var perf = host.GetPerfSnapshot();
            ctx.Seed = perf.SeedLabel ?? ""; ctx.SimHours = R2(perf.SimHours);
            ctx.Weather = perf.Weather.ToString().ToLowerInvariant();
            ctx.Fps = Math.Round(perf.SmoothedFps, 1); ctx.DrawCalls = perf.DrawCalls;
            var st = host.GameStartApplier?.ActiveGameStart;
            ctx.ActiveScenario = st?.ScenarioTitle ?? ((host.Subsystems?.GameplaySystem as GodotPlaytestController)?.WorldConfig?.ScenarioTitle ?? "Lone Survivor");
            ctx.ActiveTown = st?.TownName ?? "";
            return ctx;
        }

        public static RedPenSaveResult SaveIssue(Image rawFrame, List<RedPenAnnotation> annotations, RedPenWorldContext ctx, string inboxRoot = null)
        {
            if (rawFrame == null || annotations == null || annotations.Count == 0)
                return new RedPenSaveResult(false, "", "", "", "", "", 0, "Missing frame or annotations");
            try
            {
                var root = string.IsNullOrWhiteSpace(inboxRoot) ? DefaultInboxDir : inboxRoot;
                var issueId = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{BuildSlug(annotations[0])}";
                var folder = Path.Combine(root, issueId);
                Directory.CreateDirectory(folder);
                string rawPath = Path.Combine(folder, "raw.png"), annPath = Path.Combine(folder, "annotated.png"), jsonPath = Path.Combine(folder, "issue.json");

                rawFrame.SavePng(rawPath);
                using var annotated = RenderAnnotatedImage(rawFrame, annotations);
                annotated.SavePng(annPath);

                var doc = new RedPenIssueDocument
                {
                    Schema = SchemaVersion, Status = "new", IssueId = issueId,
                    CreatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    ViewportWidth = rawFrame.GetWidth(), ViewportHeight = rawFrame.GetHeight(),
                    WorldContext = ctx ?? new RedPenWorldContext(), Annotations = annotations
                };
                File.WriteAllText(jsonPath, JsonSerializer.Serialize(doc, WriteOpts), Encoding.UTF8);
                return new RedPenSaveResult(true, issueId, folder, rawPath, annPath, jsonPath, annotations.Count);
            }
            catch (Exception ex) { return new RedPenSaveResult(false, "", "", "", "", "", 0, ex.Message); }
        }

        public static Image RenderAnnotatedImage(Image source, List<RedPenAnnotation> annotations)
        {
            var img = (Image)source.Duplicate();
            if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
            int w = img.GetWidth(), h = img.GetHeight();
            for (var i = 0; i < annotations.Count; i++)
            {
                var a = annotations[i];
                var b = a.Bbox ?? new[] { 100, 100, 200, 200 };
                int x1 = Math.Clamp(b[0] * w / 1000, 0, Math.Max(0, w - 2)), y1 = Math.Clamp(b[1] * h / 1000, 0, Math.Max(0, h - 2));
                int x2 = Math.Clamp(b[2] * w / 1000, x1 + 2, w - 1), y2 = Math.Clamp(b[3] * h / 1000, y1 + 2, h - 1);
                var col = ResolveSeverityColor(a.Severity);
                DrawRectOutline(img, x1 - 1, y1 - 1, x2 + 1, y2 + 1, 1, new Color(0.05f, 0.05f, 0.08f, 1f));
                DrawRectOutline(img, x1, y1, x2, y2, Math.Max(3, w / 420), col);
                DrawBadge(img, x1, Math.Max(0, y1 - 24), a.Id, col);
            }
            return img;
        }

        public static Color ResolveSeverityColor(string severity) => (severity ?? "").ToUpperInvariant() switch
        {
            "MINOR" => new Color(0.18f, 0.84f, 0.96f, 1f),
            "MAJOR" => new Color(0.96f, 0.66f, 0.14f, 1f),
            _ => new Color(0.96f, 0.18f, 0.24f, 1f)
        };

        public static RedPenSelfTestResult RunHeadlessSelfTest()
        {
            var tmp = Path.Combine(Path.GetTempPath(), "zombera-redpen-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                using var raw = Image.CreateEmpty(160, 90, false, Image.Format.Rgba8);
                raw.Fill(new Color(0.18f, 0.22f, 0.26f, 1f));
                var anns = new List<RedPenAnnotation>
                {
                    new() { Id = 1, Severity = "CRITICAL", Lane = "lane-a-world-gfx", Tags = new() { "Floating", "Road" }, Note = "Curb gap", Bbox = new[] { 120, 200, 420, 560 } },
                    new() { Id = 2, Severity = "MAJOR", Lane = "AUTO", Tags = new() { "Zombie" }, Note = "Mesh clip", Bbox = new[] { 560, 300, 820, 740 } }
                };
                var res = SaveIssue(raw, anns, new RedPenWorldContext { Seed = "selftest", Weather = "clear", ActiveTown = "Westbridge" }, tmp);
                if (!res.Ok) return new RedPenSelfTestResult(false, 0, 0, 0);

                long rawLen = new FileInfo(res.RawPath).Length, annLen = new FileInfo(res.AnnotatedPath).Length;
                var loaded = JsonSerializer.Deserialize<RedPenIssueDocument>(File.ReadAllText(res.JsonPath), ReadOpts);
                using var loadedAnn = Image.LoadFromFile(res.AnnotatedPath);
                var px = loadedAnn.GetPixel(120 * 160 / 1000, 200 * 90 / 1000);
                var ok = rawLen > 100 && annLen > 100 && px.R > 0.70f && px.G < 0.35f && loaded?.Schema == SchemaVersion && loaded.Status == "new" && loaded.Annotations?.Count == 2;
                return new RedPenSelfTestResult(ok, rawLen, annLen, loaded?.Annotations?.Count ?? 0);
            }
            finally { if (Directory.Exists(tmp)) try { Directory.Delete(tmp, true); } catch { } }
        }

        private static void DrawRectOutline(Image img, int x1, int y1, int x2, int y2, int thick, Color col)
        {
            int w = img.GetWidth(), h = img.GetHeight();
            for (var t = 0; t < thick; t++)
            {
                int lx = x1 + t, rx = x2 - t, ty = y1 + t, by = y2 - t;
                for (var x = Math.Max(0, lx); x <= Math.Min(w - 1, rx); x++)
                {
                    if (ty >= 0 && ty < h) img.SetPixel(x, ty, col);
                    if (by >= 0 && by < h) img.SetPixel(x, by, col);
                }
                for (var y = Math.Max(0, ty); y <= Math.Min(h - 1, by); y++)
                {
                    if (lx >= 0 && lx < w) img.SetPixel(lx, y, col);
                    if (rx >= 0 && rx < w) img.SetPixel(rx, y, col);
                }
            }
        }

        private static void DrawBadge(Image img, int bx, int by, int id, Color bg)
        {
            var num = Math.Clamp(id, 1, 99).ToString(CultureInfo.InvariantCulture);
            int bw = 10 + num.Length * 9, bh = 22, w = img.GetWidth(), h = img.GetHeight();
            for (var y = Math.Max(0, by); y < Math.Min(h, by + bh); y++)
                for (var x = Math.Max(0, bx); x < Math.Min(w, bx + bw); x++) img.SetPixel(x, y, bg);
            for (var i = 0; i < num.Length; i++) DrawDigit(img, bx + 5 + i * 9, by + 6, num[i] - '0', Colors.White);
        }

        private static void DrawDigit(Image img, int ox, int oy, int d, Color col)
        {
            if (d < 0 || d > 9) return;
            var bits = DigitGlyphs[d]; int w = img.GetWidth(), h = img.GetHeight();
            for (var r = 0; r < 5; r++)
                for (var c = 0; c < 3; c++)
                    if (((bits >> (14 - (r * 3 + c))) & 1) != 0)
                        for (var sy = 0; sy < 2; sy++)
                            for (var sx = 0; sx < 2; sx++)
                            {
                                int px = ox + c * 2 + sx, py = oy + r * 2 + sy;
                                if (px >= 0 && px < w && py >= 0 && py < h) img.SetPixel(px, py, col);
                            }
        }

        private static void FindNearestBuilding(List<ZomberaOrchHub.WorldSim.WorldSimBuildingMeta> bldgs, float px, float pz, RedPenWorldContext ctx)
        {
            if (bldgs == null || bldgs.Count == 0) return;
            var bestSq = float.MaxValue; var bestIdx = -1;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var dSq = (bldgs[i].X - px) * (bldgs[i].X - px) + (bldgs[i].Z - pz) * (bldgs[i].Z - pz);
                if (dSq < bestSq) { bestSq = dSq; bestIdx = i; }
            }
            if (bestIdx < 0) return;
            ctx.NearestBuildingIndex = bldgs[bestIdx].BuildingIdx;
            ctx.NearestBuildingUse = bldgs[bestIdx].Use ?? "house";
            ctx.NearestBuildingDistM = R2(MathF.Sqrt(bestSq));
        }

        private static string BuildSlug(RedPenAnnotation first)
        {
            var raw = first.Tags?.Count > 0 ? first.Tags[0] : (string.IsNullOrWhiteSpace(first.Note) ? "mark" : first.Note);
            var sb = new StringBuilder(20);
            for (var i = 0; i < raw.Length && sb.Length < 18; i++)
            {
                var ch = char.ToLowerInvariant(raw[i]);
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            var s = sb.ToString().Trim('-');
            return string.IsNullOrEmpty(s) ? "qa-mark" : s;
        }

        private static float R2(float v) => MathF.Round(v, 2);
    }
}
