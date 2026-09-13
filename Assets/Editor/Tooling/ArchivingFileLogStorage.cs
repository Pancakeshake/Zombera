#if UNITY_EDITOR && UNITY_MCP_READY && UNITY_MCP_DEPS_3
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using com.IvanMurzak.Unity.MCP;
using UnityEngine;

namespace Zombera.Editor.Tooling
{
    /// <summary>
    ///     AI Game Developer (Unity-MCP) log storage that archives instead of discarding.
    ///     The plugin's own <c>FileLogStorage.ResetLogFile()</c> flushes, disposes and then
    ///     <c>File.Delete</c>s the cache file once it passes the size cap, so every byte of
    ///     history is lost at the worst possible moment. This storage renames the full file to
    ///     a timestamped sibling before reopening, and prunes the oldest archives.
    /// </summary>
    internal sealed class ArchivingFileLogStorage : BufferedFileLogStorage
    {
        /// <summary>Rotate a log file once it reaches this size.</summary>
        public const int RotationSizeMB = 128;

        /// <summary>Archives retained before the oldest is deleted.</summary>
        public const int RetainedArchives = 10;

        /// <summary>
        ///     Appends to skip between archive attempts on a log that cannot be moved. Bounds the
        ///     cost of a fallback copy while still recovering as soon as the lock clears.
        /// </summary>
        private const int ArchiveRetryAppends = 50;

        private static int _archiveFailureReported;

        private int _appendsSinceReset;

        public ArchivingFileLogStorage()
            : base(maxFileSizeMB: RotationSizeMB)
        {
        }

        /// <summary>
        ///     Rotates the current file immediately. Used at install time so an already-oversized
        ///     backlog is archived straight away instead of being carried until the next append.
        /// </summary>
        public void RotateNow()
        {
            if (IsOversized())
                ResetLogFile(forceArchive: true);
        }

        /// <summary>
        ///     Moves the size-capped log aside, then lets the base class open a fresh one.
        ///     Runs under the base class file lock; buffered entries are intentionally preserved.
        /// </summary>
        protected override void ResetLogFile() => ResetLogFile(forceArchive: false);

        private void ResetLogFile(bool forceArchive)
        {
            fileWriteStream?.Flush();
            fileWriteStream?.Dispose();
            fileWriteStream = null;

            var archivedPath = forceArchive || ShouldTryArchive() ? ArchiveCurrentFile() : null;

            // The base class opens the stream with FileMode.Append, so any oversized file left
            // behind (a copy-only rotation, or an unarchivable one) must be removed for real
            // before reopening — otherwise the new cycle starts with the old contents.
            DeleteActiveLog();

            fileWriteStream = CreateWriteStream(_requestedFileName, out fileName, out filePath);
            PruneOldArchives();

            if (archivedPath != null)
            {
                Debug.Log(
                    $"[McpLogRotation] Log reached {RotationSizeMB}MB; archived to {Path.GetFileName(archivedPath)} " +
                    $"(keeping {RetainedArchives}).");
            }
        }

        /// <summary>True when the current log has passed the rotation size.</summary>
        private bool IsOversized()
        {
            try
            {
                return File.Exists(filePath) && new FileInfo(filePath).Length >= (long)RotationSizeMB * 1024 * 1024;
            }
            catch (IOException)
            {
                return false;
            }
        }

        /// <summary>
        ///     Removes whatever is still at the active log path so the reopened stream starts
        ///     empty. The base class opens it with <c>FileMode.Append</c>, so a rotation that
        ///     could only copy — rather than move — the oversized file would otherwise carry its
        ///     full contents into the new cycle and rotate forever without reclaiming space.
        /// </summary>
        private void DeleteActiveLog()
        {
            try
            {
                if (File.Exists(filePath))
                    File.Delete(filePath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[McpLogRotation] Could not clear the rotated log. {ex.Message}");
            }
        }

        /// <summary>Until this many appends pass, an unarchivable log is left alone instead of re-copied.</summary>
        private bool ShouldTryArchive()
        {
            if (_appendsSinceReset >= ArchiveRetryAppends)
            {
                _appendsSinceReset = 0;
                return true;
            }

            _appendsSinceReset++;
            return false;
        }

        /// <summary>Renames the current log file to a timestamped archive; never deletes it.</summary>
        private string ArchiveCurrentFile()
        {
            var archivePath = BuildArchivePath(filePath);

            if (!File.Exists(filePath))
                return null;

            // A live Unity holds an append handle on the log, which blocks Move and Delete but
            // still allows a shared read. Prefer the rename, since it frees the space outright.
            try
            {
                File.Move(filePath, archivePath);
                return archivePath;
            }
            catch (IOException)
            {
                return CopyArchive(filePath, archivePath);
            }
            catch (UnauthorizedAccessException)
            {
                return CopyArchive(filePath, archivePath);
            }
        }

        /// <summary>Copies the log out through a shared-read handle, which tolerates the writer's lock.</summary>
        private static string CopyArchive(string sourcePath, string archivePath)
        {
            try
            {
                using (var source = new FileStream(
                           sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var destination = new FileStream(
                           archivePath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(destination);
                }

                TryDelete(sourcePath);
                return archivePath;
            }
            catch (Exception ex)
            {
                ReportArchiveFailure(sourcePath, ex);
                return null;
            }
        }

        /// <summary>Removes the original once it has been copied; the writer may hold it open.</summary>
        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Expected while Unity still holds its append handle; the copy already succeeded.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>Reports an archive failure once per session so a stuck log cannot spam the console.</summary>
        private static void ReportArchiveFailure(string sourcePath, Exception ex)
        {
            if (Interlocked.Exchange(ref _archiveFailureReported, 1) != 0)
                return;

            Debug.LogWarning(
                $"[McpLogRotation] Could not archive '{sourcePath}'; the log will keep growing until " +
                $"it can be rotated. {ex.Message}");
        }

        private static string BuildArchivePath(string currentPath)
        {
            var directory = Path.GetDirectoryName(currentPath) ?? string.Empty;
            var baseName = Path.GetFileNameWithoutExtension(currentPath);
            var extension = Path.GetExtension(currentPath);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmssfff");

            return Path.Combine(directory, $"{baseName}-{stamp}{extension}");
        }

        /// <summary>Deletes the oldest archives once the retention count is exceeded.</summary>
        private void PruneOldArchives()
        {
            try
            {
                var archives = CollectArchives();
                var excess = archives.Count - RetainedArchives;
                for (var i = 0; i < excess; i++)
                    File.Delete(archives[i].FullName);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[McpLogRotation] Could not prune old archives. {ex.Message}");
            }
        }

        private List<FileInfo> CollectArchives()
        {
            var directory = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return new List<FileInfo>();

            var baseName = Path.GetFileNameWithoutExtension(_requestedFileName);
            var extension = Path.GetExtension(_requestedFileName);
            var prefix = baseName + "-";

            return new DirectoryInfo(directory)
                .GetFiles(prefix + "*" + extension, SearchOption.TopDirectoryOnly)
                .Where(file => !string.Equals(file.Name, _requestedFileName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file.LastWriteTimeUtc)
                .ToList();
        }
    }
}
#endif
