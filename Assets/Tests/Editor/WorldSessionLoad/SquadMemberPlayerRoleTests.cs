#region

using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Systems;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     The player must still read as the player after the squad wiring has run.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS A TEST AND NOT A COMMENT. <c>PlayerSpawner.InitializeSquadControlSwap</c> adds a
    ///     <c>SquadMember</c> to the player root so the roster and control-swap have something to bind to, and the
    ///     demotion that attaches to it used to fire unconditionally. Those two facts together meant a spawned world
    ///     had ZERO units with <see cref="UnitRole.Player" />, which <c>StartupReadinessValidator</c> reported and
    ///     <c>GameManager</c> answered by tearing the loaded session down and reloading MainMenu - a fully loaded
    ///     world lost to a role bookkeeping fault. The rule is now one guard in
    ///     <c>SquadMember.ApplySquadMemberRoleTo</c> and it is exactly the kind of guard that gets removed as
    ///     "redundant", so it is pinned here.
    ///     <para>
    ///         THE TEST CALLS THE RULE DIRECTLY, NOT VIA AddComponent. <c>Awake</c> is driven by Unity and does not
    ///         run in Edit Mode, so adding the component and reading the role would observe nothing and pass
    ///         whichever way the rule was written - a test that cannot fail is worse than no test. That is why the
    ///         rule was extracted into a callable method; <c>Awake</c> is now a one-line call to it.
    ///     </para>
    /// </remarks>
    public sealed class SquadMemberPlayerRoleTests
    {
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = null;
        }

        private Unit CreateUnit(UnitRole role)
        {
            _root = new GameObject("unit-under-test");
            var unit = _root.AddComponent<Unit>();
            unit.SetRole(role);
            return unit;
        }

        [Test]
        public void Rule_DoesNotDemoteAnExistingPlayerUnit()
        {
            var unit = CreateUnit(UnitRole.Player);

            SquadMember.ApplySquadMemberRoleTo(unit);

            Assert.AreEqual(
                UnitRole.Player,
                unit.Role,
                "A SquadMember attached to the player must not overwrite UnitRole.Player - doing so aborts the session.");
        }

        [Test]
        public void Rule_StillDemotesANonPlayerUnit()
        {
            var unit = CreateUnit(UnitRole.Survivor);

            SquadMember.ApplySquadMemberRoleTo(unit);

            Assert.AreEqual(
                UnitRole.SquadMember,
                unit.Role,
                "A non-player unit carrying a SquadMember must still be demoted to UnitRole.SquadMember.");
        }

        [Test]
        public void Rule_IgnoresANullUnit()
        {
            // PlayerSpawner reaches this path with a possibly-null unit; it must not throw.
            Assert.DoesNotThrow(() => SquadMember.ApplySquadMemberRoleTo(null));
        }

        [Test]
        public void Rule_KeepsPlayerRoleRegardlessOfHowTheUnitGotIt()
        {
            // The role can arrive from the prefab's serialized default rather than from SetRole, which is exactly
            // what happens to the reused scene Unit that PlayerSpawner adopts. The guard must not care how.
            _root = new GameObject("player-prefab-clone");
            var unit = _root.AddComponent<Unit>();
            Assert.AreEqual(UnitRole.Player, unit.Role, "Precondition: Unit's serialized default role is Player.");

            SquadMember.ApplySquadMemberRoleTo(unit);

            Assert.AreEqual(UnitRole.Player, unit.Role, "The prefab default role must be preserved on the player.");
        }
    }
}
