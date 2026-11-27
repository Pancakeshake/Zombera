namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed partial class InlandWaterCarveProbe
    {
        /// <summary>
        ///     Conservative spatial bound: true when any registered cell lies inside the given inclusive cell
        ///     rectangle. A primitive whose rectangle contains no probed cell can record nothing, so the
        ///     record-only sweep may skip it while producing exactly the same verdict log.
        /// </summary>
        public bool MayReachCells(int minX, int maxX, int minZ, int maxZ)
        {
            if (_field == null || _byCell.Count == 0)
                return false;

            foreach (var cellIndex in _byCell.Keys)
            {
                var x = cellIndex % _field.Width;
                var z = cellIndex / _field.Width;
                if (x >= minX && x <= maxX && z >= minZ && z <= maxZ)
                    return true;
            }

            return false;
        }
    }
}