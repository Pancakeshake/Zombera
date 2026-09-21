using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// One Gerstner wave.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A Gerstner (trochoidal) wave displaces horizontally as well as vertically, which is what produces the sharp
    ///     crests and broad troughs of a real sea. A plain sine sum looks like a rippled carpet, so the shader and the
    ///     CPU sampler both use this form - and they must use the SAME form, which is why the parameters live in this
    ///     shared struct rather than being authored twice.
    ///     </para>
    ///     <para>
    ///     <see cref="Steepness"/> is the Gerstner Q parameter. Its sum across the waves in a set must stay at or below
    ///     1, or the surface folds through itself and produces visible cusps - see
    ///     <see cref="WaterWaveParameters.NormalizeSteepness"/>, which enforces that.
    ///     </para>
    /// </remarks>
    [System.Serializable]
    public struct WaterWave
    {
        /// <summary>Horizontal direction of travel, normalized.</summary>
        public Vector2 Direction;

        /// <summary>Amplitude in metres, at the wave's own scale.</summary>
        public float Amplitude;

        /// <summary>Crest-to-crest length in metres.</summary>
        public float Wavelength;

        /// <summary>Phase speed in metres per second.</summary>
        public float Speed;

        /// <summary>Gerstner steepness (Q). Zero is a pure sine; approaching 1 makes sharp crests.</summary>
        public float Steepness;

        public WaterWave(Vector2 direction, float amplitude, float wavelength, float speed, float steepness)
        {
            Direction = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector2.right;
            Amplitude = Mathf.Max(0f, amplitude);
            Wavelength = Mathf.Max(0.01f, wavelength);
            Speed = speed;
            Steepness = Mathf.Clamp01(steepness);
        }

        /// <summary>Angular wavenumber, <c>2*pi / wavelength</c>.</summary>
        public float WaveNumber => 2f * Mathf.PI / Wavelength;

        /// <summary>Angular frequency, <c>wavenumber * speed</c>.</summary>
        public float AngularFrequency => WaveNumber * Speed;

        public bool IsZero => Amplitude <= 0f;
    }

    /// <summary>
    /// The complete wave state, shared verbatim between the CPU sampler and the shader.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     This struct is the parity contract. <c>WorldWaterSystem</c> builds one of these, hands it to the CPU sampler
    ///     for query answers, and uploads the SAME four waves to the material for rendering. A gameplay surface height
    ///     and the drawn surface therefore agree by construction rather than by two authoring paths happening to match.
    ///     </para>
    ///     <para>
    ///     THAT PARITY IS NOT CURRENTLY TESTED. <c>WaterWaveSamplingTests</c> compares the CPU sampler against a C#
    ///     transcription of the HLSL, not against the shader itself, so a change to <c>ZomberaWaterWaves.hlsl</c> alone
    ///     breaks it silently.
    ///     </para>
    ///     <para>
    ///     Exactly <see cref="MaxWaves"/> waves are supported so the count can be a fixed-size shader array. Quality
    ///     tiers use fewer by zeroing the tail, which costs a uniform slot but keeps the shader branch-free.
    ///     </para>
    /// </remarks>
    public struct WaterWaveParameters
    {
        /// <summary>Wave slots in the shader's uniform array. Keep in sync with the constant in the HLSL include.</summary>
        public const int MaxWaves = 4;

        public WaterWave Wave0;
        public WaterWave Wave1;
        public WaterWave Wave2;
        public WaterWave Wave3;

        /// <summary>
        ///     Global amplitude multiplier applied on top of every wave. This is the knob weather drives: a storm raises
        ///     it, a calm lowers it, and lowering it to zero flattens the water without rebuilding anything.
        /// </summary>
        public float AmplitudeScale;

        /// <summary>Time base for displacement, in seconds. Advanced by the runtime, never by wall clock.</summary>
        public float Time;

        public static WaterWaveParameters Calm => new() { AmplitudeScale = 0f };

        public WaterWave GetWave(int index) =>
            index switch
            {
                0 => Wave0,
                1 => Wave1,
                2 => Wave2,
                3 => Wave3,
                _ => default
            };

        public void SetWave(int index, WaterWave wave)
        {
            switch (index)
            {
                case 0: Wave0 = wave; break;
                case 1: Wave1 = wave; break;
                case 2: Wave2 = wave; break;
                case 3: Wave3 = wave; break;
            }
        }

        /// <summary>Number of non-zero waves, for the quality tier's reporting and the shader's active count.</summary>
        public int ActiveWaveCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < MaxWaves; i++)
                {
                    if (!GetWave(i).IsZero)
                        count++;
                }

                return count;
            }
        }

        /// <summary>
        ///     Scales every steepness down so the total stays at or below 1.
        /// </summary>
        /// <remarks>
        ///     Summed Gerstner steepness above 1 makes the surface self-intersect: the horizontal displacement of the
        ///     crests exceeds the wavelength, the surface folds, and the render shows dark cusps with inverted normals.
        ///     Clamping the sum here - once, when the parameters are built - means no downstream consumer has to know
        ///     about the constraint, and it is why a high <c>AmplitudeScale</c> from weather stays physically valid
        ///     instead of producing artefacts.
        /// </remarks>
        public void NormalizeSteepness()
        {
            var total = 0f;
            for (var i = 0; i < MaxWaves; i++)
                total += GetWave(i).Steepness;

            if (total <= 1f || total <= 0f)
                return;

            var scale = 1f / total;
            for (var i = 0; i < MaxWaves; i++)
            {
                var wave = GetWave(i);
                wave.Steepness *= scale;
                SetWave(i, wave);
            }
        }

        /// <summary>Deepest trough reachable by this set, in metres below the still-water level.</summary>
        public float MaxTroughDepth()
        {
            var total = 0f;
            for (var i = 0; i < MaxWaves; i++)
                total += GetWave(i).Amplitude;
            return total * Mathf.Abs(AmplitudeScale);
        }
    }
}
