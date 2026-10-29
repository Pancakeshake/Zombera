// Regression: an engine-backed constructor in a MonoBehaviour field initializer aborts AddComponent and takes the
// whole input path with it. `UnitController` had `new NavMeshPath()` (an engine call), so every unit construction threw
// and the player could not move. This pins the construction of both components and a bare Update without a map.

using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Zombera.Characters;
using Zombera.Systems;

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>Constructs the input/controller pair exactly the way a spawn does, with no scene and no gameplay map.</summary>
    public sealed class PlayerInputControllerConstructionTests
    {
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = null;
        }

        [Test]
        public void Construction_CreatesTheActionCache_AndBareUpdateDoesNotThrow()
        {
            _root = new GameObject("PlayerInputControllerConstructionTests");

            // UnitController is added first on purpose: its field initializers run during AddComponent, which is the
            // exact call that threw for every spawned unit before the NavMeshPath fix.
            Assert.DoesNotThrow(() => _root.AddComponent<UnitController>());
            var input = _root.AddComponent<PlayerInputController>();
            Assert.That(input, Is.Not.Null);

            // Construction and OnEnable must produce no error/exception/assert log.
            LogAssert.NoUnexpectedReceived();

            var cacheField = typeof(PlayerInputController).GetField(
                "_cachedGameplayActions", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(cacheField, Is.Not.Null, "_cachedGameplayActions must exist (reflection contract changed)");

            var cache = cacheField.GetValue(input);
            Assert.That(cache, Is.Not.Null);
            Assert.That(cache, Is.InstanceOf<IDictionary>());

            // Call Update directly: no gameplay map is bound and no world camera/unit exists, so this exercises the
            // early-return path that must never throw. Awake does not run for a component added in Edit Mode.
            var update = typeof(PlayerInputController).GetMethod(
                "Update", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(update, Is.Not.Null, "PlayerInputController.Update must exist (reflection contract changed)");
            Assert.DoesNotThrow(() => update.Invoke(input, null));

            LogAssert.NoUnexpectedReceived();
        }
    }
}
