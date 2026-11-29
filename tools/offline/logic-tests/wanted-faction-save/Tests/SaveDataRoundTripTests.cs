// Save DTO round trips through the JsonUtility stand-in. These pin the fields a save file must carry and
// the version-gap behaviour the DTO comments state (house doors v2, barricades v3, legacy job version 0).
using NUnit.Framework;
using Zombera.Characters.Work;
using Zombera.Core;
using Zombera.Factions;
using Zombera.Jobs;
using UnityEngine;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class SaveDataRoundTripTests
    {
        private const long LargeKey = 0x0123456789ABCDEF;

        [Test]
        public void HouseOwnership_RoundTripKeepsHomeKeyAndOpenings()
        {
            var save = new HouseOwnershipSaveData
            {
                version = HouseOwnershipSaveData.CurrentVersion,
                playerHomeKey = "house.trailer.1"
            };
            save.doors.Add(new HouseDoorSaveEntry { houseKey = "house.trailer.1", doorIndex = 2, open = true });
            save.barricades.Add(new HouseDoorSaveEntry { houseKey = "house.trailer.1", doorIndex = 1, open = true });

            var copy = JsonUtilityStandIn.RoundTrip(save);

            Assert.AreEqual(HouseOwnershipSaveData.CurrentVersion, copy.version);
            Assert.AreEqual("house.trailer.1", copy.playerHomeKey);
            Assert.AreEqual(1, copy.doors.Count);
            Assert.AreEqual("house.trailer.1", copy.doors[0].houseKey);
            Assert.AreEqual(2, copy.doors[0].doorIndex);
            Assert.IsTrue(copy.doors[0].open);
            Assert.AreEqual(1, copy.barricades.Count);
            Assert.AreEqual(1, copy.barricades[0].doorIndex);
        }

        [Test]
        public void HouseOwnership_V3LoadsWithoutRemapAndV4KeepsRemap()
        {
            var v3 = JsonUtilityStandIn.RoundTrip(new HouseOwnershipSaveData { version = 3, playerHomeKey = "house.trailer.1" });
            Assert.AreEqual(3, v3.version);
            Assert.AreEqual(string.Empty, v3.migratedFrom);
            Assert.AreEqual(string.Empty, v3.migratedAt);

            var v4 = JsonUtilityStandIn.RoundTrip(new HouseOwnershipSaveData
            {
                playerHomeKey = "house.new.1", migratedFrom = "house.trailer.1", migratedAt = "2026-11-29T00:00:00Z"
            });
            Assert.AreEqual("house.trailer.1", v4.migratedFrom);
            Assert.AreEqual("2026-11-29T00:00:00Z", v4.migratedAt);
        }

        [Test]
        public void HouseOwnership_CurrentVersionHasDoorsAndBarricades()
        {
            var save = new HouseOwnershipSaveData();

            Assert.AreEqual(4, save.version);
            Assert.IsFalse(save.IsLegacyWithoutDoors);
            Assert.IsFalse(save.IsLegacyWithoutBarricades);
        }

        // Header comment: v1 had only playerHomeKey (no doors), v3 adds barricades (so v2 has doors, no barricades).
        [TestCase(1, true, true)]
        [TestCase(2, false, true)]
        [TestCase(3, false, false)]
        [TestCase(4, false, false)]
        public void HouseOwnership_LegacyFlagsDescribeTheVersionGaps(int version, bool withoutDoors,
            bool withoutBarricades)
        {
            var save = new HouseOwnershipSaveData { version = version };

            Assert.AreEqual(withoutDoors, save.IsLegacyWithoutDoors);
            Assert.AreEqual(withoutBarricades, save.IsLegacyWithoutBarricades);
        }

        [Test]
        public void HouseOwnership_TryGetPlayerHomeKey_HandlesNullAndEmpty()
        {
            Assert.IsFalse(new HouseOwnershipSaveData { playerHomeKey = null }.TryGetPlayerHomeKey(out var missing));
            Assert.AreEqual(string.Empty, missing);
            Assert.IsFalse(new HouseOwnershipSaveData { playerHomeKey = string.Empty }.TryGetPlayerHomeKey(out _));

            Assert.IsTrue(new HouseOwnershipSaveData { playerHomeKey = "house.a" }.TryGetPlayerHomeKey(out var found));
            Assert.AreEqual("house.a", found);
        }

        [Test]
        public void Crafting_RoundTripKeepsEveryQueueEntryField()
        {
            var save = new CraftingSaveData();
            save.queueEntries.Add(new CraftingQueueEntrySaveData
            {
                queueEntryId = "queue.1",
                recipeId = "bandage",
                quantityRemaining = 2,
                totalQuantity = 5,
                crafterUnitId = "unit.9",
                stationId = "station.bench",
                startedAtGameTime = 123456789.125,
                progressSeconds = 3.5f,
                perItemDurationSeconds = 12.25f,
                status = 2
            });

            var copy = JsonUtilityStandIn.RoundTrip(save);

            Assert.AreEqual(1, copy.queueEntries.Count);
            var entry = copy.queueEntries[0];
            Assert.AreEqual("queue.1", entry.queueEntryId);
            Assert.AreEqual("bandage", entry.recipeId);
            Assert.AreEqual(2, entry.quantityRemaining);
            Assert.AreEqual(5, entry.totalQuantity);
            Assert.AreEqual("unit.9", entry.crafterUnitId);
            Assert.AreEqual("station.bench", entry.stationId);
            Assert.AreEqual(123456789.125, entry.startedAtGameTime);
            Assert.AreEqual(3.5f, entry.progressSeconds, 0.0001f);
            Assert.AreEqual(12.25f, entry.perItemDurationSeconds, 0.0001f);
            Assert.AreEqual(2, entry.status);
        }

        [Test]
        public void Crafting_RoundTripKeepsAnEmptyQueueNonNull()
        {
            var copy = JsonUtilityStandIn.RoundTrip(new CraftingSaveData());

            Assert.IsNotNull(copy.queueEntries);
            Assert.AreEqual(0, copy.queueEntries.Count);
        }

        [Test]
        public void FactionSystem_RoundTripKeepsStandingRowsExactly()
        {
            var save = new FactionSystemSaveData { hasData = true };
            save.standings.Add(new FactionStandingState
            {
                factionId = FactionIds.BanditRaiders,
                standingValue = -60,
                diplomacyState = FactionDiplomacyState.Hostile,
                discovered = true,
                lastKnownRegionId = "region.north",
                lastInteractionSummary = "ambush"
            });
            save.standings.Add(new FactionStandingState
            {
                factionId = FactionIds.LawPolice,
                standingValue = 15,
                diplomacyState = FactionDiplomacyState.Neutral,
                discovered = false
            });

            var copy = JsonUtilityStandIn.RoundTrip(save);

            Assert.IsTrue(copy.hasData);
            Assert.AreEqual(2, copy.standings.Count);

            var bandit = copy.standings[0];
            Assert.AreEqual(FactionIds.BanditRaiders, bandit.factionId);
            Assert.AreEqual(-60, bandit.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Hostile, bandit.diplomacyState);
            Assert.IsTrue(bandit.discovered);
            Assert.AreEqual("region.north", bandit.lastKnownRegionId);
            Assert.AreEqual("ambush", bandit.lastInteractionSummary);

            Assert.AreEqual(FactionIds.LawPolice, copy.standings[1].factionId);
            Assert.AreEqual(15, copy.standings[1].standingValue);
            Assert.IsFalse(copy.standings[1].discovered);
        }

        [Test]
        public void FactionSystem_MissingKeys_LoadAsNoDataWithAnEmptyList()
        {
            var copy = JsonUtilityStandIn.Deserialize<FactionSystemSaveData>(new JsonObject());

            Assert.IsFalse(copy.hasData);
            Assert.IsNotNull(copy.standings);
            Assert.AreEqual(0, copy.standings.Count);
        }

        [Test]
        public void JobSystem_RoundTripKeepsFlagsProfilesAndBoard()
        {
            var save = new JobSystemSaveData { hasData = true, manualPrioritiesEnabled = false, version = 1 };
            save.memberProfiles.Add(new WorkAssignmentProfile
            {
                memberId = "member.a",
                lootingPriority = 9,
                miningPriority = 1,
                buildingPriority = 3,
                guardingPriority = 5,
                cookingPriority = 7,
                craftingPriority = 2
            });
            save.board = new JobBoardSaveData
            {
                nextJobId = long.MaxValue - 5,
                posture = ThreatPosture.Alert,
                postureLastRaiseHour = 21.5f,
                quietHours = true
            };
            save.board.jobs.Add(new JobSaveEntry
            {
                id = -7,
                typeId = "build",
                columnId = JobColumns.Construct,
                ownerKey = LargeKey,
                progress01 = 0.25f,
                state = JobState.InProgress,
                posX = 1.5f,
                posZ = 2.5f,
                rectX = 3.5f,
                rectZ = 4.5f,
                radius = 5.5f,
                workAmount = 6.5f,
                skillKey = "engineering",
                minLevel = 2,
                requiredItems = new[] { "wood", "nail" },
                stationId = "station.bench",
                maxWorkers = 3,
                noise = NoiseClass.Loud,
                outdoor = true,
                repeat = false,
                handlerAwardsXp = true,
                priorityBias = -2
            });
            var schedule = new int[DaySchedule.HourCount];
            for (var i = 0; i < schedule.Length; i++) schedule[i] = i;
            save.board.profiles.Add(new MemberProfileSaveEntry
            {
                saveKey = "member.a",
                priorities = new[] { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0 },
                playerSetMask = 0x3FF,
                mode = PriorityMode.Simple,
                leash = RangeLeash.Anywhere,
                schedule = schedule,
                fatigue = 0.5f,
                lastPreset = JobPreset.Custom
            });

            var copy = JsonUtilityStandIn.RoundTrip(save);

            Assert.IsTrue(copy.hasData);
            Assert.IsFalse(copy.manualPrioritiesEnabled);
            Assert.AreEqual(1, copy.version);
            Assert.AreEqual(1, copy.memberProfiles.Count);
            Assert.AreEqual("member.a", copy.memberProfiles[0].memberId);
            Assert.AreEqual(9, copy.memberProfiles[0].lootingPriority);
            Assert.AreEqual(2, copy.memberProfiles[0].craftingPriority);

            Assert.IsNotNull(copy.board);
            Assert.AreEqual(long.MaxValue - 5, copy.board.nextJobId);
            Assert.AreEqual(ThreatPosture.Alert, copy.board.posture);
            Assert.AreEqual(21.5f, copy.board.postureLastRaiseHour, 0.0001f);
            Assert.IsTrue(copy.board.quietHours);
            Assert.AreEqual(1, copy.board.jobs.Count);

            var job = copy.board.jobs[0];
            Assert.AreEqual(-7, job.id);
            Assert.AreEqual("build", job.typeId);
            Assert.AreEqual(JobColumns.Construct, job.columnId);
            Assert.AreEqual(LargeKey, job.ownerKey);
            Assert.AreEqual(JobState.InProgress, job.state);
            Assert.AreEqual(NoiseClass.Loud, job.noise);
            CollectionAssert.AreEqual(new[] { "wood", "nail" }, job.requiredItems);
            Assert.AreEqual(-2, job.priorityBias);

            var profile = copy.board.profiles[0];
            CollectionAssert.AreEqual(new[] { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0 }, profile.priorities);
            CollectionAssert.AreEqual(schedule, profile.schedule);
            Assert.AreEqual(PriorityMode.Simple, profile.mode);
            Assert.AreEqual(RangeLeash.Anywhere, profile.leash);
            Assert.AreEqual(JobPreset.Custom, profile.lastPreset);
            Assert.AreEqual(0.5f, profile.fatigue, 0.0001f);
        }

        // JobSystemSaveData: "0/absent = legacy 1-9 rows plus memberProfiles"; manualPrioritiesEnabled defaults on.
        [Test]
        public void JobSystem_MissingKeys_LoadAsLegacyWithManualPrioritiesOn()
        {
            var copy = JsonUtilityStandIn.Deserialize<JobSystemSaveData>(new JsonObject());

            Assert.IsFalse(copy.hasData);
            Assert.IsTrue(copy.manualPrioritiesEnabled);
            Assert.AreEqual(0, copy.version);
            Assert.IsNotNull(copy.memberProfiles);
            Assert.AreEqual(0, copy.memberProfiles.Count);
            Assert.IsNull(copy.board);
        }

        [Test]
        public void Player_RoundTripKeepsTransformStatsEquipmentWeaponAndFormation()
        {
            var save = new PlayerSaveData
            {
                position = new Vector3(1.5f, -2.5f, 3.5f),
                rotation = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f),
                health = 72.5f,
                appearanceProfileJson = "{\"seed\":7}"
            };
            save.stats.hasSkillProgressionData = true;
            save.stats.stamina = 55.5f;
            save.stats.strength = 4;
            save.stats.strengthXp = 12.5f;
            save.stats.engineering = 6;
            save.stats.engineeringXp = 1.25f;
            save.stats.driving = 3;
            save.stats.drivingXp = 0.75f;
            save.stats.thieving = 2;
            save.stats.thievingXp = 0.5f;
            save.stats.takedown = 1;
            save.stats.takedownXp = 0.25f;
            save.equipment.Add(new EquipmentSaveData { slot = 2, itemInstanceId = "iid.1", itemId = "rifle" });
            save.weaponRuntime.equippedWeaponId = "rifle";
            save.weaponRuntime.currentAmmo = 17;
            save.weaponRuntime.activeMode = "Auto";
            save.weaponRuntime.reloadProgress = 0.5f;
            save.weaponRuntime.reserves.Add(new WeaponReserveSaveEntry { weaponId = "rifle", rounds = 90 });
            save.formation.hasData = true;
            save.formation.activeFormation = 1;
            save.formation.slotSpacing = 2.5f;
            save.formation.depthSpacing = 3.5f;
            save.formation.lateralBias = 0.5f;
            save.formation.depthBias = 1.5f;
            save.formation.applyToWholeSquad = false;

            var copy = JsonUtilityStandIn.RoundTrip(save);

            Assert.AreEqual(1.5f, copy.position.x, 0.0001f);
            Assert.AreEqual(-2.5f, copy.position.y, 0.0001f);
            Assert.AreEqual(3.5f, copy.position.z, 0.0001f);
            Assert.AreEqual(0.9f, copy.rotation.w, 0.0001f);
            Assert.AreEqual(72.5f, copy.health, 0.0001f);
            Assert.AreEqual("{\"seed\":7}", copy.appearanceProfileJson);

            Assert.IsTrue(copy.stats.hasSkillProgressionData);
            Assert.AreEqual(55.5f, copy.stats.stamina, 0.0001f);
            Assert.AreEqual(4, copy.stats.strength);
            Assert.AreEqual(12.5f, copy.stats.strengthXp, 0.0001f);
            Assert.AreEqual(6, copy.stats.engineering);
            Assert.AreEqual(1.25f, copy.stats.engineeringXp, 0.0001f);
            Assert.AreEqual(3, copy.stats.driving);
            Assert.AreEqual(0.75f, copy.stats.drivingXp, 0.0001f);
            Assert.AreEqual(2, copy.stats.thieving);
            Assert.AreEqual(1, copy.stats.takedown);

            Assert.AreEqual(1, copy.equipment.Count);
            Assert.AreEqual(2, copy.equipment[0].slot);
            Assert.AreEqual("iid.1", copy.equipment[0].itemInstanceId);
            Assert.AreEqual("rifle", copy.equipment[0].itemId);

            Assert.AreEqual("rifle", copy.weaponRuntime.equippedWeaponId);
            Assert.AreEqual(17, copy.weaponRuntime.currentAmmo);
            Assert.AreEqual("Auto", copy.weaponRuntime.activeMode);
            Assert.AreEqual(0.5f, copy.weaponRuntime.reloadProgress, 0.0001f);
            Assert.AreEqual(1, copy.weaponRuntime.reserves.Count);
            Assert.AreEqual(90, copy.weaponRuntime.reserves[0].rounds);

            Assert.IsTrue(copy.formation.hasData);
            Assert.AreEqual(1, copy.formation.activeFormation);
            Assert.AreEqual(2.5f, copy.formation.slotSpacing, 0.0001f);
            Assert.AreEqual(3.5f, copy.formation.depthSpacing, 0.0001f);
            Assert.AreEqual(0.5f, copy.formation.lateralBias, 0.0001f);
            Assert.AreEqual(1.5f, copy.formation.depthBias, 0.0001f);
            Assert.IsFalse(copy.formation.applyToWholeSquad);
        }

        [Test]
        public void Player_MissingKeys_LeaveNestedDefaultsNonNull()
        {
            var copy = JsonUtilityStandIn.Deserialize<PlayerSaveData>(new JsonObject());

            Assert.IsNotNull(copy.stats);
            Assert.IsNotNull(copy.equipment);
            Assert.IsNotNull(copy.weaponRuntime);
            Assert.IsNotNull(copy.formation);
            Assert.AreEqual(0, copy.stats.driving);
            Assert.AreEqual(1.4f, copy.formation.slotSpacing, 0.0001f);
            Assert.IsTrue(copy.formation.applyToWholeSquad);
        }
    }
}
