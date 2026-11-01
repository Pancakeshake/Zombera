// Member-level move-order rules. UNITY_EDITOR-gated because SquadMember is a MonoBehaviour and the
// offline JobsCore project links this folder without UnityEngine or the gameplay assembly.
#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Jobs
{
    public sealed class SquadMoveOrderLatchTests
    {
        private GameObject _root;
        private SquadMember _member;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("squad-move-order-latch");
            _member = _root.AddComponent<SquadMember>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = null;
            _member = null;
        }

        [Test]
        public void MoveCommandBeginsTheLatch()
        {
            _member.SetCommandState(SquadCommandType.Move);

            Assert.IsTrue(_member.IsMoveOrderInFlight);
        }

        [Test]
        public void FollowCommandNeverBeginsTheLatch()
        {
            _member.SetCommandState(SquadCommandType.Follow);

            Assert.IsFalse(_member.IsMoveOrderInFlight);
        }

        [TestCase(SquadCommandType.Attack)]
        [TestCase(SquadCommandType.HoldPosition)]
        [TestCase(SquadCommandType.Follow)]
        [TestCase(SquadCommandType.Defend)]
        public void AnyNonMoveCommandCancelsTheLatch(SquadCommandType commandType)
        {
            _member.SetCommandState(SquadCommandType.Move);

            _member.SetCommandState(commandType);

            Assert.IsFalse(_member.IsMoveOrderInFlight);
        }

        [Test]
        public void ClearCommandStateCancelsTheLatch()
        {
            _member.SetCommandState(SquadCommandType.Move);

            _member.ClearCommandState();

            Assert.IsFalse(_member.IsMoveOrderInFlight);
        }

        [Test]
        public void AnArrivedMoveReleasesTheLatchAfterOneStationarySecond()
        {
            _member.SetCommandState(SquadCommandType.Move);
            var issuedAt = Time.time;
            _member.TickMoveOrderInFlight(issuedAt, true);

            _member.TickMoveOrderInFlight(issuedAt + MoveOrderLatch.StationarySeconds, false);

            Assert.IsFalse(_member.IsMoveOrderInFlight);
        }

        [Test]
        public void ADeadMemberReportsNoMoveOrder()
        {
            var health = _root.AddComponent<UnitHealth>();
            _member.RefreshReferences();
            _member.SetCommandState(SquadCommandType.Move);
            Assert.IsTrue(_member.IsMoveOrderInFlight, "precondition: the order is in flight");

            health.Die();

            Assert.IsFalse(_member.IsMoveOrderInFlight);
        }
    }
}
#endif
