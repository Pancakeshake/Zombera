// GodotSoundscapeComposer.cs — Clean, zero-chatter procedural 4-mood musical score generator
// (CalmDay peaceful acoustic/felt-piano tune, EerieNight sparse nocturnal piano/cello,
// OutbreakAlert tense string ostinato, CombatTension energetic battle percussion & bass).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public static class GodotSoundscapeComposer
    {
        private const int MusicSampleRateHz = 22050;

        // D minor / F major natural scale frequencies (Hz)
        private static readonly float[] CalmChordsBass = { 146.83f, 116.54f, 174.61f, 130.81f }; // D3, Bb2, F3, C3
        private static readonly float[][] CalmArp =
        {
            new[] { 293.66f, 349.23f, 440.00f, 523.25f, 440.00f, 349.23f, 329.63f, 293.66f }, // Dm7
            new[] { 233.08f, 293.66f, 349.23f, 440.00f, 349.23f, 293.66f, 349.23f, 293.66f }, // BbMaj7
            new[] { 261.63f, 349.23f, 440.00f, 523.25f, 587.33f, 523.25f, 440.00f, 349.23f }, // F6
            new[] { 261.63f, 329.63f, 392.00f, 440.00f, 392.00f, 329.63f, 349.23f, 329.63f }  // C6
        };

        private static readonly float[] NightChordsBass = { 110.00f, 87.31f, 98.00f, 82.41f }; // A2, F2, G2, E2
        private static readonly float[] NightMelody = { 440.00f, 0f, 392.00f, 329.63f, 0f, 349.23f, 0f, 261.63f, 293.66f, 0f, 329.63f, 0f, 246.94f, 0f, 220.00f, 0f };

        private static readonly float[] AlertBass = { 73.42f, 73.42f, 87.31f, 77.78f }; // D2, D2, F2, Eb2
        private static readonly float[] BattleBass = { 73.42f, 73.42f, 87.31f, 82.41f, 73.42f, 65.41f, 87.31f, 98.00f }; // D2 driving motif
        private static readonly float[] BattleLead = { 293.66f, 349.23f, 440.00f, 349.23f, 329.63f, 349.23f, 440.00f, 523.25f };

        public static AudioStreamWav ComposeMoodTrack(SoundscapeMood mood) => mood switch
        {
            SoundscapeMood.CalmDay => RenderPeacefulDaySong(),
            SoundscapeMood.EerieNight => RenderNocturnalNightSong(),
            SoundscapeMood.OutbreakAlert => RenderTensionOstinato(isBattle: false),
            _ => RenderTensionOstinato(isBattle: true)
        };

        private static AudioStreamWav RenderPeacefulDaySong()
        {
            const float sec = 16.0f; // 4 bars @ 60 BPM = 16s seamless peaceful loop
            var n = (int)(MusicSampleRateHz * sec);
            var bufL = new float[n];
            var bufR = new float[n];

            for (var bar = 0; bar < 4; bar++)
            {
                var barStart = bar * 4.0f;
                AddWarmPad(bufL, bufR, barStart, 4.0f, CalmChordsBass[bar], 0.14f);
                AddWarmPad(bufL, bufR, barStart, 4.0f, CalmChordsBass[bar] * 1.5f, 0.07f);
                var notes = CalmArp[bar];
                for (var step = 0; step < 8; step++)
                {
                    var pan = (step % 2 == 0) ? -0.28f : 0.28f;
                    AddFeltPianoPluck(bufL, bufR, barStart + step * 0.5f, 1.35f, notes[step], 0.16f, pan);
                }
            }
            ApplySoftStereoReverbAndFade(bufL, bufR, wet: 0.24f);
            return PackStereoWav(bufL, bufR);
        }

        private static AudioStreamWav RenderNocturnalNightSong()
        {
            const float sec = 16.0f;
            var n = (int)(MusicSampleRateHz * sec);
            var bufL = new float[n];
            var bufR = new float[n];

            for (var bar = 0; bar < 4; bar++)
            {
                AddWarmPad(bufL, bufR, bar * 4.0f, 4.0f, NightChordsBass[bar], 0.15f);
                AddWarmPad(bufL, bufR, bar * 4.0f, 4.0f, NightChordsBass[bar] * 2.0f, 0.05f);
            }
            for (var i = 0; i < NightMelody.Length; i++)
            {
                var hz = NightMelody[i];
                if (hz <= 1f) continue;
                AddFeltPianoPluck(bufL, bufR, i * 1.0f, 2.2f, hz, 0.14f, (i % 2 == 0) ? -0.35f : 0.35f);
            }
            ApplySoftStereoReverbAndFade(bufL, bufR, wet: 0.32f);
            return PackStereoWav(bufL, bufR);
        }

        private static AudioStreamWav RenderTensionOstinato(bool isBattle)
        {
            var sec = isBattle ? 8.0f : 8.0f;
            var n = (int)(MusicSampleRateHz * sec);
            var bufL = new float[n];
            var bufR = new float[n];
            var steps = isBattle ? 32 : 16;
            var stepSec = sec / steps;

            for (var s = 0; s < steps; s++)
            {
                var t0 = s * stepSec;
                var bassHz = isBattle ? BattleBass[(s / 4) % BattleBass.Length] : AlertBass[(s / 4) % AlertBass.Length];
                var accent = (s % 4 == 0) ? 1.0f : (s % 2 == 0 ? 0.72f : 0.48f);
                AddDrivingStringPulse(bufL, bufR, t0, stepSec * 1.25f, bassHz, (isBattle ? 0.22f : 0.16f) * accent);

                if (isBattle)
                {
                    if (s % 4 == 0) AddLowTomHit(bufL, bufR, t0, 92f, 42f, 0.26f);
                    else if (s % 4 == 2) AddLowTomHit(bufL, bufR, t0, 128f, 64f, 0.14f);
                    if (s % 2 == 0)
                    {
                        var leadHz = BattleLead[(s / 2) % BattleLead.Length];
                        AddFeltPianoPluck(bufL, bufR, t0, 0.48f, leadHz, 0.13f, (s % 4 == 0) ? -0.25f : 0.25f);
                    }
                }
                else if (s % 4 == 0)
                {
                    AddLowTomHit(bufL, bufR, t0, 74f, 38f, 0.15f);
                    AddFeltPianoPluck(bufL, bufR, t0 + stepSec * 0.5f, 1.1f, bassHz * 4.0f, 0.08f, (s % 8 == 0) ? -0.3f : 0.3f);
                }
            }
            AddWarmPad(bufL, bufR, 0f, sec, 146.83f, isBattle ? 0.10f : 0.12f);
            ApplySoftStereoReverbAndFade(bufL, bufR, wet: isBattle ? 0.16f : 0.22f);
            return PackStereoWav(bufL, bufR);
        }

        private static void AddWarmPad(float[] bufL, float[] bufR, float startSec, float durSec, float hz, float amp)
        {
            var s0 = Math.Max(0, (int)(startSec * MusicSampleRateHz));
            var len = Math.Min(bufL.Length - s0, (int)(durSec * MusicSampleRateHz));
            for (var i = 0; i < len; i++)
            {
                var u = i / (float)Math.Max(1, len);
                var env = MathF.Sin(MathF.PI * u);
                var t = (s0 + i) / (float)MusicSampleRateHz;
                var l = (MathF.Sin(Mathf.Tau * hz * t) * 0.72f + MathF.Sin(Mathf.Tau * hz * 2.002f * t) * 0.18f) * env * amp;
                var r = (MathF.Sin(Mathf.Tau * hz * 0.998f * t + 0.4f) * 0.72f + MathF.Sin(Mathf.Tau * hz * 1.998f * t) * 0.18f) * env * amp;
                bufL[s0 + i] += l;
                bufR[s0 + i] += r;
            }
        }

        private static void AddFeltPianoPluck(float[] bufL, float[] bufR, float startSec, float durSec, float hz, float amp, float pan)
        {
            var s0 = Math.Max(0, (int)(startSec * MusicSampleRateHz));
            var len = Math.Min(bufL.Length - s0, (int)(durSec * MusicSampleRateHz));
            var gainL = amp * (0.5f - pan * 0.5f + 0.25f);
            var gainR = amp * (0.5f + pan * 0.5f + 0.25f);
            for (var i = 0; i < len; i++)
            {
                var t = i / (float)MusicSampleRateHz;
                var atk = MathF.Min(1f, t / 0.018f);
                var dec = MathF.Exp(-t * 2.8f);
                var h2Dec = MathF.Exp(-t * 5.8f);
                var sig = (MathF.Sin(Mathf.Tau * hz * t) * 0.70f
                         + MathF.Sin(Mathf.Tau * hz * 2.0f * t) * 0.22f * h2Dec
                         + MathF.Sin(Mathf.Tau * hz * 3.0f * t) * 0.08f * h2Dec) * atk * dec;
                bufL[s0 + i] += sig * gainL;
                bufR[s0 + i] += sig * gainR;
            }
        }

        private static void AddDrivingStringPulse(float[] bufL, float[] bufR, float startSec, float durSec, float hz, float amp)
        {
            var s0 = Math.Max(0, (int)(startSec * MusicSampleRateHz));
            var len = Math.Min(bufL.Length - s0, (int)(durSec * MusicSampleRateHz));
            for (var i = 0; i < len; i++)
            {
                var t = i / (float)MusicSampleRateHz;
                var env = MathF.Min(1f, t / 0.012f) * MathF.Exp(-t * 5.2f);
                var sig = (MathF.Sin(Mathf.Tau * hz * t) * 0.65f
                         + MathF.Sin(Mathf.Tau * hz * 2f * t) * 0.25f
                         + MathF.Sin(Mathf.Tau * hz * 3f * t) * 0.10f) * env * amp;
                bufL[s0 + i] += sig;
                bufR[s0 + i] += sig;
            }
        }

        private static void AddLowTomHit(float[] bufL, float[] bufR, float startSec, float f0, float f1, float amp)
        {
            var s0 = Math.Max(0, (int)(startSec * MusicSampleRateHz));
            var len = Math.Min(bufL.Length - s0, (int)(0.24f * MusicSampleRateHz));
            var phase = 0.0;
            for (var i = 0; i < len; i++)
            {
                var u = i / (float)Math.Max(1, len);
                var f = f0 + (f1 - f0) * MathF.Sqrt(u);
                phase += Mathf.Tau * f / MusicSampleRateHz;
                var env = MathF.Min(1f, i / 40f) * MathF.Exp(-u * 6.5f);
                var sig = MathF.Sin((float)phase) * env * amp;
                bufL[s0 + i] += sig;
                bufR[s0 + i] += sig;
            }
        }

        private static void ApplySoftStereoReverbAndFade(float[] bufL, float[] bufR, float wet)
        {
            var n = bufL.Length;
            const int dL = 3307, dR = 4177; // prime stereo reflections (~150ms / ~189ms)
            for (var i = 0; i < n; i++)
            {
                bufL[i] += bufR[(i - dL + n) % n] * wet;
                bufR[i] += bufL[(i - dR + n) % n] * wet;
            }
            var fade = Math.Min(1024, n / 16);
            for (var i = 0; i < fade; i++)
            {
                var w = i / (float)fade;
                bufL[i] *= w; bufR[i] *= w;
                bufL[n - 1 - i] *= w; bufR[n - 1 - i] *= w;
            }
        }

        private static AudioStreamWav PackStereoWav(float[] bufL, float[] bufR)
        {
            var n = bufL.Length;
            var pcm = new byte[n * 4];
            for (var i = 0; i < n; i++)
            {
                var sl = (short)Math.Clamp((int)(MathF.Tanh(bufL[i]) * 30000f), short.MinValue, short.MaxValue);
                var sr = (short)Math.Clamp((int)(MathF.Tanh(bufR[i]) * 30000f), short.MinValue, short.MaxValue);
                var o = i * 4;
                pcm[o] = (byte)(sl & 0xFF); pcm[o + 1] = (byte)((sl >> 8) & 0xFF);
                pcm[o + 2] = (byte)(sr & 0xFF); pcm[o + 3] = (byte)((sr >> 8) & 0xFF);
            }
            return new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = MusicSampleRateHz,
                Stereo = true,
                LoopMode = AudioStreamWav.LoopModeEnum.Forward,
                LoopBegin = 0,
                LoopEnd = n,
                Data = pcm
            };
        }
    }
}
