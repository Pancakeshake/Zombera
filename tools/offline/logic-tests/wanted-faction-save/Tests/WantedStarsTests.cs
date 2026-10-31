// WantedStars: the public wanted read seam. With no host every query answers "no wanted state"; the host
// can be replaced, and a stale host must not clear a newer registration.
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Wanted;
using Zombera.Wanted.Host;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class WantedStarsTests
    {
        private sealed class FakeReader : IWantedReader
        {
            public int Calls;

            public int Stars { get; set; }

            public int ShootOnSightStars { get; set; }

            public WantedStatus Status { get; set; }

            public bool HasStatus { get; set; }

            public StopResult? Applied { get; private set; }

            public int StarsFor(Unit unit)
            {
                Calls++;
                return Stars;
            }

            public bool TryGetStatus(Unit unit, out WantedStatus status)
            {
                Calls++;
                status = Status;
                return HasStatus;
            }

            public bool ApplyStopResult(Unit unit, in StopResult result)
            {
                Calls++;
                Applied = result;
                return true;
            }
        }

        [SetUp]
        public void SetUp() => PrivateAccess.InvokeStatic(typeof(WantedStars), "ResetStatics");

        [TearDown]
        public void TearDown() => PrivateAccess.InvokeStatic(typeof(WantedStars), "ResetStatics");

        [Test]
        public void WithNoHost_EveryQueryAnswersNoWantedState()
        {
            var unit = NewUnit();

            Assert.AreEqual(0, WantedStars.StarsFor(unit));
            Assert.IsFalse(WantedStars.TryGetStatus(unit, out var status));
            Assert.AreEqual(0, status.Stars);
            Assert.IsFalse(WantedStars.ApplyStopResult(unit, new StopResult { NewStars = 1 }));
        }

        [Test]
        public void WithNoHost_ShootOnSightFallsBackToTheDefaultTuning()
        {
            // WantedTuning: "Shoot on sight starts at 4 stars (PLAN 6.1)".
            Assert.AreEqual(4, WantedStars.ShootOnSightStars);
            Assert.AreEqual(4, WantedTuning.CreateDefault().OfficerShootOnSightStars);
        }

        [Test]
        public void WithAHost_QueriesDelegateToIt()
        {
            var reader = new FakeReader
            {
                Stars = 3,
                ShootOnSightStars = 5,
                HasStatus = true,
                Status = new WantedStatus { Stars = 3, Heat = 70 }
            };
            WantedStars.Register(reader);
            var unit = NewUnit();

            Assert.AreEqual(3, WantedStars.StarsFor(unit));
            Assert.AreEqual(5, WantedStars.ShootOnSightStars);
            Assert.IsTrue(WantedStars.TryGetStatus(unit, out var status));
            Assert.AreEqual(70, status.Heat);
        }

        [Test]
        public void WithAHost_NullUnitIsAnsweredWithoutCallingTheHost()
        {
            var reader = new FakeReader { Stars = 3, ShootOnSightStars = 5 };
            WantedStars.Register(reader);

            Assert.AreEqual(0, WantedStars.StarsFor(null));
            Assert.IsFalse(WantedStars.TryGetStatus(null, out _));
            Assert.IsFalse(WantedStars.ApplyStopResult(null, new StopResult()));
            Assert.AreEqual(0, reader.Calls);
        }

        [Test]
        public void ApplyStopResult_ForwardsTheResolvedOutcome()
        {
            var reader = new FakeReader();
            WantedStars.Register(reader);

            Assert.IsTrue(WantedStars.ApplyStopResult(NewUnit(), new StopResult { NewStars = 2, FineCash = 100 }));

            Assert.AreEqual(1, reader.Calls);
            Assert.IsTrue(reader.Applied.HasValue);
            Assert.AreEqual(2, reader.Applied.Value.NewStars);
            Assert.AreEqual(100, reader.Applied.Value.FineCash);
        }

        [Test]
        public void Register_ReplacesTheEarlierHost()
        {
            var first = new FakeReader { Stars = 1, ShootOnSightStars = 4 };
            var second = new FakeReader { Stars = 2, ShootOnSightStars = 3 };
            WantedStars.Register(first);
            WantedStars.Register(second);

            Assert.AreEqual(2, WantedStars.StarsFor(NewUnit()));
            Assert.AreEqual(3, WantedStars.ShootOnSightStars);
        }

        [Test]
        public void Unregister_StaleHostCannotClearANewerHost()
        {
            var first = new FakeReader { Stars = 1, ShootOnSightStars = 4 };
            var second = new FakeReader { Stars = 2, ShootOnSightStars = 3 };
            WantedStars.Register(first);
            WantedStars.Register(second);

            WantedStars.Unregister(first);

            Assert.AreEqual(2, WantedStars.StarsFor(NewUnit()));
        }

        [Test]
        public void Unregister_CurrentHostClearsTheSeam()
        {
            var reader = new FakeReader { Stars = 2, ShootOnSightStars = 3 };
            WantedStars.Register(reader);

            WantedStars.Unregister(reader);

            Assert.AreEqual(0, WantedStars.StarsFor(NewUnit()));
            Assert.AreEqual(4, WantedStars.ShootOnSightStars);
        }

        private static Unit NewUnit()
        {
            var host = new GameObject("wanted-stars-unit");
            return host.AddComponent<Unit>();
        }
    }
}
