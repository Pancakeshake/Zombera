using System;
using System.IO;
using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    /// <summary>
    /// S7 hook contract for the five cues the S5 sweep listed as unhooked: Build.Place plays on the
    /// placement host's PlacementConfirmed, and the four Amb* beds resolve their cue by kind from
    /// the library the bridge binds into SfxAmbientController, then follow the day/night phase,
    /// the weather and the city footprint. Each kind must be named exactly once outside the library.
    /// </summary>
    public sealed class SfxAmbienceBuildHookTests
    {
        [Test]
        public void BuildPlace_PlaysOnTheHostsPlacementConfirmed()
        {
            var audio = AudioRoot();
            var bridge = File.ReadAllText(Path.Combine(audio, "Bridges", "SfxGameplayBridge.cs"));
            Assert.That(bridge, Does.Contain("SubscribeBuildPlace(_bus);"));
            Assert.That(bridge, Does.Contain("UnsubscribeBuildPlace(_bus);"));

            var partial = File.ReadAllText(Path.Combine(audio, "Bridges", "SfxGameplayBridge.BuildPlace.cs"));
            Assert.That(partial, Does.Contain("bus.Subscribe<BuildModeChangedEvent>(OnBuildModeChanged);"));
            Assert.That(partial, Does.Contain("bus.Unsubscribe<BuildModeChangedEvent>(OnBuildModeChanged);"));
            Assert.That(partial, Does.Contain("if (!(gameEvent.Source is PlayerPlacementHost host)) return;"),
                "the host is taken from the BuildModeChangedEvent it publishes, not found by a scene search");
            Assert.That(partial, Does.Contain("host.PlacementConfirmed += OnConfirmed;"));
            Assert.That(partial, Does.Contain("_host.PlacementConfirmed -= OnConfirmed;"));
            Assert.That(MethodBody(partial, "private void UnsubscribeBuildPlace("), Does.Contain("DetachPlacementHost();"),
                "teardown must drop the host subscription");
            Assert.That(MethodBody(partial, "private void OnPlacementConfirmed("), Does.Contain("if (!GameplayActive()) return;"),
                "a placement must not play outside a world session");
            Assert.That(partial, Does.Contain("Play(SfxCueKind.BuildPlace, new Vector3(point.X, point.Y, point.Z), TagBuildPlace);"),
                "the cue must play at the confirmed pose");
            Assert.That(CountOutsideLibrary(audio, "SfxCueKind.BuildPlace"), Is.EqualTo(1));
        }

        [Test]
        public void AmbDay_BedFallsBackToTheLibraryDayCue()
        {
            AssertBedResolvesByKind("_dayCue", "AmbDay", "AmbientDay");
            Assert.That(ReadBridge(), Does.Contain("_ambient.SetNight(phase == TimeOfDayPhase.Night || phase == TimeOfDayPhase.Dusk);"),
                "the day bed still follows the DayNightController phase");
        }

        [Test]
        public void AmbNight_BedFallsBackToTheLibraryNightCue()
        {
            AssertBedResolvesByKind("_nightCue", "AmbNight", "AmbientNight");
            Assert.That(ReadController(), Does.Contain("SetBedVolume(_night, _nightCue, _volume, Mathf.Sin(nightAngle));"),
                "the night bed is the sine half of the equal-power crossfade");
        }

        [Test]
        public void AmbWind_DucksUnderStormWindOnWeatherChanged()
        {
            AssertBedResolvesByKind("_windCue", "AmbWind", "AmbientWind");
            Assert.That(SfxWeatherMix.AmbientWindGain("Clear", 0f), Is.EqualTo(1f));
            Assert.That(SfxWeatherMix.AmbientWindGain("Rain", 1f), Is.EqualTo(1f));
            Assert.That(SfxWeatherMix.AmbientWindGain("Storm", 1f), Is.EqualTo(0f),
                "the calm wind bed must duck out while the storm-wind bed plays");

            var partial = ReadAmbience();
            Assert.That(partial, Does.Contain("GameEnvironment.WeatherChanged += OnWeatherWind;"));
            Assert.That(partial, Does.Contain("GameEnvironment.WeatherChanged -= OnWeatherWind;"));
            Assert.That(partial, Does.Contain("_ambient.SetWind(SfxWeatherMix.AmbientWindGain(weatherId, GameEnvironment.Rain01));"));
        }

        [Test]
        public void AmbCity_FadesInsideTheCityFootprintAtOneHertz()
        {
            AssertBedResolvesByKind("_cityCue", "AmbCity", "AmbientCity");
            var bridge = ReadBridge();
            Assert.That(bridge, Does.Contain("TickCityZone();"), "the bridge Update must tick the zone check");
            Assert.That(bridge, Does.Contain("AttachAmbience();"));
            Assert.That(bridge, Does.Contain("DetachAmbience();"));

            var partial = ReadAmbience();
            Assert.That(partial, Does.Contain("private const float CityZoneCheckSeconds = 1f;"));
            var tick = MethodBody(partial, "private void TickCityZone()");
            Assert.That(tick, Does.Contain("Time.time < _nextCityZoneTime) return;"), "the zone check runs at most once per second");
            Assert.That(tick, Does.Contain("_ambient.SetCity(_cityFootprint.Contains(position.x, position.z));"));
            Assert.That(MethodBody(partial, "private CityRegionAsset Resolve()"), Does.Contain("_resolved = true;"),
                "the region lookup searches the scene once per world session, not every tick");
        }

        private static void AssertBedResolvesByKind(string field, string kind, string bedName)
        {
            var controller = ReadController();
            Assert.That(controller, Does.Contain(field + " = Fill(" + field + ", library, SfxCueKind." + kind + ");"),
                kind + " must fall back to the library cue when the prefab leaves " + field + " empty");
            Assert.That(controller, Does.Contain("CreateBed(\"" + bedName + "\", " + field + ")"));
            Assert.That(ReadAmbience(), Does.Contain("_ambient.Bind(_library);"), "the bridge must bind its library into the beds");
            Assert.That(CountOutsideLibrary(AudioRoot(), "SfxCueKind." + kind), Is.EqualTo(1),
                "SfxCueKind." + kind + " must have exactly one route outside the library");
        }

        private static string ReadController() => File.ReadAllText(Path.Combine(AudioRoot(), "SfxAmbientController.cs"));

        private static string ReadBridge() => File.ReadAllText(Path.Combine(AudioRoot(), "Bridges", "SfxGameplayBridge.cs"));

        private static string ReadAmbience() => File.ReadAllText(Path.Combine(AudioRoot(), "Bridges", "SfxGameplayBridge.Ambience.cs"));

        private static int CountOutsideLibrary(string audio, string needle)
        {
            var count = 0;
            foreach (var file in Directory.GetFiles(audio, "*.cs", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(file) == "SfxCueLibrary.cs") continue;
                count += CountWord(File.ReadAllText(file), needle);
            }
            return count;
        }

        // Whole-word count, so SfxCueKind.AmbDay does not also match a longer kind name.
        private static int CountWord(string text, string needle)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                var end = index + needle.Length;
                if (end >= text.Length || !char.IsLetterOrDigit(text[end])) count++;
                index = end;
            }
            return count;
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

        private static string AudioRoot()
        {
            var audio = Path.Combine(StageRoot(), "Assets", "01_Game", "00_Framework", "Audio");
            Assert.That(Directory.Exists(audio), Is.True, "Audio folder not found at " + audio);
            return audio;
        }

        private static string StageRoot()
        {
            // Offline harness: ZOMBERA_SFX_MAPPING points at the stage's mapping.md. In the Unity Editor that
            // variable does not exist, so fall back to the project root exactly like SfxExplosionHookTests.
            var mapping = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_MAPPING");
            if (!string.IsNullOrEmpty(mapping) && File.Exists(mapping))
            {
                var mapped = Path.GetDirectoryName(mapping);
                if (!string.IsNullOrEmpty(mapped) && Directory.Exists(Path.Combine(mapped, "Assets"))) return mapped;
            }
            return RepoRoot();
        }

        private static string RepoRoot()
        {
            var configured = System.Environment.GetEnvironmentVariable("ZOMBERA_ROOT");
            if (!string.IsNullOrEmpty(configured) && File.Exists(Path.Combine(configured, "AGENTS.md"))) return configured;
            foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
            {
                if (string.IsNullOrEmpty(start)) continue;
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) return directory.FullName;
                    directory = directory.Parent;
                }
            }
            throw new DirectoryNotFoundException("Could not locate the Zombera project root (AGENTS.md).");
        }
    }
}
