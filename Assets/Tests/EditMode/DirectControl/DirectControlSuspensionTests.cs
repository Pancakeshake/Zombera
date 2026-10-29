// Scope: offline tests for the pure per-owner direct-control suspension bookkeeping.

#region

using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters.DirectControl;

#endregion

namespace Zombera.Tests.DirectControl
{
    public sealed class DirectControlSuspensionTests
    {
        private const float Tolerance = 0.0001f;

        private static readonly Vector3 PointA = new(1f, 0f, 2f);
        private static readonly Vector3 PointB = new(-3f, 0f, 4f);
        private static readonly Vector3 PointC = new(5f, 0f, -6f);

        private static DirectControlSuspension NewSuspension()
        {
            return new DirectControlSuspension();
        }

        private static List<bool> RecordChanges(DirectControlSuspension suspension)
        {
            var raised = new List<bool>();
            suspension.Changed += raised.Add;

            return raised;
        }

        private static void AssertFacePoint(DirectControlSuspension suspension, Vector3 expected)
        {
            Assert.That(suspension.TryGetFacePoint(out var actual), Is.True, "expected a face point");

            Assert.That(actual.x, Is.EqualTo(expected.x).Within(Tolerance), "x");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(Tolerance), "y");
            Assert.That(actual.z, Is.EqualTo(expected.z).Within(Tolerance), "z");
        }

        [Test]
        public void Suspend_NullOwner_IsRejected()
        {
            var suspension = NewSuspension();
            var raised = RecordChanges(suspension);

            suspension.Suspend(null, PointA);

            Assert.That(suspension.IsSuspended, Is.False);
            Assert.That(raised, Is.Empty);
        }

        [Test]
        public void Suspend_FirstOwner_BecomesSuspended()
        {
            var suspension = NewSuspension();

            suspension.Suspend(new object(), PointA);

            Assert.That(suspension.IsSuspended, Is.True);
        }

        [Test]
        public void Suspend_FirstOwner_RaisesTrueOnce()
        {
            var suspension = NewSuspension();
            var raised = RecordChanges(suspension);

            suspension.Suspend(new object(), PointA);

            Assert.That(raised, Is.EqualTo(new[] { true }));
        }

        [Test]
        public void Suspend_SameOwnerTwice_IsIdempotentAndRaisesOnlyOnce()
        {
            var suspension = NewSuspension();
            var owner = new object();
            var raised = RecordChanges(suspension);

            suspension.Suspend(owner, PointA);
            suspension.Suspend(owner, PointB);

            Assert.That(suspension.IsSuspended, Is.True);
            Assert.That(raised, Is.EqualTo(new[] { true }), "a re-suspend is not a new transition");
        }

        [Test]
        public void Suspend_SameOwnerTwice_UpdatesTheFacePoint()
        {
            var suspension = NewSuspension();
            var owner = new object();

            suspension.Suspend(owner, PointA);
            suspension.Suspend(owner, PointB);

            AssertFacePoint(suspension, PointB);
        }

        [Test]
        public void Resume_LastOwner_EndsSuspensionAndRaisesFalseOnce()
        {
            var suspension = NewSuspension();
            var owner = new object();
            var raised = RecordChanges(suspension);
            suspension.Suspend(owner, PointA);

            suspension.Resume(owner);

            Assert.That(suspension.IsSuspended, Is.False);
            Assert.That(raised, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void Resume_UnknownOwner_IsNoOp()
        {
            var suspension = NewSuspension();
            var owner = new object();
            suspension.Suspend(owner, PointA);
            var raised = RecordChanges(suspension);

            suspension.Resume(new object());

            Assert.That(suspension.IsSuspended, Is.True);
            Assert.That(raised, Is.Empty);
        }

        [Test]
        public void Resume_NullOwner_IsNoOp()
        {
            var suspension = NewSuspension();
            var owner = new object();
            suspension.Suspend(owner, PointA);

            suspension.Resume(null);

            Assert.That(suspension.IsSuspended, Is.True);
        }

        [Test]
        public void TwoOwners_SuspensionLastsUntilBothResume()
        {
            var suspension = NewSuspension();
            var first = new object();
            var second = new object();

            suspension.Suspend(first, PointA);
            suspension.Suspend(second, PointB);
            suspension.Resume(first);

            Assert.That(suspension.IsSuspended, Is.True, "the second owner still holds a suspension");

            suspension.Resume(second);

            Assert.That(suspension.IsSuspended, Is.False);
        }

        [Test]
        public void Resume_RemovesOnlyThatOwnersEntry()
        {
            var suspension = NewSuspension();
            var first = new object();
            var second = new object();
            suspension.Suspend(first, PointA);
            suspension.Suspend(second, PointB);

            suspension.Resume(first);

            AssertFacePoint(suspension, PointB);
        }

        [Test]
        public void Resume_ReverseOrder_StillEndsSuspension()
        {
            var suspension = NewSuspension();
            var first = new object();
            var second = new object();
            suspension.Suspend(first, PointA);
            suspension.Suspend(second, PointB);

            suspension.Resume(second);

            AssertFacePoint(suspension, PointA);

            suspension.Resume(first);

            Assert.That(suspension.IsSuspended, Is.False);
        }

        [Test]
        public void TryGetFacePoint_NewestOwnerWins()
        {
            var suspension = NewSuspension();

            suspension.Suspend(new object(), PointA);
            suspension.Suspend(new object(), PointB);

            AssertFacePoint(suspension, PointB);
        }

        [Test]
        public void TryGetFacePoint_NewestOwnerWithoutPoint_FallsBackToOlderPoint()
        {
            var suspension = NewSuspension();

            suspension.Suspend(new object(), PointA);
            suspension.Suspend(new object());

            AssertFacePoint(suspension, PointA);
        }

        [Test]
        public void TryGetFacePoint_NoOwnerHasPoint_ReturnsFalse()
        {
            var suspension = NewSuspension();
            suspension.Suspend(new object());

            Assert.That(suspension.TryGetFacePoint(out _), Is.False);
        }

        [Test]
        public void TryGetFacePoint_AfterAllResumed_ReturnsFalse()
        {
            var suspension = NewSuspension();
            var owner = new object();
            suspension.Suspend(owner, PointA);

            suspension.Resume(owner);

            Assert.That(suspension.TryGetFacePoint(out _), Is.False);
        }

        [Test]
        public void UpdateFacePoint_SuspendedOwner_ReplacesThePoint()
        {
            var suspension = NewSuspension();
            var owner = new object();
            suspension.Suspend(owner, PointA);

            suspension.UpdateFacePoint(owner, PointC);

            AssertFacePoint(suspension, PointC);
        }

        [Test]
        public void UpdateFacePoint_UnknownOwner_IsNoOp()
        {
            var suspension = NewSuspension();
            var owner = new object();
            suspension.Suspend(owner, PointA);

            suspension.UpdateFacePoint(new object(), PointC);

            AssertFacePoint(suspension, PointA);
        }

        [Test]
        public void UpdateFacePoint_NullOwner_IsNoOp()
        {
            var suspension = NewSuspension();
            var owner = new object();
            suspension.Suspend(owner, PointA);

            suspension.UpdateFacePoint(null, PointC);

            AssertFacePoint(suspension, PointA);
        }

        [Test]
        public void UpdateFacePoint_DoesNotRaiseChanged()
        {
            var suspension = NewSuspension();
            var owner = new object();
            suspension.Suspend(owner, PointA);
            var raised = RecordChanges(suspension);

            suspension.UpdateFacePoint(owner, PointC);

            Assert.That(raised, Is.Empty);
        }

        [Test]
        public void ReSuspend_KeepsInsertionOrder()
        {
            var suspension = NewSuspension();
            var first = new object();
            var second = new object();
            suspension.Suspend(first, PointA);
            suspension.Suspend(second, PointB);

            suspension.Suspend(first, PointC);

            AssertFacePoint(suspension, PointB);
        }

        [Test]
        public void Suspend_ResumeSuspend_RaisesOnlyTheTwoEdges()
        {
            var suspension = NewSuspension();
            var owner = new object();
            var raised = RecordChanges(suspension);

            suspension.Suspend(owner, PointA);
            suspension.Resume(owner);
            suspension.Suspend(owner, PointB);

            Assert.That(raised, Is.EqualTo(new[] { true, false, true }));
        }
    }
}
