// ZomberaMain.PngAsync.cs — EXP-036 non-blocking atomic PNG capture for Gate 3 QA suites.
// Captures the viewport Image on the main thread (~15 ms), encodes PNG on a background thread
// into a .tmp file, and atomically moves it to the final .png path so EXP-033 streaming critic
// never observes a partial file. FlushPendingPngSaves() drains all in-flight writes before exit.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly object _pngSaveLock = new();
        private readonly List<Task> _pendingPngSaves = new(8);

        public bool CaptureViewportPng(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath)) return false;
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var img = GetViewport().GetTexture()?.GetImage();
            if (img is null) return false;

            if (_subsystems?.QaHarness?.IsActive == true)
                return QueueAsyncAtomicPngSave(img, outputPath);

            using (img)
            {
                var ok = WriteAtomicPng(img, outputPath);
                if (ok) GD.Print($"[SCREENSHOT_OK] {outputPath}");
                return ok;
            }
        }

        public void FlushPendingPngSaves(int timeoutMs = 20_000)
        {
            Task[] snapshot;
            lock (_pngSaveLock)
            {
                if (_pendingPngSaves.Count == 0) return;
                snapshot = _pendingPngSaves.ToArray();
                _pendingPngSaves.Clear();
            }

            try
            {
                if (!Task.WhenAll(snapshot).Wait(timeoutMs))
                    GD.PrintErr($"[SCREENSHOT_WARN] Timed out after {timeoutMs}ms waiting for {snapshot.Length} async PNG save(s).");
            }
            catch (AggregateException ex)
            {
                GD.PrintErr($"[SCREENSHOT_ERR] Async PNG save failed: {ex.Flatten().InnerException?.Message ?? ex.Message}");
            }
        }

        private bool QueueAsyncAtomicPngSave(Image img, string outputPath)
        {
            var task = Task.Run(() =>
            {
                using (img)
                {
                    if (WriteAtomicPng(img, outputPath))
                        GD.Print($"[SCREENSHOT_OK] {outputPath}");
                }
            });

            lock (_pngSaveLock)
            {
                _pendingPngSaves.Add(task);
            }
            return true;
        }

        private static bool WriteAtomicPng(Image img, string outputPath)
        {
            var tmpPath = $"{outputPath}.tmp.{Guid.NewGuid():N}";
            try
            {
                var err = img.SavePng(tmpPath);
                if (err != Error.Ok)
                {
                    GD.PrintErr($"[SCREENSHOT_ERR] SavePng({tmpPath}) failed: {err}");
                    return false;
                }
                File.Move(tmpPath, outputPath, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[SCREENSHOT_ERR] WriteAtomicPng({outputPath}) failed: {ex.Message}");
                return false;
            }
            finally
            {
                if (File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch { }
                }
            }
        }
    }
}
