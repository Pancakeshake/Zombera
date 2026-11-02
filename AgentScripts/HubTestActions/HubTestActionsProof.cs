// HubTestActions proof — two synchronous calls.
//   unity command run_script --file AgentScripts/HubTestActions/HubTestActionsProof.cs --entry HubTestActionsProof.Act
//   unity command run_script --file AgentScripts/HubTestActions/HubTestActionsProof.cs --entry HubTestActionsProof.Read
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Data;
using Zombera.Editor;
using Zombera.Environment;
using Zombera.Social;
using Zombera.Systems;
using Zombera.Wanted.Host;
using Zombera.World.Riding;
public static class HubTestActionsProof
{
    private const string ArtifactDir = @"A:\Zombera\artifacts\hub-test-actions";
    private const string ActJsonPath = ArtifactDir + @"\act.json";
    private const string ActReportPath = ArtifactDir + @"\proof-act.txt";
    private const string ReadReportPath = ArtifactDir + @"\proof-read.txt";
    private const string HorseName = "HubTestHorse";
    private static readonly List<string> Lines = new(64);
    private static Unit _player;
    private static ProofState _state;
    private static int _passed;
    private static int _failed;
    private static int _near30AfterSpawn;
    [Serializable]
    public sealed class ProofState
    {
        public bool hasData;
        public int actFrame;
        public string actTime;
        public float playerActX, playerActY, playerActZ;
        public string horseName;
        public float horseSpawnX, horseSpawnY, horseSpawnZ;
        public float expectedHour;
        public int wantedEnd, wantedMax;
        public bool teleportRefusedNoHouse, teleportOtherFailure;
        public float teleportTargetX, teleportTargetY, teleportTargetZ;
        public float teleportAfterX, teleportAfterY, teleportAfterZ;
        public int zombieCountAfterClear;
        public float healthAfterFinalHeal, maxHealthAfterFinalHeal;
    }
    public static string Act()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Lines.Clear();
        _passed = 0;
        _failed = 0;
        _player = ResolvePlayer();
        _state = new ProofState
        {
            hasData = true,
            actFrame = Time.frameCount,
            actTime = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
            horseName = HorseName,
            expectedHour = 15f
        };
        Header("ACT");
        if (!Preconditions(out var reason))
        {
            _failed = 1;
            Lines.Add("FAIL precondition: " + reason);
            return FinishAct(watch, false);
        }
        if (_player != null)
        {
            var p = _player.transform.position;
            _state.playerActX = p.x; _state.playerActY = p.y; _state.playerActZ = p.z;
        }
        RunStep("spawn-zombies", StepSpawn);
        RunStep("melee", StepMelee);
        RunStep("guns", StepGuns);
        RunStep("horse", StepHorse);
        RunStep("heal", StepHeal);
        RunStep("time", StepTime);
        RunStep("wanted", StepWanted);
        RunStep("recruit", StepRecruit);
        RunStep("teleport", StepTeleport);
        RunStep("clear-zombies", StepClear);
        RunStep("kill-heal", StepKillHeal);
        return FinishAct(watch, true);
    }
    public static string Read()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Lines.Clear();
        _passed = 0;
        _failed = 0;
        _player = ResolvePlayer();
        Header("READ");
        if (!TryLoadState(out var loaded))
        {
            _failed = 1;
            Lines.Add("FAIL act.json: missing or unreadable");
            return FinishRead(watch);
        }
        _state = loaded;
        if (_player == null)
        {
            _failed = 1;
            Lines.Add("FAIL player: no player unit");
            return FinishRead(watch);
        }
        if (Time.frameCount <= _state.actFrame)
        {
            _failed = 1;
            Lines.Add("FAIL frame: act=" + _state.actFrame + " current=" + Time.frameCount);
            return FinishRead(watch);
        }
        Lines.Add("actFrame=" + _state.actFrame + " currentFrame=" + Time.frameCount);
        RunStep("horse", StepReadHorse);
        RunStep("hour", StepReadHour);
        RunStep("teleport", StepReadTeleport);
        RunStep("health", StepReadHealth);
        RunStep("wanted", StepReadWanted);
        RunStep("zombies", StepReadZombies);
        RunStep("death-turn", StepReadDeathTurn, " ");
        return FinishRead(watch);
    }
    private static (bool P, string A, string C) StepSpawn()
    {
        var m = ZombieManager.Instance;
        if (m == null) return (false, null, "ZombieManager missing");
        var before = m.ActiveZombieCount;
        var line = HubTestActions.SpawnZombiesNearPlayer();
        var after = m.ActiveZombieCount;
        _near30AfterSpawn = CountZombiesWithin(m, 30f);
        return (after - before == 10, line,
            "live " + before + "->" + after + " (expected +10); near30=" + _near30AfterSpawn + "; " + line);
    }
    private static (bool P, string A, string C) StepMelee()
    {
        var w = ResolveWeaponSystem();
        if (w == null) return (false, null, "no WeaponSystem");
        var line = HubTestActions.GivePlayerMeleeWeapon();
        var d = w.EquippedWeapon;
        var ok = d != null && d.meleeWeaponData != null;
        return (ok, line, "equipped=" + (d == null ? "<none>" : (string.IsNullOrEmpty(d.weaponId) ? d.name : d.weaponId)) + " melee=" + Bool(ok));
    }
    private static (bool P, string A, string C) StepGuns()
    {
        var w = ResolveWeaponSystem();
        if (w == null) return (false, null, "no WeaponSystem");
        var line = HubTestActions.GivePlayerGunsAndAmmo();
        var d = w.EquippedWeapon;
        var id = d != null ? d.weaponId : null;
        var reserve = string.IsNullOrEmpty(id) ? -1 : w.GetReserveRounds(id);
        var loaded = w.LoadedRounds;
        var firearm = d != null && d.IsFirearm;
        return (firearm && loaded > 0 && reserve >= 120, line,
            "weapon=" + (d == null ? "<none>" : (string.IsNullOrEmpty(d.weaponId) ? d.name : d.weaponId)) + " firearm=" + Bool(firearm) +
            " loaded=" + loaded + " reserve=" + reserve);
    }
    private static (bool P, string A, string C) StepHorse()
    {
        var line = HubTestActions.SpawnHorseNextToPlayer();
        var horse = FindTestHorse();
        var point = horse != null ? horse.transform.position : _player.transform.position;
        _state.horseSpawnX = point.x; _state.horseSpawnY = point.y; _state.horseSpawnZ = point.z;
        var distance = horse != null
            ? Vector3.Distance(horse.transform.position, _player.transform.position)
            : -1f;
        return (horse != null, line,
            "horse=" + (horse != null ? horse.name : "<none>") + " dist=" + F(distance));
    }
    private static (bool P, string A, string C) StepHeal()
    {
        var h = _player.Health;
        if (h == null) return (false, null, "no UnitHealth");
        var line = HubTestActions.HealPlayer();
        var ok = !h.IsDead && Mathf.Approximately(h.CurrentHealth, h.MaxHealth);
        return (ok, line,
            "dead=" + Bool(h.IsDead) + " health=" + F(h.CurrentHealth) + "/" + F(h.MaxHealth));
    }
    private static (bool P, string A, string C) StepTime()
    {
        var c = DayNightController.Instance;
        if (c == null) return (false, null, "DayNightController missing");
        var l1 = HubTestActions.SetTimeOfDay(12f);
        var h12 = c.CurrentHour;
        var l2 = HubTestActions.SkipThreeHours();
        var h15 = c.CurrentHour;
        return (Mathf.Abs(h12 - 12f) <= 0.05f && Mathf.Abs(h15 - 15f) <= 0.05f,
            l1 + " | " + l2, "hour12=" + F(h12) + " hour15=" + F(h15));
    }
    private static (bool P, string A, string C) StepWanted()
    {
        var s = WantedService.Instance;
        if (s == null) return (false, null, "WantedService missing");
        var max = SocialTuning.MaxWantedStars;
        var start = s.StarsFor(_player);
        var e1 = Mathf.Clamp(start + 1, 0, max);
        var e2 = Mathf.Clamp(e1 + 1, 0, max);
        var e3 = Mathf.Clamp(e2 - 1, 0, max);
        var e4 = Mathf.Clamp(e3 - 1, 0, max);
        var l1 = HubTestActions.AdjustWanted(1);
        var s1 = s.StarsFor(_player);
        var l2 = HubTestActions.AdjustWanted(1);
        var s2 = s.StarsFor(_player);
        var l3 = HubTestActions.AdjustWanted(-1);
        var s3 = s.StarsFor(_player);
        var l4 = HubTestActions.AdjustWanted(-1);
        var s4 = s.StarsFor(_player);
        _state.wantedEnd = s4;
        _state.wantedMax = max;
        return (s1 == e1 && s2 == e2 && s3 == e3 && s4 == e4,
            string.Join(" | ", new[] { l1, l2, l3, l4 }),
            "start=" + start + " actual=" + s1 + "," + s2 + "," + s3 + "," + s4 +
            " expected=" + e1 + "," + e2 + "," + e3 + "," + e4);
    }
    private static (bool P, string A, string C) StepRecruit()
    {
        var line = HubTestActions.RecruitNearestSurvivor();
        return (!string.IsNullOrEmpty(line), line, "non-exception result (refusal accepted)");
    }
    private static (bool P, string A, string C) StepTeleport()
    {
        var before = _player.transform.position;
        var line = HubTestActions.TeleportToNearestHouseDoor();
        var after = _player.transform.position;
        var failure = !string.IsNullOrEmpty(line) &&
                      line.StartsWith(HubTestActionRules.LogPrefix + " " +
                                     HubTestActionRules.FailureMarker + " ", StringComparison.Ordinal);
        var noHouse = !string.IsNullOrEmpty(line) &&
                      line.IndexOf("no registered house", StringComparison.Ordinal) >= 0;
        _state.teleportTargetX = _state.teleportAfterX = after.x;
        _state.teleportTargetY = _state.teleportAfterY = after.y;
        _state.teleportTargetZ = _state.teleportAfterZ = after.z;
        _state.teleportRefusedNoHouse = noHouse;
        _state.teleportOtherFailure = failure && !noHouse;
        return (!failure || noHouse, line,
            "before=" + V(before) + " after=" + V(after) + " refusal=" + Bool(noHouse));
    }
    private static (bool P, string A, string C) StepClear()
    {
        var m = ZombieManager.Instance;
        if (m == null) return (false, null, "ZombieManager missing");
        var before = m.ActiveZombieCount;
        var nearBefore = CountZombiesWithin(m, 30f);
        var line = HubTestActions.ClearNearbyZombies();
        var after = m.ActiveZombieCount;
        _state.zombieCountAfterClear = after;
        var dropped = before - after;
        return (dropped >= nearBefore, line,
            "live " + before + "->" + after + " dropped=" + dropped +
            "; near30BeforeClear=" + nearBefore + "; near30AfterSpawn=" + _near30AfterSpawn);
    }
    private static (bool P, string A, string C) StepKillHeal()
    {
        var h = _player.Health;
        if (h == null) return (false, null, "no UnitHealth");
        var killLine = HubTestActions.KillPlayer();
        var killed = h.IsDead;
        var healLine = HubTestActions.HealPlayer();
        _state.healthAfterFinalHeal = h.CurrentHealth; _state.maxHealthAfterFinalHeal = h.MaxHealth;
        var healed = !h.IsDead && Mathf.Approximately(h.CurrentHealth, h.MaxHealth);
        return (killed && healed, killLine + " | " + healLine,
            "killed=" + Bool(killed) + " healed=" + Bool(healed) +
            " health=" + F(h.CurrentHealth) + "/" + F(h.MaxHealth));
    }
    private static (bool P, string A, string C) StepReadHorse()
    {
        var horse = FindTestHorse();
        if (horse == null) return (false, null, "HubTestHorse missing");
        var actPlayer = new Vector3(_state.playerActX, _state.playerActY, _state.playerActZ);
        var actSpawn = new Vector3(_state.horseSpawnX, _state.horseSpawnY, _state.horseSpawnZ);
        var fromPlayer = Vector3.Distance(horse.transform.position, actPlayer);
        var fromSpawn = Vector3.Distance(horse.transform.position, actSpawn);
        return (fromPlayer <= 6f || fromSpawn <= 6f, null,
            "horse=" + horse.name + " distActPlayer=" + F(fromPlayer) +
            " distActSpawn=" + F(fromSpawn));
    }
    private static (bool P, string A, string C) StepReadHour()
    {
        var c = DayNightController.Instance;
        if (c == null) return (false, null, "DayNightController missing");
        var hour = c.CurrentHour;
        return (hour >= 15f && hour < 15.5f, null,
            "hour=" + F(hour) + " expected=[" + F(_state.expectedHour) + ",15.5)");
    }
    private static (bool P, string A, string C) StepReadTeleport()
    {
        if (_state.teleportRefusedNoHouse)
            return (true, null, "no registered house refusal");
        if (_state.teleportOtherFailure)
            return (false, null, "teleport recorded a non-refusal failure");
        var target = new Vector3(
            _state.teleportTargetX, _state.teleportTargetY, _state.teleportTargetZ);
        var distance = Vector3.Distance(_player.transform.position, target);
        return (distance <= 2f, null,
            "playerPos=" + V(_player.transform.position) + " target=" + V(target) +
            " distance=" + F(distance));
    }
    private static (bool P, string A, string C) StepReadHealth()
    {
        var h = _player.Health;
        if (h == null) return (false, null, "no UnitHealth");
        var ok = !h.IsDead && Mathf.Approximately(h.CurrentHealth, h.MaxHealth);
        return (ok, null,
            "dead=" + Bool(h.IsDead) + " health=" + F(h.CurrentHealth) + "/" + F(h.MaxHealth) +
            " actHealth=" + F(_state.healthAfterFinalHeal) + "/" + F(_state.maxHealthAfterFinalHeal));
    }
    private static (bool P, string A, string C) StepReadWanted()
    {
        var s = WantedService.Instance;
        if (s == null) return (false, null, "WantedService missing");
        var stars = s.StarsFor(_player);
        return (stars == _state.wantedEnd, null,
            "stars=" + stars + " actEnd=" + _state.wantedEnd + " max=" + _state.wantedMax);
    }
    private static (bool P, string A, string C) StepReadZombies()
    {
        var m = ZombieManager.Instance;
        if (m == null) return (false, null, "ZombieManager missing");
        var count = m.ActiveZombieCount;
        return (true, null,
            "actAfterClear=" + _state.zombieCountAfterClear + " read=" + count +
            " rose=" + (count - _state.zombieCountAfterClear) + " (informational)");
    }
    private static (bool P, string A, string C) StepReadDeathTurn()
    {
        var service = UnityEngine.Object.FindFirstObjectByType<DeathTurnService>();
        if (service == null) return (true, null, "service=no turnPlayerOnDeath=unknown playerTurnPending=no pendingTotal=0");
        var property = new SerializedObject(service).FindProperty("_turnPlayerOnDeath");
        var flag = property == null ? "unknown" : (property.boolValue ? "true" : "false");
        var pending = new List<PendingTurnSave>();
        service.CaptureSaveState(pending);
        var playerId = _player != null ? _player.UnitId : null;
        var playerPending = false;
        for (var i = 0; i < pending.Count; i++)
        {
            var e = pending[i];
            playerPending |= e != null && !string.IsNullOrEmpty(playerId) && string.Equals(e.unitId, playerId, StringComparison.Ordinal);
        }
        var passed = property != null && !property.boolValue && !playerPending;
        var check = "service=yes turnPlayerOnDeath=" + flag + " playerTurnPending=" + Bool(playerPending) + " pendingTotal=" + pending.Count;
        if (!passed) check += " reason=\"player may turn: alive-at-max check is not trustworthy\"";
        return (passed, null, check);
    }
    private static void RunStep(
        string name,
        Func<(bool P, string A, string C)> step,
        string separator = ": ")
    {
        try
        {
            var r = step();
            if (r.P) _passed++;
            else _failed++;
            Lines.Add((r.P ? "PASS " : "FAIL ") + name + separator + r.C);
            if (!string.IsNullOrEmpty(r.A)) Lines.Add("  action: " + r.A);
        }
        catch (Exception e)
        {
            _failed++;
            Lines.Add("FAIL " + name + ": " + e.GetType().Name + ": " + e.Message);
        }
    }
    private static string FinishAct(System.Diagnostics.Stopwatch watch, bool writeJson)
    {
        watch.Stop();
        Lines.Add("elapsedMs=" + watch.ElapsedMilliseconds);
        if (writeJson && !WriteJson(_state))
        {
            _failed++;
            Lines.Add("FAIL act.json write");
        }
        var overall = _failed == 0 ? "PASS" : "FAIL";
        Lines.Add("overall=" + overall + " " + _passed + "/" + (_passed + _failed));
        WriteText(ActReportPath, string.Join(Environment.NewLine, Lines));
        return "overall=" + overall + " act " + _passed + "/" +
               (_passed + _failed) + " elapsedMs=" + watch.ElapsedMilliseconds;
    }
    private static string FinishRead(System.Diagnostics.Stopwatch watch)
    {
        watch.Stop();
        var overall = _failed == 0 ? "PASS" : "FAIL";
        Lines.Add("elapsedMs=" + watch.ElapsedMilliseconds);
        Lines.Add("overall=" + overall + " " + _passed + "/" + (_passed + _failed));
        WriteText(ReadReportPath, string.Join(Environment.NewLine, Lines));
        return "overall=" + overall + " " + _passed + "/" +
               (_passed + _failed) + " elapsedMs=" + watch.ElapsedMilliseconds;
    }
    private static void Header(string phase)
    {
        Lines.Add("HubTestActions proof " + phase);
        Lines.Add("time=" + DateTime.Now.ToString("o", CultureInfo.InvariantCulture) + " frame=" + Time.frameCount + " scene=" + SceneManager.GetActiveScene().name);
        Lines.Add("player=" + (_player != null ? _player.name : "<none>") + " playerPos=" + (_player != null ? V(_player.transform.position) : "<none>") + " unity=" + Application.unityVersion);
    }
    private static bool Preconditions(out string reason)
    {
        var manager = GameManager.HasInstance ? GameManager.Instance : null;
        if (!EditorApplication.isPlaying) { reason = "EditorApplication.isPlaying=false"; return false; }
        if (manager == null) { reason = "GameManager missing"; return false; }
        if (manager.CurrentState != GameState.Playing) { reason = "GameState=" + manager.CurrentState; return false; }
        if (_player == null) { reason = "no player unit"; return false; }
        reason = null;
        return true;
    }
    private static bool TryLoadState(out ProofState state)
    {
        state = null;
        try
        {
            if (!File.Exists(ActJsonPath)) return false;
            state = JsonUtility.FromJson<ProofState>(File.ReadAllText(ActJsonPath));
            return state != null && state.hasData;
        }
        catch (Exception)
        {
            return false;
        }
    }
    private static bool WriteJson(ProofState state)
    {
        try
        {
            Directory.CreateDirectory(ArtifactDir);
            File.WriteAllText(ActJsonPath, JsonUtility.ToJson(state));
            return true;
        }
        catch (Exception e)
        {
            Lines.Add("WARN act.json: " + e.GetType().Name + ": " + e.Message);
            return false;
        }
    }
    private static bool WriteText(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(ArtifactDir);
            File.WriteAllText(path, text);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[HubTestActionsProof] report write failed: " +
                             e.GetType().Name + ": " + e.Message);
            return false;
        }
    }
    private static Unit ResolvePlayer()
    {
        var direct = DirectControlRegistry.Current;
        if (direct != null) return direct;
        if (!UnitManager.HasInstance) return null;
        var first = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
        if (first != null) return first;
        var players = UnitManager.Instance.GetUnitsByRole(UnitRole.Player);
        return players != null && players.Count > 0 ? players[0] : null;
    }
    private static WeaponSystem ResolveWeaponSystem()
    {
        if (_player == null) return null;
        var w = _player.GetComponent<WeaponSystem>();
        return w != null ? w : _player.GetComponentInChildren<WeaponSystem>(true);
    }
    private static RideableHorse FindTestHorse()
    {
        var all = UnityEngine.Object.FindObjectsByType<RideableHorse>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (var i = 0; i < all.Length; i++)
            if (all[i] != null && string.Equals(all[i].name, HorseName, StringComparison.Ordinal))
                return all[i];
        return null;
    }
    private static int CountZombiesWithin(ZombieManager manager, float radius)
    {
        var zombies = manager.GetActiveZombies();
        var center = _player.transform.position;
        var radiusSqr = radius * radius;
        var count = 0;
        for (var i = 0; i < zombies.Count; i++)
        {
            var z = zombies[i];
            if (z != null && (z.transform.position - center).sqrMagnitude <= radiusSqr)
                count++;
        }
        return count;
    }
    private static string V(Vector3 value) => value.x.ToString("F2", CultureInfo.InvariantCulture) + "," + value.y.ToString("F2", CultureInfo.InvariantCulture) + "," + value.z.ToString("F2", CultureInfo.InvariantCulture);
    private static string F(float value) => value.ToString("F2", CultureInfo.InvariantCulture);
    private static string Bool(bool value) => value ? "yes" : "no";
}
