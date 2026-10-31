// E5a live play probe: does loot work on a real living human Unit with a real bag?
// The probe creates its own subject through SurvivorSpawner.SpawnSingle (the method the game's
// region-materialisation entry calls) because the public entry is gated by WorldStartPopulation.
// OnlyMainCharacter at this HEAD. No Instantiate fallback: a subject that cannot be made this way
// fails step a.subject. One entry point, Run(). Writes only artifacts/money/e5a/probe-result.txt
// and restores the in-memory state it touched.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Economy;
using Zombera.Economy.Host;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;
using Zombera.Systems;
using Zombera.World.Economy.UI;
public static class E5aProbe
{
    private const string SubjectRootName = "~E5aProbeSubject";
    private const string SpawnerTypeName = "Zombera.World.Spawning.SurvivorSpawner";
    private const float MaxDistance = 3.5f;
    private static readonly Vector3 SpawnOffset = new(1.6f, 0f, 1.6f);
    private static readonly string[] KnownItems = { EconomyIds.CurrencyCash };
    private static Unit s_target;
    private static bool s_downed;
    public static string ResultPath =>
        Path.GetFullPath(Path.Combine(Application.dataPath, "..", "artifacts", "money", "e5a", "probe-result.txt"));
    /// <summary>Runs steps a-f synchronously, writes PASS/FAIL lines, restores state. One entry point.</summary>
    public static string Run()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
        File.WriteAllText(ResultPath, "RUN " + DateTime.UtcNow.ToString("o") + "\n");
        if (!Application.isPlaying) return FailFast("not playing");
        var economy = EconomyService.Instance;
        if (economy == null) return FailFast("no EconomyService.Instance");
        var state = new ProbeState { Economy = economy };
        try
        {
            if (PickPlayer(state) && SpawnSubject(state) && PrepareBag(state))
            {
                Register(state.Target);
                if (Open(state, "b") && FirstLoot(state))
                {
                    if (Theft(state)) Woke(state);
                }
            }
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
    private static bool PickPlayer(ProbeState state)
    {
        if (!UnitManager.HasInstance) { Step(state, "a.player", false, "no UnitManager"); return false; }
        state.Player = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
        if (state.Player == null || !UnitItemStores.TryGet(state.Player, out state.PlayerStore))
        {
            Step(state, "a.player", false, "no player Unit with a bag");
            return false;
        }
        state.UnitStart = UnitManager.Instance.GetAllActiveUnits().Count;
        state.RootsStart = CountRoots();
        state.PlayerStart = Snapshot(state.PlayerStore);
        Step(state, "a.player", true, "player=" + state.Player.name + " bag=" + state.PlayerStore.StoreId
            + " units=" + state.UnitStart + " roots=" + state.RootsStart);
        return true;
    }
    /// <summary>
    ///     Creates the subject through the loaded survivor spawner's own creation method. The public
    ///     SpawnForRegion entry is gated by WorldStartPopulation.OnlyMainCharacter, and PlayerSpawner
    ///     republishes that flag, so the probe invokes the private method SpawnForRegion itself calls.
    /// </summary>

    private static bool SpawnSubject(ProbeState state)
    {
        var spawner = FindSpawner();
        if (spawner == null)
        {
            Step(state, "a.subject", false, "no " + SpawnerTypeName + " in the loaded scene");
            return false;
        }
        var method = spawner.GetType().GetMethod("SpawnSingle", BindingFlags.Instance | BindingFlags.NonPublic,
            null, new[] { typeof(Vector3) }, null);
        if (method == null)
        {
            Step(state, "a.subject", false, SpawnerTypeName + ".SpawnSingle(Vector3) not found");
            return false;
        }
        var p = state.Player.transform.position;
        var position = new Vector3(p.x + SpawnOffset.x, p.y, p.z + SpawnOffset.z);
        object result;
        try { result = method.Invoke(spawner, new object[] { position }); }
        catch (Exception error)
        {
            var inner = error is TargetInvocationException invocation && invocation.InnerException != null
                ? invocation.InnerException : error;
            Step(state, "a.subject", false, "SpawnSingle threw " + inner.GetType().Name + ": " + inner.Message);
            return false;
        }
        var component = result as Component;
        if (component == null) { Step(state, "a.subject", false, "SpawnSingle returned null"); return false; }
        state.SubjectObject = component.gameObject;
        state.SubjectRoot = new GameObject(SubjectRootName);
        state.SubjectObject.transform.SetParent(state.SubjectRoot.transform, true);
        state.Target = state.SubjectObject.GetComponent<Unit>();
        if (state.Target == null)
        {
            Step(state, "a.subject", false, "spawned object has no Unit component");
            return false;
        }
        if (!UnitItemStores.TryGet(state.Target, out state.Bag))
        {
            Step(state, "a.subject", false, "spawned Unit has no UnitInventory bag");
            return false;
        }
        return ReportSubject(state, position);
    }
    private static bool ReportSubject(ProbeState state, Vector3 position)
    {
        var health = state.Target.Health;
        var alive = state.Target.IsAlive && health != null && !health.IsDead;
        var distance = Vector3.Distance(state.Target.transform.position, state.Player.transform.position);
        var agent = state.Target.GetComponent<UnityEngine.AI.NavMeshAgent>();
        var onNavMesh = agent != null && agent.isOnNavMesh;
        var roleOk = state.Target.Role != UnitRole.Zombie && state.Target.Role != UnitRole.Player;
        var ok = alive && roleOk && distance < MaxDistance;
        Step(state, "a.subject", ok, "path=" + SpawnerTypeName + ".SpawnSingle at " + position.ToString("F2")
            + " root=" + state.SubjectRoot.name + " role=" + state.Target.Role + " name=" + state.Target.name
            + " healthAlive=" + alive + " bag=" + state.Bag.StoreId + " distance=" + distance.ToString("0.00")
            + " navMesh=" + (onNavMesh ? "on" : "off")
            + " units=" + state.UnitStart + "->" + UnitManager.Instance.GetAllActiveUnits().Count
            + " roots=" + state.RootsStart + "->" + CountRoots());
        return ok;
    }
    private static bool PrepareBag(ProbeState state)
    {
        if (state.Bag.Contents.Count != 0)
        {
            Step(state, "a.bag", false, "spawned bag is not empty: " + state.Bag.Contents.Count + " stack(s)");
            return false;
        }
        if (!AddKnown(state))
        {
            Step(state, "a.bag", false, "no known item could be added to the spawned bag");
            return false;
        }
        var key = state.LastAddKey.Value;
        var cash = KnownItems[0] == EconomyIds.CurrencyCash && key.DefId == EconomyIds.CurrencyCash
                   && key.Quality == EconomyIds.CurrencyCashQuality;
        Step(state, "a.bag", cash, "knownFirst=" + KnownItems[0] + " added=" + key.DefId
            + " quality=" + key.Quality + " bagStacks=" + state.Bag.Contents.Count);
        return cash;
    }
    private static bool AddKnown(ProbeState state)
    {
        var key = new ItemStackKey(KnownItems[0], (byte)ItemQuality.Common, 0L);
        if (!state.Bag.TryAdd(in key, 1)) return false;
        state.LastAddKey = key;
        return true;
    }
    private static void Register(Unit target)
    {
        s_target = target;
        s_downed = true;
        EconomyService.RegisterDownedQuery(IsProbeDowned);
    }
    private static bool IsProbeDowned(Unit unit)
    {
        return s_downed && ReferenceEquals(unit, s_target);
    }
    private static bool Open(ProbeState state, string tag)
    {
        if (!state.Economy.OpenLoot(state.Player, state.Target))
        {
            Step(state, tag + ".open", false, "OpenLoot refused " + state.Economy.LastRefusal);
            return false;
        }
        var session = state.Economy.CurrentSession;
        var window = state.Economy.GetComponent<TradeWindow>();
        if (session == null || window == null || !window.IsOpen)
        {
            Step(state, tag + ".open", false, "no open TradeWindow/session after OpenLoot");
            return false;
        }
        if (!ReferenceEquals(session.NpcStore, state.Bag) || session.Wallet != null)
        {
            Step(state, tag + ".open", false, "session store is not the unit's own bag");
            return false;
        }
        state.Session = session;
        state.Window = window;
        Step(state, tag + ".open", true, "OpenLoot=true IsOpen=true store=" + session.NpcStore.StoreId + " wallet=null");
        return true;
    }
    /// <summary>Step c: the empty bag's first item is cash; a subject with no person id must not report theft.</summary>
    private static bool FirstLoot(ProbeState state)
    {
        if (!SelectOne(state, "c")) return false;
        var cash = state.Session.NpcLines[0].Key.DefId == EconomyIds.CurrencyCash;
        var personId = PopulationPersonId.Of(state.Target);
        var expected = LootTheftRules.Decide(personId, null, OwnerDeadOrTurned(state.Target));
        var previous = InventorySeams.TheftReporter;
        var reporter = new CountingReporter();
        InventorySeams.InstallTheftReporter(reporter);
        bool moved;
        try { moved = AcceptSelected(state, "c"); }
        finally { InventorySeams.InstallTheftReporter(previous); }
        var ok = moved && cash && personId < 0 && !expected.IsTheft && reporter.Count == 0;
        Step(state, "c.identity", ok, "personId=" + personId + " decision="
            + (expected.IsTheft ? "theft" : "not-theft") + " reporter=" + reporter.Count
            + " (no person id; counting reporter held off)");
        return ok;
    }

    private static bool Theft(ProbeState state)
    {
        if (!EnsureStock(state, "d") || !Open(state, "d") || !SelectOne(state, "d")) return false;
        var personId = PopulationPersonId.Of(state.Target);
        var expected = LootTheftRules.Decide(personId, null, OwnerDeadOrTurned(state.Target));
        var previous = InventorySeams.TheftReporter;
        var reporter = new CountingReporter();
        InventorySeams.InstallTheftReporter(reporter);
        bool moved;
        try { moved = AcceptSelected(state, "d"); }
        finally { InventorySeams.InstallTheftReporter(previous); }
        var wanted = expected.IsTheft ? 1 : 0;
        var reporterOk = reporter.Count == wanted && (!expected.IsTheft || reporter.LastOwner == expected.OwnerKey);
        var path = expected.IsTheft ? "bag/person-id" : "bag/no-person-id";
        Step(state, "d.theft", moved && reporterOk, "path=" + path + " personId=" + personId
            + " decision=" + (expected.IsTheft ? "theft" : "not-theft") + " reporter=" + reporter.Count
            + " owner=" + reporter.LastOwner);
        return moved && reporterOk;
    }
    private static bool Woke(ProbeState state)
    {
        if (!EnsureStock(state, "e") || !Open(state, "e") || !SelectOne(state, "e")) return false;
        s_downed = false;
        var stale = state.Session.Accept();
        var staleOk = !stale.Ok && stale.Refusal == TradeRefusal.StaleHoldings;
        Step(state, "e.stale", staleOk, "refusal=" + stale.Refusal + " (expected StaleHoldings)");
        state.Economy.gameObject.SendMessage("Update", SendMessageOptions.DontRequireReceiver);
        var windowOpen = state.Window != null && state.Window.IsOpen;
        var distance = Vector3.Distance(state.Target.transform.position, state.Player.transform.position);
        Step(state, "e.woke", staleOk && !windowOpen, "downed=false IsOpen=" + windowOpen
            + " distance=" + distance.ToString("0.00"));
        return staleOk && !windowOpen;
    }
    private static bool EnsureStock(ProbeState state, string tag)
    {
        if (state.Bag.Contents.Count > 0) { state.LastAddKey = null; return true; }
        if (!AddKnown(state))
        {
            Step(state, tag + ".stock", false, "no item could be added to the bag");
            return false;
        }
        Step(state, tag + ".stock", true, "added=" + state.LastAddKey.Value.DefId);
        return true;
    }
    private static bool SelectOne(ProbeState state, string tag)
    {
        var session = state.Session;
        if (session == null || session.NpcLines.Count == 0)
        {
            Step(state, tag + ".select", false, "no loot lines");
            return false;
        }
        var index = 0;
        for (var i = 0; i < session.NpcLines.Count; i++)
        {
            if (state.LastAddKey.HasValue && session.NpcLines[i].Key.Equals(state.LastAddKey.Value))
            {
                index = i;
                break;
            }
        }
        session.KeepOnlyNpcLine(index);
        if (!session.SetNpcQuantity(0, 1))
        {
            Step(state, tag + ".select", false, "SetNpcQuantity(0,1) refused");
            return false;
        }
        var line = session.NpcLines[0];
        Step(state, tag + ".select", true, "line=" + line.DefId + " qty=" + line.Quantity + " quality=" + line.Quality);
        return true;
    }
    private static bool AcceptSelected(ProbeState state, string tag)
    {
        var session = state.Session;
        if (session == null || session.NpcLines.Count == 0)
        {
            Step(state, tag + ".move", false, "no selected line");
            return false;
        }
        var key = session.NpcLines[0].Key;
        if (key.DefId == EconomyIds.CurrencyCash && key.Quality != EconomyIds.CurrencyCashQuality)
        {
            Step(state, tag + ".cash", false, "cash quality " + key.Quality);
            return false;
        }
        var bagBefore = state.Bag.Count(in key);
        var playerBefore = Snapshot(state.PlayerStore);
        var commit = session.Accept();
        if (!commit.Ok)
        {
            Step(state, tag + ".move", false, "accept refused " + commit.Refusal);
            return false;
        }
        var bagAfter = state.Bag.Count(in key);
        var playerKey = FindSingleIncrease(playerBefore, Snapshot(state.PlayerStore));
        if (bagBefore - bagAfter != 1 || !playerKey.HasValue)
        {
            Step(state, tag + ".move", false, "bag " + bagBefore + "->" + bagAfter
                + " playerDelta=" + (playerKey.HasValue ? "1" : "not-one"));
            return false;
        }
        state.PlayerMoves.Add(playerKey.Value);
        state.LastAddKey = null;
        Step(state, tag + ".move", true, "item=" + key.DefId + " qty=1 quality=" + key.Quality
            + " bag " + bagBefore + "->" + bagAfter + " playerKey=" + playerKey.Value + " movedOnce=true");
        return true;
    }
    private static bool OwnerDeadOrTurned(Unit unit)
    {
        if (unit == null) return true;
        if (unit.Health != null && unit.Health.IsDead) return true;
        if (unit.Role == UnitRole.Zombie) return true;
        var turn = unit.GetComponent<TurnEligibility>();
        return turn != null && turn.AlreadyTurned;
    }
    private static Dictionary<ItemStackKey, int> Snapshot(IItemStore store)
    {
        var map = new Dictionary<ItemStackKey, int>();
        var contents = store.Contents;
        for (var i = 0; i < contents.Count; i++)
        {
            var item = contents[i];
            if (item == null || item.Quantity <= 0) continue;
            var key = new ItemStackKey(item.DefId, (byte)item.Quality, item.StolenFromOwnerKey);
            map.TryGetValue(key, out var count);
            map[key] = count + item.Quantity;
        }
        return map;
    }
    private static ItemStackKey? FindSingleIncrease(Dictionary<ItemStackKey, int> before,
        Dictionary<ItemStackKey, int> after)
    {
        ItemStackKey? found = null;
        foreach (var pair in after)
        {
            before.TryGetValue(pair.Key, out var old);
            var delta = pair.Value - old;
            if (delta == 0) continue;
            if (delta != 1 || found.HasValue) return null;
            found = pair.Key;
        }
        foreach (var pair in before)
        {
            if (!after.ContainsKey(pair.Key)) return null;
        }
        return found;
    }

    private static void Cleanup(ProbeState state)
    {
        if (state.Economy != null) state.Economy.CloseSession();
        EconomyService.RegisterDownedQuery(null);
        s_target = null;
        s_downed = false;
        RestorePlayer(state);
        RemoveSubject(state);
    }
    private static void RestorePlayer(ProbeState state)
    {
        if (state.PlayerStore == null || state.PlayerStart == null)
        {
            Append("INFO restore skipped: no player store/start");
            return;
        }
        var ok = true;
        for (var i = state.PlayerMoves.Count - 1; i >= 0; i--)
        {
            var key = state.PlayerMoves[i];
            if (!state.PlayerStore.TryRemove(in key, 1, null))
            {
                Append("FAIL restore player key " + key);
                ok = false;
            }
        }
        var now = Snapshot(state.PlayerStore);
        var same = SameCounts(state.PlayerStart, now);
        Step(state, "f.restore", ok && same, "playerStacks=" + now.Count + " matchesStart=" + same);
    }
    /// <summary>
    ///     Destroys the probe root. SetActive(false) unregisters the Unit and SurvivorController now;
    ///     Destroy is deferred to frame end, so the check reads UnitManager after the deactivate and
    ///     reports the root count as it stands before the deferred destroy.
    /// </summary>
    private static void RemoveSubject(ProbeState state)
    {
        if (state.SubjectObject != null) state.SubjectObject.SetActive(false);
        if (state.SubjectRoot != null) UnityEngine.Object.Destroy(state.SubjectRoot);
        var units = UnitManager.HasInstance ? UnitManager.Instance.GetAllActiveUnits() : new List<Unit>();
        var listed = state.Target != null && units.Contains(state.Target);
        var ok = state.Target != null && !listed && units.Count == state.UnitStart;
        Step(state, "f.subject", ok, "listed=" + listed + " units=" + units.Count + " start=" + state.UnitStart
            + " roots=" + CountRoots() + " startRoots=" + state.RootsStart + " destroy=deferred");
    }
    private static bool SameCounts(Dictionary<ItemStackKey, int> left, Dictionary<ItemStackKey, int> right)
    {
        if (left.Count != right.Count) return false;
        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var value) || value != pair.Value) return false;
        }
        return true;
    }
    private static Component FindSpawner()
    {
        var behaviours = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
        for (var i = 0; i < behaviours.Length; i++)
        {
            var behaviour = behaviours[i];
            if (behaviour != null && behaviour.gameObject.scene.IsValid() && behaviour.GetType().FullName == SpawnerTypeName) return behaviour;
        }
        return null;
    }
    private static int CountRoots()
    {
        var total = 0;
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded) total += scene.GetRootGameObjects().Length;
        }
        return total;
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
        try { File.AppendAllText(ResultPath, line + "\n"); }
        catch (Exception error) { Debug.LogWarning("[E5aProbe] Could not write the result file: " + error.Message); }
    }
    private sealed class CountingReporter : ITheftReporter
    {
        public int Count;
        public long LastOwner;
        public int ReportTheft(object actor, WorldPoint p, long ownerStolenKey)
        {
            Count++;
            LastOwner = ownerStolenKey;
            return 1;
        }
    }
    private sealed class ProbeState
    {
        public EconomyService Economy;
        public Unit Player;
        public Unit Target;
        public GameObject SubjectObject;
        public GameObject SubjectRoot;
        public IItemStore PlayerStore;
        public IItemStore Bag;
        public TradeSession Session;
        public TradeWindow Window;
        public Dictionary<ItemStackKey, int> PlayerStart;
        public readonly List<ItemStackKey> PlayerMoves = new();
        public ItemStackKey? LastAddKey;
        public int UnitStart;
        public int RootsStart;
        public bool Failed;
    }
}
