// Stand-ins for the crafting save-state types CraftingSaveData names. The real CraftingWorldState and
// CraftBillBookState live beside the board/ledger logic in CraftingWorld.cs and CraftBillBook.cs, whose
// dependencies are the whole Jobs/Recipe core and cannot be linked for one DTO. These are the same
// [Serializable] public field shapes only - no logic; the DTO under test (CraftingSaveData and the
// JsonUtility round trip) stays real.
using System;
using System.Collections.Generic;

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
        public long OwnerId;
        public string RecipeId = "";
        public string StationId = "";
        public string JobType = "";
        public CraftBillMode Mode = CraftBillMode.Count;
        public int Count = 1;
        public int Done;
        public float ProgressMinutes;
        public float PositionX;
        public float PositionZ;
        public bool Closed;
    }

    [Serializable]
    public struct TakenItem
    {
        public string DefId;
        public int Qty;
        public int QualityTier;
    }

    [Serializable]
    public sealed class HeldBillState
    {
        public string BillId = "";
        public List<TakenItem> Items = new List<TakenItem>();
    }

    [Serializable]
    public sealed class CraftBillBookState
    {
        public List<CraftBill> Bills = new List<CraftBill>();
        public List<HeldBillState> Ledger = new List<HeldBillState>();
    }

    [Serializable]
    public sealed class CraftingWorldState
    {
        public CraftBillBookState bills = new CraftBillBookState();
        public List<string> knownRecipes = new List<string>();
        public long nextOwnerId = 1L;
    }
}
