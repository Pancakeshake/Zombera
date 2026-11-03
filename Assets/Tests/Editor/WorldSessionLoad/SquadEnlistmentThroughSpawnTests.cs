// EditMode failing-first proof for the real owner method: PlayerSpawner's load/spawn squad sweep must not
// turn an unrecruited Survivor-role unit into a squad member.
//
// The owner is private static, so it is invoked by reflection. That is deliberate: the rule has to be
// testable at the place that makes the decision, without the test reaching through InitializeSquadControlSwap
// (which would also wire input controllers and a camera). The offline mirror in
// tools/offline-world/jobs-lab/tests/Offline/SquadEnlistmentTests.cs uses the extracted predicate signature
// because this Unity-bound method cannot run there.
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.Wanted.Host;

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    public sealed class SquadEnlistmentThroughSpawnTests
    {
        private static readonly MethodInfo EnsureSquadMemberMethod = typeof(PlayerSpawner).GetMethod(
            "EnsureSquadMemberForControllableUnit",
            BindingFlags.NonPublic | BindingFlags.Static);

        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            Assert.IsNotNull(
                EnsureSquadMemberMethod,
                "PlayerSpawner.EnsureSquadMemberForControllableUnit was not found; this test pins that owner.");
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = null;
        }

        [Test]
        public void SpawnSweep_DoesNotEnlistAnUnrecruitedSurvivorRoleUnit()
        {
            var unit = CreateUnit(UnitRole.Survivor);

            InvokeOwner(unit);

            Assert.IsNull(
                unit.GetComponent<SquadMember>(),
                "an unrecruited Survivor-role unit must not become a squad member through the load or spawn path");
        }

        [Test]
        public void SpawnSweep_StillEnlistsThePlayer()
        {
            var unit = CreateUnit(UnitRole.Player);

            InvokeOwner(unit);

            Assert.IsNotNull(unit.GetComponent<SquadMember>(), "the player still needs a SquadMember for the roster");
        }

        [Test]
        public void SpawnSweep_StillEnlistsAnExistingSquadMember()
        {
            var unit = CreateUnit(UnitRole.SquadMember);

            InvokeOwner(unit);

            Assert.IsNotNull(unit.GetComponent<SquadMember>(), "a recruited squad member must stay enlisted");
        }

        [Test]
        public void SpawnSweep_StillExcludesAPoliceOfficer()
        {
            var unit = CreateUnit(UnitRole.Survivor);
            _root.AddComponent<PoliceOfficerTag>();

            InvokeOwner(unit);

            Assert.IsNull(unit.GetComponent<SquadMember>(), "a police officer is never controllable squad");
        }

        [Test]
        public void SpawnSweep_DoesNotEnlistAnUnrelatedRole()
        {
            var unit = CreateUnit(UnitRole.Enemy);

            InvokeOwner(unit);

            Assert.IsNull(unit.GetComponent<SquadMember>(), "only player/recruited units are squad");
        }

        private Unit CreateUnit(UnitRole role)
        {
            _root = new GameObject("SquadEnlistmentThroughSpawnTests_Unit")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            var unit = _root.AddComponent<Unit>();
            unit.SetRole(role);
            return unit;
        }

        private static void InvokeOwner(Unit unit)
        {
            _ = EnsureSquadMemberMethod.Invoke(null, new object[] { unit });
        }
    }
}
