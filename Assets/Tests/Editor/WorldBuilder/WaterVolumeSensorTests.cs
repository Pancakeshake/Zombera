#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Ocean;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Enter, exit, body-change and underwater notifications from <see cref="WaterVolumeSensor"/>.
    /// </summary>
    /// <remarks>
    ///     The sensor tests drive a scripted query rather than a built world, so the transition rules are asserted exactly
    ///     - including the ones about NOT raising an event, which is the half a playtest cannot check and which a
    ///     duplicated notification would break for every listener.
    /// </remarks>
    public sealed class WaterVolumeSensorTests
    {
        /// <summary>Scripted query: reports whatever body the test tells it to.</summary>
        private sealed class ScriptedWaterQuery : MonoBehaviour, IWorldWaterVolumeQuery
        {
            public bool Ready = true;
            public bool OverWater;
            public WaterBodyKind Kind = WaterBodyKind.Lake;
            public ulong BodyId = 1UL;
            public float SurfaceY;
            public float Depth = 4f;

            public bool IsReady => Ready;

            public bool TrySample(Vector3 worldPosition, out WaterVolumeSample sample)
            {
                if (!OverWater)
                {
                    sample = default;
                    return false;
                }

                sample = new WaterVolumeSample(
                    BodyId, Kind,
                    new Vector3(worldPosition.x, SurfaceY, worldPosition.z),
                    Vector3.up, Vector3.zero, Depth, SurfaceY - worldPosition.y);
                return true;
            }

            public bool IsUnderwater(Vector3 worldPosition) =>
                TrySample(worldPosition, out var sample) && sample.IsSubmerged;

            public float SampleSurfaceHeight(Vector3 worldPosition, float fallback = 0f) =>
                TrySample(worldPosition, out var sample) ? sample.SurfacePoint.y : fallback;

            public Vector3 SampleSurfaceNormal(Vector3 worldPosition) => Vector3.up;

            public Vector3 SampleFlowVelocity(Vector3 worldPosition) => Vector3.zero;
        }

        private GameObject _host;
        private ScriptedWaterQuery _query;
        private WaterVolumeSensor _sensor;
        private int _entered;
        private int _exited;
        private int _bodyChanged;
        private int _underwaterEvents;

        [TearDown]
        public void TearDown()
        {
            if (_host != null)
                Object.DestroyImmediate(_host);
            _host = null;
            _sensor = null;
            _query = null;
        }

        /// <summary>
        ///     Builds a sensor whose transform sits at the origin of the scripted query's water.
        /// </summary>
        private void CreateSensor(bool overWater, float surfaceY = 0f)
        {
            _entered = 0;
            _exited = 0;
            _bodyChanged = 0;
            _underwaterEvents = 0;

            _host = new GameObject("SensorHost");
            _host.transform.position = new Vector3(10f, 0f, 10f);

            _query = _host.AddComponent<ScriptedWaterQuery>();
            _query.OverWater = overWater;
            _query.SurfaceY = surfaceY;

            _sensor = _host.AddComponent<WaterVolumeSensor>();
            _sensor.EnteredWater += (in WaterVolumeSample sample, WaterVolumeSensor.ChangeKind kind) => _entered++;
            _sensor.ExitedWater += (in WaterVolumeSample sample, WaterVolumeSensor.ChangeKind kind) => _exited++;
            _sensor.ChangedBody += (in WaterVolumeSample sample, WaterVolumeSensor.ChangeKind kind) => _bodyChanged++;
            _sensor.UnderwaterChanged += submerged => _underwaterEvents++;
        }

        [Test]
        public void EnteringWater_RaisesExactlyOneEvent()
        {
            CreateSensor(overWater: false);

            _query.OverWater = true;
            _sensor.Evaluate();
            _sensor.Evaluate();

            Assert.AreEqual(1, _entered, "Entering water raises one event, not one per evaluation.");
            Assert.IsTrue(_sensor.IsInWater);
        }

        [Test]
        public void LeavingWater_RaisesExactlyOneEvent()
        {
            CreateSensor(overWater: true);
            _sensor.Evaluate();

            _query.OverWater = false;
            _sensor.Evaluate();
            _sensor.Evaluate();

            Assert.AreEqual(1, _exited);
            Assert.IsFalse(_sensor.IsInWater);
            Assert.AreEqual(0UL, _sensor.CurrentBodyId);
        }

        /// <summary>
        ///     Crossing from one body into another is a BODY CHANGE, not an exit followed by an enter. A swimmer crossing
        ///     from a river into the sea must not have its enter behaviour restarted.
        /// </summary>
        [Test]
        public void ChangingBody_RaisesBodyChangedInsteadOfExitThenEnter()
        {
            CreateSensor(overWater: true);
            _sensor.Evaluate();
            var enteredAfterFirst = _entered;

            _query.BodyId = 2UL;
            _query.Kind = WaterBodyKind.River;
            _sensor.Evaluate();

            Assert.AreEqual(1, _bodyChanged);
            Assert.AreEqual(enteredAfterFirst, _entered, "A body change must not re-raise entered.");
            Assert.AreEqual(0, _exited, "A body change must not raise exited.");
            Assert.AreEqual(2UL, _sensor.CurrentBodyId);
            Assert.AreEqual(WaterBodyKind.River, _sensor.CurrentKind);
        }

        [Test]
        public void RepeatedSamplingOfTheSameBody_RaisesNothingFurther()
        {
            CreateSensor(overWater: true);
            for (var i = 0; i < 5; i++)
                _sensor.Evaluate();

            Assert.AreEqual(1, _entered);
            Assert.AreEqual(0, _bodyChanged);
            Assert.AreEqual(0, _exited);
        }

        [Test]
        public void SubmersionFlip_RaisesOneUnderwaterEventPerCrossing()
        {
            CreateSensor(overWater: true, surfaceY: 0f);

            // The host sits exactly at the surface, which counts as submerged.
            _sensor.Evaluate();
            Assert.IsTrue(_sensor.IsSubmerged, "A point at the surface is submerged.");
            var afterFirst = _underwaterEvents;

            // Rising above the surface while staying inside the body's XZ flips submersion once.
            _host.transform.position = new Vector3(10f, 5f, 10f);
            _sensor.Evaluate();
            Assert.IsFalse(_sensor.IsSubmerged);
            Assert.AreEqual(afterFirst + 1, _underwaterEvents, "Surfacing is one event.");

            // Coming back down flips it again, and only once.
            _host.transform.position = new Vector3(10f, -2f, 10f);
            _sensor.Evaluate();
            _sensor.Evaluate();
            Assert.IsTrue(_sensor.IsSubmerged);
            Assert.AreEqual(afterFirst + 2, _underwaterEvents, "Diving is one event.");
        }

        [Test]
        public void UnreadyQuery_ReportsDryRatherThanInWater()
        {
            CreateSensor(overWater: true);
            _query.Ready = false;

            _sensor.Evaluate();

            Assert.IsFalse(_sensor.IsInWater, "An unready query means 'unknown', which is not 'in water'.");
            Assert.AreEqual(0, _entered);
        }

        [Test]
        public void ExitingTheBodyColumn_LeavesWater()
        {
            CreateSensor(overWater: true, surfaceY: 0f);
            _sensor.Evaluate();
            Assert.IsTrue(_sensor.IsInWater);

            // Moving clear of the body's XZ is what actually exits, whatever the height.
            _host.transform.position = new Vector3(9999f, 0f, 9999f);
            _query.OverWater = false;
            _sensor.Evaluate();
            Assert.IsFalse(_sensor.IsInWater);
        }
    }
}
#endif
