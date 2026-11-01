#if UNITY_EDITOR
// c8-window-proof.gun.cs — C8WindowProof.GunShots(): one real Glock, one shot through a live window pane and one at
// a solid wall of the same house. SELF-CONTAINED (no member of c8-window-proof.cs), so it is the ONE file for
//   unity command run_script --file AgentScripts/navmesh/c8-window-proof.gun.cs --entry C8WindowProof.GunShots
// Both files are partial of C8WindowProof; every member here is G-prefixed so the offline lab can compile them together.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Firearms;
using Zombera.Data;
using Zombera.Interiors;
using Zombera.Inventory;
using Zombera.Systems;
using Zombera.World.City.Interiors;
using Zombera.World.Building.Navigation;
using Object = UnityEngine.Object;
public static partial class C8WindowProof
{
    private const float GStandoff = 0.8f, GWindowY = 1.65f, GInset = 0.55f, GSearch = 6f, GBudget = 20f;
    private const float GShotGap = 0.2f, GTargetHealth = 10000f, GHoleHalfX = 1f, GHoleUpRoom = 0.35f;
    private const float GPlaceTolerance = 0.01f, GPlaceReach = 0.05f, GMaxRange = 24f;
    private const int GWallLimit = 64, GWindowTries = 8, GSolidTries = 12, GBuffer = 64;
    private const string GDataPath = "Assets/01_Game/05_Combat/Weapons/Pistol/Glock/Data/Glock_WeaponData.asset";
    private const string GItemPath = "Assets/01_Game/05_Combat/Weapons/Pistol/Glock/Data/Glock.asset";
    private static readonly CultureInfo GInv = CultureInfo.InvariantCulture;
    private static readonly RaycastHit[] GHits = new RaycastHit[GBuffer];
    private static readonly PlanEdgeHit[] GPlan = new PlanEdgeHit[GBuffer];
    private static readonly HouseHandle[] GHouseBuffer = new HouseHandle[64];
    private static readonly List<GWall> GWalls = new List<GWall>(64);
    private static readonly List<Transform> GChunks = new List<Transform>(64);
    private static readonly List<BoxCollider> GBoxes = new List<BoxCollider>(8);
    private static readonly List<Unit> GPlayers = new List<Unit>(4);
    private sealed class GWall { public StructureHealth Health; public int Edge; public HouseEdgeKind Kind; public Vector3 Centre, Normal; public float FloorY; }
    private sealed class GLine { public int Count, Selected, Nearest; public PassedWindow Passed; public string Hits = ""; }
    private static StringBuilder _gSb; private static Stopwatch _gClock; private static long _gMark;
    private static int _gStep, _gSavedLoaded, _gSavedReserve;
    private static bool _gArmed, _gDone, _gGunNamed, _gAResult, _gBResult;
    private static Unit _gPlayer; private static WeaponSystem _gWeapon; private static EquipmentSystem _gEquipment;
    private static ItemDefinition _gItem, _gSavedRight; private static WeaponData _gData, _gSavedWeapon;
    private static string _gSavedWeaponId = "", _gKey = "", _gSource = "none", _gWeaponLabel = "none", _gPlayerSource = "none";
    private static Vector3 _gPlayerPos, _gAimA, _gMuzzleA, _gAimB, _gMuzzleB;
    private static Transform _gChunk; private static HouseIdentity _gHouse; private static HouseHandle _gHandle;
    private static GWall _gWindow, _gSolid; private static GLine _gALine, _gBLine; private static BreakableWindow _gPane;
    private static StructureHealth _gSolidHealth; private static float _gSolidDamage, _gAFiredAt;
    private static GameObject _gTargetRoot; private static StructureHealth _gTargetHealth;
    /// <summary>One run_script call: arm the frame-driven proof; it writes the row and returns at once.</summary>
    public static string GunShots()
    {
        if (!Application.isPlaying) return "GunShots refused: not in play mode; nothing written";
        if (_gArmed) return "GunShots already armed; report=A:/Zombera/artifacts/navmesh-fix/c8-window-proof-gun.txt";
        _gArmed = true; _gDone = false; _gStep = 1; _gAResult = false; _gBResult = false; _gGunNamed = false;
        _gSb = new StringBuilder(); _gClock = Stopwatch.StartNew(); _gMark = 0;
        _gSb.AppendLine("################ c8 GunShots time=" + Time.realtimeSinceStartup.ToString("R", GInv) + " frame=" + Time.frameCount + " scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name + " budgetMs=" + (int)(GBudget * 1000f));
        EditorApplication.update += GTick;
        return "armed C8WindowProof.GunShots; report=A:/Zombera/artifacts/navmesh-fix/c8-window-proof-gun.txt";
    }
    private static void GTick()
    {
        if (_gDone) return;
        if (!EditorApplication.isPlaying) { GFinish("play mode ended before the shots", false); return; }
        if (_gClock.Elapsed.TotalSeconds > GBudget) { _gSb.AppendLine("budgetStop elapsedMs=" + _gClock.ElapsedMilliseconds); GFinish(null, true); return; }
        try
        {
            if (_gStep == 1) GEquip(); else if (_gStep == 2) GPlaceA(); else if (_gStep == 4) GPlaceB(); else if (_gStep == 6) GFinish(null, false);
        }
        catch (Exception exception) { GFinish("exception " + exception.GetType().Name + ": " + exception.Message, false); }
    }
    private static void GEquip()
    {
        _gPlayer = GPlayer();
        _gSb.AppendLine("player=" + (_gPlayer != null ? _gPlayer.name : "none") + " source=" + _gPlayerSource);
        if (_gPlayer == null) { GFinish("no player Unit (UnitManager role lookup and scene Role=Player scan both empty)", false); return; }
        _gWeapon = _gPlayer.GetComponent<WeaponSystem>() ?? _gPlayer.GetComponentInChildren<WeaponSystem>(true);
        _gEquipment = _gPlayer.GetComponent<EquipmentSystem>() ?? _gPlayer.GetComponentInChildren<EquipmentSystem>(true);
        if (_gWeapon == null) { GFinish("the player has no WeaponSystem", false); return; }
        _gPlayerPos = _gPlayer.transform.position; _gSavedWeapon = _gWeapon.EquippedWeapon;
        _gSavedWeaponId = _gSavedWeapon != null ? _gSavedWeapon.weaponId ?? string.Empty : string.Empty;
        _gSavedLoaded = _gWeapon.LoadedRounds;
        _gSavedReserve = _gSavedWeaponId.Length > 0 ? _gWeapon.GetReserveRounds(_gSavedWeaponId) : 0;
        _gSavedRight = _gEquipment != null ? _gEquipment.GetEquippedItem(EquipmentSlot.RightHand) : null;
        _gSb.AppendLine("before weapon='" + GName(_gSavedWeapon) + "' id='" + _gSavedWeaponId + "' loaded=" + _gSavedLoaded + " reserve=" + _gSavedReserve + " rightHand='" + GName(_gSavedRight) + "'");
        _gItem = AssetDatabase.LoadAssetAtPath<ItemDefinition>(GItemPath); _gData = AssetDatabase.LoadAssetAtPath<WeaponData>(GDataPath);
        if (_gItem == null || _gData == null) { GFinish("real Glock item/data asset missing at " + GItemPath, false); return; }
        var itemRoute = _gEquipment != null && _gEquipment.Equip(EquipmentSlot.RightHand, _gItem);
        _gWeapon.EquipWeapon(_gData); _gWeapon.Draw(); _gWeapon.SetAiming(true);
        _gWeaponLabel = (_gData.displayName ?? "none") + "/" + _gItem.name;
        _gGunNamed = !string.IsNullOrEmpty(_gData.displayName) && !string.IsNullOrEmpty(_gData.weaponId) && _gData.IsFirearm;
        _gSb.AppendLine("equip path=EquipmentSystem.Equip(RightHand,item) then WeaponSystem.EquipWeapon(data)+Draw()+SetAiming(true) itemRoute=" + GYn(itemRoute) + " item='" + _gItem.name + "' data='" + _gData.name + "' weaponId='" + _gData.weaponId + "' displayName='" + _gData.displayName + "' hasFirearm=" + GYn(_gWeapon.HasFirearmEquipped) + " loadedBeforeShot=" + _gWeapon.LoadedRounds + " aiming=" + GYn(_gWeapon.IsAiming));
        _gSb.AppendLine("saveCheck read EquipmentSystem.CoreBridge.Equip, Transactions.ApplyEquipmentMutation, Visuals + AppearanceUma and WeaponSystem.EquipWeapon: no SaveManager/SaveSystem/SaveProvider/PlayerPrefs call; equip moves a UnitEquipment instance in the bag in memory, the UMA sync only writes in-memory slots and a Glock carries no wardrobe recipe, and EquipWeapon sets runtime fields/visuals only. No SaveAssets, save list or RequestRegionRebake in this probe.");
        if (!itemRoute) { GFinish("real item route failed; a real gun is required, no data-only fallback", false); return; }
        if (!_gWeapon.HasFirearmEquipped) { GFinish("WeaponSystem has no firearm after equip", false); return; }
        GPhase("equip"); _gStep = 2;
    }
    private static void GPlaceA()
    {
        var edges = GFindAll<HouseWallEdge>(); GBuildChunks(edges);
        if (!GPickChunk(_gPlayer.transform.position, out _gHouse, out _gHandle, out _gChunk)) { GFinish("no live house chunk within " + GF1(GSearch) + "m of the player", false); return; }
        _gKey = HouseWallBreachHost.HouseKeyFor(_gHouse); GCollect(_gHouse, _gChunk);
        _gSb.AppendLine("chunk=" + GV(_gChunk.position) + " house=" + _gHouse.name + " key='" + _gKey + "' walls=" + GWalls.Count + " windows=" + GCountKind(HouseEdgeKind.Window) + " solids=" + GCountKind(HouseEdgeKind.Solid));
        var tried = 0; var reject = "none";
        for (var i = 0; i < GWalls.Count && tried < GWindowTries; i++)
        {
            var wall = GWalls[i]; if (wall.Kind != HouseEdgeKind.Window) continue;
            var pane = BreakableWindow.FindForOpening(wall.Edge, wall.Centre);
            if (pane == null || pane.IsBroken) { reject = "pane=" + (pane == null ? "none" : "broken"); continue; }
            tried++; var aim = wall.Centre + (Vector3.up * GWindowY);
            GCreateOrMoveTarget(aim - (wall.Normal * GInset)); GFace(aim);
            if (!GPlaceAndCast(wall, aim, out var line, out var muzzle, out var source)) { reject = "muzzlePlace"; continue; }
            reject = GCheckWindow(wall, line);
            if (reject != null) { _gSb.AppendLine("windowTry edge=" + wall.Edge + " reject=" + reject + " muzzle=" + GV(muzzle) + " aim=" + GV(aim) + " " + GLineText(line)); continue; }
            _gWindow = wall; _gPane = pane; _gAimA = aim; _gMuzzleA = muzzle; _gSource = source; _gALine = line;
            _gSb.AppendLine("windowChoice edge=" + wall.Edge + " paneId=" + pane.GetInstanceID() + " paneWallEdge=" + pane.WallEdgeIndex + " floorY=" + GF2(wall.FloorY) + " centre=" + GV(wall.Centre) + " normal=" + GV(wall.Normal) + " paneHealth=" + GF1(GPaneHealth(pane)));
            GPhase("pickA"); GShotA(); return;
        }
        GFinish("no window pane in the player's chunk with a clear muzzle-to-hole line (tried=" + tried + " lastReject=" + reject + ")", false);
    }
    private static void GShotA()
    {
        var paneId = _gPane.GetInstanceID(); var brokenBefore = _gPane.IsBroken;
        var total = GCountEdge(_gHouse, _gWindow.Edge, out var enabled);
        var breachBefore = GBreachList(); var roundsBefore = _gWeapon.LoadedRounds;
        var targetBefore = _gTargetHealth != null ? _gTargetHealth.CurrentHealth : -1f; var dir = (_gAimA - _gMuzzleA).normalized;
        _gSb.AppendLine("shotA muzzle=" + GV(_gMuzzleA) + " aim=" + GV(_gAimA) + " dir=" + GV(dir) + " distance=" + GF2(Vector3.Distance(_gMuzzleA, _gAimA)) + " muzzleSource=" + _gSource + " gunPath=WeaponSystem.TryFireAt");
        _gSb.AppendLine("shotA standoff=" + GF2(GStandoff) + " " + GSpreadLine(GStandoff));
        _gSb.AppendLine("shotA preShot " + GLineText(_gALine));
        var aimHit = _gALine != null && _gALine.Selected >= 0 ? GHits[_gALine.Selected].collider : null; var aimDamageable = aimHit != null ? aimHit.GetComponentInParent<IDamageable>() : null;
        _gSb.AppendLine("shotA aimTargetDamageable=" + GYn(aimDamageable != null) + " flinchPossible=" + GYn(aimDamageable != null) + " aimHit='" + (aimHit != null ? aimHit.name : "none") + "' size=" + (aimHit != null ? GV(aimHit.bounds.size) : "none") + " (true means the product may randomise a flinch outside that silhouette; the spread line above bounds the aim cone only)");
        _gWeapon.TryFireAt(_gAimA, false); var fired = _gWeapon.TryFireAt(_gAimA, true); _gAFiredAt = Time.realtimeSinceStartup;
        var roundsAfter = _gWeapon.LoadedRounds; var targetAfter = _gTargetHealth != null ? _gTargetHealth.CurrentHealth : -1f;
        var paneStillSame = _gPane != null && _gPane.GetInstanceID() == paneId; var brokenAfter = paneStillSame && _gPane.IsBroken;
        var totalAfter = GCountEdge(_gHouse, _gWindow.Edge, out var enabledAfter);
        var breachAfter = GBreachList(); var roundsDown = roundsBefore - roundsAfter;
        var blockerOn = totalAfter == total && enabledAfter == total && total > 0;
        _gSb.AppendLine("shotA fired=" + GYn(fired) + " triggerReset=TryFireAt(false) then one TryFireAt(true) roundsBefore=" + roundsBefore + " roundsAfter=" + roundsAfter + " roundsDownByOne=" + GYn(roundsDown == 1) + " weapon='" + _gWeaponLabel + "'");
        _gSb.AppendLine("shotA pane edge=" + _gWindow.Edge + " paneId=" + paneId + " paneStillSame=" + GYn(paneStillSame) + " brokenBefore=" + GYn(brokenBefore) + " brokenByThisShot=" + GYn(!brokenBefore && brokenAfter) + " paneHealthAfter=" + GF1(GPaneHealth(_gPane)));
        _gSb.AppendLine("shotA target healthBefore=" + GF1(targetBefore) + " healthAfter=" + GF1(targetAfter) + " damagedByThisShot=" + GYn(targetAfter >= 0f && targetAfter < targetBefore) + " damage=" + GF1(Mathf.Max(0f, targetBefore - targetAfter)));
        _gSb.AppendLine("shotA blocker totalBefore=" + total + " enabledBefore=" + enabled + " totalAfter=" + totalAfter + " enabledAfter=" + enabledAfter + " stillEnabled=" + GYn(blockerOn));
        _gSb.AppendLine("shotA breachBefore=" + GList(breachBefore) + " breachAfter=" + GList(breachAfter) + " edgeInBreachAfter=" + GYn(GContains(breachAfter, _gWindow.Edge)) + " breachHost=" + (HouseWallBreachHost.Instance != null ? "live" : "none"));
        _gAResult = fired && roundsDown == 1 && !brokenBefore && brokenAfter && paneStillSame && targetAfter >= 0f && targetAfter < targetBefore && blockerOn && !GContains(breachAfter, _gWindow.Edge);
        GPhase("shotA"); _gStep = 4;
        if (!fired) { GFinish("shot A: WeaponSystem.TryFireAt returned false (no fallback is allowed)", false); return; }
        if (!_gAResult) { GFinish("shot A did not carry on: fire=" + GYn(fired) + " roundsDown=" + roundsDown + " paneBroken=" + GYn(brokenAfter) + " targetDamaged=" + GYn(targetAfter < targetBefore) + " blockerOn=" + GYn(blockerOn) + " edgeBreached=" + GYn(GContains(breachAfter, _gWindow.Edge)), false); return; }
        _gSb.AppendLine("shotA verdict=carried-on");
    }
    private static void GPlaceB()
    {
        if (Time.realtimeSinceStartup - _gAFiredAt < GShotGap) return;
        _gSolidDamage = GPredictedDamage(out var damageSource); var tried = 0; var reject = "none";
        for (var i = 0; i < GWalls.Count && tried < GSolidTries; i++)
        {
            var wall = GWalls[i]; if (wall.Kind != HouseEdgeKind.Solid || wall.Health == null || wall.Health.IsDestroyed) continue;
            var health = wall.Health;
            if (health.CurrentHealth <= _gSolidDamage + 1f) { _gSb.AppendLine("solidSkip edge=" + wall.Edge + " health=" + GF1(health.CurrentHealth) + " oneShotDamage=" + GF2(_gSolidDamage) + " reason=one-shot-could-open-it"); continue; }
            tried++; var aim = wall.Centre + (Vector3.up * GWindowY);
            GCreateOrMoveTarget(aim - (wall.Normal * GInset)); GFace(aim);
            if (!GPlaceAndCast(wall, aim, out var line, out var muzzle, out var source)) { reject = "muzzlePlace"; continue; }
            reject = GCheckSolid(line, health);
            if (reject != null) { _gSb.AppendLine("solidTry edge=" + wall.Edge + " reject=" + reject + " health=" + GF1(health.CurrentHealth) + " muzzle=" + GV(muzzle) + " aim=" + GV(aim) + " " + GLineText(line)); continue; }
            _gSolid = wall; _gSolidHealth = health; _gAimB = aim; _gMuzzleB = muzzle; _gBLine = line;
            _gSb.AppendLine("solidChoice edge=" + wall.Edge + " healthBefore=" + GF1(health.CurrentHealth) + " maxHealth=" + GF1(health.MaxHealth) + " oneShotDamage=" + GF2(_gSolidDamage) + " damageSource=" + damageSource + " oneShotCannotOpen=" + GYn(health.CurrentHealth - _gSolidDamage > 1f));
            GPhase("pickB"); GShotB(); return;
        }
        GFinish("no solid wall with health above one shot's damage and a clean line (tried=" + tried + " lastReject=" + reject + ")", false);
    }
    private static void GShotB()
    {
        var healthBefore = _gSolidHealth != null ? _gSolidHealth.CurrentHealth : -1f;
        var targetBefore = _gTargetHealth != null ? _gTargetHealth.CurrentHealth : -1f;
        var roundsBefore = _gWeapon.LoadedRounds; var breachBefore = GBreachList();
        var preBlocker = _gBLine != null && _gBLine.Selected >= 0 && PlanEdgeHitResolver.IsBlocker(GHits[_gBLine.Selected].collider);
        var preSelected = GClsAt(_gBLine != null ? _gBLine.Selected : -1);
        _gSb.AppendLine("shotB muzzle=" + GV(_gMuzzleB) + " aim=" + GV(_gAimB) + " gunPath=WeaponSystem.TryFireAt " + GLineText(_gBLine));
        _gWeapon.TryFireAt(_gAimB, false); var fired = _gWeapon.TryFireAt(_gAimB, true);
        var roundsAfter = _gWeapon.LoadedRounds; var targetAfter = _gTargetHealth != null ? _gTargetHealth.CurrentHealth : -1f;
        var healthAfter = _gSolidHealth != null ? _gSolidHealth.CurrentHealth : -1f; var breachAfter = GBreachList();
        var targetHeld = targetAfter >= 0f && Mathf.Approximately(targetAfter, targetBefore);
        var stoppedBy = healthAfter < healthBefore ? "wallDamage" : preBlocker ? "planBlocker" : "unverified";
        var wallStopped = fired && roundsBefore - roundsAfter == 1 && targetHeld && !GContains(breachAfter, _gSolid.Edge) && (healthAfter < healthBefore || preBlocker);
        _gSb.AppendLine("shotB fired=" + GYn(fired) + " triggerReset=TryFireAt(false) then one TryFireAt(true) stoppedBy=" + stoppedBy + " roundsBefore=" + roundsBefore + " roundsAfter=" + roundsAfter + " roundsDownByOne=" + GYn(roundsBefore - roundsAfter == 1));
        _gSb.AppendLine("shotB wall edge=" + _gSolid.Edge + " healthBefore=" + GF1(healthBefore) + " healthAfter=" + GF1(healthAfter) + " wallDamage=" + GF1(Mathf.Max(0f, healthBefore - healthAfter)) + " wallAlive=" + GYn(_gSolidHealth != null && !_gSolidHealth.IsDestroyed));
        _gSb.AppendLine("shotB target healthBefore=" + GF1(targetBefore) + " healthAfter=" + GF1(targetAfter) + " targetDamagedByThisShot=" + GYn(targetAfter < targetBefore) + " targetHeld=" + GYn(targetHeld));
        _gSb.AppendLine("shotB passedWindowPreShot=" + GPassed(_gBLine) + " preShotSelected=" + preSelected + " breachBefore=" + GList(breachBefore) + " breachAfter=" + GList(breachAfter) + " edgeInBreachAfter=" + GYn(GContains(breachAfter, _gSolid.Edge)));
        _gBResult = wallStopped; GPhase("shotB"); _gStep = 6;
        if (!fired) { GFinish("shot B: WeaponSystem.TryFireAt returned false (no fallback is allowed)", false); return; }
        if (!wallStopped) { GFinish("shot B did not stop cleanly: roundsDown=" + (roundsBefore - roundsAfter) + " targetDamaged=" + GYn(targetAfter < targetBefore) + " edgeBreached=" + GYn(GContains(breachAfter, _gSolid.Edge)), false); return; }
        _gSb.AppendLine("shotB verdict=stopped");
    }
    private static void GFinish(string fail, bool budget)
    {
        if (_gDone) return;
        _gDone = true; _gArmed = false; EditorApplication.update -= GTick;
        try { GRestore(); } catch (Exception exception) { _gSb.AppendLine("restoreException=" + exception.GetType().Name + ": " + exception.Message); }
        string verdict;
        if (budget) verdict = "BUDGET"; else if (fail != null) verdict = "FAIL: " + fail;
        else if (_gAResult && _gBResult && _gGunNamed) verdict = "PASS: A passed, B stopped, real weapon '" + _gWeaponLabel + "' named and fired through WeaponSystem.TryFireAt";
        else verdict = "FAIL: A=" + (_gAResult ? "pass" : "fail") + " B=" + (_gBResult ? "stopped" : "fail") + " gunNamed=" + GYn(_gGunNamed);
        _gSb.AppendLine("totalMs=" + _gClock.ElapsedMilliseconds); _gSb.AppendLine("RESULT=" + verdict);
        try
        {
            var path = Path.Combine(GRoot, "artifacts", "navmesh-fix", "c8-window-proof-gun.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? GRoot); File.WriteAllText(path, _gSb.ToString());
            UnityEngine.Debug.Log("[c8-window-proof] " + verdict + " -> " + path);
        }
        catch (Exception exception) { UnityEngine.Debug.LogError("[c8-window-proof] report failed: " + exception.Message); }
    }
    private static void GRestore()
    {
        if (_gTargetRoot != null) { Object.DestroyImmediate(_gTargetRoot); _gTargetRoot = null; _gTargetHealth = null; }
        if (_gPlayer != null) _gPlayer.transform.position = _gPlayerPos;
        if (_gEquipment != null)
        {
            if (_gSavedRight != null) _gEquipment.Equip(EquipmentSlot.RightHand, _gSavedRight); else _gEquipment.Unequip(EquipmentSlot.RightHand);
        }
        if (_gWeapon != null)
        {
            _gWeapon.EquipWeapon(_gSavedWeapon);
            if (_gSavedWeaponId.Length > 0) { _gWeapon.RestoreAmmo(_gSavedLoaded); _gWeapon.SetReserveRounds(_gSavedWeaponId, _gSavedReserve); }
        }
        _gSb.AppendLine("restore playOnly=yes targetRootDestroy=done playerPos=" + GV(_gPlayerPos) + " weapon='" + GName(_gSavedWeapon) + "' rightHand='" + GName(_gSavedRight) + "' loaded=" + (_gWeapon != null ? _gWeapon.LoadedRounds : -1) + " reserve=" + (_gWeapon != null && _gSavedWeaponId.Length > 0 ? _gWeapon.GetReserveRounds(_gSavedWeaponId) : -1));
        GPhase("restore");
    }
    private static GLine GLineCast(Vector3 origin, Vector3 direction, float range)
    {
        var line = new GLine { Nearest = -1, Selected = -1 };
        var count = Physics.RaycastNonAlloc(origin, direction, GHits, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        count = GCompactShooter(count); line.Count = count; if (count <= 0) return line;
        line.Selected = PlanEdgeHitResolver.Select(GHits, count, GPlan, range, origin, direction, out var passed); line.Passed = passed;
        for (var i = 0; i < count; i++) if (line.Nearest < 0 || GHits[i].distance < GHits[line.Nearest].distance) line.Nearest = i;
        line.Hits = GHitList(count); return line;
    }
    private static int GCompactShooter(int count)
    {
        var kept = 0;
        for (var i = 0; i < count; i++)
        {
            var transform = GHits[i].collider != null ? GHits[i].collider.transform : null;
            if (transform == _gWeapon.transform || (transform != null && transform.IsChildOf(_gWeapon.transform))) continue;
            if (kept != i) GHits[kept] = GHits[i]; kept++;
        }
        return kept;
    }
    private static bool GPlaceAndCast(GWall wall, Vector3 aim, out GLine line, out Vector3 muzzle, out string source)
    {
        line = null; muzzle = Vector3.zero; source = "none";
        if (!GPlaceMuzzle(aim + (wall.Normal * GStandoff), out muzzle, out source)) return false;
        var direction = aim - muzzle; if (direction.sqrMagnitude < 0.0001f) return false;
        line = GLineCast(muzzle, direction.normalized, GMaxRange); return true;
    }
    private static bool GPlaceMuzzle(Vector3 desired, out Vector3 actual, out string source)
    {
        actual = GMuzzle(out source);
        for (var i = 0; i < 4; i++)
        {
            var delta = desired - actual;
            if (delta.sqrMagnitude <= GPlaceTolerance * GPlaceTolerance) break;
            _gPlayer.transform.position += delta; Physics.SyncTransforms(); actual = GMuzzle(out source);
        }
        return (actual - desired).sqrMagnitude <= GPlaceReach * GPlaceReach;
    }
    private static Vector3 GMuzzle(out string source)
    {
        var type = typeof(WeaponSystem);
        var grip = type.GetMethod("TryResolveGripMuzzle", BindingFlags.Instance | BindingFlags.NonPublic); var gripArgs = new object[] { null, null };
        if (grip != null && (bool)grip.Invoke(_gWeapon, gripArgs)) { source = "grip"; return (Vector3)gripArgs[0]; }
        var pose = type.GetMethod("TryResolveMuzzlePose", BindingFlags.Instance | BindingFlags.NonPublic); var poseArgs = new object[] { null, null };
        if (pose != null && (bool)pose.Invoke(_gWeapon, poseArgs)) { source = "muzzlePoint"; return (Vector3)poseArgs[0]; }
        var full = type.GetMethod("ResolveMuzzlePose", BindingFlags.Instance | BindingFlags.NonPublic);
        if (full == null) { source = "none"; return _gWeapon.transform.position + (Vector3.up * 1.2f); }
        var fullArgs = new object[] { null, null }; full.Invoke(_gWeapon, fullArgs); source = "transformFallback"; return (Vector3)fullArgs[0];
    }
    private static void GFace(Vector3 aim)
    {
        var controller = _gPlayer != null ? _gPlayer.Controller : null; if (controller == null || controller.IsDirectDriving) return;
        for (var i = 0; i < 40; i++) controller.RotateTowardsPosition(aim, 720f); Physics.SyncTransforms();
    }
    private static string GCheckWindow(GWall wall, GLine line)
    {
        if (line == null || line.Count == 0) return "noHits";
        if (!line.Passed.IsValid) return "passedWindow=none";
        if (line.Passed.EdgeIndex != wall.Edge) return "passedEdge=" + line.Passed.EdgeIndex;
        return GLineHasTarget(line.Count) ? null : "targetNotOnLine";
    }
    private static string GCheckSolid(GLine line, StructureHealth health)
    {
        if (line == null || line.Count == 0) return "noHits";
        if (line.Passed.IsValid) return "passedWindow=yes(edge=" + line.Passed.EdgeIndex + ")";
        if (line.Selected < 0) return "selected=none";
        var chosen = GHits[line.Selected].collider;
        var damageable = chosen != null ? chosen.GetComponentInParent<IDamageable>() : null;
        if (ReferenceEquals(damageable, health) || PlanEdgeHitResolver.IsBlocker(chosen)) return null;
        return "selectedNotWallOrBlocker";
    }
    private static float GPredictedDamage(out string source)
    {
        var stats = _gPlayer != null ? _gPlayer.Stats : null;
        var perPellet = stats != null ? stats.ApplyShootingDamageScaling(_gData.baseDamage) : _gData.baseDamage;
        var pellets = Mathf.Clamp(_gData.PelletCount, 1, FirearmShotPlanner.MaxPellets);
        var falloff = FirearmDamageFalloff.Multiplier(GStandoff, _gData.effectiveRange, _gData.FalloffMaxRange, _gData.FalloffMinMultiplier);
        source = stats != null ? "UnitStats.ApplyShootingDamageScaling" : "baseDamage"; return perPellet * pellets * falloff;
    }
    private static string GSpreadLine(float standoff)
    {
        if (!GPlannerInputs(out var inputs) || inputs.Profile == null || inputs.Tuning == null) return "spread=unavailable";
        var accuracy = new FirearmAccuracyInputs(inputs.Skill01, inputs.Perception01, inputs.BaseSpreadDegrees, inputs.MoveSpeedRatio, inputs.IsSprinting, inputs.Stance, inputs.StaminaRatio, inputs.IsAiming, inputs.BloomDegrees);
        var cone = FirearmAccuracyModel.ComputeConeHalfAngleDegrees(accuracy, inputs.Profile, inputs.Tuning);
        var pattern = inputs.Profile.PelletPatternDegreesAt(inputs.Skill01);
        var worstOffset = Mathf.Tan(Mathf.Min(79f, cone + pattern) * Mathf.Deg2Rad) * standoff;
        return "spread profile=" + _gData.firearmClass + " maxHitChance01=" + GF2(inputs.Profile.MaxHitChance01) + " baseSpreadDeg=" + GF2(inputs.BaseSpreadDegrees) + " coneHalfDeg=" + GF2(cone) + " pelletPatternDeg=" + GF2(pattern) + " bloomDeg=" + GF2(inputs.BloomDegrees) + " aiming=" + GYn(inputs.IsAiming) + " move01=" + GF2(inputs.MoveSpeedRatio) + " stamina=" + GF2(inputs.StaminaRatio) + " sprint=" + GYn(inputs.IsSprinting) + " stance=" + inputs.Stance + " standoff=" + GF2(standoff) + " worstOffsetAtPlane=" + GF2(worstOffset) + " holeHalfX=" + GF2(GHoleHalfX) + " holeUpRoom=" + GF2(GHoleUpRoom) + " wholeConeInsideHole=" + GYn(worstOffset < GHoleUpRoom - 0.02f && worstOffset < GHoleHalfX - 0.02f) + " control=" + (inputs.IsAiming ? "SetAiming(true)" : "hip") + "+stationary+" + GF2(standoff) + "m-standoff";
    }
    private static bool GPlannerInputs(out FirearmShotPlannerInputs inputs)
    {
        inputs = default; var profile = FirearmAccuracyPresets.For(_gData.firearmClass); if (profile == null) return false;
        var method = typeof(WeaponSystem).GetMethod("BuildPlannerInputs", BindingFlags.Instance | BindingFlags.NonPublic); if (method == null) return false;
        var boxed = method.Invoke(_gWeapon, new object[] { _gData, profile, false, 1f, 0.25f, 1.75f }); if (boxed == null) return false;
        inputs = (FirearmShotPlannerInputs)boxed; return true;
    }
    private static void GCreateOrMoveTarget(Vector3 position)
    {
        if (_gTargetRoot == null)
        {
            _gTargetRoot = new GameObject("~C8GunTarget");
            var box = _gTargetRoot.AddComponent<BoxCollider>(); box.size = new Vector3(0.30f, 0.50f, 0.30f);
            _gTargetHealth = _gTargetRoot.AddComponent<StructureHealth>(); _gTargetHealth.SetMaxHealth(GTargetHealth, true); _gTargetHealth.SetDestroyGameObjectOnDeath(false);
        }
        _gTargetRoot.transform.position = position; Physics.SyncTransforms();
    }
    private static void GBuildChunks(HouseWallEdge[] walls)
    {
        GChunks.Clear();
        for (var i = 0; i < walls.Length; i++)
        {
            var wall = walls[i]; if (wall == null || !wall.gameObject.activeInHierarchy || wall.EdgeIndex < 0) continue;
            if (!GChunkRoot(wall.transform, out var chunk) || GChunks.Contains(chunk)) continue; GChunks.Add(chunk);
        }
    }
    private static bool GPickChunk(Vector3 player, out HouseIdentity id, out HouseHandle handle, out Transform chunk)
    {
        id = null; handle = default; chunk = null; var best = float.MaxValue;
        for (var i = 0; i < GChunks.Count; i++)
        {
            var distance = GXz(player, GChunks[i].position); if (distance >= best) continue;
            best = distance; chunk = GChunks[i];
        }
        return chunk != null && best <= GSearch && GResolveHouse(chunk.position, out id, out handle);
    }
    private static bool GResolveHouse(Vector3 position, out HouseIdentity id, out HouseHandle handle)
    {
        id = null; handle = default; var best = float.MaxValue; var count = HouseRegistry.FindHousesNear(position, GSearch, GHouseBuffer);
        for (var i = 0; i < count; i++)
        {
            var candidate = GHouseBuffer[i]; if (!candidate.IsValid) continue;
            var distance = GXz(position, candidate.Instance.Position); if (distance >= best) continue;
            best = distance; handle = candidate;
        }
        id = handle.IsValid && handle.Id != 0 && HouseIdentity.TryGetHouse(handle.Id, out var found) ? found : null; return id != null;
    }
    private static void GCollect(HouseIdentity id, Transform chunk)
    {
        GWalls.Clear(); var plan = id.Plan != null ? id.Plan.Plan : null; if (plan == null) return;
        var walls = chunk.GetComponentsInChildren<HouseWallEdge>(true);
        for (var i = 0; i < walls.Length && GWalls.Count < GWallLimit; i++)
        {
            var wall = walls[i]; if (wall == null || wall.EdgeIndex < 0) continue;
            if (!HouseWallEdges.TryDecode(plan, wall.EdgeIndex, out var vertical, out var line, out var span)) continue;
            var kind = vertical ? plan.GetVEdge(0, line, span) : plan.GetHEdge(0, line, span);
            if (kind != HouseEdgeKind.Window && kind != HouseEdgeKind.Solid) continue;
            if (!GEdgeBox(id, wall.EdgeIndex, out var box)) continue;
            var record = GMake(wall.EdgeIndex, kind, box, plan, id, vertical, line, span);
            if (kind == HouseEdgeKind.Solid) record.Health = wall.GetComponent<StructureHealth>() ?? wall.GetComponentInChildren<StructureHealth>(true);
            GWalls.Add(record);
        }
    }
    private static GWall GMake(int edge, HouseEdgeKind kind, BoxCollider box, HousePlanData plan, HouseIdentity id, bool vertical, int line, int span)
    {
        var record = new GWall { Edge = edge, Kind = kind, FloorY = id.transform.TransformPoint(plan.originLocal).y };
        var world = box.transform.TransformPoint(box.center); record.Centre = new Vector3(world.x, record.FloorY, world.z);
        var thin = Mathf.Abs(box.size.x) <= Mathf.Abs(box.size.z) ? Vector3.right : Vector3.forward;
        var normal = GHorizontal(box.transform.TransformDirection(thin));
        record.Normal = Vector3.Dot(normal, GOutward(plan, id, vertical, line, span)) < 0f ? -normal : normal; return record;
    }
    private static bool GEdgeBox(HouseIdentity id, int edge, out BoxCollider box)
    {
        box = null; var blockers = id.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        for (var b = 0; b < blockers.Length; b++)
        {
            if (blockers[b] == null) continue;
            GBoxes.Clear(); var count = blockers[b].GetColliders(edge, GBoxes);
            for (var i = 0; i < count; i++)
            {
                if (GBoxes[i] == null) continue;
                if (GBoxes[i].enabled) { box = GBoxes[i]; return true; } if (box == null) box = GBoxes[i];
            }
        }
        return box != null;
    }
    private static int GCountEdge(HouseIdentity id, int edge, out int enabled)
    {
        enabled = 0; var total = 0; if (id == null) return 0; var blockers = id.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        for (var b = 0; b < blockers.Length; b++)
        {
            if (blockers[b] == null) continue; GBoxes.Clear(); var count = blockers[b].GetColliders(edge, GBoxes);
            for (var i = 0; i < count; i++) { if (GBoxes[i] == null) continue; total++; if (GBoxes[i].enabled) enabled++; }
        }
        return total;
    }
    private static Vector3 GOutward(HousePlanData plan, HouseIdentity id, bool vertical, int line, int span)
    {
        var neg = vertical ? plan.IsOccupied(0, line - 1, span) : plan.IsOccupied(0, span, line - 1);
        var pos = vertical ? plan.IsOccupied(0, line, span) : plan.IsOccupied(0, span, line);
        var sign = neg && !pos ? 1f : -1f;
        return GHorizontal(id.transform.TransformDirection(vertical ? new Vector3(sign, 0f, 0f) : new Vector3(0f, 0f, sign)));
    }
    private static bool GChunkRoot(Transform wall, out Transform chunk)
    {
        for (var current = wall; current != null; current = current.parent)
            if (current.parent != null && current.parent.name == "HouseInteriorChunks") { chunk = current; return true; }
        chunk = null; return false;
    }
    private static int GCountKind(HouseEdgeKind kind) { var count = 0; for (var i = 0; i < GWalls.Count; i++) if (GWalls[i].Kind == kind) count++; return count; }
    private static int[] GBreachList() { var host = HouseWallBreachHost.Instance; return host != null && _gHouse != null ? host.GetBreachedEdges(_gKey) : Array.Empty<int>(); }
    private static bool GContains(int[] values, int value) { for (var i = 0; i < values.Length; i++) if (values[i] == value) return true; return false; }
    private static string GList(int[] values)
    {
        if (values == null || values.Length == 0) return "none"; var parts = new string[values.Length];
        for (var i = 0; i < values.Length; i++) parts[i] = values[i].ToString(GInv); return string.Join(",", parts);
    }
    private static string GLineText(GLine line)
    {
        if (line == null) return "hits=[] nearest=none selected=none passedWindow=none";
        return "hits=[" + line.Hits + "] nearest=" + GClsAt(line.Nearest) + " selected=" + GClsAt(line.Selected) + " passedWindow=" + GPassed(line);
    }
    private static string GPassed(GLine line) => line != null && line.Passed.IsValid ? "yes(edge=" + line.Passed.EdgeIndex + ")" : "none";
    private static string GClsAt(int index) => index >= 0 && index < GHits.Length ? GCls(GHits[index].collider) : "none";
    private static string GHitList(int count)
    {
        var parts = new string[count];
        for (var i = 0; i < count; i++)
        {
            var collider = GHits[i].collider;
            parts[i] = GF2(GHits[i].distance) + "='" + GCls(collider) + "'" + (collider != null ? " name='" + collider.name + "'" : string.Empty);
        }
        return string.Join(", ", parts);
    }
    private static string GCls(Collider collider)
    {
        if (collider == null) return "none"; var blockers = collider.GetComponent<HouseWallEdgeBlockers>();
        if (blockers != null && blockers.TryGetEdge(collider, out var edge, out var part)) return "planBox(edge=" + edge + (part == HouseWallEdges.WholeEdgePart ? "" : ",part=" + part) + ")";
        if (collider.transform.root.name == "~C8GunTarget") return "c8Target";
        var tag = collider.GetComponentInParent<HouseWallEdge>();
        if (tag != null) return "wall(edge=" + tag.EdgeIndex + ")";
        return collider.gameObject.layer == PlanEdgeBlockerRules.NavMeshBlockerLayer ? "layer7-blocker" : "other(layer=" + collider.gameObject.layer + ")";
    }
    private static bool GLineHasTarget(int count)
    {
        for (var i = 0; i < count; i++) if (GHits[i].collider != null && GHits[i].collider.transform.root.name == "~C8GunTarget") return true;
        return false;
    }
    private static float GPaneHealth(BreakableWindow pane) { var health = pane != null ? pane.GetComponentInChildren<StructureHealth>(true) : null; return health != null ? health.CurrentHealth : 0f; }
    private static Unit GPlayer()
    {
        var manager = UnitManager.Instance;
        if (manager != null)
        {
            var first = manager.FindFirstUnitByRole(UnitRole.Player);
            if (first != null) { _gPlayerSource = "UnitManager.FindFirstUnitByRole(Player)"; return first; }
            GPlayers.Clear(); var units = manager.GetUnitsByRole(UnitRole.Player, GPlayers);
            if (units != null && units.Count > 0 && units[0] != null) { _gPlayerSource = "UnitManager.GetUnitsByRole(Player)"; return units[0]; }
        }
        var all = Object.FindObjectsByType<Unit>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (var i = 0; i < all.Length; i++) if (all[i] != null && all[i].Role == UnitRole.Player) { _gPlayerSource = "scene scan Role=Player"; return all[i]; }
        _gPlayerSource = "none"; return null;
    }
    private static T[] GFindAll<T>() where T : Component => Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
    private static void GPhase(string name) { var now = _gClock.ElapsedMilliseconds; _gSb.AppendLine("phase " + name + " ms=" + (now - _gMark) + " totalMs=" + now); _gMark = now; }
    private static Vector3 GHorizontal(Vector3 vector) { vector.y = 0f; return vector.sqrMagnitude > 0.0001f ? vector.normalized : Vector3.zero; }
    private static float GXz(Vector3 a, Vector3 b) => Mathf.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));
    private static string GName(Object value) => value != null ? value.name : "none";
    private static string GRoot => Directory.GetParent(Application.dataPath).FullName;
    private static string GYn(bool value) => value ? "yes" : "no";
    private static string GF1(float value) => float.IsNaN(value) ? "NaN" : value.ToString("0.0", GInv);
    private static string GF2(float value) => float.IsNaN(value) ? "NaN" : value.ToString("0.00", GInv);
    private static string GV(Vector3 value) => "(" + GF2(value.x) + "," + GF2(value.y) + "," + GF2(value.z) + ")";
}
#endif
