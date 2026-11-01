// Scope: the v3r mixer cut. The Master group's snapshot volume is the live 0 dB baseline minus 6.02 dB
// (amplitude x0.5); SFX, UI and Ambient stay at their live values.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxMixerCutTests
    {
        private const string MasterVolumeGuid = "cd21069f44a419a4ba11a527e11cd735";
        private const string SfxVolumeGuid = "d35606896cb618443a8fc1cf64ae6b94";
        private const string UiVolumeGuid = "d4b486096e9ee54438b77f3ec465e047";
        private const string AmbientVolumeGuid = "d4c8558f1fa96894a9c9866fea53e330";

        // The live Snapshot had m_FloatValues: {} when v3r was authored, so every group sat at 0 dB.
        private const float OriginalMasterDb = 0f;
        private const float CutDb = 6.02f;

        [Test]
        public void Master_IsOriginalMinus602()
        {
            var values = SnapshotValues(ReadMixer());

            Assert.That(values.ContainsKey(MasterVolumeGuid), Is.True,
                "the Snapshot must carry the Master volume entry after the cut");
            Assert.That(values[MasterVolumeGuid], Is.EqualTo(OriginalMasterDb - CutDb).Within(0.0001f),
                "Master must be the live value minus 6.02 dB");
        }

        [Test]
        public void SfxUiAndAmbient_AreUntouched()
        {
            var values = SnapshotValues(ReadMixer());

            AssertGroupUnchanged(values, SfxVolumeGuid, "SFX");
            AssertGroupUnchanged(values, UiVolumeGuid, "UI");
            AssertGroupUnchanged(values, AmbientVolumeGuid, "Ambient");
        }

        private static void AssertGroupUnchanged(Dictionary<string, float> values, string guid, string group)
        {
            var present = values.TryGetValue(guid, out var value);
            Assert.That(!present || Math.Abs(value) < 0.0001f, Is.True,
                group + " must stay at its live 0 dB value");
        }

        private static string ReadMixer([CallerFilePath] string source = "")
        {
            var root = SfxStagePaths.Root(source);
            return File.ReadAllText(Path.Combine(root, "Assets", "02_Shared", "Audio", "Mixers", "Zombera.mixer"));
        }

        private static Dictionary<string, float> SnapshotValues(string text)
        {
            var values = new Dictionary<string, float>(StringComparer.Ordinal);
            var lines = Normalize(text).Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i] != "AudioMixerSnapshotController:") continue;
                ReadFloatValues(lines, ref i, values);
                break;
            }

            return values;
        }

        private static void ReadFloatValues(string[] lines, ref int index, Dictionary<string, float> values)
        {
            for (var i = index + 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.StartsWith("--- !u!", StringComparison.Ordinal)) return;
                if (!line.StartsWith("  m_FloatValues:", StringComparison.Ordinal)) continue;

                if (line.Substring("  m_FloatValues:".Length).Trim() == "{}") return;
                ReadEntries(lines, i + 1, values);
                return;
            }
        }

        private static void ReadEntries(string[] lines, int start, Dictionary<string, float> values)
        {
            for (var i = start; i < lines.Length; i++)
            {
                var line = lines[i];
                if (!line.StartsWith("    ", StringComparison.Ordinal)) return;

                var colon = line.IndexOf(':');
                if (colon < 0) return;
                var guid = line.Substring(4, colon - 4).Trim();
                var raw = line.Substring(colon + 1).Trim();
                if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                    values[guid] = value;
            }
        }

        private static string Normalize(string text)
        {
            return text.Replace("\r\n", "\n");
        }
    }
}
