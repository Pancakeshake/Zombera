// Scope: the footstep tracker hands VFX the ray's point and closest collider once per emitted footstep sound.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using Zombera.Vfx;

namespace Zombera.Audio.Tests
{
    public sealed class SfxFootstepHookTests
    {
        private const BindingFlags Statics = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly Vector3 Point = new Vector3(4f, 0.5f, -2f);

        private sealed class Recorder : IFootstepListener
        {
            public int Count;
            public Vector3 Position;
            public Collider Ground;
            public bool Zombie;

            public void OnFootstep(Vector3 position, Collider ground, bool zombie)
            {
                Count++;
                Position = position;
                Ground = ground;
                Zombie = zombie;
            }
        }

        [SetUp]
        public void SetUp()
        {
            VfxService.SetFootstepListener(null);
        }

        [TearDown]
        public void TearDown()
        {
            VfxService.SetFootstepListener(null);
        }

        [Test]
        public void Hook_NotifiesOncePerEmittedFootstep()
        {
            var recorder = new Recorder();
            VfxService.SetFootstepListener(recorder);
            var ground = (Collider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));

            Notify(Point, ground, true);

            Assert.That(recorder.Count, Is.EqualTo(1), "one emitted footstep is one VFX call");
            Assert.That(recorder.Position, Is.EqualTo(Point), "the ray's hit point is forwarded");
            Assert.That(recorder.Ground, Is.SameAs(ground), "the ray's closest collider is forwarded");
            Assert.That(recorder.Zombie, Is.True, "zombie steps pass zombie=true");

            Notify(Point, null, false);

            Assert.That(recorder.Count, Is.EqualTo(2), "the next emitted step is a second call");
            Assert.That(recorder.Ground, Is.Null, "nothing hit means a null collider");
            Assert.That(recorder.Zombie, Is.False);
        }

        [Test]
        public void Hook_NoListenerMeansNoCall()
        {
            VfxService.SetFootstepListener(null);
            Assert.DoesNotThrow(() => Notify(Point, null, true));
        }

        [Test]
        public void Tracker_CallsTheHookOnlyAfterTheFootstepSoundPlays()
        {
            var path = Path.Combine(SfxStagePaths.AudioRoot(Source()), "Bridges", "SfxFootstepTracker.cs");
            var text = File.ReadAllText(path);
            var body = MethodBody(text, "private void Emit(");

            Assert.That(body, Does.Contain("service.Play(cue, position,"), "the footstep sound must play first");
            Assert.That(body, Does.Contain("NotifyFootstep(groundPoint, ground, zombie);"),
                "the VFX hook must follow it");
            Assert.That(body.IndexOf("service.Play", StringComparison.Ordinal),
                Is.LessThan(body.IndexOf("NotifyFootstep", StringComparison.Ordinal)), "notify after play");
            Assert.That(body, Does.Contain("if (cue == null) return;"), "no cue means no sound and no hook");
            Assert.That(text, Does.Contain("groundPoint = _hits[i].point;"), "the hook gets the ray's hit point");
            Assert.That(text, Does.Contain("ground = _hits[i].collider;"), "the hook gets the ray's closest collider");
        }

        private static void Notify(Vector3 point, Collider ground, bool zombie)
        {
            var method = typeof(SfxFootstepTracker).GetMethod("NotifyFootstep", Statics);
            Assert.That(method, Is.Not.Null, "SfxFootstepTracker.NotifyFootstep is missing");
            method.Invoke(null, new object[] { point, ground, zombie });
        }

        private static string MethodBody(string text, string signature)
        {
            var start = text.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0) return string.Empty;
            var open = text.IndexOf('{', start);
            if (open < 0) return string.Empty;
            var depth = 0;
            for (var i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0) return text.Substring(open, i - open + 1);
            }

            return string.Empty;
        }

        private static string Source([CallerFilePath] string source = "")
        {
            return source;
        }
    }
}
