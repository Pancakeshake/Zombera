// ForceAttackMarkedTargetTests.cs
// PlayerInputController.ResolveMarkedOrderTarget runs on the real objects: a squad member whose marked target was
// destroyed must read as no target, or the Update that refreshes force-attack intents throws every frame.
// Run both ways: without the UnitCombat.MarkedTarget guard the destroyed-mark tests fail, the other two pass.
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Systems;

namespace Zombera.Tests.DirectControl
{
    [TestFixture]
    public sealed class ForceAttackMarkedTargetTests
    {
        private GameObject _attacker;
        private GameObject _target;
        private SquadMember _member;
        private UnitCombat _combat;

        [SetUp]
        public void SetUp()
        {
            _attacker = NewHidden("ForceAttackAttacker");
            _member = _attacker.AddComponent<SquadMember>();
            _combat = _attacker.AddComponent<UnitCombat>();
            var field = typeof(SquadMember).GetField("unitCombat", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "SquadMember.unitCombat was not found by reflection.");
            field.SetValue(_member, _combat);

            _target = NewHidden("ForceAttackTarget");
            _target.AddComponent<Unit>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_attacker != null) Object.DestroyImmediate(_attacker);
            if (_target != null) Object.DestroyImmediate(_target);
        }

        [Test]
        public void LiveMarkedTarget_ResolvesToItsUnit()
        {
            _combat.SetMarkedTarget(_target.GetComponent<UnitHealth>());

            Assert.AreSame(_target.GetComponent<Unit>(), Resolve());
        }

        [Test]
        public void DestroyedMarkedTarget_ResolvesToNoUnit()
        {
            _combat.SetMarkedTarget(_target.GetComponent<UnitHealth>());
            Object.DestroyImmediate(_target);

            Assert.IsTrue(Resolve() == null);
        }

        [Test]
        public void NoMarkedTarget_ResolvesToNoUnit()
        {
            Assert.IsTrue(Resolve() == null);
        }

        [Test]
        public void DestroyedMarkedTarget_ReadsAsNoTargetFromTheGetter()
        {
            _combat.SetMarkedTarget(_target.GetComponent<UnitHealth>());
            Object.DestroyImmediate(_target);

            // A reference comparison on the interface: Unity's overloaded == does not apply here.
            Assert.IsTrue(_combat.MarkedTarget is null);
        }

        [Test]
        public void DestroyedMarkedTarget_IsNotChosen()
        {
            _combat.SetMarkedTarget(_target.GetComponent<UnitHealth>());
            Object.DestroyImmediate(_target);

            Assert.IsTrue(_combat.ChooseTarget(new List<IDamageable>()) is null);
        }

        // The route that threw 1586 times: the refresh loop must survive a destroyed mark, drop that member's
        // intent, and still reach the next member, because a throw here ends PlayerInputController.Update.
        [Test]
        public void SquadRefresh_DestroyedMark_ClearsThatIntentAndReachesTheNextMember()
        {
            var host = NewHidden("ForceAttackRoute");
            var other = NewHidden("ForceAttackOtherMember");
            var otherTarget = NewHidden("ForceAttackOtherTarget");
            try
            {
                var marker = NewOrderedMember(_attacker, _target.GetComponent<UnitHealth>());
                var liveTarget = otherTarget.AddComponent<Unit>();
                var next = NewOrderedMember(other, otherTarget.GetComponent<UnitHealth>());
                ForceAttackIntents.Grant(marker.Unit, liveTarget);
                ForceAttackIntents.Grant(next.Unit, liveTarget);
                Object.DestroyImmediate(_target);

                var input = BuildInput(host, marker, next);
                Refresh(input);

                Assert.IsFalse(ForceAttackIntents.Has(marker.Unit, liveTarget), "The destroyed mark must end the intent.");
                Assert.IsTrue(ForceAttackIntents.Has(next.Unit, liveTarget), "The next member must still be refreshed.");
            }
            finally
            {
                ForceAttackIntents.ClearAll();
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(other);
                Object.DestroyImmediate(otherTarget);
            }
        }

        private static SquadMember NewOrderedMember(GameObject gameObject, UnitHealth mark)
        {
            var unit = GetOrAdd<Unit>(gameObject);
            var member = GetOrAdd<SquadMember>(gameObject);
            var combat = gameObject.GetComponent<UnitCombat>();
            SetField(typeof(SquadMember), member, "unit", unit);
            SetField(typeof(SquadMember), member, "unitCombat", combat);
            combat.SetMarkedTarget(mark);
            return member;
        }

        private static T GetOrAdd<T>(GameObject gameObject) where T : Component
        {
            var existing = gameObject.GetComponent<T>();
            return existing != null ? existing : gameObject.AddComponent<T>();
        }

        private static PlayerInputController BuildInput(GameObject host, params SquadMember[] members)
        {
            var squad = host.AddComponent<SquadManager>();
            foreach (var member in members) squad.RegisterMember(member);
            var input = host.AddComponent<PlayerInputController>();
            SetField(typeof(PlayerInputController), input, "squadManager", squad);
            return input;
        }

        private static void Refresh(PlayerInputController input)
        {
            var method = typeof(PlayerInputController).GetMethod(
                "RefreshSquadForceAttackIntents", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, "RefreshSquadForceAttackIntents was not found by reflection.");
            method.Invoke(input, null);
        }

        private static void SetField(System.Type type, object instance, string name, object value)
        {
            var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, type.Name + "." + name + " was not found by reflection.");
            field.SetValue(instance, value);
        }

        private Unit Resolve()
        {
            var method = typeof(PlayerInputController).GetMethod(
                "ResolveMarkedOrderTarget", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(method, "ResolveMarkedOrderTarget was not found by reflection.");
            return (Unit)method.Invoke(null, new object[] { _member });
        }

        private static GameObject NewHidden(string name)
        {
            return new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
        }
    }
}
