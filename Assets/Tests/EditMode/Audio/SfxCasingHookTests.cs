using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    /// <summary>CONTROL: the casing event has exactly one bridge subscription and one matching unsubscribe.</summary>
    public sealed class SfxCasingHookTests
    {
        [Test]
        public void Casing_HasOneBridgeHook()
        {
            var audio = AudioRoot();
            var bridges = Path.Combine(audio, "Bridges");
            var partialPath = Path.Combine(bridges, "SfxGameplayBridge.Casings.cs");
            Assert.That(File.Exists(partialPath), Is.True, "missing " + partialPath);

            var partial = File.ReadAllText(partialPath);
            Assert.That(Regex.Matches(partial, @"Subscribe<CasingLandedEvent>").Count, Is.EqualTo(1),
                "the casing partial must subscribe CasingLandedEvent exactly once");
            Assert.That(Regex.Matches(partial, @"Unsubscribe<CasingLandedEvent>").Count, Is.EqualTo(1),
                "the casing partial must unsubscribe CasingLandedEvent exactly once");
            Assert.That(partial, Does.Contain("!gameEvent.HardSurface"), "soft/no-hit landings must be dropped");

            var core = File.ReadAllText(Path.Combine(bridges, "SfxGameplayBridge.cs"));
            Assert.That(core, Does.Contain("SubscribeCasings(_bus);"));
            Assert.That(core, Does.Contain("UnsubscribeCasings(_bus);"));
        }

        [Test]
        public void Casing_SelectorIsAllocationFreeSwitch()
        {
            var selector = File.ReadAllText(Path.Combine(AudioRoot(), "Bridges", "SfxCasingCueSelector.cs"));
            Assert.That(selector, Does.Contain("case CasingCaliber.P9"));
            Assert.That(selector, Does.Contain("case CasingCaliber.R556"));
            Assert.That(selector, Does.Contain("case CasingCaliber.R762"));
            Assert.That(selector, Does.Contain("case CasingCaliber.Sg"));
            Assert.That(selector, Does.Contain("case CasingCaliber.B50"));
            Assert.That(selector, Does.Not.Contain("new "));
        }

        private static string AudioRoot()
        {
            return Path.Combine(Root(), "Assets", "01_Game", "00_Framework", "Audio");
        }

        private static string Root([CallerFilePath] string source = "")
        {
            return SfxStagePaths.Root(source);
        }
    }
}
