// PopulationServiceHostTests.cs
// Scope: the play-session lifetime of the ~PopulationService host. The reported leak was ~30 hidden DontSave
// roots, one per play run, each of which could keep ticking in later sessions. These tests drive the same
// install path the RuntimeInitializeOnLoadMethod uses, in EditMode, without entering play mode.
//
// EditMode does not run Awake/OnDestroy on a plain MonoBehaviour, so PopulationService.Instance is never set here.
// These tests assert on the hosts themselves (count, name, flags); the Instance lifecycle is proven in play mode by
// the hidden-root count after each exit (ClearHiddenServiceRoots.Count).
//
// The whole file is UNITY_EDITOR-guarded because tools/offline/popsim2d links every file in this folder into a
// plain .NET test project that does not compile Zombera.World.

#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    public sealed class PopulationServiceHostTests
    {
        private const string LeakLog = "[Population] removed 2 leaked host(s) from earlier play sessions.";

        private readonly List<GameObject> _strays = new();

        [SetUp]
        public void SetUp()
        {
            DestroyHosts();
            _strays.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            DestroyHosts();
            for (var i = 0; i < _strays.Count; i++)
                if (_strays[i] != null) Object.DestroyImmediate(_strays[i]);
            _strays.Clear();
        }

        [Test]
        public void InstallTwice_LeavesExactlyOneHost()
        {
            PopulationServiceBootstrap.Install();
            PopulationServiceBootstrap.Install();

            Assert.AreEqual(1, CountHosts(), "a second install must not create a second host");
            Assert.AreEqual(PopulationServiceBootstrap.HostName, FindHost().gameObject.name);
        }

        [Test]
        public void Install_SweepsLeakedHostsAndLogsTheCountOnce()
        {
            CreateLegacyStray("~PopulationService-leak-a");
            CreateLegacyStray("~PopulationService-leak-b");
            LogAssert.Expect(LogType.Log, LeakLog);

            PopulationServiceBootstrap.Install();

            Assert.AreEqual(1, CountHosts(), "both leaked hosts must be gone and exactly one host installed");
            Assert.AreEqual(PopulationServiceBootstrap.HostName, FindHost().gameObject.name);
        }

        [Test]
        public void InstalledHost_IsNotDontSave()
        {
            PopulationServiceBootstrap.Install();
            var host = FindHost();
            Assert.IsTrue(host != null);
            var flags = host.gameObject.hideFlags;

            Assert.AreEqual(0, (int)(flags & HideFlags.DontSave),
                "a DontSave host outlives play mode and leaks into the next session");
            Assert.AreNotEqual(0, (int)(flags & HideFlags.HideInHierarchy));
            Assert.AreNotEqual(0, (int)(flags & HideFlags.NotEditable));
            Assert.AreEqual(PopulationServiceBootstrap.HostName, host.gameObject.name);
        }

        [Test]
        public void InstallAfterHostDestroyed_InstallsExactlyOneNewHost()
        {
            PopulationServiceBootstrap.Install();
            Object.DestroyImmediate(FindHost().gameObject);
            Assert.AreEqual(0, CountHosts());

            PopulationServiceBootstrap.Install();

            Assert.AreEqual(1, CountHosts(), "a destroyed host must not block the next session's install");
        }

        private static PopulationService FindHost()
        {
            var hosts = Resources.FindObjectsOfTypeAll<PopulationService>();
            for (var i = 0; i < hosts.Length; i++)
                if (hosts[i] != null && !EditorUtility.IsPersistent(hosts[i])) return hosts[i];
            return null;
        }

        private static int CountHosts()
        {
            var hosts = Resources.FindObjectsOfTypeAll<PopulationService>();
            var count = 0;
            for (var i = 0; i < hosts.Length; i++)
                if (hosts[i] != null && !EditorUtility.IsPersistent(hosts[i])) count++;
            return count;
        }

        private static void DestroyHosts()
        {
            var hosts = Resources.FindObjectsOfTypeAll<PopulationService>();
            for (var i = 0; i < hosts.Length; i++)
            {
                var host = hosts[i];
                if (host == null || EditorUtility.IsPersistent(host)) continue;
                Object.DestroyImmediate(host.gameObject);
            }
        }

        /// <summary>A host shaped like the old leak: hidden, DontSave, and inactive so its Awake does not claim
        /// Instance in this session (the tracked leaks were inert until a later session reused them).</summary>
        private void CreateLegacyStray(string name)
        {
            var stray = new GameObject(name);
            stray.SetActive(false);
            stray.hideFlags = HideFlags.HideAndDontSave;
            stray.AddComponent<PopulationService>();
            _strays.Add(stray);
        }
    }
}
#endif
