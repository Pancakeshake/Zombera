// Scope: F1b-1 EditMode tests - FireSfxAdapter tier-to-cue mapping and loop retuning against a recording service.
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Audio;
using Zombera.Fire;
using Zombera.World.Fire;

namespace Zombera.Tests.Fire
{
    [TestFixture]
    public sealed class FireSfxAdapterTests
    {
        private readonly List<Object> _created = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            }

            _created.Clear();
        }

        [Test]
        public void StartLoopMapsEveryTierToItsAuthoredFireCue()
        {
            var small = NewCue();
            var medium = NewCue();
            var big = NewCue();
            var service = new RecordingSfxService();
            var adapter = new FireSfxAdapter(service, NewLibrary(small, medium, big));

            Assert.That(adapter.StartLoop(FireTier.Small, null), Is.EqualTo(RecordingSfxService.Handle));
            Assert.That(service.LastCue, Is.SameAs(small));

            Assert.That(adapter.StartLoop(FireTier.Medium, null), Is.EqualTo(RecordingSfxService.Handle));
            Assert.That(service.LastCue, Is.SameAs(medium));

            Assert.That(adapter.StartLoop(FireTier.Big, null), Is.EqualTo(RecordingSfxService.Handle));
            Assert.That(service.LastCue, Is.SameAs(big));

            Assert.That(adapter.StartLoop(FireTier.Floor, null), Is.EqualTo(RecordingSfxService.Handle));
            Assert.That(service.LastCue, Is.SameAs(small));
            Assert.That(service.StartCalls, Is.EqualTo(4));
        }

        [Test]
        public void SetLoopScalesTheRecordedStartVolumeAndKeepsPitchAtOne()
        {
            var service = new RecordingSfxService { StartVolume = 0.5f };
            var adapter = new FireSfxAdapter(service, NewLibrary(NewCue(), NewCue(), NewCue()));

            adapter.SetLoop(7, 0.4f);

            Assert.That(service.SetCalls, Is.EqualTo(1));
            Assert.That(service.LastHandle, Is.EqualTo(7));
            Assert.That(service.LastVolume, Is.EqualTo(0.2f).Within(1e-5f));
            Assert.That(service.LastPitch, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void SetLoopWithAZeroStartVolumeSkipsTheCall()
        {
            var service = new RecordingSfxService { StartVolume = 0f };
            var adapter = new FireSfxAdapter(service, NewLibrary(NewCue(), NewCue(), NewCue()));

            adapter.SetLoop(7, 0.4f);

            Assert.That(service.SetCalls, Is.EqualTo(0));
        }

        [Test]
        public void StopLoopForwardsTheHandle()
        {
            var service = new RecordingSfxService();
            var adapter = new FireSfxAdapter(service, NewLibrary(NewCue(), NewCue(), NewCue()));

            adapter.StopLoop(7);

            Assert.That(service.StoppedHandle, Is.EqualTo(7));
        }

        [Test]
        public void MissingServiceOrCueReturnsZero()
        {
            var noService = new FireSfxAdapter(null, NewLibrary(NewCue(), NewCue(), NewCue()));
            Assert.That(noService.StartLoop(FireTier.Small, null), Is.EqualTo(0));

            var service = new RecordingSfxService();
            var noCue = new FireSfxAdapter(service, null);
            Assert.That(noCue.StartLoop(FireTier.Small, null), Is.EqualTo(0));
            Assert.That(service.StartCalls, Is.EqualTo(0));
        }

        [Test]
        public void StartLoopRetriesTheLibrarySearchAfterFiveSecondsAndFindsALibraryLoadedLater()
        {
            var clock = 0f;
            var service = new RecordingSfxService();
            var libraries = new SfxCueLibrary[0];
            var finderCalls = 0;
            var adapter = new FireSfxAdapter(service, null, () => clock, () =>
            {
                finderCalls++;
                return libraries;
            });

            Assert.That(adapter.StartLoop(FireTier.Small, null), Is.EqualTo(0),
                "first resolve with no library");
            Assert.That(finderCalls, Is.EqualTo(1), "the first resolve searches once");

            var library = NewLibrary(NewCue(), NewCue(), NewCue());
            libraries = new[] { library };

            clock = 1f;
            Assert.That(adapter.StartLoop(FireTier.Small, null), Is.EqualTo(0),
                "a resolve before the retry window must not search again");
            Assert.That(finderCalls, Is.EqualTo(1), "the throttled resolve must not call the finder");

            clock = 6f;
            Assert.That(adapter.StartLoop(FireTier.Small, null), Is.EqualTo(RecordingSfxService.Handle),
                "a resolve after the retry window finds the library that appeared");
            Assert.That(service.LastCue, Is.SameAs(library.FireSmall));
            Assert.That(service.StartCalls, Is.EqualTo(1));
            Assert.That(finderCalls, Is.EqualTo(2), "the retry searches once more");
        }

        private SfxCue NewCue()
        {
            var cue = ScriptableObject.CreateInstance<SfxCue>();
            _created.Add(cue);
            return cue;
        }

        private SfxCueLibrary NewLibrary(SfxCue small, SfxCue medium, SfxCue big)
        {
            var library = ScriptableObject.CreateInstance<SfxCueLibrary>();
            _created.Add(library);
            SetPrivate(library, "_fireSmall", small);
            SetPrivate(library, "_fireMedium", medium);
            SetPrivate(library, "_fireBig", big);
            return library;
        }

        private static void SetPrivate(object target, string name, object value)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, name);
            field.SetValue(target, value);
        }

        private sealed class RecordingSfxService : FireSfxAdapter.IFireSfxService
        {
            public const int Handle = 42;

            public SfxCue LastCue;
            public int StartCalls;
            public int SetCalls;
            public int StoppedHandle;
            public int LastHandle;
            public float LastVolume;
            public float LastPitch;
            public float StartVolume;

            public int StartLoop(SfxCue cue, Transform follow, string sourceTag)
            {
                StartCalls++;
                LastCue = cue;
                return Handle;
            }

            public void SetLoopParams(int handle, float volume01, float pitch)
            {
                SetCalls++;
                LastHandle = handle;
                LastVolume = volume01;
                LastPitch = pitch;
            }

            public float GetLoopStartVolume(int handle) => StartVolume;

            public void StopLoop(int handle) => StoppedHandle = handle;
        }
    }
}
