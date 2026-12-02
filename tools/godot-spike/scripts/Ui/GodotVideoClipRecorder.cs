// GodotVideoClipRecorder.cs — V1 One-Hotkey [F8] 8-Second Real-Footage Video Clip + 3x3 Keyframe
// Filmstrip + Telemetry Recorder for Red-Pen QA. Zero per-frame allocs when idle; async background
// PNG queue + headless ffmpeg encode (clip.mp4 + contact_sheet.png + telemetry.json + issue.json).

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed class ClipTelemetrySample
    {
        public float TSec { get; set; } public double Fps { get; set; } public float FrameMs { get; set; } public bool IsHitch { get; set; }
        public float[] PlayerPos { get; set; } = new float[3]; public float[] CamPos { get; set; } = new float[3];
        public int NearestBuildingIdx { get; set; } = -1; public string NearestBuildingUse { get; set; } = "";
        public float SimHours { get; set; } public int DrawCalls { get; set; }
    }

    public sealed class ClipTelemetryDocument
    {
        public string ClipId { get; set; } = ""; public float DurationSec { get; set; } public int FrameCount { get; set; } public int TargetFps { get; set; } = 10;
        public double AvgFps { get; set; } public double MinFps { get; set; } public float MaxFrameMs { get; set; }
        public float HitchThresholdMs { get; set; } = 35f; public int HitchCount { get; set; } public float PlayerMoveDeltaM { get; set; }
        public List<ClipTelemetrySample> Hitches { get; set; } = new(); public List<ClipTelemetrySample> Samples { get; set; } = new();
    }

    public sealed class ClipIssueDocument
    {
        public string Schema { get; set; } = GodotVideoClipRecorder.ClipSchemaVersion; public string Status { get; set; } = "new";
        public string ClipId { get; set; } = ""; public string CreatedUtc { get; set; } = "";
        public string VideoFile { get; set; } = "clip.mp4"; public string ContactSheet { get; set; } = "contact_sheet.png";
        public string TelemetryFile { get; set; } = "telemetry.json"; public float DurationSec { get; set; } public int FrameCount { get; set; }
        public string Note { get; set; } = ""; public List<string> FallbackKeyframes { get; set; } = new();
    }

    public sealed class GodotVideoClipRecorder
    {
        public const string ClipSchemaVersion = "zombera-user-redpen-clip/1";
        public const string TempFramesRoot = @"A:\ZomberaTemp\redpen-rec-tmp";
        public const float DefaultDurationSec = 8.0f;
        public const float CaptureIntervalSec = 0.10f;
        public const float HitchThresholdMs = 35.0f;
        private const int MaxQueuedFrames = 16;

        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
        private readonly record struct QueuedFrame(int Width, int Height, Image.Format Format, byte[] Data);

        private readonly List<ClipTelemetrySample> _samples = new(96);
        private readonly List<ClipTelemetrySample> _hitches = new(16);

        private ZomberaMain _host;
        private GodotAudioBridge _audio;
        private Action<string> _toastCallback;
        private Func<string> _inboxRootResolver;
        private CanvasLayer _pillLayer; private ColorRect _recDot; private Label _recLabel;
        private ConcurrentQueue<QueuedFrame> _frameQueue; private SemaphoreSlim _queueSignal; private Task _writerTask;
        private volatile bool _acceptingFrames, _isEncoding, _done;
        private string _pendingToast, _clipId = "", _tempClipDir = "", _customOutDir = "", _lastSavedClipDir = "";
        private string _lastClipPath = "", _lastContactSheetPath = "", _lastTelemetryPath = "", _lastError = "";
        private bool _isRecording, _silentQaMode;
        private float _targetDurationSec = DefaultDurationSec, _elapsedSec, _sampleAccum, _maxFrameMs;
        private int _framesCaptured, _maxFrames = 80, _queuedCount, _fpsCount;
        private double _minFps = double.MaxValue, _fpsSum;

        public bool IsRecording => _isRecording;
        public bool IsEncoding => _isEncoding;
        public bool IsDone => _done && !_isRecording && !_isEncoding;
        public string LastSavedClipDir => _lastSavedClipDir;
        public string LastClipPath => _lastClipPath;
        public string LastContactSheetPath => _lastContactSheetPath;
        public string LastTelemetryPath => _lastTelemetryPath;
        public string LastError => _lastError;

        public void Initialize(Node3D parent, ZomberaMain host, GodotAudioBridge audio, Action<string> toastCallback, Func<string> inboxRootResolver = null)
        {
            if (parent == null || _pillLayer != null) return;
            _host = host; _audio = audio; _toastCallback = toastCallback;
            _inboxRootResolver = inboxRootResolver ?? (() => GodotRedPenExporter.DefaultInboxDir);
            BuildRecordingPill(parent);
        }

        public bool ToggleRecording(float durationSec = DefaultDurationSec) =>
            _isRecording ? StopAndReturnTrue() : StartRecording(durationSec);

        private bool StopAndReturnTrue() { StopAndFinalizeEarly(); return true; }

        public bool StartRecording(
            float durationSec = DefaultDurationSec, string customOutDir = null,
            string customClipId = null, bool silentQaMode = false)
        {
            if (_isRecording || _isEncoding) return false;
            _targetDurationSec = Math.Clamp(durationSec, 0.5f, 30.0f);
            _maxFrames = Math.Max(1, (int)MathF.Ceiling(_targetDurationSec / CaptureIntervalSec));
            _silentQaMode = silentQaMode;
            _customOutDir = string.IsNullOrWhiteSpace(customOutDir) ? "" : customOutDir.Trim();
            _clipId = !string.IsNullOrWhiteSpace(customClipId) ? SanitizeClipId(customClipId) : $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-clip";
            _tempClipDir = Path.Combine(TempFramesRoot, _clipId + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(_tempClipDir);

            _samples.Clear(); _hitches.Clear();
            _elapsedSec = 0f; _sampleAccum = CaptureIntervalSec;
            _framesCaptured = 0; _queuedCount = 0; _maxFrameMs = 0f;
            _minFps = double.MaxValue; _fpsSum = 0; _fpsCount = 0;
            _done = false; _lastError = ""; _lastClipPath = ""; _lastContactSheetPath = ""; _lastTelemetryPath = "";

            _frameQueue = new ConcurrentQueue<QueuedFrame>();
            _queueSignal = new SemaphoreSlim(0);
            _acceptingFrames = true; _isRecording = true;

            var dirCopy = _tempClipDir;
            _writerTask = Task.Run(() => RunFrameWriterLoop(dirCopy));
            if (!_silentQaMode)
            {
                UpdatePillVisual(0f, _targetDurationSec, saving: false);
                if (_pillLayer != null && GodotObject.IsInstanceValid(_pillLayer)) _pillLayer.Visible = true;
                _audio?.PlayCue("ui_click");
            }
            else if (_pillLayer != null && GodotObject.IsInstanceValid(_pillLayer))
            {
                _pillLayer.Visible = false;
            }
            return true;
        }

        public void StopAndFinalizeEarly() { if (_isRecording) FinalizeActiveRecording(); }

        public void Tick(float dt)
        {
            if (_pendingToast != null)
            {
                var msg = Interlocked.Exchange(ref _pendingToast, null);
                if (!string.IsNullOrEmpty(msg)) _toastCallback?.Invoke(msg);
                if (!_isRecording && !_isEncoding && _pillLayer != null && GodotObject.IsInstanceValid(_pillLayer))
                    _pillLayer.Visible = false;
            }
            if (!_isRecording) return;

            var clampedDt = Math.Clamp(dt, 0.0001f, 0.5f);
            var frameMs = clampedDt * 1000f;
            if (frameMs > _maxFrameMs) _maxFrameMs = frameMs;
            _elapsedSec += clampedDt;
            _sampleAccum += clampedDt;

            if (frameMs > HitchThresholdMs && _hitches.Count < 64)
                _hitches.Add(CaptureTelemetrySample(_elapsedSec, frameMs, isHitch: true));

            if (_sampleAccum >= CaptureIntervalSec)
            {
                _sampleAccum -= CaptureIntervalSec;
                CaptureFrameAndSample(frameMs);
                if (!_silentQaMode) UpdatePillVisual(_elapsedSec, _targetDurationSec, saving: false);
            }
            if (_elapsedSec >= _targetDurationSec || _framesCaptured >= _maxFrames) FinalizeActiveRecording();
        }

        public void Shutdown()
        {
            _isRecording = false; _acceptingFrames = false;
            try { _queueSignal?.Release(); } catch { }
            if (_pillLayer != null && GodotObject.IsInstanceValid(_pillLayer)) _pillLayer.Visible = false;
        }

        public static bool SelfTestFfmpegDiscovery(out string resolvedPath)
        {
            resolvedPath = FindFfmpegExecutable();
            return !string.IsNullOrEmpty(resolvedPath) && File.Exists(resolvedPath);
        }

        public static string FindFfmpegExecutable()
        {
            var fromPath = SearchSystemPath("ffmpeg.exe");
            if (!string.IsNullOrEmpty(fromPath)) return fromPath;
            var capCut = FindLatestCapCutFfmpeg(Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "CapCut"));
            if (!string.IsNullOrEmpty(capCut)) return capCut;
            return File.Exists(@"C:\ffmpeg\bin\ffmpeg.exe") ? @"C:\ffmpeg\bin\ffmpeg.exe" : "";
        }

        private void CaptureFrameAndSample(float frameMs)
        {
            var sample = CaptureTelemetrySample(_elapsedSec, frameMs, isHitch: frameMs > HitchThresholdMs);
            _samples.Add(sample);
            if (sample.Fps > 0.1) { if (sample.Fps < _minFps) _minFps = sample.Fps; _fpsSum += sample.Fps; _fpsCount++; }

            if (_framesCaptured >= _maxFrames || Volatile.Read(ref _queuedCount) >= MaxQueuedFrames) return;
            var img = _host?.GetViewport()?.GetTexture()?.GetImage();
            if (img == null) return;

            int w = img.GetWidth(), h = img.GetHeight();
            var fmt = img.GetFormat();
            byte[] data = w > 0 && h > 0 ? img.GetData() : null;
            img.Dispose();
            if (data == null || data.Length == 0) return;

            _framesCaptured++;
            Interlocked.Increment(ref _queuedCount);
            _frameQueue.Enqueue(new QueuedFrame(w, h, fmt, data));
            _queueSignal.Release();
        }

        private ClipTelemetrySample CaptureTelemetrySample(float tSec, float frameMs, bool isHitch)
        {
            var ctx = GodotRedPenExporter.CaptureWorldContext(_host);
            return new ClipTelemetrySample
            {
                TSec = MathF.Round(tSec, 2),
                Fps = ctx.Fps > 0.1 ? ctx.Fps : Math.Round(1000.0 / Math.Max(1.0, frameMs), 1),
                FrameMs = MathF.Round(frameMs, 2), IsHitch = isHitch,
                PlayerPos = ctx.PlayerPos, CamPos = ctx.CameraPos,
                NearestBuildingIdx = ctx.NearestBuildingIndex, NearestBuildingUse = ctx.NearestBuildingUse,
                SimHours = ctx.SimHours, DrawCalls = ctx.DrawCalls
            };
        }

        private void FinalizeActiveRecording()
        {
            _isRecording = false; _acceptingFrames = false; _isEncoding = true;
            try { _queueSignal?.Release(); } catch { }
            if (!_silentQaMode) UpdatePillVisual(_elapsedSec, _targetDurationSec, saving: true);

            var clipId = _clipId; var tempDir = _tempClipDir;
            var targetDir = !string.IsNullOrEmpty(_customOutDir)
                ? _customOutDir
                : Path.Combine(_inboxRootResolver?.Invoke() ?? GodotRedPenExporter.DefaultInboxDir, clipId);
            var silent = _silentQaMode;
            var duration = MathF.Round(_elapsedSec, 2); var frameCount = _framesCaptured;
            var writer = _writerTask;
            var telemetry = BuildTelemetryDocument(clipId, duration, frameCount);
            _ = Task.Run(() => EncodeAndPublishClip(clipId, tempDir, targetDir, silent, duration, frameCount, writer, telemetry));
        }

        private void RunFrameWriterLoop(string tempDir)
        {
            var seq = 0;
            while (_acceptingFrames || !_frameQueue.IsEmpty)
            {
                if (_frameQueue.TryDequeue(out var item))
                {
                    Interlocked.Decrement(ref _queuedCount);
                    if (WriteQueuedFramePng(tempDir, seq + 1, item)) seq++;
                }
                else if (_acceptingFrames) { try { _queueSignal.Wait(50); } catch { break; } }
            }
        }

        private static bool WriteQueuedFramePng(string tempDir, int fileIndex, QueuedFrame item)
        {
            try
            {
                using var img = Image.CreateFromData(item.Width, item.Height, false, item.Format, item.Data);
                return img.SavePng(Path.Combine(tempDir, $"frame_{fileIndex:D4}.png")) == Error.Ok;
            }
            catch { return false; }
        }

        private void EncodeAndPublishClip(
            string clipId, string tempDir, string outDir, bool silentQaMode, float durationSec,
            int frameCount, Task writerTask, ClipTelemetryDocument telemetry)
        {
            try
            {
                try { writerTask?.Wait(15000); } catch { }
                Directory.CreateDirectory(outDir);

                var writtenFrames = CountWrittenFrames(tempDir, frameCount);
                telemetry.FrameCount = writtenFrames;
                var ffmpeg = FindFfmpegExecutable();
                var fallbackKeys = new List<string>();
                bool videoOk = false, sheetOk = false;
                var mp4Path = Path.Combine(outDir, "clip.mp4");
                var sheetPath = Path.Combine(outDir, "contact_sheet.png");
                var telemetryPath = Path.Combine(outDir, "telemetry.json");

                if (!string.IsNullOrEmpty(ffmpeg) && writtenFrames > 0)
                {
                    videoOk = EncodeClipWithFallback(ffmpeg, tempDir, mp4Path);
                    StageEvenlySpacedKeyframes(tempDir, tempDir, writtenFrames, "sheet_{0:D2}.png", null);
                    sheetOk = RunFfmpeg(ffmpeg, tempDir,
                        $"-y -i sheet_%02d.png -vf \"scale=640:-2,tile=3x3\" -frames:v 1 \"{sheetPath}\"")
                        && File.Exists(sheetPath) && new FileInfo(sheetPath).Length > 0;
                }
                if ((!videoOk || !sheetOk) && writtenFrames > 0)
                    StageEvenlySpacedKeyframes(tempDir, outDir, writtenFrames, "key_{0:D2}.png", fallbackKeys);

                File.WriteAllText(telemetryPath, JsonSerializer.Serialize(telemetry, JsonOpts), Encoding.UTF8);
                var issue = new ClipIssueDocument
                {
                    Schema = ClipSchemaVersion, Status = "new", ClipId = clipId,
                    CreatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    VideoFile = videoOk ? "clip.mp4" : "",
                    ContactSheet = sheetOk ? "contact_sheet.png" : (fallbackKeys.Count > 0 ? fallbackKeys[0] : ""),
                    TelemetryFile = "telemetry.json", DurationSec = durationSec, FrameCount = writtenFrames,
                    Note = "", FallbackKeyframes = fallbackKeys
                };
                File.WriteAllText(Path.Combine(outDir, "issue.json"), JsonSerializer.Serialize(issue, JsonOpts), Encoding.UTF8);

                _lastSavedClipDir = outDir;
                _lastClipPath = videoOk ? mp4Path : "";
                _lastContactSheetPath = sheetOk ? sheetPath : (fallbackKeys.Count > 0 ? Path.Combine(outDir, fallbackKeys[0]) : "");
                _lastTelemetryPath = telemetryPath;
                _lastError = writtenFrames == 0 ? "no frames captured" : "";
                if (videoOk && sheetOk) TryDeleteDirectory(tempDir);
                if (!silentQaMode) _pendingToast = $"Saved {durationSec:F1}s gameplay clip to Red-Pen inbox";
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                if (!silentQaMode) _pendingToast = $"CLIP SAVE FAILED: {ex.Message}";
            }
            finally { _done = true; _isEncoding = false; }
        }

        private ClipTelemetryDocument BuildTelemetryDocument(string clipId, float duration, int frameCount)
        {
            float moveDelta = 0f;
            if (_samples.Count >= 2)
            {
                var a = _samples[0].PlayerPos; var b = _samples[_samples.Count - 1].PlayerPos;
                float dx = b[0] - a[0], dy = b[1] - a[1], dz = b[2] - a[2];
                moveDelta = MathF.Round(MathF.Sqrt(dx * dx + dy * dy + dz * dz), 2);
            }
            return new ClipTelemetryDocument
            {
                ClipId = clipId, DurationSec = duration, FrameCount = frameCount, TargetFps = 10,
                AvgFps = _fpsCount > 0 ? Math.Round(_fpsSum / _fpsCount, 1) : 0,
                MinFps = _minFps < double.MaxValue ? Math.Round(_minFps, 1) : 0,
                MaxFrameMs = MathF.Round(_maxFrameMs, 2), HitchThresholdMs = HitchThresholdMs,
                HitchCount = _hitches.Count, PlayerMoveDeltaM = moveDelta,
                Hitches = new List<ClipTelemetrySample>(_hitches), Samples = new List<ClipTelemetrySample>(_samples)
            };
        }

        private void BuildRecordingPill(Node3D parent)
        {
            _pillLayer = new CanvasLayer { Name = "RedPenRecPillLayer", Layer = 15, Visible = false };
            parent.AddChild(_pillLayer);
            var wrap = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
            wrap.SetAnchorsPreset(Control.LayoutPreset.FullRect); _pillLayer.AddChild(wrap);
            var card = new PanelContainer
            {
                AnchorLeft = 1f, AnchorRight = 1f, AnchorTop = 0f, AnchorBottom = 0f,
                OffsetLeft = -256f, OffsetRight = -12f, OffsetTop = 10f, OffsetBottom = 40f,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            card.AddThemeStyleboxOverride("panel", CT.MakeBox(new Color(0.11f, 0.02f, 0.04f, 0.94f), CT.CrimsonBright, 1, 3, 10, 4, leftSlashW: 3));
            wrap.AddChild(card);

            var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 6); card.AddChild(row);
            _recDot = new ColorRect { Color = CT.CrimsonBright, CustomMinimumSize = new Vector2(8f, 8f), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
            row.AddChild(_recDot);
            _recLabel = CT.MakeLabel("● REC 0.0 / 8.0s  [F8 STOP]", 11, Colors.White);
            row.AddChild(_recLabel);
        }

        private void UpdatePillVisual(float elapsed, float target, bool saving)
        {
            if (_recLabel == null || !GodotObject.IsInstanceValid(_recLabel)) return;
            _recLabel.Text = saving ? "● SAVING CLIP TO INBOX..." : $"● REC {elapsed:F1} / {target:F1}s  [F8 STOP]";
            if (_recDot != null && GodotObject.IsInstanceValid(_recDot))
                _recDot.Color = saving ? CT.AmberWarn : (((int)(elapsed * 4f) & 1) == 0 ? CT.CrimsonBright : CT.Crimson);
        }

        private static bool EncodeClipWithFallback(string ffmpeg, string tempDir, string mp4Path)
        {
            string[] codecArgs =
            {
                "-c:v libx264 -pix_fmt yuv420p -preset ultrafast -crf 24 -movflags +faststart",
                "-c:v h264_mf -pix_fmt yuv420p -b:v 2200k -movflags +faststart",
                "-c:v mpeg4 -pix_fmt yuv420p -q:v 4 -movflags +faststart"
            };
            for (var i = 0; i < codecArgs.Length; i++)
            {
                var args = $"-y -framerate 10 -i frame_%04d.png -vf \"scale=1280:-2\" {codecArgs[i]} -an \"{mp4Path}\"";
                if (RunFfmpeg(ffmpeg, tempDir, args) && File.Exists(mp4Path) && new FileInfo(mp4Path).Length > 0) return true;
            }
            return false;
        }

        private static void StageEvenlySpacedKeyframes(string srcDir, string dstDir, int totalFrames, string nameFmt, List<string> recordNames)
        {
            for (var k = 0; k < 9; k++)
            {
                var idx = totalFrames <= 1 ? 1 : 1 + (int)Math.Round(k * (totalFrames - 1) / 8.0);
                var src = Path.Combine(srcDir, $"frame_{idx:D4}.png");
                if (!File.Exists(src)) continue;
                var fileName = string.Format(CultureInfo.InvariantCulture, nameFmt, k + 1);
                File.Copy(src, Path.Combine(dstDir, fileName), overwrite: true);
                recordNames?.Add(fileName);
            }
        }

        private static int CountWrittenFrames(string tempDir, int expected)
        {
            var count = 0;
            for (var i = 1; i <= expected; i++) if (File.Exists(Path.Combine(tempDir, $"frame_{i:D4}.png"))) count++;
            return count;
        }

        private static bool RunFfmpeg(string exePath, string workDir, string args)
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath, Arguments = "-loglevel error " + args, WorkingDirectory = workDir,
                    CreateNoWindow = true, UseShellExecute = false,
                    RedirectStandardOutput = true, RedirectStandardError = true
                });
                if (proc == null) return false;
                var outDrain = proc.StandardOutput.ReadToEndAsync();
                var errDrain = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(45000)) { try { proc.Kill(); } catch { } return false; }
                try { Task.WaitAll(new Task[] { outDrain, errDrain }, 1500); } catch { }
                return proc.ExitCode == 0;
            }
            catch { return false; }
        }

        private static string SearchSystemPath(string exeName)
        {
            var pathEnv = System.Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var cand = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(cand)) return cand;
            }
            return "";
        }

        private static string FindLatestCapCutFfmpeg(string capCutRoot)
        {
            if (!Directory.Exists(capCutRoot)) return "";
            var bestPath = ""; Version bestVer = null;
            foreach (var dir in Directory.EnumerateDirectories(capCutRoot))
            {
                var cand = Path.Combine(dir, "ffmpeg.exe");
                if (!File.Exists(cand)) continue;
                if (Version.TryParse(Path.GetFileName(dir), out var ver))
                {
                    if (bestVer == null || ver > bestVer) { bestVer = ver; bestPath = cand; }
                }
                else if (string.IsNullOrEmpty(bestPath)) bestPath = cand;
            }
            return bestPath;
        }

        private static string SanitizeClipId(string raw)
        {
            var sb = new StringBuilder(raw.Length);
            for (var i = 0; i < raw.Length && sb.Length < 48; i++)
                sb.Append(char.IsLetterOrDigit(raw[i]) || raw[i] is '-' or '_' ? raw[i] : '-');
            var s = sb.ToString().Trim('-');
            return string.IsNullOrEmpty(s) ? "qa-clip" : s;
        }

        private static void TryDeleteDirectory(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }
}
