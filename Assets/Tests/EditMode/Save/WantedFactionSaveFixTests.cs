// WantedFactionSaveFixTests.cs
// EditMode coverage for the two old-save hazards: a missing wanted block and an empty wanted payload,
// plus a real JsonUtility round trip of the current format (including 64-bit keys), the serialized key
// names guard, and the faction standing/diplomacy save path. No scene is opened, saved or dirtied.
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Core;
using Zombera.Factions;
using Zombera.Wanted;
using Zombera.Wanted.Host;

namespace Zombera.Tests.Save
{
    [TestFixture]
    public sealed class WantedFactionSaveFixTests
    {
        private const long LargeKey = 0x0123456789ABCDEF;

        // Every public instance field of WantedSaveData at the tree, in declaration order. The const
        // ActIdsPerGroup is not a field and is not serialized, so it is not listed.
        private static readonly string[] SerializedKeys =
        {
            "hasData",
            "sessionId",
            "worldGeneration",
            "perceptionHostInstanceId",
            "cursor",
            "lastNow",
            "ledgerGapRecords",
            "gapEventEmitted",
            "rejectedItems",
            "perpCount",
            "groupCount",
            "reportCount",
            "perpetrators",
            "groups",
            "reports",
            "groupActIds",
            "perpKeyLow",
            "perpKeyHigh",
            "groupTargetLow",
            "groupTargetHigh",
            "groupVictimLow",
            "groupVictimHigh",
            "reportObserverLow",
            "reportObserverHigh",
            "reportTargetLow",
            "reportTargetHigh"
        };

        private GameObject _host;
        private FactionManager _manager;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("WantedFactionSaveFixTests");
            _host.hideFlags = HideFlags.HideAndDontSave;
            _manager = _host.AddComponent<FactionManager>();
            // Awake is a Unity callback and does not run in edit mode, so the seed rows have to be built here.
            InvokeAwake(_manager);
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            _host = null;
            _manager = null;
        }

        [Test]
        public void OldSave_NoWantedKey_LoadsWithNoWantedData()
        {
            var save = JsonUtility.FromJson<GameSaveData>("{}");

            Assert.IsNotNull(save);
            Assert.IsNotNull(save.wanted, "GameSaveData.wanted must exist for a save that has no wanted key.");
            Assert.IsFalse(save.wanted.hasData);
        }

        [Test]
        public void OldSave_EmptyWantedBlock_IsSafe()
        {
            var payload = JsonUtility.FromJson<WantedSaveData>("{}");
            // A throw fails the test; the counts prove an empty block loads as no wanted data at all.
            var snapshot = payload.ToSnapshot(WantedTuning.CreateDefault());

            Assert.IsNotNull(snapshot);
            Assert.AreEqual(0, snapshot.PerpCount);
            Assert.AreEqual(0, snapshot.GroupCount);
            Assert.AreEqual(0, snapshot.ReportCount);
        }

        [Test]
        public void CurrentFormat_RoundTripsThroughJsonUtility()
        {
            var tuning = WantedTuning.CreateDefault();
            var source = OneOfEverything(tuning);
            var payload = new WantedSaveData();
            payload.ReadFrom(source, 314, 7, 2);

            var json = JsonUtility.ToJson(payload);
            var reloaded = JsonUtility.FromJson<WantedSaveData>(json);
            var restored = reloaded.ToSnapshot(tuning);

            Assert.IsTrue(reloaded.hasData);
            Assert.AreEqual(1, restored.PerpCount);
            Assert.AreEqual(1, restored.GroupCount);
            Assert.AreEqual(1, restored.ReportCount);

            Assert.AreEqual(source.Perpetrators[0].Key, restored.Perpetrators[0].Key);
            Assert.AreEqual(source.Groups[0].TargetKey, restored.Groups[0].TargetKey);
            Assert.AreEqual(source.Groups[0].VictimKey, restored.Groups[0].VictimKey);
            Assert.AreEqual(source.Reports[0].ObserverKey, restored.Reports[0].ObserverKey);
            Assert.AreEqual(source.Reports[0].TargetKey, restored.Reports[0].TargetKey);
        }

        [Test]
        public void CurrentFormat_KeyNamesAreUnchanged()
        {
            var json = JsonUtility.ToJson(new WantedSaveData());

            foreach (var key in SerializedKeys)
            {
                StringAssert.Contains("\"" + key + "\":", json,
                    "WantedSaveData key '" + key + "' is missing from the serialized payload.");
            }
        }

        [Test]
        public void ToSnapshot_NullArrays_AreSafe()
        {
            var payload = new WantedSaveData
            {
                hasData = true,
                perpetrators = null,
                groups = null,
                reports = null
            };

            Assert.DoesNotThrow(() => payload.ToSnapshot(WantedTuning.CreateDefault()));
        }

        [Test]
        public void SetStanding_ReproducesTheSeededBanditRow()
        {
            _manager.SetStanding(FactionIds.BanditRaiders, -60);

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var state));
            Assert.AreEqual(-60, state.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Hostile, state.diplomacyState);
        }

        [Test]
        public void SetStanding_ClampingStillReachesAtWar()
        {
            _manager.SetStanding(FactionIds.BanditRaiders, -61);
            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var justBelowHostile));
            Assert.AreEqual(-61, justBelowHostile.standingValue);
            Assert.AreEqual(FactionDiplomacyState.AtWar, justBelowHostile.diplomacyState);

            _manager.SetStanding(FactionIds.BanditRaiders, -1000);
            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var clamped));
            Assert.AreEqual(-100, clamped.standingValue);
            Assert.AreEqual(FactionDiplomacyState.AtWar, clamped.diplomacyState);
        }

        [Test]
        public void RestoreStandings_ClampsStandingAndKeepsSavedDiplomacy()
        {
            var saved = new List<FactionStandingState>
            {
                new()
                {
                    factionId = FactionIds.BanditRaiders,
                    standingValue = 500,
                    diplomacyState = FactionDiplomacyState.Hostile,
                    discovered = true
                }
            };

            _manager.RestoreStandings(saved);

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.BanditRaiders, out var restored));
            Assert.AreEqual(100, restored.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Hostile, restored.diplomacyState);
            Assert.AreEqual(500, saved[0].standingValue, "RestoreStandings must not rewrite the caller's row.");
        }

        private static void InvokeAwake(FactionManager manager)
        {
            var method = typeof(FactionManager).GetMethod(
                "Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, "FactionManager.Awake was not found by reflection.");
            method.Invoke(manager, null);
        }

        private static WantedSnapshot OneOfEverything(WantedTuning tuning)
        {
            var snapshot = new WantedSnapshot(tuning)
            {
                Cursor = 9001,
                LastNow = 123.25f,
                LedgerGapRecords = 5,
                GapEventEmitted = true,
                RejectedItems = 6,
                PerpCount = 1,
                GroupCount = 1,
                ReportCount = 1
            };

            // The key is deliberately wider than 32 bits: the payload stores it as a low/high int pair.
            snapshot.Perpetrators[0] = new WantedPerpSnapshot
            {
                Key = LargeKey,
                Heat = 37,
                Stars = 3,
                Phase = WantedPhase.Pursuit,
                KnownX = -12.5f,
                KnownZ = 44.25f,
                HasKnown = true,
                ArrivalAt = 9.5f,
                PackageStars = 4,
                Cars = 2,
                Officers = 6,
                ArmedResponse = true,
                Presence = (int)PolicePresence.Gone,
                SearchStart = 1.5f,
                SearchUntil = 2.5f,
                CooldownAt = 3.5f,
                CooldownEntryStars = 2,
                WaveAt = 4.5f,
                MemoryStars = 3,
                MemoryExpiry = 5.5f
            };

            snapshot.Groups[0] = new WantedGroupSnapshot
            {
                TargetKey = -1L,
                Crime = CrimeKind.Murder,
                VictimKey = long.MaxValue,
                LastActTime = 11.25f,
                ActCount = 3,
                StoredActs = 3,
                ExtraHeat = 15,
                ExtraApplied = 10,
                Reported = true,
                Closed = true,
                GraceActive = false,
                GraceUntil = 6.75f,
                HouseIdAtOpen = 42,
                ActIds = new[] { 101u, 202u, 303u }
            };

            snapshot.Reports[0] = new WantedReportSnapshot
            {
                Sequence = uint.MaxValue,
                ObserverKey = LargeKey,
                TargetKey = -LargeKey,
                Crime = CrimeKind.KillPolice,
                Path = ReportPath.Phone,
                GroupIndex = 2,
                CompleteAt = 8.5f,
                CrimeX = -3.5f,
                CrimeZ = 19.5f,
                Started = true
            };

            return snapshot;
        }
    }
}
