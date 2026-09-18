#if UNITY_EDITOR && UNITY_MCP_READY && UNITY_MCP_DEPS_4
using System;
using System.Reflection;
using com.IvanMurzak.ReflectorNet.Utils;
using com.IvanMurzak.Unity.MCP;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.Tooling
{
    /// <summary>
    ///     Keeps <see cref="ArchivingFileLogStorage"/> installed over the AI Game Developer
    ///     (Unity-MCP) log collector, so a size-capped log is archived rather than deleted.
    ///     The plugin hardcodes <c>new BufferedFileLogStorage()</c> at every install site and
    ///     exposes no storage-provider hook, so the collector is replaced after the plugin's own
    ///     <c>[InitializeOnLoad]</c> statics have run and re-checked as the editor runs.
    /// </summary>
    [InitializeOnLoad]
    internal static class McpLogRotationBootstrap
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        /// <summary>Editor ticks between ownership checks; Update fires far more often than needed.</summary>
        private const int CheckIntervalTicks = 120;

        private static readonly FieldInfo LogCollectorField =
            typeof(UnityMcpPlugin).GetField("<LogCollector>k__BackingField", PrivateInstance);

        private static readonly FieldInfo CollectorStorageField =
            typeof(UnityLogCollector).GetField("_logStorage", PrivateInstance);

        private static readonly FieldInfo CollectorDisposedField =
            typeof(UnityLogCollector).GetField("_isDisposed", PrivateInstance);

        private static readonly FieldInfo BufferLengthField =
            typeof(BufferedFileLogStorage).GetField("_logEntriesBufferLength", PrivateInstance);

        private static readonly MethodInfo TrySetDisposedMethod =
            CollectorDisposedField?.FieldType.GetMethod("TrySetTrue", BindingFlags.Public | BindingFlags.Instance);

        private static int _ticks;

        static McpLogRotationBootstrap()
        {
            // delayCall runs after every [InitializeOnLoad] static ctor has completed, which is
            // what guarantees the plugin's built-in collector already exists and is in use.
            EditorApplication.delayCall += EnsureArchivingLogStorage;
            EditorApplication.update += OnEditorUpdate;
        }

        /// <summary>
        ///     Re-asserts ownership when something reinstalls the plugin's default storage.
        ///     Without this, a later plugin initialisation silently reverts log rotation.
        /// </summary>
        private static void OnEditorUpdate()
        {
            if (++_ticks < CheckIntervalTicks)
                return;

            _ticks = 0;
            EnsureArchivingLogStorage();
        }

        private static void EnsureArchivingLogStorage()
        {
            try
            {
                var plugin = UnityMcpPluginEditor.Instance;
                if (IsArchiving(plugin))
                    return;

                ReplaceCollector(plugin);

                Debug.Log(
                    $"[McpLogRotation] Active for Unity-MCP logs: archive at {ArchivingFileLogStorage.RotationSizeMB}MB, " +
                    $"keeping {ArchivingFileLogStorage.RetainedArchives} archives.");
            }
            catch (Exception ex)
            {
                // Never let a logging concern break the editor; the plugin's storage stays in place.
                Debug.LogWarning($"[McpLogRotation] Could not install archiving log storage. {ex.Message}");
            }
        }

        private static bool IsArchiving(UnityMcpPlugin plugin)
        {
            var collector = plugin.LogCollector;
            return collector != null && CollectorStorageField?.GetValue(collector) is ArchivingFileLogStorage;
        }

        private static void ReplaceCollector(UnityMcpPlugin plugin)
        {
            var previous = plugin.LogCollector;
            if (previous != null)
            {
                Detach(plugin, previous);
                AbandonWithoutFlushing(previous);
            }

            plugin.AddUnityLogCollector(new ArchivingFileLogStorage());
        }

        /// <summary>Unhooks the previous collector from the plugin so a replacement can be added.</summary>
        private static void Detach(UnityMcpPlugin plugin, UnityLogCollector previous)
        {
            if (LogCollectorField == null)
                throw new InvalidOperationException("UnityMcpPlugin.LogCollector backing field was not found.");

            LogCollectorField.SetValue(plugin, null);
            previous.Dispose();
        }

        /// <summary>
        ///     Releases the previous collector without its log-flush semantics. Disposing normally
        ///     routes through <c>UnityMcpPlugin.DisposeLogCollector()</c> → <c>Save()</c>, which
        ///     flushes a full buffer and, when the log already sits at its size cap, tries to
        ///     <c>File.Delete</c> it — throwing on the OS lock another MCP process holds on it.
        ///     Dropping the buffer first makes that reset unreachable.
        /// </summary>
        private static void AbandonWithoutFlushing(UnityLogCollector previous)
        {
            // Best effort: if the plugin's internals move, the standard disposal below still runs.
            try
            {
                var disposed = CollectorDisposedField?.GetValue(previous);
                if (disposed != null && TrySetDisposedMethod != null &&
                    TrySetDisposedMethod.Invoke(disposed, null) is true)
                {
                    if (CollectorStorageField?.GetValue(previous) is BufferedFileLogStorage storage)
                        BufferLengthField?.SetValue(storage, 0);
                    return;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[McpLogRotation] Collector detach fallback used. {ex.Message}");
            }

            previous.Dispose();
        }
    }
}
#endif
