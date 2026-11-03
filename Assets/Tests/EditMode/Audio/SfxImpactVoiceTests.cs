// Scope: EditMode coverage for the one-voice impact rule, both event orders, the full buffer and sink ownership.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Vfx;

namespace Zombera.Audio.Tests
{
    public sealed class SfxImpactVoiceTests
    {
        private const BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private static readonly Vector3 Point = new Vector3(1f, 2f, 3f);

        private readonly struct Play
        {
            public readonly SfxCueKind Kind;
            public readonly Vector3 Position;

            public Play(SfxCueKind kind, Vector3 position)
            {
                Kind = kind;
                Position = position;
            }
        }

        private sealed class Recorder : ISfxImpactPlayback
        {
            private readonly List<Play> _plays = new List<Play>();

            public int Count => _plays.Count;
            public Play this[int index] => _plays[index];

            public void PlayImpactCue(SfxCueKind kind, Vector3 position)
            {
                _plays.Add(new Play(kind, position));
            }
        }

        [SetUp]
        public void SetUp()
        {
            VfxService.SetSoundSink(null);
            GameManagerGateway.Instance = new PlayingGateway();
        }

        [TearDown]
        public void TearDown()
        {
            VfxService.SetSoundSink(null);
            GameManagerGateway.Instance = null;
        }

        [Test]
        public void HitThenSink_PlaysOnlyTheSinkCue()
        {
            var plays = new Recorder();
            var bridge = NewBridge(plays, out var sink);

            RaiseHit(bridge, Point, true);
            Assert.That(plays.Count, Is.EqualTo(0), "a hit must wait for the frame flush");

            sink.PlayImpactSound("Bullet.ImpactMetal", Point);
            Assert.That(plays.Count, Is.EqualTo(1), "the sink call consumes the pending hit");
            Assert.That(plays[0].Kind, Is.EqualTo(SfxCueKind.BulletImpactWorld), "the surface cue wins");

            Flush(bridge);
            Assert.That(plays.Count, Is.EqualTo(1), "the consumed hit must not play its own cue");
        }

        [Test]
        public void SinkThenHit_PlaysOnlyTheSinkCue()
        {
            var plays = new Recorder();
            var bridge = NewBridge(plays, out var sink);

            sink.PlayImpactSound("Bullet.ImpactMetal", Point);
            Assert.That(plays.Count, Is.EqualTo(1));

            RaiseHit(bridge, Point, true);
            Flush(bridge);
            Assert.That(plays.Count, Is.EqualTo(1), "a hit after the sink call must not double the voice");
            Assert.That(plays[0].Kind, Is.EqualTo(SfxCueKind.BulletImpactWorld), "the sink cue is the one voice");
        }

        [Test]
        public void HitAlone_PlaysItsOwnCueAfterTheFlush()
        {
            var plays = new Recorder();
            var bridge = NewBridge(plays, out _);

            RaiseHit(bridge, Point, true);
            Assert.That(plays.Count, Is.EqualTo(0), "no VFX means the hit is held, not played at once");

            Flush(bridge);
            Assert.That(plays.Count, Is.EqualTo(1));
            Assert.That(plays[0].Kind, Is.EqualTo(SfxCueKind.BulletImpactFlesh));
            Assert.That(plays[0].Position, Is.EqualTo(Point));
        }

        [Test]
        public void SinkAlone_PlaysItsOwnCue()
        {
            var plays = new Recorder();
            var bridge = NewBridge(plays, out var sink);

            sink.PlayImpactSound("Bullet.ImpactMetal", Point);
            Flush(bridge);

            Assert.That(plays.Count, Is.EqualTo(1));
            Assert.That(plays[0].Kind, Is.EqualTo(SfxCueKind.BulletImpactWorld));
        }

        [Test]
        public void SinkFarFromHit_PlaysTwoVoices()
        {
            var plays = new Recorder();
            var bridge = NewBridge(plays, out var sink);

            RaiseHit(bridge, Point, true);
            sink.PlayImpactSound("Bullet.ImpactMetal", Point + new Vector3(1f, 0f, 0f));
            Assert.That(plays.Count, Is.EqualTo(1));
            Assert.That(plays[0].Kind, Is.EqualTo(SfxCueKind.BulletImpactWorld));

            Flush(bridge);
            Assert.That(plays.Count, Is.EqualTo(2), "an impact more than 0.25 m away is not this hit");
            Assert.That(plays[1].Kind, Is.EqualTo(SfxCueKind.BulletImpactFlesh));
        }

        [Test]
        public void MeleeBlockAndParry_PlayNothing()
        {
            var plays = new Recorder();
            var bridge = NewBridge(plays, out var sink);

            sink.PlayImpactSound("Melee.Block", Point);
            sink.PlayImpactSound("Melee.Parry", Point);
            Flush(bridge);

            Assert.That(plays.Count, Is.EqualTo(0), "SfxBlockCueRoute already owns block and parry audio");
        }

        [Test]
        public void FullBuffer_NeverDropsAHit()
        {
            var plays = new Recorder();
            var bridge = NewBridge(plays, out _);

            for (var i = 0; i < SfxImpactVoice.Capacity; i++)
                RaiseHit(bridge, Point + new Vector3(i * 3f, 0f, 0f), true);
            Assert.That(plays.Count, Is.EqualTo(0), "the buffer holds a full frame of hits");

            RaiseHit(bridge, Point + new Vector3(100f, 0f, 0f), true);
            Assert.That(plays.Count, Is.EqualTo(1), "the incoming hit plays rather than being dropped");

            Flush(bridge);
            Assert.That(plays.Count, Is.EqualTo(SfxImpactVoice.Capacity + 1));
        }

        [Test]
        public void OnDisable_DoesNotClearASinkAnotherOwnerInstalled()
        {
            var bridge = (SfxGameplayBridge)FormatterServices.GetUninitializedObject(typeof(SfxGameplayBridge));
            SetField(bridge, "_worldSubscribed", true);
            SetField(bridge, "_busSubscribed", true);
            Invoke(bridge, "OnEnable");

            var ours = GetField(bridge, "_impactSink").GetValue(bridge) as SfxImpactSoundSink;
            Assert.That(ours, Is.Not.Null, "OnEnable must create and register the bridge sink");
            Assert.That(VfxService.SoundSink, Is.SameAs(ours));

            var other = new OtherSink();
            VfxService.SetSoundSink(other);
            Invoke(bridge, "OnDisable");
            Assert.That(VfxService.SoundSink, Is.SameAs(other), "another owner's sink must survive our OnDisable");

            VfxService.SetSoundSink(ours);
            Invoke(bridge, "OnDisable");
            Assert.That(VfxService.SoundSink, Is.Null, "our own sink is cleared");
        }

        private static SfxGameplayBridge NewBridge(Recorder plays, out SfxImpactSoundSink sink)
        {
            var bridge = (SfxGameplayBridge)FormatterServices.GetUninitializedObject(typeof(SfxGameplayBridge));
            var voice = new SfxImpactVoice(plays);
            SetField(bridge, "_impactVoice", voice);
            sink = new SfxImpactSoundSink(voice, message => { });
            SetField(bridge, "_impactSink", sink);
            return bridge;
        }

        private static void RaiseHit(SfxGameplayBridge bridge, Vector3 point, bool hitUnit)
        {
            var hit = new WeaponHitEvent { Point = point, HitUnit = hitUnit };
            Invoke(bridge, "OnWeaponHit", hit);
        }

        private static void Flush(SfxGameplayBridge bridge)
        {
            Invoke(bridge, "FlushPendingImpacts");
        }

        private static void Invoke(object target, string name, params object[] arguments)
        {
            var method = target.GetType().GetMethod(name, PrivateInstance);
            Assert.That(method, Is.Not.Null, target.GetType().Name + "." + name + " is missing");
            method.Invoke(target, arguments);
        }

        private static void SetField(object target, string name, object value)
        {
            GetField(target, name).SetValue(target, value);
        }

        private static FieldInfo GetField(object target, string name)
        {
            var field = target.GetType().GetField(name, PrivateInstance);
            Assert.That(field, Is.Not.Null, target.GetType().Name + "." + name + " is missing");
            return field;
        }

        private sealed class OtherSink : IImpactSoundSink
        {
            public void PlayImpactSound(string cueId, Vector3 point)
            {
            }
        }

        private sealed class PlayingGateway : IGameManagerGateway
        {
            public GameState CurrentState => GameState.Playing;
            public bool IsLoadingSession => false;
            public bool IsInitialized => true;

            public void SetGameState(GameState newState)
            {
            }

            public void RegisterSystem<T>(T system) where T : Component
            {
            }

            public void LoadGame(string slotId)
            {
            }

            public void InitializeSystems()
            {
            }

            public void StartNewGame()
            {
            }

            public void StartNewGame(WorldSessionRequest request)
            {
            }

            public void QuitToMainMenu()
            {
            }
        }
    }
}
