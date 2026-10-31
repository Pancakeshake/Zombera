using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Tests.Save
{
    /// <summary>
    ///     A throwaway save folder under the system temp directory, plus SaveSystem instances pointed at it.
    ///     The real Saves folder is never used: each instance's path is set before Initialize.
    /// </summary>
    internal sealed class SaveFolderRig : IDisposable
    {
        private static readonly DateTime SeededWriteTimeUtc = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        private readonly string _root;
        private readonly List<SaveSystem> _instances = new();
#if UNITY_5_3_OR_NEWER
        private readonly List<GameObject> _hosts = new();
#endif

        public SaveFolderRig()
        {
            _root = Path.Combine(Path.GetTempPath(), "ZomberaSaveTests", Guid.NewGuid().ToString("N"));
            Folder = Path.Combine(_root, "Saves");
            Directory.CreateDirectory(Folder);
            StringAssert.DoesNotContain("LocalLow", Folder);

            if (SynchronizationContext.Current == null)
                SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
        }

        public string Folder { get; }

        public string SavPath(string slotId) => Path.Combine(Folder, slotId + ".sav");

        public string BakPath(string slotId) => SavPath(slotId) + ".bak";

        public SaveSystem NewInstance()
        {
            var system = CreateComponent();
            SetPrivateField(system, "_persistentDataPath", _root);
            SetPrivateField(system, "saveFolderName", "Saves");
            system.Initialize();
            _instances.Add(system);
            return system;
        }

        public static GameSaveData Data(string slotId, string slotName = null, float playTime = 1f)
        {
            return new GameSaveData
            {
                metadata = new SaveMetadata
                {
                    slotId = slotId,
                    slotName = slotName ?? slotId,
                    playTimeSeconds = playTime
                }
            };
        }

        /// <summary>Puts a slot on disk the way an older game version left it, with a distinct .bak.</summary>
        public void SeedOldSlot(string slotId, int saveVersion = 5)
        {
            WriteSeed(SavPath(slotId), slotId, saveVersion, slotId + " current");
            WriteSeed(BakPath(slotId), slotId, saveVersion, slotId + " previous");
        }

        public Dictionary<string, (byte[] bytes, DateTime writeTimeUtc)> Snapshot()
        {
            var snapshot = new Dictionary<string, (byte[], DateTime)>();
            foreach (var file in Directory.GetFiles(Folder))
            {
                if (Path.GetFileName(file) == "index.json") continue;
                snapshot[Path.GetFileName(file)] = (File.ReadAllBytes(file), File.GetLastWriteTimeUtc(file));
            }

            return snapshot;
        }

        public void AssertUnchanged(Dictionary<string, (byte[] bytes, DateTime writeTimeUtc)> before)
        {
            var after = Snapshot();
            CollectionAssert.AreEquivalent(before.Keys, after.Keys, "save files appeared or disappeared");
            foreach (var pair in before)
            {
                CollectionAssert.AreEqual(pair.Value.bytes, after[pair.Key].bytes, pair.Key + " bytes changed");
                Assert.AreEqual(pair.Value.writeTimeUtc, after[pair.Key].writeTimeUtc, pair.Key + " was rewritten");
            }
        }

        /// <summary>The slot name stored in a save file on disk, read without any SaveSystem.</summary>
        public string SlotNameOnDisk(string path)
        {
            var envelope = JsonUtility.FromJson<SaveEnvelope>(Encoding.UTF8.GetString(File.ReadAllBytes(path)));
            return JsonUtility.FromJson<GameSaveData>(envelope.payload).metadata.slotName;
        }

        public int SaveVersionOnDisk(string path)
        {
            return JsonUtility.FromJson<SaveEnvelope>(Encoding.UTF8.GetString(File.ReadAllBytes(path))).saveVersion;
        }

        public static void WaitForWrites(SaveSystem system, string slotId)
        {
            var timer = Stopwatch.StartNew();
            while (system.IsSaving(slotId))
            {
                Assert.Less(timer.ElapsedMilliseconds, 10000L, "write of '" + slotId + "' did not finish");
                Thread.Sleep(5);
            }
        }

        public void Dispose()
        {
            foreach (var system in _instances)
                if (system.IsInitialized) system.Shutdown();

            DestroyHosts();

            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private static void WriteSeed(string path, string slotId, int saveVersion, string slotName)
        {
            var envelope = new SaveEnvelope
            {
                saveVersion = saveVersion,
                gameVersion = "seed",
                timestamp = "seed",
                payload = JsonUtility.ToJson(Data(slotId, slotName))
            };
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes(JsonUtility.ToJson(envelope)));
            File.SetLastWriteTimeUtc(path, SeededWriteTimeUtc);
        }

        private static void SetPrivateField(SaveSystem system, string fieldName, string value)
        {
            var field = typeof(SaveSystem).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "SaveSystem field '" + fieldName + "' is gone; the rig cannot isolate the folder");
            field.SetValue(system, value);
        }

#if UNITY_5_3_OR_NEWER
        private SaveSystem CreateComponent()
        {
            var host = new GameObject("SaveFolderRig") { hideFlags = HideFlags.HideAndDontSave };
            _hosts.Add(host);
            return host.AddComponent<SaveSystem>();
        }

        private void DestroyHosts()
        {
            foreach (var host in _hosts)
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
        }
#else
        private static SaveSystem CreateComponent() => new();

        private static void DestroyHosts() { }
#endif
    }
}
