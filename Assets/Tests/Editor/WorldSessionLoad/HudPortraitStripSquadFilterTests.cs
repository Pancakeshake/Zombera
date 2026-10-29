#region

using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.UI;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     The squad portrait roster admits the player and recruited squad members only - never an unrecruited
    ///     survivor - and the strip is told when a unit changes role.
    /// </summary>
    /// <remarks>
    ///     THE TEST NPC FROM <c>Survivor.prefab</c> IS THE REGRESSION. <c>SurvivorController.Awake</c> gives every
    ///     spawned survivor <see cref="UnitRole.Survivor" />, and only recruitment promotes it to
    ///     <see cref="UnitRole.SquadMember" />. The strip used to admit Survivor directly, so an NPC that had never
    ///     been recruited appeared in the player's portrait row.
    /// </remarks>
    public sealed class HudPortraitStripSquadFilterTests
    {
        private readonly List<Unit> _roleChangedUnits = new();
        private GameObject _unitObject;
        private Unit _unit;

        [SetUp]
        public void SetUp()
        {
            _roleChangedUnits.Clear();
            Unit.RoleChanged += HandleRoleChanged;

            // HideAndDontSave keeps the probe unit out of the open scene and out of any save.
            _unitObject = new GameObject("HudPortraitStripSquadFilterTests_Unit")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            _unit = _unitObject.AddComponent<Unit>();
        }

        [TearDown]
        public void TearDown()
        {
            Unit.RoleChanged -= HandleRoleChanged;
            _roleChangedUnits.Clear();

            if (_unitObject != null)
                UnityEngine.Object.DestroyImmediate(_unitObject);
        }

        [Test]
        public void BelongsOnSquadRoster_AdmitsPlayerAndSquadMemberOnly()
        {
            Assert.IsFalse(SquadPortraitStrip.BelongsOnSquadRoster(UnitRole.Survivor),
                "an unrecruited survivor is not the player's squad");
            Assert.IsTrue(SquadPortraitStrip.BelongsOnSquadRoster(UnitRole.SquadMember),
                "a recruited survivor must be on the roster");
            Assert.IsTrue(SquadPortraitStrip.BelongsOnSquadRoster(UnitRole.Player),
                "the player must be on the roster");

            foreach (UnitRole role in Enum.GetValues(typeof(UnitRole)))
            {
                var expected = role is UnitRole.Player or UnitRole.SquadMember;
                Assert.AreEqual(expected, SquadPortraitStrip.BelongsOnSquadRoster(role),
                    role + " should " + (expected ? "" : "not ") + "belong on the squad roster");
            }
        }

        [Test]
        public void RoleChanged_FiresOnlyWhenTheRoleActuallyChanges()
        {
            _unit.SetRole(UnitRole.Survivor);

            Assert.AreEqual(1, _roleChangedUnits.Count,
                "the Player -> Survivor change must raise RoleChanged");
            Assert.AreSame(_unit, _roleChangedUnits[0]);
            Assert.IsFalse(SquadPortraitStrip.BelongsOnSquadRoster(_unit.Role));

            _unit.SetRole(UnitRole.SquadMember);

            Assert.AreEqual(2, _roleChangedUnits.Count,
                "the Survivor -> SquadMember change must raise RoleChanged");
            Assert.AreSame(_unit, _roleChangedUnits[1]);
            Assert.IsTrue(SquadPortraitStrip.BelongsOnSquadRoster(_unit.Role));

            _unit.SetRole(UnitRole.SquadMember);

            Assert.AreEqual(2, _roleChangedUnits.Count,
                "setting the same role again must not raise RoleChanged");
        }

        private void HandleRoleChanged(Unit unit)
        {
            _roleChangedUnits.Add(unit);
        }
    }
}
