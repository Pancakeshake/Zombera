// One crafting bill (PLAN.md §13). The board owns reservation/assignment; this is the durable record.
using System;

namespace Zombera.Crafting
{
    public enum CraftBillMode
    {
        Count,
        UntilStock,
        Forever
    }

    [Serializable]
    public sealed class CraftBill
    {
        public string BillId = "";
        // Stable numeric identity for JobSpec.OwnerId (the board's owner key is a long).
        public long OwnerId;
        public string RecipeId = "";
        public string StationId = "";
        // "craft" | "cook" fixed at AddBill so a station registration change cannot break Rebind.
        public string JobType = "";
        public CraftBillMode Mode = CraftBillMode.Count;
        public int Count = 1;
        public int Done;
        // Caller-owned current-unit progress handed to CraftJobHandler.Tick (game minutes).
        public float ProgressMinutes;
        // Posted work position; a hand craft has no registry entry, so its position must survive save.
        public float PositionX;
        public float PositionZ;
        // C6 repair: durable Inventory InstanceId of the chosen target; 0 for every ordinary craft.
        public long TargetInstanceId;
        // True once Complete/Cancel finalised the bill; excluded from Rebind.
        public bool Closed;

        public bool IsHandCraft
        {
            get { return string.IsNullOrEmpty(StationId); }
        }

        public int Remaining
        {
            get
            {
                var remaining = Count - Done;
                return remaining < 0 ? 0 : remaining;
            }
        }
    }
}
