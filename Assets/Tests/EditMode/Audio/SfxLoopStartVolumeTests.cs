// Scope: SfxService.GetLoopStartVolume returns the volume a loop's voice was given at StartLoop (cue
// volume with jitter, caller scale and the indoor gain), recorded per voice, and not the live voice
// volume that SetLoopParams retunes. The offline NUnit host cannot construct an AudioSource, so the
// service is built with GetUninitializedObject (like SfxIndoorGainHookTests): StartVolumeFor is the
// Unity-free half of ConfigureSource, StopLoop/ReleaseVoice clears the record, and SetLoopParams is
// proved not to touch that record by reading its method body.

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
    public sealed class SfxLoopStartVolumeTests
    {
        private const BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private const int Handle = 41;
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
        public void Service_StartVolumeIncludesTheIndoorGain()
        {
            var service = NewService();
            var cue = NewCue(0.6f, 0f, 1f);
            GameEnvironment.PublishInteriorFocus(true, ListenerHouse);
            var outside = new Vector3(100000f, 0f, 100000f);

            var recorded = StartVolume(service, 0, cue, outside, false, 1f);
            MarkLoop(service, 0, Handle);

            Assert.That(recorded, Is.EqualTo(0.3f).Within(0.0001f));
            Assert.That(service.GetLoopStartVolume(Handle), Is.EqualTo(0.3f).Within(0.0001f));
        }

        [Test]
        public void Service_StartVolumeIncludesCueJitter()
        {
            var service = NewService();
            var cue = NewCue(0.6f, 0.25f, 1f);
            GameEnvironment.PublishInteriorFocus(false, -1);
            var random = new System.Random(0);
            var expected = Mathf.Clamp01(0.6f * (1f + ((float)random.NextDouble() * 2f - 1f) * 0.25f));

            var recorded = StartVolume(service, 0, cue, Vector3.zero, false, 1f);
            MarkLoop(service, 0, Handle);

            Assert.That(recorded, Is.EqualTo(expected).Within(0.000001f));
            Assert.That(service.GetLoopStartVolume(Handle), Is.EqualTo(expected).Within(0.000001f));
        }

        [Test]
        public void Service_SetLoopParamsDoesNotRewriteTheStartVolume()
        {
            var source = File.ReadAllText(Path.Combine(AudioRoot(), "SfxService.cs"));
            var start = source.IndexOf("public bool SetLoopParams", StringComparison.Ordinal);
            var end = source.IndexOf("public float GetLoopStartVolume", StringComparison.Ordinal);

            Assert.That(start, Is.GreaterThanOrEqualTo(0), "SfxService.SetLoopParams is missing");
            Assert.That(end, Is.GreaterThan(start), "SfxService.GetLoopStartVolume is missing");
            var body = source.Substring(start, end - start);
            Assert.That(body, Does.Contain("_sources[i].volume = Mathf.Clamp01(volume01);"),
                "SetLoopParams must clamp the live voice volume");
            Assert.That(body, Does.Not.Contain("_loopStartVolumes"),
                "SetLoopParams must never write the volume recorded at StartLoop");
        }

        [Test]
        public void Service_GetLoopStartVolumeIsZeroAfterStopLoop()
        {
            var service = NewService();
            var cue = NewCue(0.6f, 0f, 1f);
            GameEnvironment.PublishInteriorFocus(true, ListenerHouse);
            StartVolume(service, 0, cue, new Vector3(100000f, 0f, 100000f), false, 1f);
            MarkLoop(service, 0, Handle);

            service.StopLoop(Handle);

            Assert.That(service.GetLoopStartVolume(Handle), Is.EqualTo(0f));
        }

        [TestCase(0)]
        [TestCase(999)]
        public void Service_GetLoopStartVolumeIsZeroForAnUnknownHandle(int handle)
        {
            var service = NewService();
            var cue = NewCue(0.6f, 0f, 1f);
            GameEnvironment.PublishInteriorFocus(false, -1);
            StartVolume(service, 0, cue, Vector3.zero, false, 1f);
            MarkLoop(service, 0, Handle);

            Assert.That(service.GetLoopStartVolume(handle), Is.EqualTo(0f));
        }

        [Test]
        public void Service_StartVolumeIsWiredIntoConfigureSourceAndReleased()
        {
            var source = File.ReadAllText(Path.Combine(AudioRoot(), "SfxService.cs"));

            Assert.That(Regex.IsMatch(source,
                    @"source\.volume = StartVolumeFor\(voice, cue, position, is2D, volumeScale\);"),
                Is.True, "ConfigureSource must record the volume it gives the voice");
            Assert.That(Regex.IsMatch(source, @"_loopStartVolumes\[voice\] = 0f;"),
                Is.True, "ReleaseVoice must clear the recorded start volume");
        }

#pragma warning disable SYSLIB0050
        private static SfxService NewService()
        {
            var service = (SfxService)FormatterServices.GetUninitializedObject(typeof(SfxService));
            Field("_indoorOutsideGain").SetValue(service, OutsideGain);
            Field("_random").SetValue(service, new System.Random(0));
            Field("_sources").SetValue(service, new AudioSource[1]);
            Field("_states").SetValue(service, new SfxVoiceState[1]);
            Field("_voiceCueKeys").SetValue(service, new int[1]);
            Field("_voiceLoopHandles").SetValue(service, new int[1]);
            Field("_loopStartVolumes").SetValue(service, new float[1]);
            Field("_follow").SetValue(service, new Transform[1]);
            Field("_gate").SetValue(service, new SfxVoiceGate(8));
            return service;
        }

        private static SfxCue NewCue(float volume, float jitter, float spatialBlend)
        {
            var cue = (SfxCue)FormatterServices.GetUninitializedObject(typeof(SfxCue));
            Field(typeof(SfxCue), "_volume").SetValue(cue, volume);
            Field(typeof(SfxCue), "_volumeJitter").SetValue(cue, jitter);
            Field(typeof(SfxCue), "_spatialBlend").SetValue(cue, spatialBlend);
            return cue;
        }
#pragma warning restore SYSLIB0050

        private static void MarkLoop(SfxService service, int voice, int handle)
        {
            var states = (SfxVoiceState[])Field("_states").GetValue(service);
            states[voice].Active = true;
            states[voice].Loop = true;
            ((int[])Field("_voiceLoopHandles").GetValue(service))[voice] = handle;
        }

        private static float StartVolume(SfxService service, int voice, SfxCue cue, Vector3 position, bool is2D,
            float volumeScale)
        {
            var method = typeof(SfxService).GetMethod("StartVolumeFor", PrivateInstance);
            Assert.That(method, Is.Not.Null, "SfxService.StartVolumeFor is missing");
            return (float)method.Invoke(service, new object[] { voice, cue, position, is2D, volumeScale });
        }

        private static FieldInfo Field(string name)
        {
            return Field(typeof(SfxService), name);
        }

        private static FieldInfo Field(Type type, string name)
        {
            var field = type.GetField(name, PrivateInstance)
                        ?? type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null) throw new MissingFieldException(type.Name, name);
            return field;
        }

        private static string AudioRoot([CallerFilePath] string source = "")
        {
            return SfxStagePaths.AudioRoot(source);
        }
    }
}
