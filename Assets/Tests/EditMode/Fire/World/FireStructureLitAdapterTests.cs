// Scope: F1b-1 EditMode tests - FireSource is an IStructureLitSource and the adapter reaches StructurePointLight.
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Building;
using Zombera.Fire;
using Zombera.World.Building;
using Zombera.World.Fire;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class FireStructureLitAdapterTests
    {
        private readonly List<GameObject> _objects = new();

        [SetUp]
        public void SetUp()
        {
            FirePorts.StructureLit = null;
        }

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _objects.Count; i++)
            {
                if (_objects[i] != null) FireEditModeLifecycle.DestroyNow(_objects[i]);
            }

            _objects.Clear();
            FirePorts.StructureLit = null;
            FireEditModeLifecycle.ReleaseAll();
        }

        [Test]
        public void StructureFireSatisfiesTheLitSourceAndSetLitReachesThePointLight()
        {
            var root = new GameObject("[TestStructureFire]");
            FireEditModeLifecycle.Deactivate(root);
            _objects.Add(root);

            var light = root.AddComponent<StructurePointLight>();
            var fire = root.AddComponent<FireSource>();
            fire.ConfigureForTests("campfire", true, false);
            FireEditModeLifecycle.Awake(fire);

            var source = fire as IStructureLitSource;
            Assert.That(source, Is.Not.Null);
            Assert.IsFalse(source.IsLit);
            Assert.That(source.Intensity01, Is.EqualTo(0f));

            FirePorts.StructureLit = new FireStructureLitAdapter();
            FireEditModeLifecycle.Activate(root);

            Assert.IsFalse(ReadField<bool>(light, "_isLit"));

            fire.Ignite(1f);

            Assert.IsTrue(source.IsLit);
            Assert.IsTrue(ReadField<bool>(light, "_isLit"));

            // The ignition edge pushes 0 by design; advance the tick path until the fire makes light.
            var tickHour = FireDirector.NowGameHour();
            for (var i = 0; i < 50 && fire.Intensity01 <= 0.05f; i++)
            {
                fire.ApplyTick(0.1f, tickHour, 0f, 0f);
            }

            Assert.That(fire.Intensity01, Is.GreaterThan(0.05f));
            var sourceIntensity = ReadField<float>(light, "_sourceIntensity01");
            Assert.That(sourceIntensity, Is.GreaterThan(0f));
            Assert.That(sourceIntensity, Is.EqualTo(fire.Intensity01).Within(0.05f));

            fire.Extinguish(FireOutReason.Extinguished);

            Assert.IsFalse(source.IsLit);
            Assert.IsFalse(ReadField<bool>(light, "_isLit"));
            Assert.That(ReadField<float>(light, "_sourceIntensity01"), Is.EqualTo(0f));
        }

        [Test]
        public void StructureLitIntensityUpdatesAreQuantised()
        {
            var port = new RecordingStructureLitPort();
            FirePorts.StructureLit = port;

            var root = new GameObject("[TestStructureFireQuantised]");
            FireEditModeLifecycle.Deactivate(root);
            _objects.Add(root);

            var fire = root.AddComponent<FireSource>();
            fire.ConfigureForTests("campfire", true, false);
            FireEditModeLifecycle.Awake(fire);
            FireEditModeLifecycle.Activate(root);

            var tickHour = FireDirector.NowGameHour();
            for (var i = 0; i < 5; i++)
            {
                fire.ApplyTick(0.1f, tickHour, 0f, 0f);
            }

            Assert.That(port.Intensities.Count, Is.EqualTo(1), "unlit fires must not push");
            Assert.IsFalse(port.LitStates[0]);

            fire.Ignite(1f);
            var beforeTicks = port.Intensities.Count;
            for (var i = 0; i < 30; i++)
            {
                var before = port.Intensities.Count;
                fire.ApplyTick(0.05f, tickHour, 0f, 0f);
                Assert.That(port.Intensities.Count - before, Is.LessThanOrEqualTo(1),
                    "each tick must push at most once");
            }

            var pushedDuringTicks = port.Intensities.Count - beforeTicks;
            Assert.That(pushedDuringTicks, Is.GreaterThan(0));
            Assert.That(pushedDuringTicks, Is.LessThan(30), "a push per tick would not be quantised");

            var previous = -1f;
            for (var i = 0; i < port.Intensities.Count; i++)
            {
                if (!port.LitStates[i]) continue;

                var intensity = port.Intensities[i];
                if (previous == 0f)
                {
                    Assert.That(intensity, Is.GreaterThan(0f));
                }
                else if (previous > 0f)
                {
                    Assert.That(Mathf.Abs(intensity - previous), Is.GreaterThanOrEqualTo(0.05f));
                }

                previous = intensity;
            }

            fire.Extinguish(FireOutReason.Extinguished);
            var afterExtinguish = port.Intensities.Count;
            for (var i = 0; i < 5; i++)
            {
                fire.ApplyTick(0.1f, tickHour, 0f, 0f);
            }

            Assert.That(port.Intensities.Count, Is.EqualTo(afterExtinguish), "unlit fires must not push");
        }

        [Test]
        public void AdapterIgnoresARootWithoutAStructurePointLight()
        {
            var root = new GameObject("[TestStructureFireNoLight]");
            FireEditModeLifecycle.Deactivate(root);
            _objects.Add(root);

            var adapter = new FireStructureLitAdapter();
            adapter.SetLit(root, true, 1f);

            Assert.That(root.GetComponent<StructurePointLight>(), Is.Null);
        }

        private static T ReadField<T>(object target, string name)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, name);
            return (T)field.GetValue(target);
        }

        private sealed class RecordingStructureLitPort : IFireStructureLitPort
        {
            public readonly List<float> Intensities = new();

            public readonly List<bool> LitStates = new();

            public void SetLit(GameObject structureRoot, bool lit, float intensity01)
            {
                Intensities.Add(intensity01);
                LitStates.Add(lit);
            }
        }
    }
}
