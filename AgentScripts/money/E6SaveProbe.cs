// E6 save round trip against a SCRATCH copy of Saves, never the user's real folder.
// Save()/RequestLoad() switch every live SaveSystem._persistentDataPath to the scratch root named by
// A:\ZomberaTemp\e6-save-scratch-current.txt, clear the real-folder caches, force
// SaveSystem.LoadMetadataIndex() again, and prove the reload with a sentinel only scratch carries.
// VerifyAfterJoin() re-checks every live instance after the load and reports a new one.
// The helper half carries the same scratch switch as part of its Squad Jobs contract; it never
// refreshes the save list, never calls DeleteSave, and never writes an Asset.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;
using Zombera.Economy.Host;
using Zombera.Systems;
public static class E6SaveProbe
{
    public const string SlotPrefix = "E6SaveProbe_";
    public const string ScratchSentinel = "E6ScratchSentinel";
    public const string ScratchPointerPath = @"A:\ZomberaTemp\e6-save-scratch-current.txt";
    public const string KnownState =
        "v1\n700000777\nv1\n" +
        "p:900001|1000|0|0|12345|1|1|1|0|0|234|\n" +
        "p:900002|500|0|0|54321|1|1|1|0|0|99|";
    private const string ChangedState = "v1\n1\n";
    private const string WalletA = "p:900001";
    private const string WalletB = "p:900002";
    private const int WalletACash = 1234;
    private const int WalletBCash = 599;
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly FieldInfo _pathField =
        typeof(SaveSystem).GetField("_persistentDataPath", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _liveField =
        typeof(SaveSystem).GetField("_liveInstances", BindingFlags.Static | BindingFlags.NonPublic);
    private static string _watchSlot;
    private static int _watchPreHandle;
    public static string ArtifactDir =>
        Path.GetFullPath(Path.Combine(Application.dataPath, "..", "artifacts", "money", "e6", "save"));
    private static string StatePath => Path.Combine(ArtifactDir, "probe-state.json");
    private static string ResultPath => Path.Combine(ArtifactDir, "probe-result.txt");
    private static string ReadyPath => Path.Combine(ArtifactDir, "probe-ready.txt");
    // ---------------------------------------------------------------- call 1/3
    public static string Save()
    {
        Directory.CreateDirectory(ArtifactDir);
        File.WriteAllText(ResultPath, "RUN " + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\n");
        try
        {
            if (!Application.isPlaying) return Fail("not playing");
            var gm = GameManager.Instance;
            if (gm == null) return Fail("no GameManager.Instance");
            if (gm.CurrentState != GameState.Playing) return Fail("state is " + gm.CurrentState + ", not Playing");
            if (gm.IsLoadingSession) return Fail("already loading a session");
            var route = EnsureScratchRoute("session1-before-save", true);
            var economy = EconomyService.Instance;
            if (economy == null) return Fail("no EconomyService.Instance");
            if (economy.Ledger == null) return Fail("EconomyService has no ledger yet (call after join)");
            var sm = gm.ActiveSaveManager;
            if (sm == null) return Fail("GameManager.ActiveSaveManager is null");
            var active = GetActiveSaveSystem(sm);
            if (active == null) return Fail("ActiveSaveManager has no SaveSystem");
            var slot = NewSlotId();
            var savePath = GetSavePath(active, slot);
            var expected = Path.Combine(route.Root, "Saves", slot + ".sav");
            Debug.Log("[E6SaveProbe] session1 resolvedSave=" + savePath + " expected=" + expected
                + " instances=" + route.Instances);
            if (!PathEquals(savePath, expected))
                return Fail("resolved save path is not scratch: " + savePath + " != " + expected);
            economy.RestoreState(KnownState);
            var installed = economy.CaptureState();
            if (!string.Equals(installed, KnownState, StringComparison.Ordinal))
                return Fail("known ledger did not install; got " + Short(installed));
            if (!CheckWallets(economy)) return Fail("wallet cash mismatch after install");
            if (!sm.SaveGame(slot)) return Fail("GameManager.ActiveSaveManager.SaveGame returned false");
            var after = GetSavePath(active, slot);
            if (!PathEquals(after, expected)) return Fail("save path moved during save: " + after);
            var scene = SceneManager.GetActiveScene();
            WriteState(new ProbeState
            {
                Phase = "SAVED",
                Slot = slot,
                EconomyStateB64 = B64(KnownState),
                PreSceneHandle = scene.handle,
                PreSceneName = scene.name,
                Call = 1,
                ScratchRoot = route.Root
            });
            Append("CALL 1/3 SAVE slot=" + slot + " stateB64=" + B64(KnownState)
                + " saveReturned=True preScene=" + scene.name + "#" + scene.handle
                + " scratch=" + route.Root + " savePath=" + savePath);
            return "SAVE_OK slot=" + slot + " call=1/3 scratch=" + route.Root
                + " instances=" + route.Instances + " savePath=" + savePath;
        }
        catch (Exception error)
        {
            return Fail("call 1 exception " + error.GetType().Name + ": " + error.Message);
        }
    }

    // ---------------------------------------------------------------- call 2/3
    public static string RequestLoad()
    {
        try
        {
            if (!Application.isPlaying) return Fail("not playing");
            var state = ReadState();
            if (state?.Phase != "SAVED") return Fail("state phase is not SAVED");
            var gm = GameManager.Instance;
            if (gm == null) return Fail("no GameManager.Instance");
            var economy = EconomyService.Instance;
            if (economy == null) return Fail("no EconomyService.Instance");
            var route = EnsureScratchRoute("session2-before-load", true);
            if (!PathEquals(state.ScratchRoot, route.Root))
                return Fail("scratch root changed between sessions: " + state.ScratchRoot + " -> " + route.Root);
            var savePath = SlotPath(state.Slot);
            if (!File.Exists(savePath)) return "NOT_READY save file missing: " + savePath;
            var expected = B64Decode(state.EconomyStateB64);
            var disk = ReadSlotEconomyState(state.Slot);
            if (!string.Equals(disk, expected, StringComparison.Ordinal))
                return Fail("control failed: scratch slot economyState != saved state");
            economy.RestoreState(ChangedState);
            var changed = economy.CaptureState();
            if (string.Equals(changed, disk, StringComparison.Ordinal)) return Fail("live state did not change before load");
            if (changed.Contains(WalletA)) return Fail("sentinel wallet survived the state change");
            // Capture the scene BEFORE LoadGame: it may load the intermediate scene synchronously.
            var pre = SceneManager.GetActiveScene();
            if (File.Exists(ReadyPath)) File.Delete(ReadyPath);
            gm.LoadGame(state.Slot);
            state.Phase = "LOAD_REQUESTED";
            state.PreSceneHandle = pre.handle;
            state.PreSceneName = pre.name;
            state.Call = 2;
            WriteState(state);
            AttachWatcher(state.Slot, pre.handle);
            Append("CALL 2/3 LOAD_REQUESTED slot=" + state.Slot + " control=True changed=True preScene="
                + pre.name + "#" + pre.handle + " scratch=" + route.Root + " savePath=" + savePath);
            return "LOAD_REQUESTED slot=" + state.Slot + " call=2/3 scratch=" + route.Root
                + " instances=" + route.Instances + " savePath=" + savePath;
        }
        catch (Exception error)
        {
            return Fail("call 2 exception " + error.GetType().Name + ": " + error.Message);
        }
    }
    // ---------------------------------------------------------------- call 3/3
    public static string VerifyAfterJoin()
    {
        try
        {
            if (!Application.isPlaying) return Fail("not playing");
            var state = ReadState();
            if (state?.Phase != "LOAD_REQUESTED") return Fail("state phase is not LOAD_REQUESTED");
            if (!File.Exists(ReadyPath)) return "NOT_READY watcher has not written " + ReadyPath;
            var gm = GameManager.Instance;
            if (gm == null) return Fail("no GameManager.Instance");
            if (gm.CurrentState != GameState.Playing || gm.IsLoadingSession)
                return "NOT_READY state=" + gm.CurrentState + " loading=" + gm.IsLoadingSession;
            var scene = SceneManager.GetActiveScene();
            if (scene.handle == state.PreSceneHandle) return Fail("active scene handle did not change; no reload");
            var ready = File.ReadAllLines(ReadyPath);
            var readyHandle = ReadInt(ready, "sceneHandle=", -1);
            if (readyHandle != scene.handle) return Fail("ready file handle " + readyHandle + " != active " + scene.handle);
            // A SaveSystem created during the load would initialize on the real path. Re-check after the join.
            var route = EnsureScratchRoute("session2-after-join", false);
            if (!PathEquals(state.ScratchRoot, route.Root))
                return Fail("scratch root changed after join: " + state.ScratchRoot + " -> " + route.Root);
            if (route.Changed > 0)
                Debug.LogWarning("[E6SaveProbe] NEW_SAVESYSTEM_INSTANCES=" + route.Changed
                    + " after join; switched to scratch; real-folder hash is the backstop.");
            var disk = ReadSlotEconomyState(state.Slot);
            var live = ReadLiveEconomyState();
            if (string.IsNullOrEmpty(disk)) return Fail("scratch slot file has no economyState");
            if (!string.Equals(live, disk, StringComparison.Ordinal))
                return Fail("live ledger != scratch ledger; live=" + Short(live) + " disk=" + Short(disk));
            if (!CheckWallets(EconomyService.Instance)) return Fail("wallet cash mismatch after load");
            Append("CALL 3/3 VERIFIED slot=" + state.Slot + " diskB64=" + B64(disk) + " liveB64=" + B64(live)
                + " scene=" + scene.name + "#" + scene.handle + " preScene=" + state.PreSceneName + "#"
                + state.PreSceneHandle + " scratch=" + route.Root + " newInstances=" + route.Changed
                + " DONE PASS 3/3");
            return "DONE PASS 3/3 slot=" + state.Slot + " scratch=" + route.Root
                + " instances=" + route.Instances + " newInstances=" + route.Changed;
        }
        catch (Exception error)
        {
            return Fail("call 3 exception " + error.GetType().Name + ": " + error.Message);
        }
    }

    // ------------------------------------------------- reusable helper contract
    /// <summary>Switch to scratch, then save the current session through GameManager's SaveManager.</summary>
    public static bool TrySaveCurrent(string slotId, out string error)
    {
        error = null;
        try { EnsureScratchRoute("helper-before-save", true); }
        catch (Exception e) { error = "scratch switch failed: " + e.Message; return false; }
        var gm = GameManager.Instance;
        if (gm == null || gm.ActiveSaveManager == null) { error = "no GameManager/SaveManager"; return false; }
        if (!gm.ActiveSaveManager.SaveGame(slotId)) { error = "SaveGame returned false"; return false; }
        return true;
    }
    /// <summary>Switch to scratch, then load a slot through GameManager. The world reload is asynchronous.</summary>
    public static bool TryLoadViaGameManager(string slotId, out string error)
    {
        error = null;
        try { EnsureScratchRoute("helper-before-load", true); }
        catch (Exception e) { error = "scratch switch failed: " + e.Message; return false; }
        var gm = GameManager.Instance;
        if (gm == null) { error = "no GameManager"; return false; }
        gm.LoadGame(slotId);
        return true;
    }
    /// <summary>Read the slot's own .sav/.bak from SCRATCH (never the real folder); no index/list read.</summary>
    public static string ReadSlotEconomyState(string slotId)
    {
        var path = SlotPath(slotId);
        if (!File.Exists(path)) path += ".bak";
        if (!File.Exists(path)) return string.Empty;
        var json = File.ReadAllText(path, Encoding.UTF8);
        var envelope = JsonUtility.FromJson<SaveEnvelope>(json);
        var payload = envelope != null && !string.IsNullOrEmpty(envelope.payload) ? envelope.payload : json;
        var data = JsonUtility.FromJson<GameSaveData>(payload);
        return data != null ? data.economyState ?? string.Empty : string.Empty;
    }
    /// <summary>The live ledger after the join, in the same format the provider writes to the file.</summary>
    public static string ReadLiveEconomyState()
    {
        return EconomyService.Instance != null ? EconomyService.Instance.CaptureState() : string.Empty;
    }
    /// <summary>Scratch path only. The pointer file names the scratch root; the real folder is never used.</summary>
    public static string SlotPath(string slotId)
    {
        return Path.Combine(ReadScratchRoot(), "Saves", slotId + ".sav");
    }

    // --------------------------------------------------------------- scratch route
    private static (string Root, int Instances, int Changed) EnsureScratchRoute(string phase, bool resetCaches)
    {
        var root = ReadScratchRoot();
        AssertScratchPath(root);
        if (_pathField == null) throw new InvalidOperationException("SaveSystem._persistentDataPath field missing");
        if (_liveField == null) throw new InvalidOperationException("SaveSystem._liveInstances field missing");
        var instances = GetLiveInstances();
        if (instances.Count == 0) throw new InvalidOperationException("no live SaveSystem instances");
        var changed = SwitchInstances(instances, root, phase);
        AssertInstances(instances, root, phase);
        var active = GetActiveSaveSystem(GameManager.Instance != null ? GameManager.Instance.ActiveSaveManager : null);
        if (active == null) throw new InvalidOperationException("ActiveSaveManager's SaveSystem is null");
        if (!instances.Contains(active))
            throw new InvalidOperationException("ActiveSaveManager's SaveSystem is not a registered live instance");
        ReloadAll(instances, changed, root, resetCaches);
        return (root, instances.Count, changed.Count);
    }
    private static List<SaveSystem> SwitchInstances(List<SaveSystem> instances, string root, string phase)
    {
        var changed = new List<SaveSystem>();
        foreach (var ss in instances)
        {
            if (PathEquals(_pathField.GetValue(ss) as string, root)) continue;
            _pathField.SetValue(ss, root);
            changed.Add(ss);
        }
        if (changed.Count > 0) Debug.Log("[E6SaveProbe] " + phase + " SWITCHED=" + changed.Count);
        return changed;
    }
    private static void AssertInstances(List<SaveSystem> instances, string root, string phase)
    {
        foreach (var ss in instances)
        {
            var path = _pathField.GetValue(ss) as string;
            if (PathEquals(path, Application.persistentDataPath))
                throw new InvalidOperationException("SaveSystem still points at the real folder: " + path);
            if (!PathEquals(path, root))
                throw new InvalidOperationException("SaveSystem still points at " + path + ", not " + root);
            Debug.Log("[E6SaveProbe] " + phase + " instance=" + ss.GetInstanceID()
                + " path=" + path + " index=" + GetIndexPath(ss)
                + " real=" + Normalize(Application.persistentDataPath) + " scratch=" + root);
        }
    }
    private static void ReloadAll(List<SaveSystem> instances, List<SaveSystem> changed, string root, bool resetCaches)
    {
        if (!resetCaches)
        {
            foreach (var ss in changed) { ClearCaches(ss); ReloadIndex(ss, root); }
            return;
        }
        foreach (var ss in instances) ClearCaches(ss);
        WriteSentinelIndex(root);
        foreach (var ss in instances) ReloadIndex(ss, root);
    }
    private static List<SaveSystem> GetLiveInstances()
    {
        var result = new List<SaveSystem>();
        var raw = _liveField != null ? _liveField.GetValue(null) as IEnumerable : null;
        if (raw == null) return result;
        foreach (var item in raw) if (item is SaveSystem ss) result.Add(ss);
        return result;
    }
    private static SaveSystem GetActiveSaveSystem(SaveManager manager)
    {
        if (manager == null) return null;
        var field = typeof(SaveManager).GetField("saveSystem", AnyInstance);
        return field != null ? field.GetValue(manager) as SaveSystem : null;
    }
    private static void ClearCaches(SaveSystem ss)
    {
        var unwritten = GetDictionary(ss, "_unwrittenSlots");
        if (unwritten != null && unwritten.Count > 0)
            throw new InvalidOperationException("SaveSystem has " + unwritten.Count + " unwritten real-folder slots");
        var active = GetDictionary(ss, "_activeSlotWrites");
        if (active != null && active.Count > 0)
            throw new InvalidOperationException("SaveSystem has " + active.Count + " active real-folder writes");
        var slots = GetDictionary(ss, "_saveSlots");
        if (slots == null) throw new InvalidOperationException("SaveSystem._saveSlots field missing");
        slots.Clear();
        unwritten?.Clear();
    }
    private static IDictionary GetDictionary(SaveSystem ss, string name)
    {
        var field = typeof(SaveSystem).GetField(name, AnyInstance);
        return field != null ? field.GetValue(ss) as IDictionary : null;
    }
    private static void WriteSentinelIndex(string root)
    {
        var dir = Path.Combine(root, "Saves");
        Directory.CreateDirectory(dir);
        var indexPath = Path.Combine(dir, "index.json");
        SaveMetadataIndex index = null;
        if (File.Exists(indexPath))
        {
            try { index = JsonUtility.FromJson<SaveMetadataIndex>(File.ReadAllText(indexPath)); }
            catch { index = null; }
        }
        if (index == null) index = new SaveMetadataIndex();
        if (index.slotIds == null) index.slotIds = new List<string>();
        if (!index.slotIds.Contains(ScratchSentinel)) index.slotIds.Add(ScratchSentinel);
        File.WriteAllText(indexPath, JsonUtility.ToJson(index));
    }
    private static void ReloadIndex(SaveSystem ss, string root)
    {
        var index = GetIndexPath(ss);
        if (!PathEquals(index, Path.Combine(root, "Saves", "index.json")))
            throw new InvalidOperationException("index path is not scratch: " + index);
        var method = typeof(SaveSystem).GetMethod("LoadMetadataIndex", AnyInstance);
        if (method == null) throw new InvalidOperationException("SaveSystem.LoadMetadataIndex method missing");
        method.Invoke(ss, null);
        var slots = GetDictionary(ss, "_saveSlots");
        if (slots == null || !slots.Contains(ScratchSentinel))
            throw new InvalidOperationException("reloaded index did not come from scratch (sentinel missing)");
    }
    private static string GetIndexPath(SaveSystem ss) => InvokePath(ss, "GetIndexFilePath", null);
    private static string GetSavePath(SaveSystem ss, string slot) =>
        InvokePath(ss, "GetSaveFilePath", new object[] { slot });
    private static string InvokePath(SaveSystem ss, string name, object[] args)
    {
        var method = typeof(SaveSystem).GetMethod(name, AnyInstance);
        return method != null ? method.Invoke(ss, args) as string : string.Empty;
    }
    private static string ReadScratchRoot()
    {
        if (!File.Exists(ScratchPointerPath))
            throw new InvalidOperationException("scratch pointer missing: " + ScratchPointerPath);
        var text = File.ReadAllText(ScratchPointerPath).Trim();
        if (string.IsNullOrEmpty(text)) throw new InvalidOperationException("scratch pointer is empty");
        return Path.GetFullPath(text);
    }
    private static void AssertScratchPath(string root)
    {
        var full = Normalize(root);
        var temp = Normalize(@"A:\ZomberaTemp");
        if (!full.StartsWith(temp + "\\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("scratch path is not under A:\\ZomberaTemp: " + full);
        if (!Path.GetFileName(full).StartsWith("e6-save-scratch-", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("scratch path does not contain e6-save-scratch-: " + full);
    }
    private static bool PathEquals(string left, string right)
    {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return false;
        try { return string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
    private static string Normalize(string path)
    {
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    // --------------------------------------------------------------- internals
    // An editor tick, as the other play probes use: a MonoBehaviour from this in-memory assembly is unproven.
    private static void AttachWatcher(string slot, int preHandle)
    {
        _watchSlot = slot;
        _watchPreHandle = preHandle;
        UnityEditor.EditorApplication.update -= WatchLoad;
        UnityEditor.EditorApplication.update += WatchLoad;
    }
    private static void WatchLoad()
    {
        if (!Application.isPlaying)
        {
            UnityEditor.EditorApplication.update -= WatchLoad;
            return;
        }
        var gm = GameManager.Instance;
        if (gm == null || gm.CurrentState != GameState.Playing || gm.IsLoadingSession) return;
        var scene = SceneManager.GetActiveScene();
        if (scene.handle == _watchPreHandle) return;
        UnityEditor.EditorApplication.update -= WatchLoad;
        File.WriteAllText(ReadyPath, "phase=READY\nslot=" + _watchSlot + "\nsceneHandle=" + scene.handle
            + "\nsceneName=" + scene.name + "\n", Encoding.UTF8);
    }
    private static bool CheckWallets(EconomyService economy)
    {
        return economy != null
            && economy.TryGetWallet(WalletA, out var a) && a.Cash == WalletACash
            && economy.TryGetWallet(WalletB, out var b) && b.Cash == WalletBCash;
    }
    private static string NewSlotId()
    {
        return SlotPrefix + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)
            + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
    }
    [Serializable]
    public sealed class ProbeState
    {
        public string Phase;
        public string Slot;
        public string EconomyStateB64;
        public int PreSceneHandle;
        public string PreSceneName;
        public int Call;
        public string ScratchRoot;
    }
    private static void WriteState(ProbeState state)
    {
        Directory.CreateDirectory(ArtifactDir);
        File.WriteAllText(StatePath, JsonUtility.ToJson(state, true), Encoding.UTF8);
    }
    private static ProbeState ReadState()
    {
        if (!File.Exists(StatePath)) return null;
        var state = JsonUtility.FromJson<ProbeState>(File.ReadAllText(StatePath, Encoding.UTF8));
        return state != null && !string.IsNullOrEmpty(state.Slot) ? state : null;
    }
    private static int ReadInt(string[] lines, string prefix, int fallback)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith(prefix, StringComparison.Ordinal)) continue;
            return int.TryParse(lines[i].Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : fallback;
        }
        return fallback;
    }
    private static string B64(string text)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? string.Empty));
    }
    private static string B64Decode(string text)
    {
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(text ?? string.Empty)); }
        catch { return string.Empty; }
    }
    private static string Short(string text)
    {
        if (string.IsNullOrEmpty(text)) return "<empty>";
        return text.Length <= 160 ? text.Replace("\n", "\\n") : text.Substring(0, 160).Replace("\n", "\\n") + "...";
    }
    private static void Append(string line)
    {
        File.AppendAllText(ResultPath, line + "\n");
    }
    private static string Fail(string message)
    {
        Append("FAIL " + message);
        return "FAIL " + message;
    }
}
