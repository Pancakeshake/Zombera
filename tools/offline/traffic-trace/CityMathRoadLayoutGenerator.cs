namespace Zombera.World.Roads
{
    // The real generator pulls in the whole city layout pipeline. JunctionRegistry only needs this
    // predicate, copied from CityMathRoadLayoutGenerator.SquareStreetGrid.Emit.cs; keep them in step.
    public static class CityMathRoadLayoutGenerator
    {
        private const int OrganicStreetIdBase = 20000;

        internal static bool IsOrganicStreet(RoadPolyline road) =>
            road != null && road.roadClass == RoadClass.Local && road.id % 100000 >= OrganicStreetIdBase;
    }
}
