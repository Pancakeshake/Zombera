// Pure tests for K3/K4/K6: exact old-key fallback, tolerance order, deterministic tie-break, idempotence, no-match
// retention, in-range/out-of-range record rewrites, lot/grid durability, the 20 m bound, and the version/backup rules.
// No Unity: the real linked sources are the same ones the game compiles.

using NUnit.Framework;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.Inventory;
using Zombera.World.Population;

namespace Zombera.HouseTests
{
    [TestFixture]
    public sealed class HomeKeyMigrationTests
    {
        private const string OldKey = "96863:306:79698|Residential_1_Bedroom_6x6_2";
        private const string NewKey = "lot:0123456789abcdef0123456789abcdef:0";

        private static HouseInstance HouseAt(string archetype = "Residential_1_Bedroom_6x6_2",
            string lotId = "", int slot = 0, string areaId = "", int areaOrdinal = -1)
        {
            return new HouseInstance
            {
                Position = new HouseSpawnPositionShim { x = 9686.35f, y = 30.6f, z = 7969.8f },
                ArchetypeKey = archetype,
                LotId = lotId,
                Slot = slot,
                AreaId = areaId,
                AreaOrdinal = areaOrdinal,
            };
        }

        private static HomeKeyCandidate Candidate(string key, string archetype, float x, float z) =>
            new(key, archetype, x, 30.6f, z);

        [Test]
        public void ExactOldKey_RegistersTheHouseWithoutARemap()
        {
            var store = new HouseOwnershipStore();
            store.SetPendingPlayerHome(OldKey);
            HomeKeyMigrationRules.TryParseLegacyKey(OldKey, out var x, out var y, out var z, out var archetype);

            var instance = HouseAt(archetype, NewKey.Substring(4, 32), 0);
            instance.Position = new HouseSpawnPositionShim { x = x, y = y, z = z };
            var durable = HouseOwnershipStore.BuildStableKey(instance);
            store.OnHouseRegistered(7, durable, HouseOwnershipStore.BuildLegacyKey(x, y, z, archetype));

            Assert.That(store.TryGetPlayerHome(out var houseId), Is.True);
            Assert.That(houseId, Is.EqualTo(7));
            Assert.That(store.TryGetPlayerHomeKey(out var key), Is.True);
            Assert.That(key, Is.EqualTo(durable), "the exact old-key match moves the home onto the durable key");
            Assert.That(store.MigratePlayerHome(OldKey, durable), Is.False, "no second remap after an exact match");
        }

        [Test]
        public void LotKey_SurvivesArchetypeAndPositionChange()
        {
            var before = HouseAt("Residential_1_Bedroom_6x6_2", "abc", 2);
            var after = HouseAt("Residential_2_Bedroom_8x8", "abc", 2);
            after.Position = new HouseSpawnPositionShim { x = -500f, y = 0f, z = 900f };

            Assert.That(HouseOwnershipStore.BuildStableKey(before), Is.EqualTo("lot:abc:2"));
            Assert.That(HouseOwnershipStore.BuildStableKey(after), Is.EqualTo("lot:abc:2"));
        }

        [Test]
        public void GridRule_UsesDistrictAndAreaOrdinal()
        {
            var grid = HouseAt("Commercial_Shop_6x4", string.Empty, 0, "deadbeef", 17);
            Assert.That(HouseOwnershipStore.BuildStableKey(grid), Is.EqualTo("grid:deadbeef:17"));
        }

        [Test]
        public void SameArchetype_BeatsANearerFamilyHouse()
        {
            var match = HomeKeyMigrationRules.Match(OldKey, new[]
            {
                Candidate("lot:family:0", "Residential_1_Bedroom_5x4_2", 9686.35f + 1f, 7969.8f),
                Candidate("lot:exact:0", "Residential_1_Bedroom_6x6_2", 9686.35f + 19f, 7969.8f),
            });

            Assert.That(match.Found, Is.True);
            Assert.That(match.NewKey, Is.EqualTo("lot:exact:0"));
            Assert.That(match.Tier, Is.EqualTo(HomeKeyMatchTier.SameArchetype));
        }

        [Test]
        public void SameFamily_BeatsANearerStranger()
        {
            var match = HomeKeyMigrationRules.Match(OldKey, new[]
            {
                Candidate("lot:stranger:0", "Commercial_Shop_6x4", 9686.35f + 1f, 7969.8f),
                Candidate("lot:family:0", "Residential_2_Bedroom_8x8", 9686.35f + 15f, 7969.8f),
            });

            Assert.That(match.NewKey, Is.EqualTo("lot:family:0"));
            Assert.That(match.Tier, Is.EqualTo(HomeKeyMatchTier.SameFamily));
        }

        [Test]
        public void NearerWins_WithinTheSameTier()
        {
            var match = HomeKeyMigrationRules.Match(OldKey, new[]
            {
                Candidate("lot:far:0", "Residential_1_Bedroom_6x6_2", 9686.35f + 10f, 7969.8f),
                Candidate("lot:near:0", "Residential_1_Bedroom_6x6_2", 9686.35f + 2f, 7969.8f),
            });

            Assert.That(match.NewKey, Is.EqualTo("lot:near:0"));
        }

        [Test]
        public void EqualDistance_TieBreaksByKeyNeverByLiveId()
        {
            var a = HomeKeyMigrationRules.Match(OldKey, new[]
            {
                Candidate("lot:b:0", "Residential_1_Bedroom_6x6_2", 9686.35f + 4f, 7969.8f),
                Candidate("lot:a:0", "Residential_1_Bedroom_6x6_2", 9686.35f - 4f, 7969.8f),
            });
            var b = HomeKeyMigrationRules.Match(OldKey, new[]
            {
                Candidate("lot:a:0", "Residential_1_Bedroom_6x6_2", 9686.35f - 4f, 7969.8f),
                Candidate("lot:b:0", "Residential_1_Bedroom_6x6_2", 9686.35f + 4f, 7969.8f),
            });

            Assert.That(a.NewKey, Is.EqualTo("lot:a:0"));
            Assert.That(b.NewKey, Is.EqualTo(a.NewKey), "input order must not decide the winner");
        }

        [Test]
        public void TwentyMetreBound_IsTheEligibilityEdge()
        {
            HomeKeyMigrationRules.TryParseLegacyKey(OldKey, out var x, out _, out var z, out _);
            var inside = HomeKeyMigrationRules.Match(OldKey, new[]
            {
                Candidate("lot:inside:0", "Residential_1_Bedroom_6x6_2", x + 19.99f, z),
            });
            var outside = HomeKeyMigrationRules.Match(OldKey, new[]
            {
                Candidate("lot:outside:0", "Residential_1_Bedroom_6x6_2", x + 20.01f, z),
            });

            Assert.That(inside.Found, Is.True);
            Assert.That(outside.Found, Is.False, "the named 20 m bound is exclusive past the edge");
            Assert.That(HomeKeyMigrationRules.MaxDistanceMeters, Is.EqualTo(20f));
        }

        [Test]
        public void NoMatch_KeepsTheOldKeyPending()
        {
            var store = new HouseOwnershipStore();
            store.SetPendingPlayerHome(OldKey);

            var match = HomeKeyMigrationRules.Match(OldKey, new HomeKeyCandidate[0]);
            Assert.That(match.Found, Is.False);
            Assert.That(store.MigratePlayerHome(OldKey, match.NewKey), Is.False);

            Assert.That(store.TryGetPlayerHomeKey(out var key), Is.True);
            Assert.That(key, Is.EqualTo(OldKey), "nothing is destroyed when no house matches");
        }

        [Test]
        public void Migration_IsIdempotent()
        {
            var store = new HouseOwnershipStore();
            store.SetPendingPlayerHome(OldKey);

            Assert.That(store.MigratePlayerHome(OldKey, NewKey), Is.True);
            Assert.That(store.MigratePlayerHome(OldKey, "lot:other:9"), Is.False);
            Assert.That(store.TryGetPlayerHomeKey(out var key), Is.True);
            Assert.That(key, Is.EqualTo(NewKey));
        }

        [Test]
        public void ContainerRewrite_InRangeKeepsPropIndex_OutOfRangeDrops()
        {
            var id = ContainerIds.House(OldKey, 3);

            var kept = HomeKeyMigrationRules.RewriteContainerId(id, OldKey, NewKey, 4, out var rewritten);
            Assert.That(kept, Is.EqualTo(HomeKeyRewrite.Rewritten));
            Assert.That(rewritten, Is.EqualTo(ContainerIds.House(NewKey, 3)));

            var dropped = HomeKeyMigrationRules.RewriteContainerId(id, OldKey, NewKey, 3, out var empty);
            Assert.That(dropped, Is.EqualTo(HomeKeyRewrite.Dropped));
            Assert.That(empty, Is.Empty);

            var foreign = HomeKeyMigrationRules.RewriteContainerId(
                ContainerIds.House("lot:other:0", 1), OldKey, NewKey, 4, out var untouched);
            Assert.That(foreign, Is.EqualTo(HomeKeyRewrite.Unchanged));
            Assert.That(untouched, Is.EqualTo(ContainerIds.House("lot:other:0", 1)));
        }

        [Test]
        public void DoorRange_ChecksBothEdges()
        {
            Assert.That(HomeKeyMigrationRules.DoorIndexInRange(0, 4), Is.True);
            Assert.That(HomeKeyMigrationRules.DoorIndexInRange(3, 4), Is.True);
            Assert.That(HomeKeyMigrationRules.DoorIndexInRange(4, 4), Is.False);
            Assert.That(HomeKeyMigrationRules.DoorIndexInRange(-1, 4), Is.False);
        }

        [Test]
        public void MalformedKeys_AreNotTreatedAsOldFormat()
        {
            Assert.That(HomeKeyMigrationRules.IsLegacyFormat(OldKey), Is.True);
            Assert.That(HomeKeyMigrationRules.IsLegacyFormat(NewKey), Is.False);
            Assert.That(HomeKeyMigrationRules.IsLegacyFormat("grid:abc:1"), Is.False);
            Assert.That(HomeKeyMigrationRules.IsLegacyFormat("96863:306|arch"), Is.True,
                "it has the old bar shape; parsing then rejects its 2-part position");
            Assert.That(HomeKeyMigrationRules.TryParseLegacyKey("96863:306|arch", out _, out _, out _, out _),
                Is.False);
        }

        [Test]
        public void OwnershipBlockVersion_IsFour()
        {
            Assert.That(HouseOwnershipSaveData.CurrentVersion, Is.EqualTo(4));
            var data = new HouseOwnershipSaveData();
            Assert.That(data.version, Is.EqualTo(4));
            Assert.That(data.migratedFrom, Is.Empty);
            Assert.That(data.migratedAt, Is.Empty);
        }

        [Test]
        public void PremigrationBackup_CopiesOnceAndNeverClobbers()
        {
            Assert.That(PremigrationBackupRules.Decide(true, true, false),
                Is.EqualTo(PremigrationBackupAction.Copy));
            Assert.That(PremigrationBackupRules.Decide(true, true, true),
                Is.EqualTo(PremigrationBackupAction.None), "an existing copy is never overwritten");
            Assert.That(PremigrationBackupRules.Decide(false, true, false),
                Is.EqualTo(PremigrationBackupAction.None));
            Assert.That(PremigrationBackupRules.Decide(true, false, false),
                Is.EqualTo(PremigrationBackupAction.None));
            Assert.That(PremigrationBackupRules.AfterCopy(false),
                Is.EqualTo(PremigrationBackupAction.RefuseWrite));
        }
    }
}
