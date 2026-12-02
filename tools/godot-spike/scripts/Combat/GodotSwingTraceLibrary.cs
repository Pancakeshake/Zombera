// GodotSwingTraceLibrary.cs — Lazy, zero-boot-cost Orch swing-traces.json loader & blade-arc sampler.
// Parses 92 motion-captured weapon trace clips on demand via streaming Utf8JsonReader (zero DOM tree),
// caches compact SwingTraceSample arrays, and provides zero-allocation blade-segment sampling,
// release-window queries, clip/weaponKind fallback resolution, and swept blade-tip hit evaluation.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct SwingTraceSample
    {
        public readonly float T, RootX, RootZ;
        public readonly Vector3 BaseLocal, TipLocal;

        public SwingTraceSample(float t, Vector3 baseLocal, Vector3 tipLocal, float rootX, float rootZ)
        {
            T = t; BaseLocal = baseLocal; TipLocal = tipLocal; RootX = rootX; RootZ = rootZ;
        }
    }

    public readonly struct SweptHitResult
    {
        public readonly bool Hit, InReleaseWindow;
        public readonly Vector3 ImpactWorldPos, SlashDirWorld;
        public readonly float ReachM, DistanceM;

        public SweptHitResult(bool hit, bool inRelease, Vector3 impactWorldPos, Vector3 slashDirWorld, float reachM, float distanceM)
        {
            Hit = hit; InReleaseWindow = inRelease; ImpactWorldPos = impactWorldPos;
            SlashDirWorld = slashDirWorld; ReachM = reachM; DistanceM = distanceM;
        }
    }

    public readonly struct SwingTraceSelfTestReport
    {
        public readonly bool Ok, ReleaseWindowOk, RibbonAllocFree;
        public readonly int Clips;
        public readonly double ParseMs;

        public SwingTraceSelfTestReport(bool ok, int clips, bool releaseWindowOk, bool ribbonAllocFree, double parseMs)
        {
            Ok = ok; Clips = clips; ReleaseWindowOk = releaseWindowOk; RibbonAllocFree = ribbonAllocFree; ParseMs = parseMs;
        }

        public string FormatSmokeLine()
        {
            var ms = ParseMs.ToString("F1", CultureInfo.InvariantCulture);
            return $"[SwingTraces] SelfTest={(Ok ? "PASS" : "FAIL")} Clips={Clips} " +
                   $"ReleaseWindowOk={ReleaseWindowOk} RibbonAllocFree={RibbonAllocFree} ParseMs={ms}";
        }
    }

    public sealed class SwingTraceClip
    {
        public string Id { get; init; } = "";
        public string Pack { get; init; } = "";
        public string Category { get; init; } = "";
        public string WeaponKind { get; init; } = "";
        public string Direction { get; init; } = "";
        public bool Loop { get; init; }
        public float Duration { get; init; }
        public float ReleaseStart { get; init; }
        public float ReleaseEnd { get; init; }
        public float PeakHandSpeed { get; init; }
        public float ReachM { get; init; }
        public float RootLungeZ { get; init; }
        public SwingTraceSample[] Samples { get; init; } = Array.Empty<SwingTraceSample>();

        public bool IsInReleaseWindow(float normalizedT) =>
            ReleaseEnd > ReleaseStart && normalizedT >= ReleaseStart && normalizedT <= ReleaseEnd;

        public void SampleAt(float normalizedT, out Vector3 baseLocal, out Vector3 tipLocal)
        {
            var arr = Samples;
            if (arr == null || arr.Length == 0)
            {
                baseLocal = new Vector3(0f, 1.12f, 0.25f);
                tipLocal = new Vector3(0f, 1.12f, 1.15f);
                return;
            }
            var last = arr.Length - 1;
            if (last == 0 || normalizedT <= arr[0].T) { baseLocal = arr[0].BaseLocal; tipLocal = arr[0].TipLocal; return; }
            if (normalizedT >= arr[last].T) { baseLocal = arr[last].BaseLocal; tipLocal = arr[last].TipLocal; return; }

            var lo = 0;
            var hi = last;
            while (lo + 1 < hi)
            {
                var mid = (lo + hi) >> 1;
                if (arr[mid].T <= normalizedT) lo = mid;
                else hi = mid;
            }
            var a = arr[lo];
            var b = arr[hi];
            var span = b.T - a.T;
            var alpha = span > 1e-5f ? Math.Clamp((normalizedT - a.T) / span, 0f, 1f) : 0f;
            baseLocal = a.BaseLocal.Lerp(b.BaseLocal, alpha);
            tipLocal = a.TipLocal.Lerp(b.TipLocal, alpha);
        }
    }

    public sealed class GodotSwingTraceLibrary
    {
        private const string FallbackTracesPath = @"A:\Zombera\artifacts\orch\gamesim-assets\combat\swing-traces.json";

        private readonly Dictionary<string, SwingTraceClip> _clips = new(128, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SwingTraceClip> _bySuffix = new(128, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SwingTraceClip> _attackByWeaponKind = new(24, StringComparer.OrdinalIgnoreCase);
        private readonly List<SwingTraceSample> _parseScratch = new(320);

        private string _combatAssetsDir;
        private bool _loadAttempted;
        private double _lastParseMs;
        private SwingTraceClip _defaultMeleeClip;

        public bool IsLoaded => _loadAttempted && _clips.Count > 0;
        public double LastParseMs => _lastParseMs;
        public int ClipCount { get { EnsureLoaded(); return _clips.Count; } }

        public void Configure(string combatAssetsDir) => _combatAssetsDir = combatAssetsDir;

        public void EnsureLoaded()
        {
            if (_loadAttempted) return;
            _loadAttempted = true;
            var path = ResolveTracesPath();
            if (string.IsNullOrEmpty(path)) return;

            var sw = Stopwatch.StartNew();
            try { ParseTracesUtf8(File.ReadAllBytes(path)); }
            catch (Exception ex) { GD.PushWarning($"[SwingTraces] Failed to parse '{path}': {ex.Message}"); }
            finally { _parseScratch.Clear(); sw.Stop(); _lastParseMs = sw.Elapsed.TotalMilliseconds; }
        }

        public bool TryGetClip(string clipId, out SwingTraceClip clip)
        {
            EnsureLoaded();
            if (!string.IsNullOrEmpty(clipId) && _clips.TryGetValue(clipId, out clip)) return true;
            if (!string.IsNullOrEmpty(clipId) && TryResolveFallbackClip(clipId, out clip)) return true;
            clip = _defaultMeleeClip;
            return clip != null;
        }

        public bool TryGetClipByWeaponKind(string weaponKind, out SwingTraceClip clip)
        {
            EnsureLoaded();
            if (!string.IsNullOrEmpty(weaponKind) && _attackByWeaponKind.TryGetValue(weaponKind, out clip)) return true;
            clip = _defaultMeleeClip;
            return clip != null;
        }

        public bool SampleBladeSegment(string clipId, float normalizedT, out Vector3 baseLocal, out Vector3 tipLocal)
        {
            if (!TryGetClip(clipId, out var clip)) { baseLocal = Vector3.Zero; tipLocal = Vector3.Forward; return false; }
            clip.SampleAt(normalizedT, out baseLocal, out tipLocal);
            return true;
        }

        public bool IsInReleaseWindow(string clipId, float normalizedT) =>
            TryGetClip(clipId, out var clip) && clip.IsInReleaseWindow(normalizedT);

        public static Vector3 LocalToWorld(Vector3 local, Vector3 actorWorldPos, float sinYaw, float cosYaw) =>
            new(actorWorldPos.X + local.X * cosYaw + local.Z * sinYaw,
                actorWorldPos.Y + local.Y,
                actorWorldPos.Z - local.X * sinYaw + local.Z * cosYaw);

        public SweptHitResult EvaluateSweptHit(
            string clipId, float prevT, float curT, Vector3 attackerWorldPos, float attackerYawRad,
            Vector3 defenderWorldPos, float defenderRadiusM = 0.45f)
        {
            if (!TryGetClip(clipId, out var clip)) return default;

            var inRelease = clip.IsInReleaseWindow(curT) || clip.IsInReleaseWindow(prevT);
            var sinY = MathF.Sin(attackerYawRad);
            var cosY = MathF.Cos(attackerYawRad);
            clip.SampleAt(prevT, out _, out var prevTipL);
            clip.SampleAt(curT, out var curBaseL, out var curTipL);

            var prevTipW = LocalToWorld(prevTipL, attackerWorldPos, sinY, cosY);
            var curBaseW = LocalToWorld(curBaseL, attackerWorldPos, sinY, cosY);
            var curTipW = LocalToWorld(curTipL, attackerWorldPos, sinY, cosY);
            var slashDir = ResolveSlashDirection(prevTipW, curBaseW, curTipW, sinY, cosY);

            var reachM = clip.ReachM > 0.1f ? clip.ReachM : 1.25f;
            var dx = defenderWorldPos.X - attackerWorldPos.X;
            var dz = defenderWorldPos.Z - attackerWorldPos.Z;
            var horizDist = MathF.Sqrt(dx * dx + dz * dz);
            if (!inRelease || horizDist > reachM + defenderRadiusM + 0.15f)
                return new SweptHitResult(false, inRelease, curTipW, slashDir, reachM, horizDist);

            var targetY = Math.Clamp(curTipW.Y, defenderWorldPos.Y + 0.45f, defenderWorldPos.Y + 1.65f);
            var targetCenter = new Vector3(defenderWorldPos.X, targetY, defenderWorldPos.Z);
            var onBlade = ClosestPointOnSegment(curBaseW, curTipW, targetCenter);
            var onSweep = ClosestPointOnSegment(prevTipW, curTipW, targetCenter);
            var bladeDistSq = onBlade.DistanceSquaredTo(targetCenter);
            var sweepDistSq = onSweep.DistanceSquaredTo(targetCenter);
            var impactPt = sweepDistSq < bladeDistSq ? onSweep : onBlade;
            var minDist = MathF.Sqrt(MathF.Min(bladeDistSq, sweepDistSq));
            return new SweptHitResult(minDist <= defenderRadiusM + 0.18f, inRelease, impactPt, slashDir, reachM, minDist);
        }

        private static Vector3 ResolveSlashDirection(Vector3 prevTipW, Vector3 curBaseW, Vector3 curTipW, float sinY, float cosY)
        {
            var deltaTip = curTipW - prevTipW;
            if (deltaTip.LengthSquared() > 1e-5f) return deltaTip.Normalized();
            var bladeAxis = curTipW - curBaseW;
            return bladeAxis.LengthSquared() > 1e-5f ? bladeAxis.Normalized() : new Vector3(sinY, 0f, cosY);
        }

        private bool TryResolveFallbackClip(string clipId, out SwingTraceClip clip)
        {
            var slashIdx = clipId.LastIndexOf('/');
            if (slashIdx >= 0 && slashIdx + 1 < clipId.Length)
            {
                var tail = clipId.Substring(slashIdx + 1);
                if (_clips.TryGetValue(tail, out clip) || _bySuffix.TryGetValue(tail, out clip)) return true;
            }
            if (_bySuffix.TryGetValue(clipId, out clip)) return true;
            var kind = InferWeaponKind(clipId);
            if (kind != null && _attackByWeaponKind.TryGetValue(kind, out clip)) return true;
            clip = null;
            return false;
        }

        private static string InferWeaponKind(string clipId)
        {
            if (Has(clipId, "katana") || Has(clipId, "ual_sword")) return "Katana";
            if (Has(clipId, "axe") || Has(clipId, "2h")) return "FireAxe2H";
            if (Has(clipId, "pole") || Has(clipId, "spear")) return "Polearm";
            if (Has(clipId, "sledge") || Has(clipId, "hammer")) return "Sledgehammer2H";
            if (Has(clipId, "shield")) return "SwordAndShield";
            if (Has(clipId, "sword") || Has(clipId, "slash") || Has(clipId, "1h")) return "Sword1H";
            if (Has(clipId, "zombie") || Has(clipId, "zf_")) return "ZombieClaw";
            if (Has(clipId, "punch") || Has(clipId, "kick") || Has(clipId, "unarmed")) return "Unarmed";
            return null;
        }

        private static bool Has(string s, string token) => s.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

        private string ResolveTracesPath()
        {
            if (!string.IsNullOrEmpty(_combatAssetsDir))
            {
                var direct = Path.Combine(_combatAssetsDir, "swing-traces.json");
                if (File.Exists(direct)) return direct;
            }
            return File.Exists(FallbackTracesPath) ? FallbackTracesPath : null;
        }

        private void ParseTracesUtf8(ReadOnlySpan<byte> utf8)
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("clips"u8)) continue;
                if (reader.Read() && reader.TokenType == JsonTokenType.StartObject) ReadClipsObject(ref reader);
                return;
            }
        }

        private void ReadClipsObject(ref Utf8JsonReader reader)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                var key = reader.GetString() ?? "";
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                var clip = ReadSingleClip(ref reader, key);
                if (clip != null) RegisterClip(clip);
            }
        }

        private SwingTraceClip ReadSingleClip(ref Utf8JsonReader reader, string key)
        {
            var b = new ClipDraft(key);
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("samples"u8)) { b.Samples = ReadSamplesArray(ref reader); continue; }
                var prop = reader.ValueSpan;
                if (!reader.Read()) break;
                ApplyClipField(prop, ref reader, ref b);
            }
            return b.Build();
        }

        private static void ApplyClipField(ReadOnlySpan<byte> prop, ref Utf8JsonReader reader, ref ClipDraft b)
        {
            if (prop.SequenceEqual("id"u8)) { b.Id = reader.GetString() ?? b.Id; return; }
            if (prop.SequenceEqual("pack"u8)) { b.Pack = reader.GetString() ?? ""; return; }
            if (prop.SequenceEqual("category"u8)) { b.Category = reader.GetString() ?? ""; return; }
            if (prop.SequenceEqual("weaponKind"u8)) { b.WeaponKind = reader.GetString() ?? ""; return; }
            if (prop.SequenceEqual("direction"u8)) { b.Direction = reader.GetString() ?? ""; return; }
            if (prop.SequenceEqual("loop"u8)) { b.Loop = reader.TokenType == JsonTokenType.True; return; }
            if (prop.SequenceEqual("duration"u8)) { b.Duration = reader.GetSingle(); return; }
            if (prop.SequenceEqual("releaseStart"u8)) { b.RelStart = reader.GetSingle(); return; }
            if (prop.SequenceEqual("releaseEnd"u8)) { b.RelEnd = reader.GetSingle(); return; }
            if (prop.SequenceEqual("peakHandSpeed"u8)) { b.PeakSpeed = reader.GetSingle(); return; }
            if (prop.SequenceEqual("reachM"u8)) { b.ReachM = reader.GetSingle(); return; }
            if (prop.SequenceEqual("rootLungeZ"u8)) { b.LungeZ = reader.GetSingle(); return; }
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip();
        }

        private SwingTraceSample[] ReadSamplesArray(ref Utf8JsonReader reader)
        {
            _parseScratch.Clear();
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) return Array.Empty<SwingTraceSample>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                if (reader.TokenType == JsonTokenType.StartObject) _parseScratch.Add(ReadSingleSample(ref reader));
            return _parseScratch.Count > 0 ? _parseScratch.ToArray() : Array.Empty<SwingTraceSample>();
        }

        private static SwingTraceSample ReadSingleSample(ref Utf8JsonReader reader)
        {
            float t = 0f, bx = 0f, by = 0f, bz = 0f, tx = 0f, ty = 0f, tz = 0f, rx = 0f, rz = 0f;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                var prop = reader.ValueSpan;
                if (!reader.Read()) break;
                var v = reader.TokenType == JsonTokenType.Number ? reader.GetSingle() : 0f;
                if (prop.Length == 1 && prop[0] == (byte)'t') { t = v; continue; }
                if (prop.Length != 2) continue;
                AssignSampleCoord(prop[0], prop[1], v, ref bx, ref by, ref bz, ref tx, ref ty, ref tz, ref rx, ref rz);
            }
            return new SwingTraceSample(t, new Vector3(bx, by, bz), new Vector3(tx, ty, tz), rx, rz);
        }

        private static void AssignSampleCoord(
            byte group, byte axis, float v,
            ref float bx, ref float by, ref float bz,
            ref float tx, ref float ty, ref float tz,
            ref float rx, ref float rz)
        {
            if (group == (byte)'b')
            {
                if (axis == (byte)'x') bx = v; else if (axis == (byte)'y') by = v; else if (axis == (byte)'z') bz = v;
            }
            else if (group == (byte)'t')
            {
                if (axis == (byte)'x') tx = v; else if (axis == (byte)'y') ty = v; else if (axis == (byte)'z') tz = v;
            }
            else if (group == (byte)'r')
            {
                if (axis == (byte)'x') rx = v; else if (axis == (byte)'z') rz = v;
            }
        }

        private void RegisterClip(SwingTraceClip clip)
        {
            _clips[clip.Id] = clip;
            var underIdx = clip.Id.IndexOf('_');
            if (underIdx > 0 && underIdx + 1 < clip.Id.Length) _bySuffix.TryAdd(clip.Id.Substring(underIdx + 1), clip);
            var isAttack = string.Equals(clip.Category, "attack", StringComparison.OrdinalIgnoreCase);
            if (isAttack && !string.IsNullOrEmpty(clip.WeaponKind)
                && (!_attackByWeaponKind.TryGetValue(clip.WeaponKind, out var cur) || clip.PeakHandSpeed > cur.PeakHandSpeed))
            {
                _attackByWeaponKind[clip.WeaponKind] = clip;
            }
            if (string.Equals(clip.Id, "UAL_Sword_Light_A", StringComparison.OrdinalIgnoreCase) || (_defaultMeleeClip == null && isAttack))
                _defaultMeleeClip = clip;
        }

        private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 p)
        {
            var ab = b - a;
            var lenSq = ab.LengthSquared();
            if (lenSq <= 1e-6f) return a;
            return a + ab * Math.Clamp((p - a).Dot(ab) / lenSq, 0f, 1f);
        }

        private struct ClipDraft
        {
            public string Id, Pack, Category, WeaponKind, Direction;
            public bool Loop;
            public float Duration, RelStart, RelEnd, PeakSpeed, ReachM, LungeZ;
            public SwingTraceSample[] Samples;

            public ClipDraft(string key)
            {
                Id = key; Pack = ""; Category = ""; WeaponKind = ""; Direction = "";
                Loop = false; Duration = 0.6f; RelStart = 0.25f; RelEnd = 0.60f; PeakSpeed = 0f; ReachM = 1.0f; LungeZ = 0f;
                Samples = Array.Empty<SwingTraceSample>();
            }

            public SwingTraceClip Build() => new()
            {
                Id = Id, Pack = Pack, Category = Category, WeaponKind = WeaponKind, Direction = Direction,
                Loop = Loop, Duration = Duration, ReleaseStart = RelStart, ReleaseEnd = RelEnd,
                PeakHandSpeed = PeakSpeed, ReachM = ReachM, RootLungeZ = LungeZ, Samples = Samples
            };
        }
    }
}
