# Wave System Plan

**Status:** Proposed — no code changes made.
**Scope:** the Gerstner wave model, its CPU/GPU contract, its authoring path and its cost.
**Evidence:** four parallel read-only investigations. Every claim below is cited to a file, and the
Crest comparison is sourced in `docs/crest-ocean-research.md`.

---

## 1. What exists today

A **four-component Gerstner sea, already derived from wind at runtime.** There are no authored waves
anywhere: no `.asset` in the project contains a `WaterWave`.

`WaterWaveSettings.FromWind` (`Assets/01_Game/02_World/Water/Runtime/WaterWaveSettings.cs:50-103`)
builds the set:

| step | formula |
|---|---|
| significant height | `clamp(0.021 · v² · weight, 0.02, 12)` m, `v` = wind in m/s |
| peak period | `clamp(0.6 · √Hs + 1.2, 1.2, 11)` s |
| peak wavelength | `1.56 · T²` |
| component wavelengths | peak × `{1, 0.61, 0.37, 0.23}` |
| amplitude shares | `{0.5, 0.28, 0.15, 0.07}` |
| direction offsets | `{0°, +17°, −24°, +38°}` |
| phase speed | `√(g·L/2π)` per component (deep water) |
| steepness | `clamp(0.55 · share · 2, 0.05, 0.85)`, then `NormalizeSteepness()` |

Directions are deliberately diverged so the surface does not read as parallel ridges. The model is
sound; **the only thing wrong with it is that it is four.**

**Where waves reach:**
- the water shader (`ZomberaWater.shader`, includes `ZomberaWaterWaves.hlsl`) — **per fragment only**;
  `WaterVertex` never evaluates waves, so the mesh is geometrically flat and displacement is a
  shading-only offset;
- the underwater pass's submersion test (`ZomberaUnderwaterRendererFeature.cs:124,162`), via
  `WorldWaterSystem.Queries.cs:44`;
- nothing else. **No buoyancy, swimming, boat or rigidbody consumer exists**; `WaterVolumeSensor` has
  no production subscriber. Roads/biomes/coast use a separate wave-free raster path.

**Upload:** `WaterMaterialSet.ApplyCommon` → `SetVectorArray` for `_Waves` + `_WaveDirections`, plus
`_WaveCount` and `_WaveAmplitudeScale`, on three per-family materials, driven from `ApplyWeather`.
**On weather change or profile bind — not per frame.**

---

## 2. Defects found (independent of any feature work)

### D1 — Hard crash if the wave count changes *(blocker)*
`WaterWaveSettings.cs:83-93` loops `i < WaterWaveParameters.MaxWaves` while indexing three
`static readonly float[4]` tables at `:105-107`. At `MaxWaves = 8` it throws
`IndexOutOfRangeException` at `i = 4`, killing every `FromWind` caller — including four test call
sites. Verified first-hand.

### D2 — GPU/CPU parity is pinned by nothing
`WaterWaveParityTests` **does not exist.** It is named in five comments
(`WaterWaveSampler.cs:11,21`, `WaterWaveParameters.cs:65`, `IWorldWaterVolumeQuery.cs:22`,
`ZomberaWaterWaves.hlsl:7`). The real fixture, `WaterWaveSamplingTests.cs:40-41`, compares
`WaterWaveSampler.SampleHeight` against `WaterWaveSampler.SampleHeightShaderForm` — **two C# methods in
the same file.** The shader is never compiled or executed. Verified first-hand.

### D3 — A test that cannot fail, guarding a mechanism that does not exist
`WaterWaveSamplingTests.WaveSet_SatisfiesTheShaderReferenceSpeedContract` asserts
`wave.WaveNumber * wave.Speed == wave.AngularFrequency`, and `WaterWaveParameters.cs:52` defines
`AngularFrequency => WaveNumber * Speed`. It asserts a property equals its own definition.
Its doc-comment calls it *"the contract that makes the parity possible at all"* — but the HLSL never
inverts ω→k; it reads `k` from `wave.x`. `ZOMBERA_WATER_REFERENCE_SPEED` does not exist anywhere; the
only occurrences are the two comments claiming it does. This is **worse than a missing test**: it
gives active false assurance in the one place parity failure is silent.

### D4 — Quality tiers do not reduce waves
`WaterSettings.ResolveWaveCount()` (`:244-250`) returns 2/3/4 by tier and has **zero callers**. The
live path uploads `ActiveWaveCount`, which is 4 whenever wind > 0. Low and Medium pay full cost.

### D5 — Dead shader fallback
`WaterMaterialSet.cs:47` looks up `"Zombera/Water/URP Ocean"`, which is not a shader in the project;
the lookup silently falls through to `Universal Render Pipeline/Lit`.

### D6 — Two fingerprint expectations that are not enforced
Wave *inputs* are hashed (`WorldProfileFingerprints.cs:437-445,484`; per-body at
`WorldWaterSystem.Ocean.cs:40-42`, `Inland.cs:135-137`), so **editing wind forces a world rebuild**.
But `MaxWaves` and the derivation are not hashed, and `WaterProfileFingerprintTests` — which
`WorldProfileFingerprints.cs:417-419` claims enforces exhaustiveness by reflection — **does not exist**
either.

---

## 3. Decision: do not adopt Crest

Researched in depth; full sourcing in `docs/crest-ocean-research.md`. Summary of the decision inputs:

- **The free path is the wrong pipeline.** Crest Water 4 is MIT on GitHub, but its README states the
  repository targets the **built-in renderer**. A URP 17.3 ocean means **Crest Water 4 URP ($100)** or
  **Crest Water 5 ($120)**, under the Asset Store EULA.
- **Neither store compatibility table names Unity 6 or URP 17.** Both still list only 2022.3.62f3.
  Crest 5's requirement docs link the Unity 6000.3 and URP 17.3 manuals, and 4.23.x carries Unity
  6.4–6.6 fixes — strong indirect evidence, but nowhere stated. Unverified.
- **It would replace a working system for a rendering upgrade we can get incrementally**, and it
  brings a GPU-readback query path with documented ≥1 frame latency — *worse* for gameplay than our
  CPU sampler, which answers synchronously.
- **Its parity story is weaker than ours claims to be.** Crest's FFT is GPU-only and achieves
  consistency by *baking*, not a second evaluator; its Gerstner is dual-evaluated via a ComputeBuffer.
  There is no documented CPU-vs-HLSL parity test.

**What we should take from it, conceptually — not as code:**

1. **Wavelength banding instead of a flat component list.** Crest buckets waves into LOD rings by
   wavelength, and snaps each wave vector to an integral repeat across the ring domain so tiling is
   *exact and therefore invisible*. We have neither banding nor any anti-tiling mechanism.
2. **A spectrum as data.** Crest's `OceanWaveSpectrum` is a ScriptableObject of per-octave power,
   chop and gravity scale, with a seeded stratified-random derivation — reproducible, and *not*
   re-jittered per LOD. Our derivation is equivalent but its constants are inline in `FromWind`.
3. **Wind speed and wind direction have very different costs.** Crest treats direction as cheap and
   speed as a full regeneration. Ours regenerates on any weather change, which is fine at our cadence,
   but the distinction is worth preserving deliberately.

---

## 4. Plan

### Phase 0 — restore trust in the contract *(do this first; small, and it de-risks everything after)*

1. **Delete the vacuum.** Remove `WaveSet_SatisfiesTheShaderReferenceSpeedContract`, remove
   `WaterWaveSampler.ReferenceSpeedMetersPerSecond`, and correct the five comments that name a
   `ZOMBERA_WATER_REFERENCE_SPEED` the HLSL does not contain.
2. **Add a real parity test.** The honest minimum is a PlayMode test that runs the *actual* HLSL over
   the same inputs and compares against the CPU sampler — e.g. a 1×1 render of a quad with known
   wave uniforms, read back, versus `WaterWaveSampler.SampleHeightShaderForm`. If that proves too
   costly, the fallback is to state plainly in the docs that GPU parity is unverified rather than to
   keep pretending.
3. **Fix D5** (dead shader name) and **D4** (wire or delete `ResolveWaveCount`).

*Acceptance:* no test asserts a tautology; parity is either tested against the shader or explicitly
documented as untested; no dead shader lookup.

### Phase 1 — make the component count a parameter

1. Replace the three `float[4]` tables with N-entry generation, so `MaxWaves` can grow without a
   crash (D1). Keep the shapes: ratios falling below the peak, amplitudes falling faster, directions
   diverging.
2. Replace the `Wave0..Wave3` fields and the two `0..3` switches in `GetWave`/`SetWave` with an
   indexed fixed array, so the count has one owner.
3. Raise `MaxWaves` **4 → 8** and `ZOMBERA_WATER_MAX_WAVES`
   (`ZomberaWaterWaves.hlsl:21`) in the same commit, and add an edit-time or test-time check that the
   two agree — they are a cross-language contract with nothing enforcing them today.
4. Re-baseline `WaterWaveSamplingTests`; it loops `MaxWaves` generically, so most assertions survive.

*Acceptance:* build and tests pass at `MaxWaves = 8`; no `IndexOutOfRangeException`; C# and HLSL
counts asserted equal by a test; a before/after visual capture.

*Cost, measured from the shader:* +2 `sin`, +1 `cos`, ≈21 FLOPs **per fragment per wave**, on a
full-screen transparent surface. Two extra `float4` uniform slots per wave (8 slots at 4 waves → 16
at 8). **Variant count is unchanged** as long as the count stays a plain uniform — do *not* promote it
to a keyword.

### Phase 2 — make quality tiers real

With the tail zeroed, the shader already skips zero-amplitude waves (`waves[i].z <= 0`) and breaks on
`_WaveCount`, so tier reduction costs nothing to implement and buys the per-fragment saving that
Phase 1 spends.

*Acceptance:* Low uses 2 components, Medium 3, High 8 (or whatever the tier table says), asserted by
a test.

### Phase 3 — banding and anti-tiling

Our ocean is a flat sheet with per-fragment evaluation, so we do not need Crest's clipmap. We do need
the *idea*: fade the shortest wavelengths with distance from the camera, using the same camera
distance already available in the fragment shader.

*Acceptance:* no shimmer or moiré on the ocean at far distance; a capture at two distances.

### Phase 4 — decide whether waves displace geometry

Today the mesh is flat and waves are shading only, so the silhouette never moves. Displacing the ocean
sheet's vertices is a vertex-stage cost across all components, but at 8 components and a coarse ocean
grid it is likely cheap — and it is what makes the scene read as a real sea at the horizon. Note it
raises the stakes on Phase 0: the moment geometry moves, CPU/GPU parity becomes visible rather than
academic.

### Phase 5 — wind range (optional)

`FromWind` already handles the full range. If we want per-frame wind response, `AmplitudeScale` is the
existing cheap knob; regenerating the set is bounded by N and is currently done only on weather
change, which is correct.

---

## 5. Risks

- **Per-fragment cost is the real budget**, not uniform slots. Measure with the Profiler after
  Phase 1 before choosing 8 over 12.
- **Fingerprints do not cover the wave layout** (D6), so a wave-layout change will not by itself
  invalidate world rebuilds. Materials are runtime-created and will pick up new arrays, but any cached
  body state needs checking.
- **Phase 0 item 2 may be genuinely awkward** — if a real GPU parity test is not practical, say so
  rather than substituting another C#-to-C# comparison.
- Waves apply to the ocean, to lakes, and to rivers (which use the lake set at 0.35× amplitude), so
  every phase lands in three places at once.

---

## 6. Explicitly out of scope

- Adopting Crest, or any FFT ocean (`ShapeFFT` is GPU-only with a baked-collision CPU path; it is a
  different project, not a wave-count change).
- Geometric clipmap LOD rings — unnecessary for a flat sheet at this viewing distance.
- Buoyancy/swimming/boat consumers: none exist, and this plan does not add any.
