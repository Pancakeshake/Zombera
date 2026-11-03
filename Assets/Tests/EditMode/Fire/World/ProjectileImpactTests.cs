// Scope: F1b-1 EditMode tests - the projectile impact seam is null-safe and calls a live child listener once per impact.
using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Pool;
using Zombera.Combat;
using Zombera.World.Fire;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class ProjectileImpactTests
    {
        private readonly List<GameObject> _objects = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _objects.Count; i++)
            {
                if (_objects[i] != null) FireEditModeLifecycle.DestroyNow(_objects[i]);
            }

            _objects.Clear();
            FireEditModeLifecycle.ReleaseAll();
        }

        [Test]
        public void ProjectileWithoutAListenerTakesTheExistingDespawnPath()
        {
            var pool = new RecordingPool();
            var projectile = CreateProjectile(false, out _);
            projectile.PrepareForPoolReuse(pool);

            InvokeHandleImpact(projectile);

            Assert.That(pool.ReleasedCount, Is.EqualTo(1));
            Assert.That(pool.Released, Is.SameAs(projectile));
        }

        [Test]
        public void ProjectileWithAChildIncendiaryListenerSpawnsOneFirePerImpact()
        {
            var before = FireIds();
            var pool = new RecordingPool();
            var projectile = CreateProjectile(true, out _);
            projectile.PrepareForPoolReuse(pool);
            projectile.transform.position = new Vector3(3f, 1f, 4f);

            InvokeHandleImpact(projectile);
            InvokeHandleImpact(projectile);

            var fires = NewFiresSince(before);
            Assert.That(fires.Count, Is.EqualTo(2));
            for (var i = 0; i < fires.Count; i++)
            {
                Assert.That(fires[i].transform.position, Is.EqualTo(new Vector3(3f, 1f, 4f)));
                Assert.IsTrue(fires[i].IsLit);
            }
        }

        [Test]
        public void DestroyedChildListenerIsNotInvoked()
        {
            var before = FireIds();
            var pool = new RecordingPool();
            var projectile = CreateProjectile(true, out var listener);
            projectile.PrepareForPoolReuse(pool);

            FireEditModeLifecycle.DestroyNow(listener.gameObject);
            InvokeHandleImpact(projectile);

            Assert.That(NewFiresSince(before).Count, Is.EqualTo(0));
        }

        private Projectile CreateProjectile(bool withListener, out IncendiaryImpactListener listener)
        {
            var root = new GameObject("[TestProjectile]");
            FireEditModeLifecycle.Deactivate(root);
            _objects.Add(root);

            listener = null;
            var projectile = root.AddComponent<Projectile>();
            if (withListener)
            {
                var child = new GameObject("[TestIncendiaryListener]");
                child.transform.SetParent(root.transform, false);
                listener = child.AddComponent<IncendiaryImpactListener>();
            }

            FireEditModeLifecycle.Awake(projectile);
            return projectile;
        }

        private static void InvokeHandleImpact(Projectile projectile)
        {
            var method = typeof(Projectile).GetMethod("HandleImpact", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            method.Invoke(projectile, new object[] { null, default(RaycastHit) });
        }

        private static HashSet<int> FireIds()
        {
            var ids = new HashSet<int>();
            var fires = UnityEngine.Object.FindObjectsByType<FireSource>(FindObjectsSortMode.None);
            for (var i = 0; i < fires.Length; i++) ids.Add(fires[i].GetInstanceID());
            return ids;
        }

        private List<FireSource> NewFiresSince(HashSet<int> before)
        {
            var found = new List<FireSource>();
            var fires = UnityEngine.Object.FindObjectsByType<FireSource>(FindObjectsSortMode.None);
            for (var i = 0; i < fires.Length; i++)
            {
                if (before.Contains(fires[i].GetInstanceID())) continue;

                found.Add(fires[i]);
                _objects.Add(fires[i].gameObject);
            }

            return found;
        }

        private sealed class RecordingPool : IObjectPool<Projectile>
        {
            public int ReleasedCount;
            public Projectile Released;

            public int Count => 0;
            public int CountInactive => 0;

            public void Add(Projectile element)
            {
            }

            public void Clear()
            {
            }

            public Projectile Get() => null;

            public PooledObject<Projectile> Get(out Projectile element)
            {
                element = null;
                return default;
            }

            public void Release(Projectile element)
            {
                ReleasedCount++;
                Released = element;
            }

            public bool TryGet(out Projectile element)
            {
                element = null;
                return false;
            }
        }
    }
}
