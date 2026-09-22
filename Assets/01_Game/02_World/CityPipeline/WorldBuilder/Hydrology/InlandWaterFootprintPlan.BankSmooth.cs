using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Relaxes the carved river bank into the terrain it was cut from, so the channel edge is a slope rather than a
    /// drop.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE OWNER ASKED FOR THIS DIRECTLY: *"is it possible to smooth the height eg the equivalent of smoothing
    ///     height on the carve unless this is inefficient."* It is not inefficient - it is a bounded relaxation over the
    ///     corridor cells the carve touched, a few thousand cells at three passes, which is microseconds next to the
    ///     10-second carve that precedes it.
    ///     </para>
    ///     <para>
    ///     WHY A RELAXATION AND NOT MORE PROFILE. The channel's cross-section is already continuous: a bed a clearance
    ///     under the water, ramping to the waterline at the rendered edge, then a 30 m blend back to the natural ground.
    ///     What is NOT continuous is the join between that blend and the world outside it, and - measured on the
    ///     seed-1 inlet - the ground one metre outside the rendered edge regularly sits 2 to 9 m above the water in a
    ///     single step, which is the vertical wall the owner photographed. The blend describes the bank the profile
    ///     wants; the relaxation fixes the bank the RASTER actually got, wherever the two disagree, without needing to
    ///     know which segment claimed which cell.
    ///     </para>
    ///     <para>
    ///     THE CHANNEL IS EXEMPT AND THAT IS THE WHOLE SAFETY ARGUMENT. <c>CarvedChannelCells</c> is the carve's own
    ///     classification, so every cell the water occupies keeps the exact height the profile gave it: the bed cannot
    ///     silt up and the waterline cannot be raised over the water. Only ground the carve wrote OUTSIDE the channel
    ///     moves, and it moves toward its own neighbours - including the channel edge it has to meet.
    ///     </para>
    ///     <para>
    ///     A cell the carve did not touch is left exactly as the landforms made it, so the relaxation can never spread
    ///     past the corridor or disturb a lake, a pad or a hillside the river never entered.
    ///     </para>
    /// </remarks>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>Relaxation passes over the bank. Three reaches about 45 m at the production 15 m raster.</summary>
        public const int BankSmoothPasses = 3;

        /// <summary>How much of the neighbour average each pass takes. Half is a firm smooth that cannot oscillate.</summary>
        public const float BankSmoothWeight = 0.5f;

        /// <summary>
        ///     How far outside the channel the bank reaches, in cells. Three covers the 30 m lip band plus a cell at the
        ///     production 15 m raster. The bank is the RING AROUND the channel and nothing else.
        /// </summary>
        public const int BankSmoothReachCells = 3;

        /// <summary>
        ///     Smooths the carved bank outside the channel. Returns how many cell heights it moved.
        /// </summary>
        /// <remarks>
        ///     THE FIRST VERSION OF THIS SMOOTHED 431,008 CELLS AND WAS REVERTED. It selected the bank with "this
        ///     cell's height differs from the pre-carve ground", which is true of a THIRD OF THE MAP by the time the
        ///     carve runs - every lake basin, every pad, every eroded slope - so a three-pass relaxation was quietly
        ///     blurring terrain the river never touched. A predicate that has to be true of the bank is not a
        ///     definition of the bank.
        ///     <para>
        ///     The bank IS defined, by the carve's own classification: it is the ring of cells around
        ///     <c>CarvedChannelCells</c>. Dilating that mask needs no new plumbing, cannot reach outside the corridor by
        ///     construction, and measures a few thousand cells instead of a few hundred thousand.
        ///     </para>
        /// </remarks>
        public int SmoothRiverBanks(LandformField field, float[] naturalHeights, int passes)
        {
            if (field == null || naturalHeights == null)
                return 0;
            if (naturalHeights.Length != field.WorldHeights.Length)
                return 0;
            if (CarvedChannelCells == null || CarvedChannelCells.Length != field.WorldHeights.Length)
                return 0;

            var count = field.WorldHeights.Length;
            var bank = BuildBankMask(field, count);
            if (bank == null)
                return 0;

            var scratch = new float[count];
            var moved = 0;
            for (var pass = 0; pass < Mathf.Max(1, passes); pass++)
            {
                // Relax against the PREVIOUS pass, never against cells already rewritten this pass: in-place would
                // sweep the change in one direction and make the result depend on the iteration order.
                System.Array.Copy(field.WorldHeights, scratch, count);
                var movedThisPass = 0;
                for (var z = 0; z < field.Height; z++)
                {
                    for (var x = 0; x < field.Width; x++)
                    {
                        var index = field.Index(x, z);
                        if (index < 0 || index >= count)
                            continue;
                        if (!bank[index])
                            continue;

                        if (!TryAverageNeighbours(field, scratch, x, z, index, out var average))
                            continue;

                        var relaxed = Mathf.Lerp(scratch[index], average, BankSmoothWeight);
                        if (Mathf.Abs(relaxed - scratch[index]) < 0.001f)
                            continue;

                        field.WorldHeights[index] = relaxed;
                        movedThisPass++;
                    }
                }

                moved += movedThisPass;
                if (movedThisPass == 0)
                    break;
            }

            return moved;
        }

        /// <summary>
        ///     True for cells that are bank: inside the ring around the channel, and NOT the channel itself.
        /// </summary>
        private bool[] BuildBankMask(LandformField field, int count)
        {
            var bank = new bool[count];
            var reach = Mathf.Max(1, BankSmoothReachCells);
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    if (!IsChannelNear(field, x, z, reach))
                        continue;

                    var index = field.Index(x, z);
                    if (index < 0 || index >= count)
                        continue;
                    // THE CHANNEL IS EXEMPT, and that is the whole safety argument: every cell the water occupies keeps
                    // the exact height the profile gave it, so the bed cannot silt up and the waterline cannot be
                    // raised over the water.
                    bank[index] = !CarvedChannelCells[index];
                }
            }

            return bank;
        }

        private bool IsChannelNear(LandformField field, int x, int z, int reach)
        {
            for (var dz = -reach; dz <= reach; dz++)
            {
                var zz = z + dz;
                if (zz < 0 || zz >= field.Height)
                    continue;
                for (var dx = -reach; dx <= reach; dx++)
                {
                    var xx = x + dx;
                    if (xx < 0 || xx >= field.Width)
                        continue;
                    if (CarvedChannelCells[field.Index(xx, zz)])
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        ///     Mean of the four orthogonal neighbours, or false at the raster's edge.
        /// </summary>
        /// <remarks>
        ///     THE CHANNEL IS NOT A NEIGHBOUR. Averaging the lip against the bed drags the waterline DOWN into the
        ///     channel - and the deeper the bed, the harder it drags. Measured with the bed at 2 m the effect was
        ///     invisible; at 5.5 m it took the ribbon's edge from 13 proud stations (worst 2.32 m) to 26 (worst
        ///     **23.50 m**), i.e. the smoothing was manufacturing the very "water standing in the air" defect it exists to
        ///     remove. The bed is the one value the lip must NOT be pulled toward: it is a floor, not a neighbour.
        /// </remarks>
        private bool TryAverageNeighbours(
            LandformField field, float[] heights, int x, int z, int index, out float average)
        {
            average = 0f;
            var sum = 0f;
            var n = 0;
            if (x > 0 && !CarvedChannelCells[index - 1]) { sum += heights[index - 1]; n++; }
            if (x < field.Width - 1 && !CarvedChannelCells[index + 1]) { sum += heights[index + 1]; n++; }
            if (z > 0 && !CarvedChannelCells[index - field.Width]) { sum += heights[index - field.Width]; n++; }
            if (z < field.Height - 1 && !CarvedChannelCells[index + field.Width]) { sum += heights[index + field.Width]; n++; }
            if (n == 0)
                return false;

            average = sum / n;
            return true;
        }
    }
}
