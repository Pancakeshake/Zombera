// C5 UI-facing projection of the bill book: the tab must list every open bill, and a closed bill
// must drop out on the next refresh. Kept in a partial so CraftBillBook.cs stays under the line limit.
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public sealed partial class CraftBillBook
    {
        /// <summary>Fills <paramref name="into"/> with open bills in owner-id order and returns the count.</summary>
        public int CopyOpenBills(List<CraftBill> into)
        {
            if (into == null)
            {
                return 0;
            }

            into.Clear();
            foreach (var pair in _bills)
            {
                if (!pair.Value.Closed)
                {
                    into.Add(pair.Value);
                }
            }

            into.Sort(CompareBills);
            return into.Count;
        }

        /// <summary>Deep copy shared by Capture and LoadState; TargetInstanceId keeps the repair target.</summary>
        private static CraftBill Copy(CraftBill source)
        {
            return new CraftBill
            {
                BillId = source.BillId,
                OwnerId = source.OwnerId,
                RecipeId = source.RecipeId,
                StationId = source.StationId,
                JobType = source.JobType,
                Mode = source.Mode,
                Count = source.Count,
                Done = source.Done,
                ProgressMinutes = source.ProgressMinutes,
                PositionX = source.PositionX,
                PositionZ = source.PositionZ,
                TargetInstanceId = source.TargetInstanceId,
                Closed = source.Closed
            };
        }
    }
}
