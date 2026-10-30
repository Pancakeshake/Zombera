// EnviroFogLightPurgeTests.cs
// EditMode coverage for the Unity-free purge used by EnviroConfigSaveGuard. The control reproduces
// the build leak: eight real UnityEngine.Objects destroyed to Unity-null plus one live object.

using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Enviro;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class EnviroFogLightPurgeTests
    {
        private readonly List<UnityEngine.Object> _created = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                    UnityEngine.Object.DestroyImmediate(_created[i]);
            }

            _created.Clear();
        }

        [Test]
        public void RemoveDead_Control_RemovesEightDestroyedObjectsAndKeepsLive()
        {
            var list = new List<UnityEngine.Object>();
            for (var i = 0; i < 8; i++)
            {
                var dead = NewLive();
                list.Add(dead);
                UnityEngine.Object.DestroyImmediate(dead);
            }

            var live = NewLive();
            list.Add(live);

            var removed = EnviroFogLightPurge.RemoveDead(list, IsDead);

            Assert.AreEqual(8, removed);
            Assert.AreEqual(1, list.Count);
            Assert.AreSame(live, list[0]);
        }

        [Test]
        public void RemoveDead_NoDeadEntries_ReturnsZeroAndKeepsOrder()
        {
            var first = NewLive();
            var second = NewLive();
            var third = NewLive();
            var list = new List<UnityEngine.Object> { first, second, third };

            var removed = EnviroFogLightPurge.RemoveDead(list, IsDead);

            Assert.AreEqual(0, removed);
            Assert.AreEqual(3, list.Count);
            Assert.AreSame(first, list[0]);
            Assert.AreSame(second, list[1]);
            Assert.AreSame(third, list[2]);
        }

        [Test]
        public void RemoveDead_IsIdempotent()
        {
            var deadOne = NewLive();
            var deadTwo = NewLive();
            var live = NewLive();
            var list = new List<UnityEngine.Object> { deadOne, live, deadTwo };
            UnityEngine.Object.DestroyImmediate(deadOne);
            UnityEngine.Object.DestroyImmediate(deadTwo);

            Assert.AreEqual(2, EnviroFogLightPurge.RemoveDead(list, IsDead));
            Assert.AreEqual(0, EnviroFogLightPurge.RemoveDead(list, IsDead));
            Assert.AreEqual(1, list.Count);
            Assert.AreSame(live, list[0]);
        }

        [Test]
        public void RemoveDead_RemovesTrueNullEntries()
        {
            var list = new List<object> { "first", null, "second", null };

            var removed = EnviroFogLightPurge.RemoveDead(list, IsDead);

            Assert.AreEqual(2, removed);
            Assert.AreEqual(2, list.Count);
            Assert.AreEqual("first", list[0]);
            Assert.AreEqual("second", list[1]);
        }

        [Test]
        public void RemoveDead_NullList_ReturnsZero() =>
            Assert.AreEqual(0, EnviroFogLightPurge.RemoveDead(null, IsDead));

        private ScriptableObject NewLive()
        {
            var created = ScriptableObject.CreateInstance<ScriptableObject>();
            _created.Add(created);
            return created;
        }

        private static bool IsDead(object value) =>
            value is UnityEngine.Object unityObject ? unityObject == null : value == null;
    }
}
