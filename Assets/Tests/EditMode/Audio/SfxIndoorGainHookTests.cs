// Scope: SfxService really applies SfxIndoorGain to the voice volume, and reads the cut-away house pair from
// Core (the same GameEnvironment focus HouseInteriorViewService publishes). Offline the service is built with
// GetUninitializedObject because constructing an AudioSource needs the editor runtime; the rule itself is pure.

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using Zombera.Core.Environment;

namespace Zombera.Audio.Tests
{
    public sealed class SfxIndoorGainHookTests
    {
        private const BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private const float OutsideGain = 0.5f;
        private const int ListenerHouse = 7;

        [SetUp]
        public void SetUp()
        {
            GameEnvironment.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            GameEnvironment.ResetForTests();
        }

        [Test]
        public void Service_Outdoors_KeepsUnityVolume()
        {
            var service = NewService();
            var cue = NewCue(1f);
            GameEnvironment.PublishInteriorFocus(false, -1);

            Assert.That(IndoorGain(service, cue, Vector3.zero, false), Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void Service_IndoorsPositionalOutsideSource_AppliesOutsideGain()
        {
            var service = NewService();
            var cue = NewCue(1f);
            GameEnvironment.PublishInteriorFocus(true, ListenerHouse);
            // Far from every registered house, so the source resolves to OutsideHouseId.
            var point = new Vector3(100000f, 0f, 100000f);
            Assert.That(IndoorGain(service, cue, point, false),
                Is.EqualTo(OutsideGain).Within(0.0001f));
        }

        [Test]
        public void Service_IndoorsTwoD_KeepsUnityVolume()
        {
            var service = NewService();
            var cue = NewCue(1f);
            GameEnvironment.PublishInteriorFocus(true, ListenerHouse);

            Assert.That(IndoorGain(service, cue, Vector3.zero, true), Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void Service_IndoorsNonPositionalCue_KeepsUnityVolume()
        {
            var service = NewService();
            var cue = NewCue(0f);
            GameEnvironment.PublishInteriorFocus(true, ListenerHouse);

            Assert.That(IndoorGain(service, cue, Vector3.zero, false), Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void Service_ConfigureSourceMultipliesIndoorGain()
        {
            var source = File.ReadAllText(Path.Combine(AudioRoot(), "SfxService.cs"));

            Assert.That(Regex.IsMatch(source,
                    @"source\.volume = StartVolumeFor\(voice, cue, position, is2D, volumeScale\);"),
                Is.True, "ConfigureSource must give the voice the recorded start volume");
            Assert.That(Regex.IsMatch(source,
                    @"ComputeVolume\(cue\) \* volumeScale \* IndoorGainFor\(cue, position, is2D\);"),
                Is.True, "StartVolumeFor must multiply the indoor gain into the voice volume at play");
            Assert.That(source, Does.Contain("GameEnvironment.InteriorFocusInside"),
                "the listener side must use the cut-away interior focus, not the listener position");
            Assert.That(source, Does.Contain("HouseRegistry.TryGetHouseAt(position, out var house)"),
                "the source side must resolve its house from the play position");
        }

        private static float IndoorGain(SfxService service, SfxCue cue, Vector3 position, bool is2D)
        {
            var method = typeof(SfxService).GetMethod("IndoorGainFor", PrivateInstance);
            Assert.That(method, Is.Not.Null, "SfxService.IndoorGainFor is missing");
            return (float)method.Invoke(service, new object[] { cue, position, is2D });
        }

#pragma warning disable SYSLIB0050
        private static SfxService NewService()
        {
            var service = (SfxService)FormatterServices.GetUninitializedObject(typeof(SfxService));
            Field(typeof(SfxService), "_indoorOutsideGain").SetValue(service, OutsideGain);
            return service;
        }

        private static SfxCue NewCue(float spatialBlend)
        {
            var cue = (SfxCue)FormatterServices.GetUninitializedObject(typeof(SfxCue));
            Field(typeof(SfxCue), "_spatialBlend").SetValue(cue, spatialBlend);
            return cue;
        }
#pragma warning restore SYSLIB0050

        private static FieldInfo Field(Type type, string name)
        {
            var field = type.GetField(name, PrivateInstance);
            if (field == null) throw new MissingFieldException(type.Name, name);
            return field;
        }

        private static string AudioRoot([CallerFilePath] string source = "")
        {
            return SfxStagePaths.AudioRoot(source);
        }
    }
}
