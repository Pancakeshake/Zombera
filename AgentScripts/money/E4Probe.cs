// E4 live play probe. Entry points are Run() and Read(); Run does all work synchronously in one call.
// It never creates, loads or deletes a save slot, never reads the save list, and never writes to disk
// except artifacts/money/e4/probe-result.txt.
#if E4_OFFLINE
extern alias ProbeSave;
using GameSaveData = ProbeSave::Zombera.Core.GameSaveData;
using EconomySaveProvider = ProbeSave::Zombera.Systems.EconomySaveProvider;
#endif
using System;
using System.IO;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Core;
using Zombera.Economy;
using Zombera.Economy.Host;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;
using Zombera.Social;
using Zombera.Systems;
using Zombera.World.Economy.UI;

public static class E4Probe
{
    private const string CannedFoodId = "food_canned";
    private const string ProbeNpcKey = "a:e4probe";
    private const int ProbeCash = 2000;

    public static string ResultPath
    {
        get
        {
            return Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "artifacts", "money", "e4", "probe-result.txt"));
        }
    }

    /// <summary>Runs every step synchronously and writes the result file. Returns DONE PASS/FAIL.</summary>
    public static string Run()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
        File.WriteAllText(ResultPath, "RUN " + DateTime.UtcNow.ToString("o") + "\n");

        if (!Application.isPlaying) return FailFast("not playing");
        if (!GameManager.HasInstance || GameManager.Instance.CurrentState != GameState.Playing)
        {
            return FailFast("not GameState.Playing");
        }

        var economy = EconomyService.Instance;
        if (economy == null || economy.Ledger == null) return FailFast("EconomyService has no Ledger");

        var state = new ProbeState { Economy = economy };
        try
        {
            RunCore(state);
        }
        catch (Exception error)
        {
            Append("FAIL exception " + error.GetType().Name + ": " + error.Message);
            state.Failed = true;
        }
        finally
        {
            Cleanup(state);
        }

        return Finish(state.Failed);
    }

    /// <summary>Reads the result file. Does not touch the save system.</summary>
    public static string Read()
    {
        return File.Exists(ResultPath) ? File.ReadAllText(ResultPath) : "NO RESULT";
    }

    private static void RunCore(ProbeState state)
    {
        if (!ResolvePlayerAndStore(state)) return;
        state.StartCash = state.Store.Count(EconomyIds.CurrencyCash);
        state.StartCans = state.Store.Count(CannedFoodId);

        Talk(state);
        if (state.Failed) return;

        OpenWindow(state);
        if (state.Failed) return;

        Trade(state);
        if (state.Failed) return;

        ProviderRoundTrip(state);
        if (state.Failed) return;

        Beg(state);
        if (state.Failed) return;

        Fine(state);
    }

    private static bool ResolvePlayerAndStore(ProbeState state)
    {
        state.Player = UnitManager.HasInstance
            ? UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player)
            : null;
        if (state.Player == null)
        {
            Step(state, "player", false, "no player Unit");
            return false;
        }

        if (!UnitItemStores.TryGet(state.Player, out state.Store))
        {
            Step(state, "player/store", false, "player has no item store");
            return false;
        }

        Step(state, "player/store", true, state.Player.name);
        return !state.Failed;
    }

    private static void Talk(ProbeState state)
    {
        state.Dialogue = NpcDialogueService.Instance;
        if (state.Dialogue == null) state.Dialogue = NpcDialogueService.EnsureInstalled();
        if (state.Dialogue == null)
        {
            Step(state, "talk", false, "no NpcDialogueService");
            return;
        }

        state.ProbeNpcObject = new GameObject("~E4ProbeNpc");
        state.ProbeNpc = state.ProbeNpcObject.AddComponent<NpcTalkable>();
        state.ProbeNpc.Configure("a", "e4probe", "civilian", null);
        state.SuspendedBeforeTalk = DirectControlRegistry.IsSuspended;
        if (!state.Dialogue.TryOpen(state.Player, state.ProbeNpc))
        {
            Step(state, "talk", false, "TryOpen refused key=" + state.ProbeNpc.Key.Format());
            return;
        }

        state.NpcKey = state.ProbeNpc.Key.Format();
        state.Dialogue.Close();
        var noLeak = DirectControlRegistry.IsSuspended == state.SuspendedBeforeTalk;
        Step(state, "talk", noLeak, "opened and closed key=" + state.NpcKey
            + "; suspended=" + state.SuspendedBeforeTalk + "->" + DirectControlRegistry.IsSuspended);
    }

    private static void OpenWindow(ProbeState state)
    {
        state.DirectlyControlled = DirectControlRegistry.IsDirectlyControlled(state.Player);
        state.Session = state.Economy.Open(state.Player, ProbeNpcKey, null);
        if (state.Session == null)
        {
            Step(state, "window/open", false, "EconomyService.Open refused " + state.Economy.LastRefusal);
            return;
        }

        var window = state.Economy.GetComponent<TradeWindow>();
        if (window == null)
        {
            Step(state, "window/open", false, "no TradeWindow component on the Economy host");
            return;
        }

        if (!window.IsOpen)
        {
            Step(state, "window/open", false, "TradeWindow.IsOpen false after session open");
            return;
        }

        if (state.DirectlyControlled && !DirectControlRegistry.IsSuspended)
        {
            Step(state, "window/open", false, "direct control not suspended while the trade is open");
            return;
        }

        if (!state.DirectlyControlled)
        {
            Append("INFO direct control not active, suspension not checked");
        }

        Step(state, "window/open", true, "TradeWindow.IsOpen=true session=" + state.NpcKey
            + " directlyControlled=" + state.DirectlyControlled);
    }

    private static void WindowClosed(ProbeState state)
    {
        var window = state.Economy.GetComponent<TradeWindow>();
        if (window == null)
        {
            Step(state, "window/closed", false, "no TradeWindow component after close");
            return;
        }

        var open = window.IsOpen;
        var stillSuspended = state.DirectlyControlled && DirectControlRegistry.IsSuspended;
        Step(state, "window/closed", !open && !stillSuspended,
            "IsOpen=" + open + " suspended=" + DirectControlRegistry.IsSuspended);
    }

    private static int CashAtCanonicalQuality(IItemStore store)
    {
        var key = new ItemStackKey(
            EconomyIds.CurrencyCash,
            EconomyIds.CurrencyCashQuality,
            0);
        return store.Count(in key);
    }

    private static void Trade(ProbeState state)
    {
        var session = state.Session;
        var have = state.Store.Count(EconomyIds.CurrencyCash);
        if (have < ProbeCash) state.Store.TryAdd(EconomyIds.CurrencyCash, ProbeCash - have);

        var cashBefore = CashAtCanonicalQuality(state.Store);
        var cansBefore = state.Store.Count(CannedFoodId);
        if (!session.Wallet.TryAdd(CannedFoodId, 2) || !session.AddNpcLine(CannedFoodId, 2))
        {
            Step(state, "trade", false, "could not put 2 cans on the NPC side");
            session.Close();
            return;
        }

        var balance = session.CashToBalance;
        if (balance > 0) session.AddPlayerCash(balance + 1);
        else if (balance < 0) session.AddNpcCash(-balance);
        if (!session.IsAcceptable) session.AddPlayerCash(1);
        if (!session.IsAcceptable)
        {
            Step(state, "trade", false, "offer not acceptable " + session.Refusal);
            session.Close();
            return;
        }

        var npcCashBefore = session.NpcCash;
        var commit = session.Accept();
        if (!commit.Ok)
        {
            Step(state, "trade", false, "commit refused " + commit.Refusal);
            return;
        }

        var cashAfter = CashAtCanonicalQuality(state.Store);
        var cansAfter = state.Store.Count(CannedFoodId);
        var price = cashBefore - cashAfter;
        var npcCashAfter = session.NpcCash;
        var exact = cansAfter == cansBefore + 2
                    && price > 0
                    && npcCashAfter == npcCashBefore + price;
        Step(state, "trade", exact, "price=" + price + " cash=" + cashBefore + "->" + cashAfter
            + " cans=" + cansBefore + "->" + cansAfter + " npc=" + npcCashBefore + "->" + npcCashAfter);
        WindowClosed(state);
    }

    private static void ProviderRoundTrip(ProbeState state)
    {
        // No window may be open when the provider captures state.
        if (state.Session != null && !state.Session.IsClosed) state.Session.Close();
        state.Economy.CloseSession();

        var saveManager = GameManager.Instance.ActiveSaveManager;
        var provider = saveManager != null ? saveManager.GetComponent<EconomySaveProvider>() : null;
        if (provider == null)
        {
            Step(state, "provider", false, "no EconomySaveProvider on ActiveSaveManager");
            return;
        }

        var data = new GameSaveData();
        provider.OnSave(data);
        if (string.IsNullOrEmpty(data.economyState))
        {
            Step(state, "provider", false, "OnSave wrote an empty economyState");
            return;
        }

        if (GameManager.Instance.CurrentState != GameState.Playing)
        {
            Step(state, "provider", false, "OnLoad would defer outside Playing");
            return;
        }

        if (!state.Economy.TryGetWallet(state.NpcKey, out var wallet) || state.Economy.Transactions == null)
        {
            Step(state, "provider", false, "wallet/transactions missing");
            return;
        }

        var cashBefore = wallet.Cash;
        var idBefore = state.Economy.Transactions.NextTransactionId;
        var seam = state.Dialogue.CashService;
        if (seam == null || !seam.TryPayToNpc(state.Player, state.NpcKey, 3, out var paid) || paid != 3)
        {
            Step(state, "provider", false, "could not move the wallet by 3");
            return;
        }

        if (!state.Economy.TryGetWallet(state.NpcKey, out wallet) || wallet.Cash != cashBefore + 3)
        {
            Step(state, "provider", false, "wallet did not move to " + (cashBefore + 3));
            return;
        }

        if (!state.Economy.Transactions.RestoreNextTransactionId(idBefore + 1))
        {
            Step(state, "provider", false, "could not advance the transaction id");
            return;
        }

        provider.OnLoad(data);
        var idAfter = state.Economy.Transactions.NextTransactionId;
        if (!state.Economy.TryGetWallet(state.NpcKey, out wallet))
        {
            Step(state, "provider", false, "wallet missing after OnLoad");
            return;
        }

        var exact = wallet.Cash == cashBefore && idAfter == idBefore;
        Step(state, "provider", exact, "in-memory provider round trip (no disk): path=StashPendingRestore->RestoreState"
            + " stateChars=" + data.economyState.Length + " wallet=" + cashBefore + "->" + (cashBefore + 3)
            + "->" + wallet.Cash + " nextId=" + idBefore + "->" + (idBefore + 1) + "->" + idAfter);
    }

    private static void Beg(ProbeState state)
    {
        var seam = state.Dialogue != null ? state.Dialogue.CashService : null;
        if (seam == null)
        {
            Step(state, "beg", false, "cash seam missing");
            return;
        }

        var before = CashAtCanonicalQuality(state.Store);
        var ok = seam.TryGiveFromNpc(state.NpcKey, 2, state.Player, out var given);
        var after = CashAtCanonicalQuality(state.Store);
        Step(state, "beg", ok && given == 2 && after == before + given,
            "given=" + given + " canonicalCash=" + before + "->" + after);
    }

    private static void Fine(ProbeState state)
    {
        var seam = state.Dialogue != null ? state.Dialogue.CashService : null;
        if (seam == null)
        {
            Step(state, "fine", false, "cash seam missing");
            return;
        }

        var before = CashAtCanonicalQuality(state.Store);
        var ok = seam.TryPayToNpc(state.Player, EconomyIds.SinkPolice, 1, out var paid);
        var after = CashAtCanonicalQuality(state.Store);
        Step(state, "fine", ok && paid == 1 && after == before - paid,
            "paid=" + paid + " canonicalCash=" + before + "->" + after);
    }

    private static void Cleanup(ProbeState state)
    {
        if (state.Session != null && !state.Session.IsClosed) state.Session.Close();
        if (state.Economy != null) state.Economy.CloseSession();
        if (state.Dialogue != null && state.Dialogue.IsOpen) state.Dialogue.Close();
        if (state.ProbeNpcObject != null) UnityEngine.Object.Destroy(state.ProbeNpcObject);

        if (state.Player == null || state.Store == null) return;
        if (!RestoreItem(state.Store, EconomyIds.CurrencyCash, state.StartCash))
        {
            Append("FAIL restore cash to " + state.StartCash);
            state.Failed = true;
        }

        if (!RestoreItem(state.Store, CannedFoodId, state.StartCans))
        {
            Append("FAIL restore cans to " + state.StartCans);
            state.Failed = true;
        }
    }

    private static bool RestoreItem(IItemStore store, string defId, int target)
    {
        var current = store.Count(defId);
        if (current == target) return true;
        if (current < target) return store.TryAdd(defId, target - current);

        return store.TryRemove(defId, current - target, null);
    }

    private static string FailFast(string detail)
    {
        Append("FAIL run " + detail);
        Append("DONE FAIL");
        return "DONE FAIL";
    }

    private static void Step(ProbeState state, string name, bool ok, string detail)
    {
        state.Failed |= !ok;
        Append((ok ? "PASS " : "FAIL ") + name + " " + detail);
    }

    private static string Finish(bool failed)
    {
        Append(failed ? "DONE FAIL" : "DONE PASS");
        return failed ? "DONE FAIL" : "DONE PASS";
    }

    private static void Append(string line)
    {
        try
        {
            File.AppendAllText(ResultPath, line + "\n");
        }
        catch (Exception error)
        {
            Debug.LogWarning("[E4Probe] Could not write the result file: " + error.Message);
        }
    }

    private sealed class ProbeState
    {
        public EconomyService Economy;
        public NpcDialogueService Dialogue;
        public Unit Player;
        public IItemStore Store;
        public TradeSession Session;
        public NpcTalkable ProbeNpc;
        public GameObject ProbeNpcObject;
        public string NpcKey = ProbeNpcKey;
        public int StartCash;
        public int StartCans;
        public bool DirectlyControlled;
        public bool SuspendedBeforeTalk;
        public bool Failed;
    }
}
