// Every port the work handler needs, grouped so tests and the Unity shell can
// build one without the handler knowing about Unity or Zombera.Jobs.
namespace Zombera.Landscaping
{
    public sealed class LandscapeHandlerContext
    {
        public ITerrainSurfaceSource Surfaces;
        public TerrainEditQueue Queue;
        public LandscapeTileRegistry Registry;
        public ILandscapeMaterialPort Material;
        public ILandscapeNoisePort Noise;
        public ILandscapeWitnessPort Witness;
        public IForeignLandQuery ForeignLand;
        public INavRegionPort Nav;
        public ILandscapeXpSink XpSink;
        public LandscapeXpLedger XpLedger;
        public IWorkerToolQuery Tools;
        public IWorkerSkillQuery Skill;
        public IProtectionSource[] Protection;
    }
}
