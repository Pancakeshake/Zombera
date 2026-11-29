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

        private void IndexLoadedOwners(long priorNextOwnerId)
        {
            foreach (var bill in _bills.Values)
            {
                if (bill.OwnerId <= 0L)
                {
                    continue;
                }

                _billByOwnerId[bill.OwnerId] = bill;
                if (bill.OwnerId >= _nextOwnerId && bill.OwnerId < long.MaxValue)
                {
                    _nextOwnerId = bill.OwnerId + 1L;
                }
            }

            foreach (var bill in _bills.Values)
            {
                if (bill.OwnerId > 0L)
                {
                    continue;
                }

                // A migrated bill must not claim the owner of a job from before this load.
                _nextOwnerId = System.Math.Max(_nextOwnerId, priorNextOwnerId);
                bill.OwnerId = AllocateOwnerId();
                _billByOwnerId.Add(bill.OwnerId, bill);
            }
        }

        private long AllocateOwnerId()
        {
            long id;
            do
            {
                id = _nextOwnerId;
                _nextOwnerId = id == long.MaxValue ? 1L : id + 1L;
            } while (_billByOwnerId.ContainsKey(id));

            return id;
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
