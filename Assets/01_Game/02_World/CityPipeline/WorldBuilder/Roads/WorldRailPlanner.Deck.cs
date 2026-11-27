namespace Zombera.World.CityPipeline.WorldBuilder
{
    // P14 R16: the deck rule the maps rail seal applies to the final ground.
    public static partial class WorldRailPlanner
    {
        // Town streets, lots and water keep their own grade under RestoreBed, so a bed left more than the
        // off-terrain tolerance over that ground stands on a deck span instead of floating.
        public const float RailDeckLiftMeters = 2f;

        public static bool NeedsDeck(float bedY, float groundY) => bedY - groundY > RailDeckLiftMeters;
    }
}
