// GodotSpatialAudio3D.Synth.cs — Procedural PCM16 fallback cue & ambience loop synthesizers
// for GodotSpatialAudio3D (skipped for minimal zero-CPU stubs when running under Dummy audio driver).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSpatialAudio3D
    {
        private void SynthesizeSpatialCues(bool dummyMinimal)
        {
            if (dummyMinimal)
            {
                var stub = GodotAudioSemanticCatalog.BuildMinimalDummyStub();
                string[] baseKeys = { "melee_hit", "gunshot", "footstep", "zombie_groan", "build_place", "loot_open", "fire_extinguish", "hoof_step" };
                for (var i = 0; i < baseKeys.Length; i++) _cues[baseKeys[i]] = stub;
                GodotAudioSemanticCatalog.RegisterExtendedProceduralCues(_cues, dummyMinimal: true);
                return;
            }
            _cues["melee_hit"] = BuildImpactSweep(0.15f, 165f, 48f, 0.34f, 0.48f, 801);
            _cues["gunshot"] = BuildTransientNoise(0.20f, 0.88f, 13.5f, 802);
            _cues["footstep"] = BuildImpactSweep(0.085f, 118f, 54f, 0.45f, 0.30f, 803);
            _cues["zombie_groan"] = BuildZombieGroan(0.62f, 0.34f, 804);
            _cues["build_place"] = BuildImpactSweep(0.16f, 240f, 145f, 0.22f, 0.44f, 805);
            _cues["loot_open"] = BuildImpactSweep(0.18f, 280f, 460f, 0.14f, 0.32f, 806);
            _cues["fire_extinguish"] = BuildTransientNoise(0.28f, 0.42f, 6.5f, 807);
            _cues["hoof_step"] = BuildImpactSweep(0.12f, 200f, 95f, 0.30f, 0.36f, 808);
            GodotAudioSemanticCatalog.RegisterExtendedProceduralCues(_cues, dummyMinimal: false);
            _weatherExteriorLoop = BuildPinkNoiseLoop(1.6f, 0.05f, 901);
            _weatherInteriorRoofLoop = GodotAudioSemanticCatalog.BuildInteriorRoofRainLoop(1.6f, 0.24f, 903);
            _hordeSwellLoop = GodotAudioSemanticCatalog.BuildHordeSwellLoop(2.0f, 0.26f, 904);
            _engineLoop = BuildEngineHumLoop(1.0f, 0.20f, 902);
        }

        private static AudioStreamWav BuildImpactSweep(float sec, float f0, float f1, float noiseMix, float gain, int seed)
        {
            var count = Math.Max(64, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var phase = 0.0;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                phase += 2.0 * Math.PI * (f0 + (f1 - f0) * t) / SampleRateHz;
                var env = MathF.Exp(-t * 5.6f) * MathF.Min(1f, i / 32f);
                var noise = ((float)rng.NextDouble() * 2f - 1f) * noiseMix;
                WritePcm16(pcm, i, (MathF.Sin((float)phase) * (1f - noiseMix) + noise) * env * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildTransientNoise(float sec, float gain, float decay, int seed)
        {
            var count = Math.Max(64, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var lp = 0f;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var raw = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.52f + raw * 0.48f;
                WritePcm16(pcm, i, (raw * 0.45f + lp * 0.55f) * MathF.Exp(-t * decay) * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildZombieGroan(float sec, float gain, int seed)
        {
            var count = Math.Max(128, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var phase = 0.0;
            var lp = 0f;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var f0 = 96f - 28f * t + MathF.Sin(t * 22f) * 5.5f;
                phase += 2.0 * Math.PI * f0 / SampleRateHz;
                var rasp = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.78f + rasp * 0.22f;
                var vocal = MathF.Sin((float)phase) * 0.58f + MathF.Sin((float)phase * 2.02f) * 0.28f + lp * 0.35f;
                WritePcm16(pcm, i, vocal * MathF.Sin(MathF.PI * t) * MathF.Exp(-t * 1.1f) * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildPinkNoiseLoop(float sec, float gain, int seed)
        {
            var count = Math.Max(512, (int)(SampleRateHz * sec));
            var raw = new float[count];
            var rng = new Random(seed);
            float b0 = 0f, b1 = 0f, b2 = 0f;
            for (var i = 0; i < count; i++)
            {
                var white = (float)rng.NextDouble() * 2f - 1f;
                b0 = 0.99765f * b0 + white * 0.0990460f;
                b1 = 0.96300f * b1 + white * 0.2965164f;
                b2 = 0.57000f * b2 + white * 1.0526913f;
                raw[i] = (b0 + b1 + b2 + white * 0.1848f) * 0.18f;
            }
            var fade = Math.Min(1024, count / 8);
            var pcm = new byte[count * 2];
            for (var i = 0; i < count; i++)
            {
                var sample = raw[i];
                if (i < fade) { var w = (float)i / fade; sample = sample * w + raw[count - fade + i] * (1f - w); }
                WritePcm16(pcm, i, sample * gain);
            }
            return WrapWav(pcm, true, count);
        }

        private static AudioStreamWav BuildEngineHumLoop(float sec, float gain, int seed)
        {
            var cycles = Math.Max(24, (int)MathF.Round(58f * sec));
            var count = Math.Max(512, (int)(SampleRateHz * (cycles / 58f)));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var lp = 0f;
            for (var i = 0; i < count; i++)
            {
                var p = 2f * MathF.PI * cycles * i / count;
                lp = lp * 0.92f + ((float)rng.NextDouble() * 2f - 1f) * 0.08f;
                var val = MathF.Sin(p) * 0.52f + MathF.Sin(p * 2f) * 0.28f + MathF.Sin(p * 3f) * 0.14f + lp * 0.18f;
                WritePcm16(pcm, i, val * gain);
            }
            return WrapWav(pcm, true, count);
        }

        private static void WritePcm16(byte[] dst, int idx, float val)
        {
            var s = (short)Math.Clamp((int)(val * 32767f), short.MinValue, short.MaxValue);
            var o = idx * 2;
            dst[o] = (byte)(s & 0xFF);
            dst[o + 1] = (byte)((s >> 8) & 0xFF);
        }

        private static AudioStreamWav WrapWav(byte[] pcm, bool loop, int sampleCount) => new()
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SampleRateHz, Stereo = false,
            LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
            LoopBegin = 0, LoopEnd = loop ? sampleCount : 0, Data = pcm
        };
    }
}
