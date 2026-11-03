namespace Zombera.Vfx.Runtime
{
    /// <summary>One cell of the impact matrix: effect, decal, sound cue and scale.</summary>
    public readonly struct SurfaceImpactRow
    {
        public readonly VfxKey Effect;
        public readonly VfxKey Decal;
        public readonly string SfxCue;
        public readonly float Scale;

        public SurfaceImpactRow(VfxKey effect, VfxKey decal, string sfxCue, float scale)
        {
            Effect = effect;
            Decal = decal;
            SfxCue = sfxCue;
            Scale = scale <= 0f ? 1f : scale;
        }

        public bool HasEffect => Effect.IsValid;

        public bool HasDecal => Decal.IsValid;

        public bool HasCue => !string.IsNullOrEmpty(SfxCue);
    }
}
