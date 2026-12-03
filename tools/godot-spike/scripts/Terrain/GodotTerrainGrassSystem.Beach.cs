// Beach grass establishes in isolated tussocks above the marine wash line, then grades into meadow.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainGrassSystem
    {
        private readonly record struct BeachGrass(float Influence, float Cover);
        // The shared foliage_grass_blade slot registers sage_drab and beige.
        private static readonly Color DuneSage = Color.FromHtml("889172");
        private static readonly Color DuneStraw = Color.FromHtml("c8b48c");

        private BeachGrass BeachHabitat(float x, float z, float ground, float slope)
        {
            if (ground > 12f || _terrainTiles == null ||
                !_terrainTiles.TrySampleCoast(x, z, out float inland, out float exposure)) return default;
            return BeachCover(x, z, ground, slope, inland, exposure);
        }

        private static BeachGrass BeachCover(float x, float z, float ground, float slope, float inland, float exposure)
        {
            float strength = (1f - Mathf.SmoothStep(34f, 69f, inland)) * (1f - Mathf.SmoothStep(7f, 12f, ground));
            if (strength <= 0f) return default;
            float washHeight = 0.68f + 0.58f * exposure;
            float washWidth = 4f + 5f * exposure;
            if (ground <= washHeight || inland <= washWidth) return new BeachGrass(strength, 0f);
            float dry = Mathf.SmoothStep(washHeight, washHeight + 1.25f, ground)
                * Mathf.SmoothStep(washWidth, washWidth + 8f, inland);
            // Short runners fill individual hummocks. A wider field leaves open sand between them.
            float macro = GrassNoise(x * 0.052f, z * 0.067f, 937u);
            float tuft = GrassNoise(x * 0.23f, z * 0.19f, 769u);
            float pocket = Mathf.SmoothStep(0.32f, 0.69f, macro * 0.62f + tuft * 0.38f);
            float cover = dry * (0.025f + 0.83f * pocket * pocket) * (1f - Mathf.SmoothStep(0.22f, 0.48f, slope));
            return new BeachGrass(strength, Mathf.Lerp(1f, cover, strength));
        }

        private static float GrassNoise(float x, float z, uint seed)
        {
            int gx = Mathf.FloorToInt(x), gz = Mathf.FloorToInt(z);
            float u = Mathf.SmoothStep(0f, 1f, x - gx), v = Mathf.SmoothStep(0f, 1f, z - gz);
            float south = Mathf.Lerp(HashCell(gx, gz, seed), HashCell(gx + 1, gz, seed), u);
            float north = Mathf.Lerp(HashCell(gx, gz + 1, seed), HashCell(gx + 1, gz + 1, seed), u);
            return Mathf.Lerp(south, north, v);
        }
    }
}
