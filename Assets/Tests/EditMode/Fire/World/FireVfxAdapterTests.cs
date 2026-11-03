// Scope: F1b-1 EditMode tests - FireVfxAdapter tier, priority and handle mapping against a recording service.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Fire;
using Zombera.Vfx;
using Zombera.World.Fire;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class FireVfxAdapterTests
    {
        [Test]
        public void AcquireMapsEachTierToItsKeyAndResolvesThatKeyOnce()
        {
            var service = new RecordingVfxService();
            var adapter = new FireVfxAdapter(service);

            Assert.That(adapter.Acquire(FireTier.Small, Vector3.zero, Quaternion.identity,
                FireVisualPriority.PlayerBase), Is.GreaterThan(0));
            Assert.That(adapter.Acquire(FireTier.Medium, Vector3.zero, Quaternion.identity,
                FireVisualPriority.PlayerBase), Is.GreaterThan(0));
            Assert.That(adapter.Acquire(FireTier.Big, Vector3.zero, Quaternion.identity,
                FireVisualPriority.PlayerBase), Is.GreaterThan(0));
            Assert.That(adapter.Acquire(FireTier.Floor, Vector3.zero, Quaternion.identity,
                FireVisualPriority.PlayerBase), Is.GreaterThan(0));

            Assert.That(service.KeyIds, Is.EqualTo(new[]
            {
                "fire.small", "fire.medium", "fire.big", "fire.floor.01",
            }));

            adapter.Acquire(FireTier.Small, Vector3.zero, Quaternion.identity, FireVisualPriority.PlayerBase);
            adapter.Acquire(FireTier.Medium, Vector3.zero, Quaternion.identity, FireVisualPriority.PlayerBase);
            adapter.Acquire(FireTier.Big, Vector3.zero, Quaternion.identity, FireVisualPriority.PlayerBase);
            adapter.Acquire(FireTier.Floor, Vector3.zero, Quaternion.identity, FireVisualPriority.PlayerBase);

            Assert.That(service.KeyIds.Count, Is.EqualTo(4));
        }

        [Test]
        public void AcquireMapsFirePriorityToVfxPriorityAndRequestsTheSameLight()
        {
            var service = new RecordingVfxService();
            var adapter = new FireVfxAdapter(service);

            adapter.Acquire(FireTier.Small, Vector3.zero, Quaternion.identity, FireVisualPriority.PlayerBase);
            Assert.That(service.LastAcquirePriority, Is.EqualTo(VfxPriority.PlayerBase));
            Assert.That(service.LastLightPriority, Is.EqualTo(VfxPriority.PlayerBase));

            adapter.Acquire(FireTier.Small, Vector3.zero, Quaternion.identity, FireVisualPriority.ActiveCombat);
            Assert.That(service.LastAcquirePriority, Is.EqualTo(VfxPriority.ActiveCombat));
            Assert.That(service.LastLightPriority, Is.EqualTo(VfxPriority.ActiveCombat));

            adapter.Acquire(FireTier.Small, Vector3.zero, Quaternion.identity, FireVisualPriority.WorldDressing);
            Assert.That(service.LastAcquirePriority, Is.EqualTo(VfxPriority.WorldDressing));
            Assert.That(service.LastLightPriority, Is.EqualTo(VfxPriority.WorldDressing));
        }

        [Test]
        public void HandleOperationsForwardMoveRateScaleAndVisibility()
        {
            var service = new RecordingVfxService();
            var adapter = new FireVfxAdapter(service);
            var position = new Vector3(2f, 3f, 4f);
            var rotation = Quaternion.Euler(0f, 90f, 0f);

            var handle = adapter.Acquire(FireTier.Small, position, rotation, FireVisualPriority.ActiveCombat);
            var vfxHandle = service.LastHandle;

            adapter.Move(handle, position, rotation);
            Assert.That(service.LastPosition, Is.EqualTo(position));
            Assert.That(service.LastRotation, Is.EqualTo(rotation));

            adapter.SetIntensity(handle, 0.5f);
            Assert.That(service.LastRate, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(service.LastScale, Is.EqualTo(0.8f).Within(1e-5f));

            Assert.IsTrue(adapter.IsVisible(handle));
            Assert.That(service.LastVisibleHandle, Is.EqualTo(vfxHandle));
        }

        [Test]
        public void ReleaseFadesAndFreesTheHandleSlot()
        {
            var service = new RecordingVfxService();
            var adapter = new FireVfxAdapter(service);

            var handle = adapter.Acquire(FireTier.Small, Vector3.zero, Quaternion.identity,
                FireVisualPriority.PlayerBase);
            var vfxHandle = service.LastHandle;

            adapter.Release(handle, 0.25f);

            Assert.That(service.ReleaseCalls, Is.EqualTo(1));
            Assert.That(service.LastReleaseHandle, Is.EqualTo(vfxHandle));
            Assert.That(service.LastReleaseFade, Is.EqualTo(0.25f).Within(1e-5f));
            Assert.IsFalse(adapter.IsVisible(handle));

            var reused = adapter.Acquire(FireTier.Small, Vector3.zero, Quaternion.identity,
                FireVisualPriority.PlayerBase);
            Assert.That(reused, Is.EqualTo(handle));
        }

        [Test]
        public void InvalidAcquireReturnsZeroWithoutRequestingALight()
        {
            var service = new RecordingVfxService { ReturnInvalidHandle = true };
            var adapter = new FireVfxAdapter(service);

            var handle = adapter.Acquire(FireTier.Small, Vector3.zero, Quaternion.identity,
                FireVisualPriority.PlayerBase);

            Assert.That(handle, Is.EqualTo(0));
            Assert.That(service.RequestLightCalls, Is.EqualTo(0));
        }

        [Test]
        public void ZeroHandleOperationsAreNoOps()
        {
            var service = new RecordingVfxService();
            var adapter = new FireVfxAdapter(service);

            adapter.Move(0, Vector3.one, Quaternion.identity);
            adapter.SetIntensity(0, 1f);
            adapter.Release(0, 1f);

            Assert.IsFalse(adapter.IsVisible(0));
            Assert.That(service.MoveCalls, Is.EqualTo(0));
            Assert.That(service.SetRateCalls, Is.EqualTo(0));
            Assert.That(service.ReleaseCalls, Is.EqualTo(0));
        }

        private sealed class RecordingVfxService : FireVfxAdapter.IFireVfxService
        {
            private readonly Dictionary<string, int> _ids = new()
            {
                { "fire.small", 1 },
                { "fire.medium", 2 },
                { "fire.big", 3 },
                { "fire.floor.01", 4 },
            };

            private int _nextSlot = 1;

            public readonly List<string> KeyIds = new();

            public VfxHandle LastHandle;
            public VfxPriority LastAcquirePriority;
            public VfxPriority LastLightPriority;
            public VfxHandle LastVisibleHandle;
            public VfxHandle LastReleaseHandle;
            public Vector3 LastPosition;
            public Quaternion LastRotation;
            public float LastRate;
            public float LastScale;
            public float LastReleaseFade;
            public int RequestLightCalls;
            public int MoveCalls;
            public int SetRateCalls;
            public int ReleaseCalls;
            public bool ReturnInvalidHandle;

            public VfxKey Key(string id)
            {
                KeyIds.Add(id);
                return new VfxKey(_ids[id]);
            }

            public VfxHandle Acquire(VfxKey key, Vector3 position, Quaternion rotation, VfxPriority priority)
            {
                LastAcquirePriority = priority;
                if (ReturnInvalidHandle) return default;

                LastHandle = new VfxHandle(_nextSlot, 1);
                _nextSlot++;
                return LastHandle;
            }

            public void Move(VfxHandle handle, Vector3 position, Quaternion rotation)
            {
                MoveCalls++;
                LastPosition = position;
                LastRotation = rotation;
            }

            public void SetScale(VfxHandle handle, float scale)
            {
                LastScale = scale;
            }

            public void SetRate(VfxHandle handle, float rate01)
            {
                SetRateCalls++;
                LastRate = rate01;
            }

            public void Release(VfxHandle handle, float fadeOutSeconds)
            {
                ReleaseCalls++;
                LastReleaseHandle = handle;
                LastReleaseFade = fadeOutSeconds;
            }

            public bool IsVisible(VfxHandle handle)
            {
                LastVisibleHandle = handle;
                return true;
            }

            public bool RequestLight(VfxHandle handle, VfxPriority priority)
            {
                RequestLightCalls++;
                LastLightPriority = priority;
                return true;
            }
        }
    }
}
