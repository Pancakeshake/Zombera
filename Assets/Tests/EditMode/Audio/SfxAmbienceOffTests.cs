using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;

namespace Zombera.Audio.Tests
{
    /// <summary>
    ///     Proves the two ambience-off switches. The reflection cases also run in the offline NUnit host,
    ///     where constructing a Unity object throws; the GameObject cases need the editor runtime.
    /// </summary>
    public sealed class SfxAmbienceOffTests
    {
        private const BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        /// <summary>Records bed creation without touching Unity, so the Awake switch is measurable offline.</summary>
        private sealed class RecordingController : SfxAmbientController
        {
            public List<string> Beds = new List<string>();

            protected override AudioSource CreateBed(string bedName, SfxCue cue)
            {
                Beds.Add(bedName);
                return null;
            }
        }

        [Test]
        public void BedsOff_AwakeCreatesNoBeds()
        {
            var controller = NewController(false);

            Assert.That(controller.Beds, Is.Empty);
            Assert.That(Bed(controller, "_day"), Is.Null);
            Assert.That(Bed(controller, "_night"), Is.Null);
            Assert.That(Bed(controller, "_wind"), Is.Null);
        }

        [Test]
        public void BedsOn_AwakeCreatesTheFourBeds()
        {
            var controller = NewController(true);

            Assert.That(controller.Beds, Is.EqualTo(new[] { "AmbientDay", "AmbientNight", "AmbientWind", "AmbientCity" }));
        }

        [Test]
        public void WeatherOff_TickWeatherCreatesNoLayer()
        {
            var bridge = NewBridge(false);
            Invoke(bridge, "TickWeather");

            Assert.That(Weather(bridge), Is.Null);
        }

        [Test]
        public void WeatherOn_CreateWeatherLayerCreatesOneLayer()
        {
            var bridge = NewBridge(true);
            Invoke(bridge, "CreateWeatherLayer");
            try
            {
                Assert.That(Weather(bridge), Is.Not.Null);
            }
            finally
            {
                Invoke(bridge, "DisposeWeatherLayer");
            }
        }

#if UNITY_EDITOR
        [Test]
        public void BedsOff_ActivatedGameObject_HasNoPlayingChildSource()
        {
            var clip = AudioClip.Create("SfxAmbienceOffTest", 441, 1, 44100, false);
            SfxCue cue = null;
            GameObject root = null;
            try
            {
                cue = NewCue(clip);
                root = NewControllerObject(cue, false);
                var sources = root.GetComponentsInChildren<AudioSource>(true);
                Assert.That(sources.Length, Is.EqualTo(0));
                foreach (var source in sources) Assert.That(source.isPlaying, Is.False);
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                if (cue != null) UnityEngine.Object.DestroyImmediate(cue);
                UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void BedsOn_ActivatedGameObject_CreatesThreeChildSources()
        {
            var clip = AudioClip.Create("SfxAmbienceOnTest", 441, 1, 44100, false);
            SfxCue cue = null;
            GameObject root = null;
            try
            {
                cue = NewCue(clip);
                root = NewControllerObject(cue, true);
                Assert.That(root.GetComponentsInChildren<AudioSource>(true).Length, Is.EqualTo(3));
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                if (cue != null) UnityEngine.Object.DestroyImmediate(cue);
                UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void WeatherTick_OffAndOn_FollowTheSwitch()
        {
            var off = NewBridge(false);
            Invoke(off, "TickWeather");
            Assert.That(Weather(off), Is.Null);

            var on = NewBridge(true);
            Invoke(on, "TickWeather");
            try
            {
                Assert.That(Weather(on), Is.Not.Null);
            }
            finally
            {
                Invoke(on, "DisposeWeatherLayer");
            }
        }
#endif

#pragma warning disable SYSLIB0050
        private static RecordingController NewController(bool bedsEnabled)
        {
            var controller = (RecordingController)FormatterServices.GetUninitializedObject(typeof(RecordingController));
            Field(typeof(RecordingController), "Beds").SetValue(controller, new List<string>());
            Field(typeof(SfxAmbientController), "_bedsEnabled").SetValue(controller, bedsEnabled);
            Invoke(controller, "Awake");
            return controller;
        }

        private static SfxGameplayBridge NewBridge(bool enabled)
        {
            var bridge = (SfxGameplayBridge)FormatterServices.GetUninitializedObject(typeof(SfxGameplayBridge));
            Field(typeof(SfxGameplayBridge), "_weatherAudioEnabled").SetValue(bridge, enabled);
            return bridge;
        }
#pragma warning restore SYSLIB0050

        private static object Bed(SfxAmbientController controller, string name)
        {
            return Field(typeof(SfxAmbientController), name).GetValue(controller);
        }

        private static object Weather(SfxGameplayBridge bridge)
        {
            return Field(typeof(SfxGameplayBridge), "_weather").GetValue(bridge);
        }

        private static void Invoke(object target, string name)
        {
            var method = Method(target.GetType(), name);
            method.Invoke(target, null);
        }

        private static MethodInfo Method(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                var method = current.GetMethod(name, PrivateInstance);
                if (method != null) return method;
            }

            throw new MissingMethodException(type.Name, name);
        }

        private static FieldInfo Field(Type type, string name)
        {
            var field = type.GetField(name, PrivateInstance);
            if (field == null) throw new MissingFieldException(type.Name, name);
            return field;
        }

#if UNITY_EDITOR
        private static SfxCue NewCue(AudioClip clip)
        {
            var cue = ScriptableObject.CreateInstance<SfxCue>();
            Field(typeof(SfxCue), "_clips").SetValue(cue, new[] { clip });
            return cue;
        }

        private static GameObject NewControllerObject(SfxCue cue, bool bedsEnabled)
        {
            var root = new GameObject("SfxAmbienceOffTest");
            root.SetActive(false);
            var controller = root.AddComponent<SfxAmbientController>();
            Field(typeof(SfxAmbientController), "_bedsEnabled").SetValue(controller, bedsEnabled);
            Field(typeof(SfxAmbientController), "_dayCue").SetValue(controller, cue);
            Field(typeof(SfxAmbientController), "_nightCue").SetValue(controller, cue);
            Field(typeof(SfxAmbientController), "_windCue").SetValue(controller, cue);
            root.SetActive(true);
            // Activation does not fire Awake in edit mode.
            Invoke(controller, "Awake");
            return root;
        }
#endif
    }
}
