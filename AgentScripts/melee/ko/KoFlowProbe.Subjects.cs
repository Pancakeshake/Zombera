// KoFlowProbe.Subjects.cs - p7g: the probe's own living humans. The world starts "main character only"
// (WorldStartPopulation.OnlyMainCharacter), so region survivor spawning and the pool prewarm are
// skipped and the first live run found pool=0. The real creation path is SurvivorSpawner.SpawnSingle
// (private, gated by SpawnForRegion); the probe invokes that one method on the loaded spawner, so the
// clone is the SAME Assets/Survivor.prefab the game spawns, with the spawner's own activation, variant and
// health-reset steps. If it cannot be invoked, the fallback repeats those public steps around the same
// prefab and says so. Every clone is probe-owned, parented under the probe root, and destroyed on every
// exit path (Collect/Stop/refusal/timeout/ExitingPlayMode). Unit.OnDisable unregisters it from UnitManager
// and SurvivorController.OnDisable from RuntimeGameplayAiRegistry. The population store is never touched.
//
// Avatar readiness is a bounded wait, not a sleep: UMA builds over later frames, so a subject counts as
// ready only when its animator Avatar is valid AND a skinned body mesh exists AND (when the UMA component
// is present) activeRace is set. A subject that misses the bound is notExercised with the reason; no pose
// frame is ever taken of an unbuilt avatar.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.AI;
using UnityEditor;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World.Roads;
using Zombera.World.Spawning;
using Zombera.World.Vehicles;

public static partial class KoFlowProbe
{
    // 3 scenario subjects + 1 zombie + 4 panel (tie/kill/cancel/screenshot) + 2 standing pose reserves.
    private const int RequiredSubjects = 10;
    private const int PoseReserveCount = 2;
    private const float AvatarWaitSeconds = 20f;
    private const float ArenaMargin = 3f;
    private const float RoadClearanceMeters = 8f;
    private const float SubjectSpacingMeters = 1.8f;
    private const string SurvivorPrefabPath = "Assets/Survivor.prefab";

    private sealed class SubjectRecord
    {
        public Unit Unit;
        public string Label = "<none>";
        public string Source = "world";
        public string Sex = "notAsserted";
        public string Role = "<none>";
        public string Faction = "<none>";
        public bool AvatarReady;
        public float AvatarSeconds = -1f;
        public string Error = string.Empty;
    }

    private sealed class SubjectDeath
    {
        public string Unit = "<none>";
        public string Source = "<none>";
        public string SourceType = "<none>";
        public string SourceRole = "<none>";
        public string LastDamageSource = "<none>";
        public string Phase = "<none>";
        public float At;
        public bool Expected;
    }

    private static readonly List<SubjectRecord> _subjectRecords = new List<SubjectRecord>(RequiredSubjects);
    private static readonly List<Unit> _probeSubjects = new List<Unit>(RequiredSubjects);
    private static readonly List<Unit> _poseReserve = new List<Unit>(PoseReserveCount);
    private static readonly List<SubjectDeath> _subjectDeaths = new List<SubjectDeath>(8);
    private static readonly HashSet<Unit> _watched = new HashSet<Unit>();
    private static readonly Dictionary<Unit, string> _lastDamage = new Dictionary<Unit, string>(16);
    private static SurvivorSpawner _subjectSpawner;
    private static GameObject _subjectPrefab;
    private static Vector3 _arena;
    private static bool _arenaFound, _poolRootCreated, _subjectsReady, _subjectSpawnFailed;
    private static float _subjectsDeadline, _subjectsPhaseStart;
    private static int _unexpectedDeaths, _subjectsFromWorld, _subjectsCreated;
    private static string _subjectsWhy = "not run";
    private static Unit _expectedKill;
    private static bool _expectingKill;

    /// <summary>Called once from Start: take the world's humans, then make up the shortfall.</summary>
    private static void BeginSubjects()
    {
        _phase = "subjects";
        _subjectsPhaseStart = Time.time;
        _subjectsDeadline = Time.time + AvatarWaitSeconds;
        _subjectRecords.Clear();
        _probeSubjects.Clear();
        _poseReserve.Clear();
        _subjectDeaths.Clear();
        _lastDamage.Clear();
        _subjectsFromWorld = _pool.Count;
        _arenaFound = TryFindArena(_player.transform.position, out _arena);
        if (!_arenaFound)
        {
            _subjectsWhy = "no outdoor NavMesh point on the 8..32 m rings (HomeSpawnExclusion/road clearance)";
            Gaps.Add("subjects: " + _subjectsWhy);
        }

        var needed = Mathf.Max(0, RequiredSubjects - _pool.Count);
        if (_arenaFound)
        {
            for (var i = 0; i < needed; i++) SpawnProbeSubject(i);
        }

        for (var i = 0; i < _pool.Count; i++) AddSubjectRecord(_pool[i], "world");
        for (var i = 0; i < _probeSubjects.Count; i++) { AddSubjectRecord(_probeSubjects[i], "probe"); _watched.Add(_probeSubjects[i]); }
        _subjectsWhy = "world=" + _subjectsFromWorld + " probeCreated=" + _probeSubjects.Count +
                       " required=" + RequiredSubjects + " arena=" + (_arenaFound ? "yes" : "NO") +
                       " spawn=" + (_subjectSpawnFailed ? "fallback" : "SurvivorSpawner.SpawnSingle");
        _spawned = _subjectsWhy;
        Events.Add("subjects: " + _subjectsWhy);
    }

    /// <summary>Bounded wait for the avatars; then the first three ready humans become the scenario subjects.</summary>
    private static void TickSubjects()
    {
        var ready = 0;
        var pending = 0;
        for (var i = 0; i < _probeSubjects.Count; i++)
        {
            var unit = _probeSubjects[i];
            if (unit == null || !unit.IsAlive) continue;
            var record = RecordOf(unit);
            if (record != null && record.AvatarReady) { ready++; continue; }
            if (!AvatarReady(unit))
            {
                pending++;
                continue;
            }
            if (record != null)
            {
                record.AvatarReady = true;
                record.AvatarSeconds = Time.time - _subjectsPhaseStart;
            }
            ready++;
        }
        if (pending > 0 && Time.time < _subjectsDeadline) return;
        if (pending > 0)
        {
            for (var i = 0; i < _probeSubjects.Count; i++)
            {
                var record = RecordOf(_probeSubjects[i]);
                if (record == null || record.AvatarReady) continue;
                record.Error = "avatar not ready inside the " + F(AvatarWaitSeconds) + " s bound";
                record.AvatarReady = false;
                Gaps.Add("subject " + record.Label + ": " + record.Error);
            }
        }

        for (var i = 0; i < _probeSubjects.Count; i++)
        {
            var unit = _probeSubjects[i];
            if (unit == null || !unit.IsAlive || _pool.Contains(unit)) continue;
            var record = RecordOf(unit);
            if (record != null && record.AvatarReady) _pool.Add(unit);
        }
        _pool.RemoveAll(unit => unit == null || !unit.IsAlive || RecordOf(unit) == null || !RecordOf(unit).AvatarReady);
        _survivor = TakeSubject();
        _second = TakeSubject();
        _third = TakeSubject();
        while (_pool.Count > 0 && _poseReserve.Count < PoseReserveCount)
        {
            var reserve = _pool[_pool.Count - 1];
            _pool.RemoveAt(_pool.Count - 1);
            if (reserve != null && reserve.IsAlive) { _poseReserve.Add(reserve); _watched.Add(reserve); }
        }
        _subjectsReady = true;
        _subjectsWhy += " avatarReady=" + ready + " notReady=" + pending + " taking=" +
                        (NameOf(_survivor) + "/" + NameOf(_second) + "/" + NameOf(_third)) +
                        " poseReserve=" + _poseReserve.Count + " poolLeft=" + _pool.Count;
        Events.Add("subjects ready: " + _subjectsWhy);
        _phase = "select";
        _next = Time.time + 0.2f;
    }

    private static void AddSubjectRecord(Unit unit, string source)
    {
        if (unit == null) return;
        _subjectRecords.Add(new SubjectRecord
        {
            Unit = unit,
            Label = unit.name,
            Source = source,
            Sex = SexOf(unit),
            Role = unit.Role.ToString(),
            Faction = unit.Faction.ToString()
        });
    }

    private static SubjectRecord RecordOf(Unit unit)
    {
        if (unit == null) return null;
        for (var i = 0; i < _subjectRecords.Count; i++)
            if (_subjectRecords[i].Unit == unit) return _subjectRecords[i];
        return null;
    }

    /// <summary>
    ///     The one real creation method on the loaded spawner. The private method is the game's own
    ///     activation/variant/health-reset path; the fallback repeats its public steps on the same prefab.
    /// </summary>
    private static void SpawnProbeSubject(int index)
    {
        var position = ArenaPoint(index);
        var spawner = _subjectSpawner != null ? _subjectSpawner : UnityEngine.Object.FindFirstObjectByType<SurvivorSpawner>();
        if (spawner != null)
        {
            if (_subjectSpawner == null)
            {
                _subjectSpawner = spawner;
                _poolRootCreated = spawner.transform.Find("SurvivorPool") == null;
            }
            var method = typeof(SurvivorSpawner).GetMethod("SpawnSingle",
                BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Vector3) }, null);
            if (method != null)
            {
                try
                {
                    var survivor = method.Invoke(spawner, new object[] { position }) as SurvivorController;
                    if (survivor != null && survivor.gameObject != null)
                    {
                        AdoptProbeSubject(survivor.gameObject, position, "SurvivorSpawner.SpawnSingle");
                        return;
                    }
                }
                catch (TargetInvocationException) { /* fall through to the public-step fallback */ }
                catch (ArgumentException) { /* fall through */ }
            }
        }
        _subjectSpawnFailed = true;
        SpawnProbeSubjectFallback(position);
    }

    private static void SpawnProbeSubjectFallback(Vector3 position)
    {
        if (_subjectPrefab == null) _subjectPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SurvivorPrefabPath);
        if (_subjectPrefab == null)
        {
            Errors.Add("subjects: " + SurvivorPrefabPath + " not found; cannot create a probe subject");
            return;
        }
        var root = _root != null ? _root.transform : null;
        var unitObject = UnityEngine.Object.Instantiate(_subjectPrefab, position, Quaternion.identity, root);
        unitObject.SetActive(false);
        var controller = unitObject.GetComponent<UnitController>();
        if (controller != null) controller.HoldAgentBeforeActivation();
        unitObject.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
        unitObject.SetActive(true);
        if (controller != null) controller.ConfirmAgentHoldAfterActivation();
        var variant = unitObject.GetComponent<NpcAppearanceVariantSpawner>();
        if (variant == null) variant = unitObject.AddComponent<NpcAppearanceVariantSpawner>();
        variant.ApplyRandomAppearanceNow(true);
        unitObject.GetComponent<UnitHealth>()?.ResetHealthToMax();
        AdoptProbeSubject(unitObject, position, "Instantiate(Survivor.prefab)+public steps");
    }

    private static void AdoptProbeSubject(GameObject unitObject, Vector3 position, string path)
    {
        var unit = unitObject.GetComponent<Unit>();
        if (unit == null) { UnityEngine.Object.Destroy(unitObject); return; }
        unitObject.transform.SetParent(_root != null ? _root.transform : null, true);
        WarpSubject(unit, position);
        _probeSubjects.Add(unit);
        _subjectsCreated++;
        Events.Add("subject " + _subjectsCreated + " created via " + path + " at " + F(position.x) + "," + F(position.z));
    }

    /// <summary>Warps onto the NavMesh without fighting an enabled agent.</summary>
    private static void WarpSubject(Unit unit, Vector3 position)
    {
        if (unit == null) return;
        if (!NavMesh.SamplePosition(position, out var hit, 2f, NavMesh.AllAreas)) hit.position = position;
        var agent = unit.GetComponent<NavMeshAgent>();
        if (agent != null && agent.enabled)
        {
            if (agent.isOnNavMesh) { agent.Warp(hit.position); return; }
            agent.enabled = false;
            unit.transform.position = hit.position;
            agent.enabled = true;
            return;
        }
        unit.transform.position = hit.position;
    }

    /// <summary>8..32 m rings around the player, outdoor NavMesh, outside the owned house and off a road.</summary>
    private static bool TryFindArena(Vector3 origin, out Vector3 arena)
    {
        var roads = UnityEngine.Object.FindFirstObjectByType<RoadGameplayService>();
        for (var ring = 0; ring < 6; ring++)
        {
            var radius = 8f + ring * 4.8f;
            for (var bearing = 0; bearing < 12; bearing++)
            {
                var angle = (Mathf.PI * 2f / 12f) * bearing;
                var candidate = origin + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                if (!NavMesh.SamplePosition(candidate, out var hit, 2f, NavMesh.AllAreas)) continue;
                if (HomeSpawnExclusion.IsExcluded(hit.position, ArenaMargin)) continue;
                if (roads != null && roads.TryGetNearestRoadSample(hit.position, RoadClearanceMeters, out _)) continue;
                arena = hit.position;
                return true;
            }
        }
        arena = origin;
        return false;
    }

    private static Vector3 ArenaPoint(int index)
    {
        var row = index / 4;
        var column = index % 4;
        var offset = new Vector3((column - 1.5f) * SubjectSpacingMeters, 0f, (row - 0.5f) * SubjectSpacingMeters);
        var wanted = _arena + offset;
        return NavMesh.SamplePosition(wanted, out var hit, 2f, NavMesh.AllAreas) ? hit.position : wanted;
    }

    /// <summary>Valid animator Avatar + a real skinned body + (when present) a UMA activeRace.</summary>
    private static bool AvatarReady(Unit unit)
    {
        if (unit == null) return false;
        var animator = unit.GetComponentInChildren<Animator>();
        if (animator == null || animator.avatar == null || !animator.avatar.isValid) return false;
        var skinned = unit.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var hasBody = false;
        for (var i = 0; i < skinned.Length; i++)
            if (skinned[i] != null && skinned[i].sharedMesh != null && skinned[i].sharedMesh.vertexCount > 0) { hasBody = true; break; }
        if (!hasBody) return false;
        var components = unit.GetComponentsInChildren<Component>(true);
        for (var i = 0; i < components.Length; i++)
        {
            var component = components[i];
            if (component == null || component.GetType().Name != "DynamicCharacterAvatar") continue;
            var race = component.GetType().GetProperty("activeRace", BindingFlags.Public | BindingFlags.Instance)?.GetValue(component);
            return race != null;
        }
        return true; // no UMA component: the animator+mesh test above is the whole bound
    }

    /// <summary>UnitDamagedEvent: remember the last source for a subject, so a death names a source.</summary>
    private static void OnSubjectDamaged(UnitDamagedEvent e)
    {
        var unit = e.UnitObject != null ? e.UnitObject.GetComponent<Unit>() : null;
        if (unit == null || !_watched.Contains(unit)) return;
        var source = e.DamageSource != null ? e.DamageSource.name : "<none>";
        _lastDamage[unit] = source + " (" + SourceType(e.DamageSource) + ")";
    }

    private static void OnSubjectDeath(UnitDeathEvent e)
    {
        var unit = e.UnitObject != null ? e.UnitObject.GetComponent<Unit>() : null;
        if (unit == null || !_watched.Contains(unit)) return;
        var expected = _expectingKill && _expectedKill != null && e.UnitObject == _expectedKill.gameObject;
        var death = new SubjectDeath
        {
            Unit = unit.name,
            Source = e.DamageSource != null ? e.DamageSource.name : "<none>",
            SourceType = SourceType(e.DamageSource),
            SourceRole = SourceRole(e.DamageSource),
            LastDamageSource = _lastDamage.TryGetValue(unit, out var last) ? last : "<none recorded>",
            Phase = _phase,
            At = Time.time,
            Expected = expected
        };
        _subjectDeaths.Add(death);
        Events.Add("subject death " + death.Unit + " expected=" + Bool(expected) + " source=" + death.Source +
                   " type=" + death.SourceType + " phase=" + death.Phase);
        if (expected) return;
        _unexpectedDeaths++;
        _inconclusive = true;
        Gaps.Add("unexpected death: subject " + death.Unit + " died from " + death.Source + " (" + death.SourceType +
                 ") during " + death.Phase + "; that scenario is inconclusive, not a kill result");
        if (_panel != null && string.Equals(_panel.Status, "running", StringComparison.Ordinal))
        {
            _panel.Status = "inconclusive";
            _panel.Why = "subject died unexpectedly from " + death.Source + " during " + death.Phase;
        }
    }

    private static string SourceType(GameObject source)
    {
        if (source == null) return "<none>";
        if (source.GetComponent<DrivableVehicle>() != null) return "DrivableVehicle";
        if (source.GetComponent<Unit>() != null) return "Unit";
        if (source.GetComponent<Projectile>() != null) return "Projectile";
        return source.GetType().Name;
    }

    private static string SourceRole(GameObject source)
    {
        var unit = source != null ? source.GetComponent<Unit>() : null;
        return unit != null ? unit.Role + "/" + unit.Faction : "<none>";
    }

    private static bool IsTiedUnit(Unit unit)
    {
        if (unit == null) return false;
        var restraint = GetRestraint(unit);
        return restraint != null && GetBool(restraint, "IsTied");
    }

    private static void MarkExpectedKill(Unit target)    {
        _expectedKill = target;
        _expectingKill = true;
    }

    private static void ClearExpectedKill()
    {
        _expectingKill = false;
        _expectedKill = null;
    }

    /// <summary>Destroys every probe clone (world units are never in this list) and the pool root it made.</summary>
    /// <summary>
    ///     P7i: end any encounter the player or the three scenario subjects are in, every tick. The KO, tie,
    ///     free and kill path is the direct TryResolveMeleeTakedown call, so this cannot change what the
    ///     scenarios measure. The zombie scenario's own subject is deliberately excluded: the zombie must be
    ///     free to open and swing there.
    /// </summary>
    private static void EndPlayerAndSubjectEncounters()
    {
        if (_manager == null) return;
        if (_player != null) _manager.TryDisengageUnit(_player, "p7-probe-auto-gate");
        if (_survivor != null) _manager.TryDisengageUnit(_survivor, "p7-probe-auto-gate");
        if (_second != null) _manager.TryDisengageUnit(_second, "p7-probe-auto-gate");
        if (_third != null) _manager.TryDisengageUnit(_third, "p7-probe-auto-gate");
    }

    /// <summary>Test-only: keeps every watched subject above 35%; counted, never revives.</summary>
    private static void KeepSubjectsAlive()
    {
        foreach (var unit in _watched)
        {
            if (unit == null || unit == _player || unit.Health == null || unit.Health.IsDead) continue;
            var max = Mathf.Max(1f, unit.Health.MaxHealth);
            if (unit.Health.CurrentHealth / max >= 0.35f) continue;
            unit.Health.ResetHealthToMax();
            _subjectHeals++;
            _heals++;
        }
    }

    /// <summary>
    ///     P7i: a scenario subject that died before its scenario is replaced from the pool, or by a fresh
    ///     SurvivorSpawner.SpawnSingle subject. The replacement is recorded and every later scenario keeps
    ///     running; a death during a scenario is reported as that scenario's inconclusive cause.
    /// </summary>
    private static bool EnsureScenarioSubject(ref Unit field, string label)
    {
        if (field != null && field.IsAlive) return true;
        // Only a field that WAS assigned and is now dead is a death/replacement. A subject not yet
        // assigned for this phase is neither, so it must not inflate replacements or claim "died early".
        var dead = field != null && !field.IsAlive ? field : null;
        var replacement = TakeSubject();
        if (replacement == null)
        {
            SpawnProbeSubject(_probeSubjects.Count);
            if (_probeSubjects.Count > 0)
            {
                replacement = _probeSubjects[_probeSubjects.Count - 1];
                if (replacement != null)
                {
                    if (!_watched.Contains(replacement)) _watched.Add(replacement);
                    if (RecordOf(replacement) == null) AddSubjectRecord(replacement, "probe-replacement");
                }
            }
        }
        if (replacement == null || !replacement.IsAlive)
        {
            Gaps.Add(label + ": no live subject and no replacement could be created");
            return false;
        }
        field = replacement;
        if (dead == null)
        {
            Events.Add(label + " subject assigned (" + replacement.name + ")");
            return true;
        }
        _subjectReplacements++;
        Events.Add(label + " subject replaced (" + dead.name + " -> " + replacement.name + ")");
        Gaps.Add(label + ": subject died early and was replaced; " + dead.name + " -> " + replacement.name);
        return true;
    }

    /// <summary>Destroys every probe clone (world units are never in this list) and the pool root it made.</summary>
    private static void ReleaseSubjects()
    {
        for (var i = 0; i < _probeSubjects.Count; i++)
        {
            var unit = _probeSubjects[i];
            if (unit != null) UnityEngine.Object.DestroyImmediate(unit.gameObject);
        }
        _probeSubjects.Clear();
        _poseReserve.Clear();
        _subjectRecords.Clear();
        _watched.Clear();
        if (_subjectSpawner != null && _poolRootCreated)
        {
            var pool = _subjectSpawner.transform.Find("SurvivorPool");
            if (pool != null && pool.childCount == 0) UnityEngine.Object.Destroy(pool.gameObject);
        }
        _subjectSpawner = null;
        _poolRootCreated = false;
        _subjectsReady = false;
        _subjectsCreated = 0;
    }

    private static void SubjectsJson(System.Text.StringBuilder json)
    {
        json.AppendLine("  \"subjects\": { \"why\": \"" + Escape(_subjectsWhy) + "\", \"required\": " + RequiredSubjects +
                        ", \"fromWorld\": " + _subjectsFromWorld + ", \"created\": " + _subjectsCreated +
                        ", \"unexpectedDeaths\": " + _unexpectedDeaths + ", \"replacements\": " + _subjectReplacements +
                        ", \"heals\": " + _subjectHeals +
                        ", \"playerAutoCombat\": { \"found\": " + _playerAutoCombatFound +
                        ", \"disabled\": " + _playerAutoCombatDisabled +
                        ", \"restored\": " + AutoCombatCount("restored") +
                        ", \"mismatch\": " + AutoCombatCount("mismatch") +
                        ", \"destroyed\": " + AutoCombatCount("destroyed") +
                        ", \"missing\": " + AutoCombatCount("missing") +
                        ", \"readBack\": " + Bool(_playerAutoCombatReadBackDone) +
                        ", \"safetyGate\": " + Bool(PlayerAutoCombatGatePassed()) +
                        ", \"off\": " + Bool(_playerAutoCombatOff) + ", \"wasOff\": " + Bool(_playerAutoCombatWasOff) +
                        ", \"components\": [");
        for (var i = 0; i < _playerAutoCombatReadbacks.Count; i++)
        {
            var c = _playerAutoCombatReadbacks[i];
            json.Append("      { \"component\": \"" + Escape(c.Component) + "\", \"instanceId\": " + c.InstanceId +
                        ", \"enabledBefore\": \"" + c.EnabledBefore + "\", \"enabledAfter\": \"" + c.EnabledAfter +
                        "\", \"disabledByProbe\": " + Bool(c.DisabledByProbe) + ", \"state\": \"" + c.State + "\" }" +
                        (i < _playerAutoCombatReadbacks.Count - 1 ? "," : ""));
            json.AppendLine();
        }
        // `] }` closes the components array AND playerAutoCombat; both are inside `subjects`, which the
        // final `] },` closes after `deaths`. (p6's fault was the opposite: it opened attackerDeaths
        // BEFORE these object members, so they landed inside that array.)
        json.AppendLine("    ] }" +
                        ", \"autoEngageRestored\": " + _autoEngageRestored +
                        ", \"autoEngage\": { \"before\": " + F(float.IsNaN(_autoEngageBefore) ? -1f : _autoEngageBefore) +
                        ", \"after\": " + F(float.IsNaN(_autoEngageAfter) ? -1f : _autoEngageAfter) +
                        ", \"readBack\": " + Bool(_autoEngageObserved) +
                        ", \"restored\": " + Bool(_autoEngageObserved && Mathf.Abs(_autoEngageBefore - _autoEngageAfter) < 0.0001f) + " }" +
                        ", \"arena\": \"" +
                        (_arenaFound ? "outdoor NavMesh, " + F(RoadClearanceMeters) + " m road clearance" : "NOT FOUND") +
                        "\", \"list\": [");
        for (var i = 0; i < _subjectRecords.Count; i++)
        {
            var r = _subjectRecords[i];
            json.AppendLine("    { \"label\": \"" + Escape(r.Label) + "\", \"source\": \"" + Escape(r.Source) +
                            "\", \"sex\": \"" + Escape(r.Sex) + "\", \"role\": \"" + Escape(r.Role) +
                            "\", \"faction\": \"" + Escape(r.Faction) + "\", \"avatarReady\": " + Bool(r.AvatarReady) +
                            ", \"avatarSeconds\": " + F(r.AvatarSeconds) + ", \"error\": \"" + Escape(r.Error) + "\" }" +
                            (i < _subjectRecords.Count - 1 ? "," : ""));
        }
        json.AppendLine("  ], \"deaths\": [");
        for (var i = 0; i < _subjectDeaths.Count; i++)
        {
            var d = _subjectDeaths[i];
            json.AppendLine("    { \"unit\": \"" + Escape(d.Unit) + "\", \"source\": \"" + Escape(d.Source) +
                            "\", \"sourceType\": \"" + Escape(d.SourceType) + "\", \"sourceRole\": \"" + Escape(d.SourceRole) +
                            "\", \"lastDamageSource\": \"" + Escape(d.LastDamageSource) + "\", \"phase\": \"" + Escape(d.Phase) +
                            "\", \"expected\": " + Bool(d.Expected) + " }" + (i < _subjectDeaths.Count - 1 ? "," : ""));
        }
        json.AppendLine("  ] },");
    }
}
