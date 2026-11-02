using NUnit.Framework;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.LogicTests.DoorExit
{
    /// <summary>
    ///     Regression tests for leaving a house by its own exterior door. The measured case is house 10 of the
    ///     navmesh-fix probe: the unit stands inside, the click is south outside, door 2 is the only exterior door
    ///     and sits 4.5 m behind the unit, and the old ahead test therefore opens interior door 3 instead.
    /// </summary>
    public sealed class DoorExitRuleTests
    {
        private const int House = 10;
        private const float CornerRadius = 1.5f;

        private static readonly Vector3 Unit = new Vector3(9750f, 0f, 8028.91f);
        private static readonly Vector3 Target = new Vector3(9750f, 0f, 8012f);
        private static readonly Vector3 LastCorner = new Vector3(9750f, 0f, 8022.35f);

        [Test]
        public void UnitInside_ClickOutside_PicksTheExteriorDoorBehindIt()
        {
            var doors = MeasuredDoors();
            var corners = new[] { Unit, LastCorner };
            var order = Order(Target);

            var oldFound = HouseDoorPathFinder.TryFindClosedDoorOnPath(
                corners, corners.Length, doors, doors.Length, Unit, Target, CornerRadius, order, out var oldSlot);
            Assert.That(oldFound, Is.True);
            Assert.That(oldSlot, Is.EqualTo(3), "control: the old ahead rule cannot reach the front door");

            var found = TryFind(doors, corners, Unit, Target, order, true, false, House, out var slot);
            Assert.That(found, Is.True);
            Assert.That(slot, Is.EqualTo(2), "door 2 is the only exterior door and leads out");
        }

        [Test]
        public void TargetInsideTheSameHouse_KeepsTheOldChoice()
        {
            var targetInside = new Vector3(9750f, 0f, 8024f);
            var doors = MeasuredDoors();
            var corners = new[] { Unit, LastCorner };
            var order = Order(targetInside);

            Assert.That(HouseDoorPathFinder.TryFindClosedDoorOnPath(
                corners, corners.Length, doors, doors.Length, Unit, targetInside, CornerRadius, order,
                out var oldSlot), Is.True);
            Assert.That(oldSlot, Is.EqualTo(3));

            Assert.That(TryFind(doors, corners, Unit, targetInside, order, true, true, House, out var slot),
                Is.True);
            Assert.That(slot, Is.EqualTo(3), "an inside click must not activate the exterior-door branch");
        }

        [Test]
        public void UnitOutsideTheHouse_KeepsTheOldChoice()
        {
            var outsideUnit = new Vector3(9750f, 0f, 8020f);
            var outsideTarget = new Vector3(9750f, 0f, 8040f);
            var outsideCorner = new Vector3(9753f, 0f, 8020.5f);
            var corners = new[] { outsideUnit, outsideCorner };
            var doors = MeasuredDoors();
            var order = Order(outsideTarget);

            Assert.That(HouseDoorPathFinder.TryFindClosedDoorOnPath(
                corners, corners.Length, doors, doors.Length, outsideUnit, outsideTarget, CornerRadius, order,
                out var oldSlot), Is.True);
            Assert.That(oldSlot, Is.EqualTo(3));

            Assert.That(TryFind(doors, corners, outsideUnit, outsideTarget, order, false, false, House, out var slot),
                Is.True);
            Assert.That(slot, Is.EqualTo(3), "a unit outside the house gets no exterior-door bypass");
        }

        [Test]
        public void LockedExteriorDoor_IsNotChosen()
        {
            var doors = MeasuredDoors();
            doors[2].Locked = true;

            Assert.That(TryFind(doors, new[] { Unit, LastCorner }, Unit, Target, Order(Target),
                true, false, House, out var slot), Is.True);
            Assert.That(slot, Is.EqualTo(3));
        }

        [Test]
        public void ExteriorDoorAlreadyOpenedForThisOrder_IsNotChosen()
        {
            var doors = MeasuredDoors();
            var order = Order(Target);
            order.NoteDoorOpened(House, 2);

            Assert.That(TryFind(doors, new[] { Unit, LastCorner }, Unit, Target, order,
                true, false, House, out var slot), Is.True);
            Assert.That(slot, Is.EqualTo(3));
        }

        [Test]
        public void TwoExteriorDoors_TheNearestToTheLastCornerWins()
        {
            var doors = new[]
            {
                Door(0, 9745.5f, 8028.91f, false, new Vector3(1f, 0f, 0f)),
                Door(1, 9742.5f, 8022.91f, false, new Vector3(1f, 0f, 0f)),
                Door(2, 9747f, 8033.41f, true, new Vector3(0f, 0f, 1f)),
                Door(3, 9753f, 8024.41f, false, new Vector3(0f, 0f, 1f)),
                Door(4, 9748f, 8030f, true, new Vector3(0f, 0f, 1f)),
            };
            var corners = new[] { Unit, LastCorner };
            var order = Order(Target);

            Assert.That(HouseDoorPathFinder.TryFindClosedDoorOnPath(
                corners, corners.Length, doors, doors.Length, Unit, Target, CornerRadius, order,
                out var oldSlot), Is.True);
            Assert.That(oldSlot, Is.EqualTo(3));

            Assert.That(TryFind(doors, corners, Unit, Target, order, true, false, House, out var slot), Is.True);
            Assert.That(slot, Is.EqualTo(4), "door 4 is nearer the partial end than door 2");
        }

        [Test]
        public void ExteriorDoorComesFromThePlansOccupiedCellEdges()
        {
            var plan = HousePlanData.Create(5, 4, 1);
            for (var i = 0; i < plan.occupied.Length; i++) plan.occupied[i] = 1;

            Assert.That(HouseDoorExteriorRule.IsExteriorDoor(plan, DoorRecord(true, 3, 1)), Is.False);
            Assert.That(HouseDoorExteriorRule.IsExteriorDoor(plan, DoorRecord(true, 4, 3)), Is.False);
            Assert.That(HouseDoorExteriorRule.IsExteriorDoor(plan, DoorRecord(false, 0, 2)), Is.True);
            Assert.That(HouseDoorExteriorRule.IsExteriorDoor(plan, DoorRecord(false, 3, 0)), Is.False);
            Assert.That(HouseDoorExteriorRule.IsExteriorDoor(plan, DoorRecord(true, 0, 0)), Is.True,
                "a second boundary edge is exterior too, even though isFront marks only one door");
        }

        private static HouseDoorCandidate[] MeasuredDoors()
        {
            return new[]
            {
                Door(0, 9745.5f, 8028.91f, false, new Vector3(1f, 0f, 0f)),
                Door(1, 9742.5f, 8022.91f, false, new Vector3(1f, 0f, 0f)),
                Door(2, 9747f, 8033.41f, true, new Vector3(0f, 0f, 1f)),
                Door(3, 9753f, 8024.41f, false, new Vector3(0f, 0f, 1f)),
            };
        }

        private static HouseDoorCandidate Door(int doorIndex, float x, float z, bool exterior, Vector3 outward,
            bool open = false, bool locked = false, int storey = 0)
        {
            return new HouseDoorCandidate
            {
                HouseId = House,
                DoorIndex = doorIndex,
                Storey = storey,
                Center = new Vector3(x, 0f, z),
                Outward = outward,
                Open = open,
                Locked = locked,
                Exterior = exterior,
            };
        }

        private static HouseDoorRecord DoorRecord(bool vertical, int line, int span)
        {
            return new HouseDoorRecord
            {
                storey = 0,
                vertical = vertical,
                line = line,
                span = span,
            };
        }

        private static DoorAutoOpenOrder Order(Vector3 target)
        {
            var order = new DoorAutoOpenOrder();
            order.Begin(target);
            return order;
        }

        private static bool TryFind(HouseDoorCandidate[] doors, Vector3[] corners, Vector3 unit, Vector3 target,
            DoorAutoOpenOrder order, bool unitInside, bool targetInside, int houseId, out int slot)
        {
            return HouseDoorExteriorRule.TryFindDoor(
                corners, corners.Length, doors, doors.Length, unit, target, CornerRadius, order,
                unitInside, targetInside, houseId, out slot);
        }
    }
}
