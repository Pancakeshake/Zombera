// Scope: pure hover/proximity ranking - the resolver's decisions without Physics or a scene.
using NUnit.Framework;
using Zombera.Interaction;

namespace Zombera.Tests.Interaction
{
    public sealed class InteractionRankingTests
    {
        private static InteractionHitInfo Hit(int source, float distance, bool trigger, bool cutAway)
        {
            return new InteractionHitInfo(source, source, distance, trigger, cutAway);
        }

        [Test]
        public void SolidHitBlocksEveryClaimBehindIt()
        {
            var hits = new[] { Hit(0, 1f, false, false), Hit(1, 2f, true, false), Hit(2, 3f, true, false) };
            var claims = new[] { new InteractionClaimInfo(2, 300) };

            Assert.AreEqual(-1, InteractionRanking.PickHoverClaim(hits, 3, claims, 1),
                "the wall at 1m must hide the claimed trigger at 3m");
        }

        [Test]
        public void BlockerItselfCanBeClaimedAndCloserClaimsStillWin()
        {
            var hits = new[] { Hit(0, 1f, true, false), Hit(1, 2f, false, false), Hit(2, 3f, true, false) };

            var doorClaim = new[] { new InteractionClaimInfo(1, 300) };
            Assert.AreEqual(0, InteractionRanking.PickHoverClaim(hits, 3, doorClaim, 1));

            var nearClaim = new[] { new InteractionClaimInfo(1, 300), new InteractionClaimInfo(0, 300) };
            var chosen = InteractionRanking.PickHoverClaim(hits, 3, nearClaim, 2);
            Assert.AreEqual(1, chosen, "claim 1 sits on the nearer hit 0");
            Assert.AreEqual(0, nearClaim[chosen].HitIndex, "the nearest claimed hit wins");
        }

        [Test]
        public void CutAwayHitIsSkippedAndDoesNotBlock()
        {
            var hits = new[] { Hit(0, 1f, false, true), Hit(1, 2f, true, false) };
            var claims = new[] { new InteractionClaimInfo(0, 400), new InteractionClaimInfo(1, 300) };

            var chosen = InteractionRanking.PickHoverClaim(hits, 2, claims, 2);

            Assert.AreEqual(1, chosen, "a cut-away hit is skipped entirely");
            Assert.AreEqual(1, claims[chosen].HitIndex);
        }

        [Test]
        public void SameColliderAsksHigherPriorityFirst()
        {
            var hits = new[] { Hit(0, 1f, true, false) };
            var claims = new[] { new InteractionClaimInfo(0, 300), new InteractionClaimInfo(0, 400) };

            var chosen = InteractionRanking.PickHoverClaim(hits, 1, claims, 2);

            Assert.AreEqual(400, claims[chosen].Priority);
        }

        [Test]
        public void ProximityForceWinBeatsAngle()
        {
            var provider = new FakeProvider { Priority = 100 };
            var forced = new InteractionCandidate { Provider = provider, ForceWin = true, FacingAngle = 170f, Distance = 9f };
            var facing = new InteractionCandidate { Provider = provider, FacingAngle = 1f, Distance = 1f };

            Assert.IsTrue(InteractionRanking.IsBetterProximity(in forced, in facing));
            Assert.IsFalse(InteractionRanking.IsBetterProximity(in facing, in forced));
        }

        [Test]
        public void ProximityOrdersByAngleThenDistanceThenPriority()
        {
            var low = new FakeProvider { Priority = 100 };
            var high = new FakeProvider { Priority = 400 };
            var wide = new InteractionCandidate { Provider = high, FacingAngle = 20f, Distance = 1f };
            var narrow = new InteractionCandidate { Provider = low, FacingAngle = 10f, Distance = 9f };
            Assert.IsTrue(InteractionRanking.IsBetterProximity(in narrow, in wide), "angle before distance");

            var far = new InteractionCandidate { Provider = low, FacingAngle = 10f, Distance = 2f };
            var near = new InteractionCandidate { Provider = high, FacingAngle = 10f, Distance = 1f };
            Assert.IsTrue(InteractionRanking.IsBetterProximity(in near, in far), "distance before priority");

            var lowSame = new InteractionCandidate { Provider = low, FacingAngle = 10f, Distance = 1f };
            var highSame = new InteractionCandidate { Provider = high, FacingAngle = 10f, Distance = 1f };
            Assert.IsTrue(InteractionRanking.IsBetterProximity(in highSame, in lowSame), "priority breaks a full tie");
        }

        internal sealed class FakeProvider : IInteractionTargetProvider
        {
            public int Priority { get; set; } = 300;
            public string Kind => "fake";

            public bool TryClaimHit(in UnityEngine.RaycastHit hit, in InteractionQuery query,
                out InteractionCandidate candidate)
            {
                candidate = default;
                return false;
            }

            public bool TryGetNearest(in InteractionQuery query, out InteractionCandidate candidate)
            {
                candidate = default;
                return false;
            }

            public bool Execute(in InteractionCandidate candidate, in InteractionQuery query)
            {
                return false;
            }
        }
    }
}
