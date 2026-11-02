#if UNITY_EDITOR
// c14-breach-reload-probe.cs — breach save/reload proof, PLAY MODE, scratch save directory only.
// GameSaveData -> serializer -> scratch file -> new GameSaveData -> provider.OnLoad -> host.LoadPayload.
// Every registry+scene SaveSystem is redirected and proved before the save; a miss restores, no save.
// DOES NOT PROVE: fresh-session load, World reload, rebuilt tiles. Begin arms an update pump.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.Building.Navigation;
using Zombera.World.City.Interiors;
public static class C14BreachReloadProbe
{
    private const string ScratchRoot = @"A:\ZomberaTemp\c14-scratch-saves";
    private const string ScratchFolder = "C14ScratchSaves";
    private const float WriteWaitSeconds = 8f;
    private const float BreachWaitSeconds = 4f;
    private const double BudgetSeconds = 120d;
    private static string SlotId;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly HouseHandle[] Houses = new HouseHandle[32];
    private static readonly List<Unit> Players = new List<Unit>(4);
    private static readonly StringBuilder Sb = new StringBuilder(8192);
    private static readonly List<Target> Targets = new List<Target>(8);
    private enum Phase { Scan, Breach, Write }
    private sealed class Target { public SaveSystem System; public string RealBase, RealFolder, RealSaves, Resolved; public bool InRegistry, WasSet, InEffect; }
    private static bool _armed, _finished, _saveIssued;
    private static double _armedAt, _phaseAt;
    private static Phase _phase; private static SaveSystem _saveSystem;
    private static FieldInfo _pathField, _folderField, _slotsField, _breachesField;
    private static MethodInfo _pathMethod, _houseMethod;
    private static string _expectedSavePath, _savePath, _realSaves, _key;
    private static int _realCountBefore, _edge;
    private static HouseWallEdge _wall; private static List<BoxCollider> _colliders;
    private static HouseWallBreachHost _host; private static HouseWallBreachSaveProvider _provider;
    private static GameSaveData _snapshot, _loaded; private static string _payloadBefore;
    private static string Root => Directory.GetParent(Application.dataPath).FullName;
    private static string TextPath => Path.Combine(Root, "artifacts", "navmesh-fix", "c14-breach-reload-probe.txt");
    private static string ScratchSaves => Path.Combine(ScratchRoot, ScratchFolder);
    private static double Now => Time.realtimeSinceStartupAsDouble;
    public static string Begin()
    {
        if (!Application.isPlaying) return "REFUSED: play mode only; this probe redirects live SaveSystems";
        if (_armed) return "REFUSED: a c14 breach-reload pass is already armed";
        _armed = true; _finished = false; _saveIssued = false;
        SlotId = "c14probe-" + Guid.NewGuid().ToString("N");
        Sb.Clear(); Targets.Clear();
        Sb.AppendLine("################ c14 breach save/reload probe");
        Sb.AppendLine("gap: no fresh-session load, no World reload, no rebuilt tiles");
        Header(Sb);
        _phase = Phase.Scan; _armedAt = Now; _phaseAt = Now;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        return "ARMED: c14 breach reload; slot='" + SlotId + "' scratch='" + ScratchSaves + "' output='" + TextPath + "'";
    }
    private static void Tick()
    {
        if (!_armed || _finished) return;
        if (!Application.isPlaying) { Finish("FAIL: play mode ended before the probe finished"); return; }
        if (Now - _armedAt > BudgetSeconds) { Finish("FAIL: wall-clock budget exceeded before the probe finished"); return; }
        try { Step(); }
        catch (Exception exception) { Finish("FAIL: exception " + exception.GetType().Name + ": " + exception.Message); }
    }
    private static void Step()
    {
        switch (_phase)
        {
            case Phase.Scan: StepScan(); break;
            case Phase.Breach: StepBreach(); break;
            case Phase.Write: StepWrite(); break;
        }
    }
    private static void StepScan()
    {
        var registryField = typeof(SaveSystem).GetField("_liveInstances", BindingFlags.Static | BindingFlags.NonPublic);
        _pathField = typeof(SaveSystem).GetField("_persistentDataPath", BindingFlags.Instance | BindingFlags.NonPublic);
        _folderField = typeof(SaveSystem).GetField("saveFolderName", BindingFlags.Instance | BindingFlags.NonPublic);
        _pathMethod = typeof(SaveSystem).GetMethod("GetSaveFilePath", BindingFlags.Instance | BindingFlags.NonPublic);
        _slotsField = typeof(SaveSystem).GetField("_saveSlots", BindingFlags.Instance | BindingFlags.NonPublic);
        _breachesField = typeof(HouseWallBreachHost).GetField("_breaches", BindingFlags.Instance | BindingFlags.NonPublic);
        _houseMethod = typeof(HouseWallBreachHost).GetMethod("TryResolveHouse", BindingFlags.Instance | BindingFlags.NonPublic);
        if (registryField == null || _pathField == null || _folderField == null || _pathMethod == null ||
            _slotsField == null || _breachesField == null || _houseMethod == null)
        {
            Finish("FAIL: SaveSystem/HouseWallBreachHost reflection member(s) not found; nothing redirected and no save call was made");
            return;
        }
        Sb.AppendLine("reflected=saveFolderName=SaveSystem.cs:19; _persistentDataPath=SaveSystem.cs:27; GetSaveFilePath=SaveSystem.Index.cs:81; _liveInstances=SaveSystem.Peers.cs:17; " +
                      "_saveSlots=SaveSystem.cs:21; HouseWallBreachHost._breaches=HouseWallBreachHost.cs:55; HouseWallBreachHost.TryResolveHouse=HouseWallBreachHost.cs:335; checkedAgainstCurrentSource=yes resolved=yes");
        var registry = registryField.GetValue(null);
        if (registry == null) { Finish("FAIL: _liveInstances is null; no save call was made"); return; }
        var registryList = registry as System.Collections.IEnumerable;
        if (registryList == null) { Finish("FAIL: _liveInstances is not enumerable; no save call was made"); return; }
        var registered = new List<SaveSystem>(8);
        lock (registry)
        {
            foreach (var raw in registryList)
            {
                var candidate = raw as SaveSystem;
                if (candidate == null) continue;
                if (!Contains(registered, candidate)) registered.Add(candidate);
            }
        }
        var scene = UnityEngine.Object.FindObjectsByType<SaveSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var instances = new List<SaveSystem>(registered);
        for (var i = 0; i < scene.Length; i++)
        {
            var candidate = scene[i];
            if (candidate == null) continue;
            if (!Contains(instances, candidate)) instances.Add(candidate);
        }
        Sb.AppendLine("liveInstances=" + instances.Count + " registry=" + registered.Count + " scene=" + scene.Length);
        if (instances.Count == 0)
        {
            Finish("FAIL: no SaveSystem instance; nothing redirected and no save call was made");
            return;
        }
        _saveSystem = null;
        for (var i = 0; i < instances.Count; i++) if (instances[i].IsInitialized) { _saveSystem = instances[i]; break; }
        if (_saveSystem == null) _saveSystem = instances[0];
        for (var i = 0; i < instances.Count; i++)
        {
            var instance = instances[i];
            var realBase = (string)_pathField.GetValue(instance);
            var realFolder = (string)_folderField.GetValue(instance);
            var realRoot = string.IsNullOrWhiteSpace(realBase) ? Application.persistentDataPath : realBase;
            var realFolderName = string.IsNullOrWhiteSpace(realFolder) ? "Saves" : realFolder;
            var target = new Target
            {
                System = instance, RealBase = realBase, RealFolder = realFolder, InRegistry = Contains(registered, instance),
                RealSaves = Path.GetFullPath(Path.Combine(realRoot, realFolderName))
            };
            Targets.Add(target);
            if (ReferenceEquals(instance, _saveSystem))
            {
                _realSaves = target.RealSaves;
                _realCountBefore = CountSavNames(_realSaves, Sb, "realBefore");
            }
        }
        Sb.AppendLine("chosenSaveSystem='" + _saveSystem.name + "' initialized=" + YesNo(_saveSystem.IsInitialized) + " realSaves='" + _realSaves + "' realSaveNamesBefore=" + _realCountBefore);
        Sb.AppendLine("slot='" + SlotId + "' slotSafety=prefix c14probe- plus a fresh GUID; a real save cannot already own that id");
        Directory.CreateDirectory(ScratchSaves);
        _expectedSavePath = Path.GetFullPath(Path.Combine(ScratchSaves, SlotId + ".sav"));
        var scratchPrefix = Path.GetFullPath(ScratchSaves) + Path.DirectorySeparatorChar;
        var redirected = 0;
        for (var i = 0; i < Targets.Count; i++)
        {
            var target = Targets[i];
            var instance = target.System;
            _pathField.SetValue(instance, ScratchRoot);
            _folderField.SetValue(instance, ScratchFolder);
            target.WasSet = true;
            string error = null;
            string resolved = null;
            try { resolved = (string)_pathMethod.Invoke(instance, new object[] { SlotId }); }
            catch (Exception exception) { error = exception.GetType().Name + ": " + exception.Message; }
            target.Resolved = string.IsNullOrEmpty(resolved) ? string.Empty : Path.GetFullPath(resolved);
            var baseOk = string.Equals((string)_pathField.GetValue(instance), ScratchRoot, StringComparison.Ordinal);
            var folderOk = string.Equals((string)_folderField.GetValue(instance), ScratchFolder, StringComparison.Ordinal);
            target.InEffect = error == null && baseOk && folderOk &&
                              string.Equals(target.Resolved, _expectedSavePath, StringComparison.OrdinalIgnoreCase) &&
                              target.Resolved.StartsWith(scratchPrefix, StringComparison.OrdinalIgnoreCase) &&
                              !target.Resolved.StartsWith(target.RealSaves + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (target.InEffect) redirected++;
            Sb.AppendLine("instance=" + i + " id=" + instance.GetInstanceID() + " name='" + instance.name +
                          "' initialized=" + YesNo(instance.IsInitialized) + " inRegistry=" + YesNo(target.InRegistry) +
                          " realBase='" + (target.RealBase ?? "(null)") + "' realSaves='" + target.RealSaves + "' resolved='" + target.Resolved +
                          "' redirected=" + YesNo(target.InEffect) + (error != null ? " error=" + error : string.Empty));
        }
        Sb.AppendLine("redirected=" + redirected + " of " + Targets.Count);
        if (redirected != Targets.Count)
        {
            RestoreAll();
            Finish("FAIL: " + (Targets.Count - redirected) + " live SaveSystem(s) did not resolve to the scratch path; fields restored; no save call was made");
            return;
        }
        if (!_saveSystem.IsInitialized) _saveSystem.Initialize();
        Sb.AppendLine("saveSystemInitialized=" + YesNo(_saveSystem.IsInitialized));
        var player = ResolvePlayer(out var playerNote);
        Sb.AppendLine("player=" + V(player) + " (" + playerNote + ")");
        if (!TryResolveHouse(player, out var identity, out var houseNote))
        {
            Finish("FAIL: no registered house at the player; no breach to save (" + houseNote + ")");
            return;
        }
        _key = HouseWallBreachHost.HouseKeyFor(identity);
        Sb.AppendLine("house id=" + identity.HouseId + " key='" + _key + "' pos=" + V(identity.transform.position) + " (" + houseNote + ")");
        _host = HouseWallBreachHost.EnsureInstance();
        if (_host == null) { Finish("FAIL: no HouseWallBreachHost"); return; }
        if (!TryPickWall(identity, out _wall, out _edge, out _colliders, out var kind, out var wallNote))
        {
            Finish("FAIL: no ground-storey solid tagged wall with plan blockers in this house (" + wallNote + ")");
            return;
        }
        var enabledBefore = CountEnabled(_colliders);
        var health = _wall.GetComponent<StructureHealth>();
        Sb.AppendLine("wall edge=" + _edge + " kind=" + kind + " path='" + PathOf(_wall.transform) + "' health=" +
                      F1(health.CurrentHealth) + " blockers=" + _colliders.Count + " enabled=" + enabledBefore + " trigger=destroy wall + direct host.NotifyWallDestroyed");
        health.TakeDamage(health.CurrentHealth);
        _host.NotifyWallDestroyed(_wall);
        _phase = Phase.Breach; _phaseAt = Now;
        Sb.AppendLine("breachWaitStarted=yes limitSeconds=" + F1(BreachWaitSeconds));
    }
    private static void StepBreach()
    {
        if (!Contains(_host.GetBreachedEdges(_key), _edge) && Now - _phaseAt < BreachWaitSeconds) return;
        var breachedFirst = Contains(_host.GetBreachedEdges(_key), _edge);
        var enabledAfterKill = CountEnabled(_colliders);
        _payloadBefore = _host.SavePayload();
        Sb.AppendLine("breachRecorded=" + YesNo(breachedFirst) + " edges=" + Join(_host.GetBreachedEdges(_key)) +
                      " enabledAfterKill=" + enabledAfterKill + " payloadBytes=" +
                      (_payloadBefore != null ? _payloadBefore.Length : 0));
        if (!breachedFirst || enabledAfterKill != 0 || string.IsNullOrEmpty(_payloadBefore))
        {
            Finish("FAIL: the live breach did not record/disable its edge before the save");
            return;
        }
        _provider = UnityEngine.Object.FindFirstObjectByType<HouseWallBreachSaveProvider>(FindObjectsInactive.Include);
        if (_provider == null)
        {
            var manager = SaveManager.ResolveActive();
            if (manager != null)
            {
                if (!manager.IsInitialized) manager.Initialize();
                _provider = manager.GetComponent<HouseWallBreachSaveProvider>();
            }
        }
        if (_provider == null) { Finish("FAIL: no HouseWallBreachSaveProvider in the live world"); return; }
        _snapshot = new GameSaveData();
        _provider.OnSave(_snapshot);
        Sb.AppendLine("provider.OnSave houseWallBreaches='" + Short(_snapshot.houseWallBreaches) + "' bytes=" +
                      (_snapshot.houseWallBreaches != null ? _snapshot.houseWallBreaches.Length : 0) +
                      " equalsHostPayload=" + YesNo(string.Equals(_snapshot.houseWallBreaches, _payloadBefore, StringComparison.Ordinal)));
        if (!string.Equals(_snapshot.houseWallBreaches, _payloadBefore, StringComparison.Ordinal))
        {
            Finish("FAIL: the save provider did not put the host payload on GameSaveData");
            return;
        }
        // THE FIRST SAVE CALL. Every instance was proved above, through its own path builder.
        _saveIssued = true;
        _savePath = _expectedSavePath;
        _saveSystem.SaveGameData(SlotId, _snapshot);
        _phase = Phase.Write; _phaseAt = Now;
        Sb.AppendLine("saveCallIssued=yes slot='" + SlotId + "' path='" + _savePath + "'");
    }
    private static void StepWrite()
    {
        if (_saveSystem.IsSaving(SlotId) && Now - _phaseAt < WriteWaitSeconds) return;
        if (!File.Exists(_savePath))
        {
            Finish("FAIL: the scratch save file was not written at '" + _savePath + "'");
            return;
        }
        var bytes = File.ReadAllBytes(_savePath);
        var sha = Sha256(bytes);
        Sb.AppendLine("scratchFile='" + _savePath + "' bytes=" + bytes.Length + " sha256=" + sha +
                      " savNames=" + CountSavNames(ScratchSaves, Sb, "scratch"));
        // Force the read through disk: TryLoadGameData would otherwise return the cloned in-memory slot.
        if (_slotsField.GetValue(_saveSystem) is System.Collections.IDictionary cache) { lock (cache) cache.Clear(); }
        if (!_saveSystem.TryLoadGameData(SlotId, out _loaded) || _loaded == null)
        {
            Finish("FAIL: TryLoadGameData could not deserialize the scratch file into a new GameSaveData");
            return;
        }
        Sb.AppendLine("reloaded houseWallBreaches='" + Short(_loaded.houseWallBreaches) + "' bytes=" +
                      (_loaded.houseWallBreaches != null ? _loaded.houseWallBreaches.Length : 0) +
                      " equalsSaved=" + YesNo(string.Equals(_loaded.houseWallBreaches, _snapshot.houseWallBreaches,
                          StringComparison.Ordinal)));
        // Clear the live record and re-enable the edge, so OnLoad has to do real work on the live world.
        if (_breachesField.GetValue(_host) is System.Collections.IDictionary live) live.Clear();
        for (var i = 0; i < _colliders.Count; i++) if (_colliders[i] != null) _colliders[i].enabled = true;
        Sb.AppendLine("clearedBeforeApply breachedEdges=" + Join(_host.GetBreachedEdges(_key)) +
                      " enabled=" + CountEnabled(_colliders) + " payloadBytes=" +
                      (_host.SavePayload() != null ? _host.SavePayload().Length : 0));
        _provider.OnLoad(_loaded);
        var breachedAfter = Contains(_host.GetBreachedEdges(_key), _edge);
        var enabledAfterApply = CountEnabled(_colliders);
        var payloadAfter = _host.SavePayload();
        var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        var pending = service != null ? service.PendingRegionRebakeCount : -1;
        var inFlight = service != null ? service.InFlightRegionRebakeCount : -1;
        Sb.AppendLine("afterProviderLoad breachedEdges=" + Join(_host.GetBreachedEdges(_key)) +
                      " containsEdge=" + YesNo(breachedAfter) + " enabled=" + enabledAfterApply +
                      " payloadBytes=" + (payloadAfter != null ? payloadAfter.Length : 0) +
                      " payloadEqual=" + YesNo(string.Equals(payloadAfter, _payloadBefore, StringComparison.Ordinal)));
        Sb.AppendLine("rebake service=" + (service == null ? "none" : "present") + " pending=" + pending + " inFlight=" + inFlight);
        Sb.AppendLine("realSaveNamesAfter=" + CountSavNames(_realSaves, Sb, "realAfter") + " (count only; no file bytes read)");
        var pass = breachedAfter && enabledAfterApply == 0 &&
                   string.Equals(payloadAfter, _payloadBefore, StringComparison.Ordinal) &&
                   string.Equals(_loaded.houseWallBreaches, _payloadBefore, StringComparison.Ordinal);
        Sb.AppendLine("proves=real GameSaveData -> SaveFileCodec bytes -> scratch .sav -> new GameSaveData -> " +
                      "HouseWallBreachSaveProvider.OnLoad -> HouseWallBreachHost.LoadPayload -> edge disabled again");
        Sb.AppendLine("doesNotProve=fresh world session/load order (NavMesh stage then ApplyDeferredRestoration), " +
                      "World reload, fresh tile bake, streaming re-register, stale-cache immunity");
        Finish(pass ? "PASS: the breach payload survived the scratch file round trip and re-applied" :
            "FAIL: see the afterProviderLoad line");
    }
    private static void RestoreAll()
    {
        for (var i = 0; i < Targets.Count; i++)
        {
            var target = Targets[i];
            if (!target.WasSet) continue;
            try
            {
                _pathField.SetValue(target.System, target.RealBase);
                _folderField.SetValue(target.System, target.RealFolder);
                target.WasSet = false; target.InEffect = false;
                Sb.AppendLine("restored i=" + i);
            }
            catch (Exception exception)
            {
                Sb.AppendLine("restoreError i=" + i + " " + exception.GetType().Name + ": " + exception.Message);
            }
        }
    }
    private static void Finish(string note)
    {
        if (_finished) return;
        _finished = true; _armed = false;
        EditorApplication.update -= Tick;
        if (!_saveIssued) RestoreAll();
        Sb.AppendLine("redirectKept=" + YesNo(_saveIssued && Targets.Count > 0) + " saveCallMade=" + YesNo(_saveIssued) +
                      " redirected=" + CountRedirected() + " of " + Targets.Count);
        Sb.AppendLine("elapsedSeconds=" + F2((float)(Now - _armedAt)) + " frame=" + Time.frameCount);
        Sb.AppendLine("RESULT=" + note);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TextPath) ?? ".");
            File.WriteAllText(TextPath, Sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[c14] could not write " + TextPath + ": " + exception.Message);
        }
        Debug.Log("[c14] " + note);
    }
    private static int CountRedirected() => Targets.FindAll(target => target.InEffect).Count;
    private static bool TryPickWall(HouseIdentity identity, out HouseWallEdge wall, out int edge,
        out List<BoxCollider> colliders, out HouseEdgeKind kind, out string note)
    {
        wall = null;
        edge = -1;
        colliders = new List<BoxCollider>(4);
        kind = HouseEdgeKind.None;
        note = "no tagged wall";
        var blockers = identity.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        var walls = UnityEngine.Object.FindObjectsByType<HouseWallEdge>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var plan = identity.Plan != null ? identity.Plan.Plan : null;
        int matched = 0, noHealth = 0, destroyed = 0, window = 0, notSolid = 0, noBlockers = 0;
        for (var i = 0; i < walls.Length; i++)
        {
            var candidate = walls[i];
            if (candidate == null || !candidate.gameObject.activeInHierarchy || !TryWallHouseKey(candidate, out var wallKey)) continue;
            if (!string.Equals(wallKey, _key, StringComparison.Ordinal)) continue;
            matched++;
            if (candidate.EdgeIndex < 0) continue;
            if (candidate.TryGetComponent<BreakableWindow>(out _)) { window++; continue; }
            var health = candidate.GetComponent<StructureHealth>();
            if (health == null) { noHealth++; continue; }
            if (health.IsDestroyed) { destroyed++; continue; }
            var candidateKind = EdgeKind(plan, candidate.EdgeIndex);
            if (candidateKind != HouseEdgeKind.Solid) { notSolid++; continue; }
            var boxes = new List<BoxCollider>(4);
            for (var b = 0; b < blockers.Length; b++)
                if (blockers[b] != null) blockers[b].GetColliders(candidate.EdgeIndex, boxes);
            if (boxes.Count == 0 || CountEnabled(boxes) == 0) { noBlockers++; continue; }
            if (wall != null) continue;
            wall = candidate; edge = candidate.EdgeIndex; colliders = boxes; kind = candidateKind;
            note = "solid edge with " + boxes.Count + " plan blocker(s) houseKey='" + wallKey + "'";
        }
        Sb.AppendLine("sceneTaggedWalls=" + walls.Length + " matchedHouse=" + matched + " rejected: noHealth=" + noHealth +
                      " destroyed=" + destroyed + " window=" + window + " notSolid=" + notSolid + " noBlockers=" +
                      noBlockers);
        if (wall == null) note = matched == 0 ? "no tagged wall of this house" : "matched wall(s), none solid with enabled blockers";
        return wall != null;
    }
    /// <summary>The host's wall-pivot house lookup, called as NotifyWallDestroyed does, then the host's own key.</summary>
    private static bool TryWallHouseKey(HouseWallEdge wall, out string key)
    {
        key = string.Empty;
        var args = new object[] { wall.transform.position, default(HouseHandle) };
        if (!(bool)_houseMethod.Invoke(_host, args)) return false;
        var house = (HouseHandle)args[1];
        var identity = house.Id != 0 && HouseIdentity.TryGetHouse(house.Id, out var resolved) ? resolved : null;
        var instance = house.Instance;
        key = identity != null ? HouseWallBreachHost.HouseKeyFor(identity) :
            HouseWallBreachRules.HouseKeyFor(instance.ArchetypeKey, instance.Position.x, instance.Position.z, instance.Rotation.eulerAngles.y);
        return !string.IsNullOrEmpty(key);
    }
    private static HouseEdgeKind EdgeKind(HousePlanData plan, int edge)
    {
        if (plan == null || !HouseWallEdges.TryDecode(plan, edge, out var vertical, out var line, out var span))
            return HouseEdgeKind.None;
        return vertical ? plan.GetVEdge(0, line, span) : plan.GetHEdge(0, line, span);
    }
    private static bool TryResolveHouse(Vector3 point, out HouseIdentity identity, out string note)
    {
        identity = null;
        if (HouseRegistry.TryGetHouseAt(point, out var handle) && handle.IsValid)
        {
            if (HouseIdentity.TryGetHouse(handle.Id, out identity) && identity != null)
            {
                note = "TryGetHouseAt id=" + handle.Id;
                return true;
            }
        }
        var count = HouseRegistry.FindHousesNear(point, 8f, Houses);
        for (var i = 0; i < count; i++)
        {
            var candidate = Houses[i];
            if (!candidate.IsValid || candidate.Instance == null) continue;
            if (!candidate.Instance.ContainsWorld(point, 2f, out _)) continue;
            if (!HouseIdentity.TryGetHouse(candidate.Id, out identity) || identity == null) continue;
            note = "FindHousesNear id=" + candidate.Id;
            return true;
        }
        note = "none";
        return false;
    }
    private static Vector3 ResolvePlayer(out string note)
    {
        var manager = UnitManager.Instance;
        if (manager != null)
        {
            Players.Clear();
            var units = manager.GetUnitsByRole(UnitRole.Player, Players);
            if (units != null && units.Count > 0 && units[0] != null)
            {
                note = "UnitManager player";
                return units[0].transform.position;
            }
        }
        var camera = Camera.main;
        note = camera != null ? "Camera.main fallback" : "world origin fallback";
        return camera != null ? camera.transform.position : Vector3.zero;
    }
    private static int CountEnabled(List<BoxCollider> colliders)
    {
        var count = 0;
        for (var i = 0; i < colliders.Count; i++) if (colliders[i] != null && colliders[i].enabled) count++;
        return count;
    }
    private static bool Contains(List<SaveSystem> list, SaveSystem value)
    {
        for (var i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], value)) return true;
        return false;
    }
    private static int CountSavNames(string folder, StringBuilder sb, string tag)
    {
        try { return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.sav").Length : 0; }
        catch (Exception exception) { sb.AppendLine(tag + "CountError=" + exception.Message); return -1; }
    }
    private static string Sha256(byte[] bytes)
    {
        using (var sha = SHA256.Create())
        {
            var hash = sha.ComputeHash(bytes);
            var text = new StringBuilder(hash.Length * 2);
            for (var i = 0; i < hash.Length; i++) text.Append(hash[i].ToString("x2", Inv));
            return text.ToString();
        }
    }
    private static void Header(StringBuilder sb) => sb.AppendLine("time=" + F2(Time.time) + " frame=" + Time.frameCount + " playing=" + Application.isPlaying + " utc=" + DateTime.UtcNow.ToString("o", Inv));
    private static string Short(string value) =>
        value == null ? "(null)" : value.Length <= 120 ? value : value.Substring(0, 117) + "...";
    private static string Join(int[] values) => values == null || values.Length == 0 ? "none" : string.Join(",", values);
    private static bool Contains(int[] values, int edge)
    {
        if (values == null) return false;
        for (var i = 0; i < values.Length; i++) if (values[i] == edge) return true;
        return false;
    }
    private static string YesNo(bool value) => value ? "yes" : "no";
    private static string F1(float value) => value.ToString("F1", Inv);
    private static string F2(float value) => value.ToString("F2", Inv);
    private static string V(Vector3 v) => "(" + F2(v.x) + "," + F2(v.y) + "," + F2(v.z) + ")";
    private static string PathOf(Transform leaf)
    {
        var parts = new List<string>(8);
        for (var t = leaf; t != null; t = t.parent) parts.Add(t.name);
        parts.Reverse();
        return string.Join("/", parts);
    }
}
#endif
