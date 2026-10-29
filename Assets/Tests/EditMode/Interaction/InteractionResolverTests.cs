// Scope: the resolver's press order and proximity selection, driven by fake providers (no Physics, no scene).
using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.Interaction;

namespace Zombera.Tests.Interaction
{
    public sealed class InteractionResolverTests
    {
        [Test]
        public void InteractPressedFiresBeforeAnyResolution()
        {
            var provider = new FakeProvider { Priority = 300, HasNearest = true };
            var firedBeforeResolution = false;
            Action<InteractionQuery> handler = _ => firedBeforeResolution =
                provider.ClaimCalls == 0 && provider.NearestCalls == 0;

            InteractionResolver.InteractPressed += handler;
            InteractionTargetRegistry.Register(provider);
            try
            {
                var query = new InteractionQuery { Reach = 2.5f };
                Assert.IsTrue(InteractionResolver.TryHandlePress(in query));
                Assert.IsTrue(firedBeforeResolution, "InteractPressed must be raised before hover/proximity resolution");
                Assert.AreEqual(1, provider.NearestCalls);
                Assert.AreEqual(1, provider.ExecuteCalls);
            }
            finally
            {
                InteractionResolver.InteractPressed -= handler;
                InteractionTargetRegistry.Unregister(provider);
            }
        }

        [Test]
        public void ProximityPicksSmallestAngleAndExecutesIt()
        {
            var facing = new FakeProvider
            {
                Priority = 100,
                HasNearest = true,
                Nearest = new InteractionCandidate { FacingAngle = 5f, Distance = 3f }
            };
            var wide = new FakeProvider
            {
                Priority = 400,
                HasNearest = true,
                Nearest = new InteractionCandidate { FacingAngle = 40f, Distance = 1f }
            };

            InteractionTargetRegistry.Register(facing);
            InteractionTargetRegistry.Register(wide);
            try
            {
                var query = new InteractionQuery { Reach = 2.5f };
                Assert.IsTrue(InteractionResolver.TryHandlePress(in query));
                Assert.AreEqual(1, facing.ExecuteCalls);
                Assert.AreEqual(0, wide.ExecuteCalls, "angle outranks distance and priority");
            }
            finally
            {
                InteractionTargetRegistry.Unregister(facing);
                InteractionTargetRegistry.Unregister(wide);
            }
        }

        [Test]
        public void ProximityForceWinOutranksAngle()
        {
            var facing = new FakeProvider
            {
                Priority = 400,
                HasNearest = true,
                Nearest = new InteractionCandidate { FacingAngle = 1f, Distance = 1f }
            };
            var doorway = new FakeProvider
            {
                Priority = 300,
                HasNearest = true,
                Nearest = new InteractionCandidate { ForceWin = true, FacingAngle = 170f, Distance = 8f }
            };

            InteractionTargetRegistry.Register(facing);
            InteractionTargetRegistry.Register(doorway);
            try
            {
                var query = new InteractionQuery { Reach = 2.5f };
                Assert.IsTrue(InteractionResolver.TryHandlePress(in query));
                Assert.AreEqual(1, doorway.ExecuteCalls);
                Assert.AreEqual(0, facing.ExecuteCalls);
            }
            finally
            {
                InteractionTargetRegistry.Unregister(facing);
                InteractionTargetRegistry.Unregister(doorway);
            }
        }

        [Test]
        public void NothingResolvedLeavesLegacyChainUntouched()
        {
            var provider = new FakeProvider { Priority = 300, HasNearest = false };
            InteractionTargetRegistry.Register(provider);
            try
            {
                var query = new InteractionQuery { Reach = 2.5f };
                Assert.IsFalse(InteractionResolver.TryHandlePress(in query));
                Assert.AreEqual(0, provider.ExecuteCalls);
            }
            finally
            {
                InteractionTargetRegistry.Unregister(provider);
            }
        }

        private sealed class FakeProvider : IInteractionTargetProvider
        {
            public int Priority { get; set; } = 300;
            public string Kind => "fake";
            public int ClaimCalls;
            public int NearestCalls;
            public int ExecuteCalls;
            public bool HasNearest;
            public InteractionCandidate Nearest;

            public bool TryClaimHit(in RaycastHit hit, in InteractionQuery query, out InteractionCandidate candidate)
            {
                ClaimCalls++;
                candidate = default;
                return false;
            }

            public bool TryGetNearest(in InteractionQuery query, out InteractionCandidate candidate)
            {
                NearestCalls++;
                candidate = Nearest;
                if (candidate.Provider == null) candidate.Provider = this;
                return HasNearest;
            }

            public bool Execute(in InteractionCandidate candidate, in InteractionQuery query)
            {
                ExecuteCalls++;
                return true;
            }
        }
    }
}
