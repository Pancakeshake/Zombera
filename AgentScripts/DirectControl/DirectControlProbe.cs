// Play-mode probe for direct control: Status / SelectOne / TeleportNearZombie / synthetic Drive-Block-Dodge-Attack / Log.
// New types are resolved by name (reflection) so it compiles before T1/T3 land; every entry is one short call.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Systems;

namespace AgentScripts
{
    /// <summary>
    ///     Play-mode probe for direct control. Each public entry point is one <c>run_script</c> call and returns in
    ///     milliseconds - no waiting loops, and no state kept in this assembly (each call recompiles), so the only
    ///     cross-call state is <c>DirectControlSyntheticInput</c>'s own fields.
    /// </summary>
    public static class DirectControlProbe
    {
        private const string RegistryTypeName = "Zombera.Characters.DirectControl.DirectControlRegistry";
        private const string DefenseTypeName = "Zombera.Characters.DirectControl.UnitDirectDefense";
        private const string SyntheticTypeName = "Zombera.World.Input.DirectControlSyntheticInput";
        private const string LogRelative = "artifacts/direct-control/play/probe-log.txt";
        private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        // ------------------------------------------------------------- entries

        public static string Status() => BuildStatus().TrimEnd();

        public static string Log()
        {
            var line = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + OneLineStatus();
            try
            {
                Directory.CreateDirectory(ProjectPath("artifacts/direct-control/play"));
                File.AppendAllText(ProjectPath(LogRelative), line + Environment.NewLine);
                return $"appended -> {LogRelative}" + Environment.NewLine + line;
            }
            catch (Exception exception)
            {
                return $"[FAIL] could not append {LogRelative}: {exception.Message}" + Environment.NewLine + line;
            }
        }

        public static string SelectOne()
        {
            var refusal = RequirePlayMode();
            if (refusal != null) return refusal;
            var manager = ResolveSquadManager();
            if (manager == null) return "[FAIL] no SquadManager in the loaded scene";

            var member = PickSingleMember(manager);
            if (member == null) return $"[FAIL] no alive squad member in the roster (members={manager.SquadMembers.Count})";
            manager.SetSelectedMembers(new List<SquadMember>(1) { member });
            return $"selected 1/{manager.SquadMembers.Count}: '{Describe(member)}' (selected now={manager.SelectedMembers.Count})";
        }

        public static string DriveForward() => SetSynthetic("DriveForward: Enabled=true Move=(0,1) forward",
            ("Enabled", true), ("Move", new Vector2(0f, 1f)));

        public static string DriveStop() => SetSynthetic("DriveStop: Enabled=false Move=(0,0)",
            ("Enabled", false), ("Move", Vector2.zero));

        public static string BlockOn() => SetSynthetic("BlockOn: Enabled=true BlockHeld=true",
            ("Enabled", true), ("BlockHeld", true));

        public static string BlockOff() => SetSynthetic("BlockOff: Enabled=true BlockHeld=false",
            ("Enabled", true), ("BlockHeld", false));

        public static string Dodge() => SetSynthetic("Dodge: Enabled=true DodgeRequested=true (consumed once)",
            ("Enabled", true), ("DodgeRequested", true));

        public static string Attack() => SetSynthetic("Attack: Enabled=true AttackRequested=true (consumed once)",
            ("Enabled", true), ("AttackRequested", true));

        /// <summary>Deterministic aim: the synthetic aim point sits on the nearest zombie instead of the OS cursor.</summary>
        public static string AimAtNearestZombie()
        {
            var refusal = RequirePlayMode();
            if (refusal != null) return refusal;
            var unit = ResolveControlledUnit(ResolveSquadManager());
            if (unit == null) return "[FAIL] no controlled unit: select one and enter direct control first (SelectOne)";

            var zombie = FindNearestZombie(unit.transform.position, out var distance);
            if (zombie == null) return "[FAIL] no alive zombie unit found";

            var aimPoint = zombie.transform.position;
            return SetSynthetic($"AimAtNearestZombie: Enabled=true AimOverride=true AimPoint={Format(aimPoint)} " +
                                $"('{zombie.name}', {distance:F2} m)",
                ("Enabled", true), ("AimOverride", true), ("AimPoint", aimPoint));
        }

        public static string TeleportNearZombie()
        {
            var refusal = RequirePlayMode();
            if (refusal != null) return refusal;
            var unit = ResolveControlledUnit(ResolveSquadManager());
            if (unit == null) return "[FAIL] no controlled unit: select one and enter direct control first (SelectOne)";

            var zombie = FindNearestZombie(unit.transform.position, out var distance);
            if (zombie == null) return "[FAIL] no alive zombie unit found";
            var agent = unit.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent == null) return $"[FAIL] controlled unit '{unit.name}' has no NavMeshAgent";

            var target = zombie.transform.position;
            var warpPosition = ResolveWarpPosition(unit.transform.position, target);
            if (UnityEngine.AI.NavMesh.SamplePosition(warpPosition, out var hit, 2f, UnityEngine.AI.NavMesh.AllAreas))
                warpPosition = hit.position;
            if (!agent.Warp(warpPosition)) return $"[FAIL] NavMeshAgent.Warp rejected {Format(warpPosition)} for '{unit.name}'";

            var facing = target - warpPosition;
            facing.y = 0f;
            if (facing.sqrMagnitude > 0.0001f) unit.transform.rotation = Quaternion.LookRotation(facing.normalized, Vector3.up);
            return $"warped '{unit.name}' to {Format(unit.transform.position)} - {Vector3.Distance(unit.transform.position, target):F2} m " +
                   $"from '{zombie.name}' (was {distance:F2} m), facing it";
        }

        // -------------------------------------------------------------- status

        private static string BuildStatus()
        {
            var sb = new StringBuilder(1024);
            sb.AppendLine($"[play] playing={Application.isPlaying} scene='{SceneManager.GetActiveScene().name}' frame={Time.frameCount}");
            var manager = ResolveSquadManager();
            AppendSelection(sb, manager);
            var unit = ResolveControlledUnit(manager);
            AppendRegistry(sb);
            if (unit == null)
            {
                sb.AppendLine("[unit] controlled=<none>");
                sb.AppendLine("[zombie] nearest=<none>");
                return sb.ToString();
            }

            AppendUnit(sb, unit);
            AppendNav(sb, unit);
            AppendDefense(sb, unit);
            AppendStamina(sb, unit);
            AppendAnimator(sb, unit);
            AppendNearestZombie(sb, unit);
            return sb.ToString();
        }

        private static void AppendSelection(StringBuilder sb, SquadManager manager)
        {
            if (manager == null) { sb.AppendLine("[squad] <none>"); return; }
            var selected = manager.SelectedMembers;
            var names = new List<string>(selected.Count);
            foreach (var member in selected) names.Add(Describe(member));
            sb.AppendLine($"[squad] members={manager.SquadMembers.Count} selected={selected.Count} [{string.Join(", ", names)}]");
        }

        private static void AppendRegistry(StringBuilder sb)
        {
            var type = FindType(RegistryTypeName);
            if (type == null) { sb.AppendLine($"[registry] absent: type '{RegistryTypeName}' not in any loaded assembly"); return; }
            var current = ReadStaticMember(type, "Current") as Unit;
            sb.AppendLine($"[registry] found HasActive={Describe(ReadStaticBool(type, "HasActive"))} " +
                          $"Current={(current != null ? "'" + current.name + "'" : "<null>")}");
        }

        private static void AppendUnit(StringBuilder sb, Unit unit)
        {
            var controller = unit.Controller;
            sb.AppendLine($"[unit] '{unit.name}' role={unit.Role} id={unit.UnitId} pos={Format(unit.transform.position)} " +
                          $"agentVel={Format(controller != null ? controller.WorldVelocity : Vector3.zero)} " +
                          $"isDirectDriving={Describe(ReadBoolMember(controller, "IsDirectDriving"))}");
            var health = unit.Health;
            if (health == null) { sb.AppendLine("[health] <none>"); return; }
            sb.AppendLine($"[health] {health.CurrentHealth:F1}/{health.MaxHealth:F1} dead={health.IsDead} " +
                          $"meleeMultiplier={health.GetDamageMultiplier(DamageType.Melee):F3}");
        }

        private static void AppendNav(StringBuilder sb, Unit unit)
        {
            var agent = unit.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent == null || !agent.enabled) { sb.AppendLine("[nav] <no agent>"); return; }
            sb.Append($"[nav] onNavMesh={agent.isOnNavMesh} isOnOffMeshLink={agent.isOnOffMeshLink} " +
                      $"hasPath={agent.hasPath} pathPending={agent.pathPending} pathStatus={agent.pathStatus} " +
                      $"isStopped={StoppedValue(agent)} remaining={RemainingValue(agent)} dest={Format(agent.destination)} " +
                      $"agentVelRaw={Format(agent.velocity)} desiredVel={Format(agent.desiredVelocity)}");
            AppendNavLink(sb, agent);
            AppendNavTraversal(sb, unit);
            AppendNavPosition(sb, agent, unit);
            sb.AppendLine($" t={Time.time:F2} frame={Time.frameCount}");
        }

        private static void AppendNavLink(StringBuilder sb, UnityEngine.AI.NavMeshAgent agent)
        {
            if (!agent.isOnOffMeshLink) return;
            var link = agent.currentOffMeshLinkData;
            var owner = agent.navMeshOwner as UnityEngine.Object;
            sb.Append($" link.valid={link.valid} link.start={Format(link.startPos)} link.end={Format(link.endPos)} " +
                      $"link.owner='{(owner != null ? owner.name : "<null>")}' " +
                      $"link.type={link.linkType} link.len={Vector3.Distance(link.startPos, link.endPos):F2}");
        }

        private static void AppendNavPosition(StringBuilder sb, UnityEngine.AI.NavMeshAgent agent, Unit unit)
        {
            var position = unit.transform.position;
            var seamDist = SeamDistance(position, out var seamAxis);
            sb.Append($" pos={Format(position)} nextPos={Format(agent.nextPosition)} " +
                      $"seamDist={seamDist:F2} seamAxis={seamAxis}");
        }

        /// <summary>
        ///     Planar distance from <paramref name="position" /> to the nearest 1000 m world seam line
        ///     (x = k*1000 or z = k*1000), and the quantised axis that line belongs to.
        /// </summary>
        private static float SeamDistance(Vector3 position, out char axis)
        {
            var dx = Mathf.Abs(position.x - Mathf.Round(position.x / 1000f) * 1000f);
            var dz = Mathf.Abs(position.z - Mathf.Round(position.z / 1000f) * 1000f);
            var xIsCloser = dx <= dz;
            axis = xIsCloser ? 'x' : 'z';
            return xIsCloser ? dx : dz;
        }

        private static void AppendNavTraversal(StringBuilder sb, Unit unit)
        {
            var controller = unit.Controller;
            if (controller == null) { sb.Append(" omlActive=absent omlVel=absent"); return; }
            var type = controller.GetType();
            var activeField = FindPrivateField(type, "_offMeshLinkTraversalActive");
            var velocityField = FindPrivateField(type, "_offMeshLinkTraversalVelocity");
            sb.Append($" omlActive={BoolFieldText(activeField, controller)} omlVel={VectorFieldText(velocityField, controller)}");
        }

        private static string StoppedValue(UnityEngine.AI.NavMeshAgent agent) =>
            agent.isOnNavMesh ? agent.isStopped.ToString() : "n/a";

        private static string RemainingValue(UnityEngine.AI.NavMeshAgent agent) =>
            agent.hasPath ? agent.remainingDistance.ToString("F2") : "n/a";

        private static FieldInfo FindPrivateField(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            for (var current = type; current != null; current = current.BaseType)
            {
                var field = current.GetField(name, flags);
                if (field != null) return field;
            }

            return null;
        }

        private static string BoolFieldText(FieldInfo field, object target)
        {
            if (field == null) return "absent";
            return field.GetValue(target) is bool value ? value.ToString() : "absent";
        }

        private static string VectorFieldText(FieldInfo field, object target)
        {
            if (field == null) return "absent";
            return field.GetValue(target) is Vector3 value ? Format(value) : "absent";
        }

        private static void AppendDefense(StringBuilder sb, Unit unit)
        {
            var type = FindType(DefenseTypeName);
            if (type == null) { sb.AppendLine($"[defense] absent: type '{DefenseTypeName}' not in any loaded assembly"); return; }
            var defense = unit.GetComponent(type);
            if (defense == null) { sb.AppendLine($"[defense] no {DefenseTypeName} on '{unit.name}'"); return; }
            sb.AppendLine($"[defense] IsBlocking={Describe(ReadBoolMember(defense, "IsBlocking"))} " +
                          $"IsDodging={Describe(ReadBoolMember(defense, "IsDodging"))} " +
                          $"IsInvulnerable={Describe(ReadBoolMember(defense, "IsInvulnerable"))}");
        }

        private static void AppendStamina(StringBuilder sb, Unit unit)
        {
            var stats = unit.Stats;
            if (stats == null) { sb.AppendLine("[stamina] <no stats>"); return; }
            sb.AppendLine($"[stamina] cur={stats.Stamina:F2} max={stats.MaxStamina:F2} t={Time.time:F2}");
        }

        private static void AppendAnimator(StringBuilder sb, Unit unit)
        {
            var animator = unit.GetComponentInChildren<Animator>(true);
            if (animator == null) { sb.AppendLine("[animator] <none>"); return; }
            var info = animator.GetCurrentAnimatorStateInfo(0);
            var clips = animator.GetCurrentAnimatorClipInfo(0);
            var clip = clips.Length > 0 && clips[0].clip != null ? clips[0].clip.name : "<none>";
            sb.AppendLine($"[animator] layer0 shortNameHash={info.shortNameHash} state='{ResolveStateName(animator, info.shortNameHash)}' " +
                          $"clip='{clip}' normalizedTime={info.normalizedTime:F2}");
        }

        private static void AppendNearestZombie(StringBuilder sb, Unit from)
        {
            var zombie = FindNearestZombie(from.transform.position, out var distance);
            if (zombie == null) { sb.AppendLine("[zombie] nearest=<none>"); return; }
            var health = zombie.Health;
            var healthText = health == null ? "<none>" : $"{health.CurrentHealth:F1}/{health.MaxHealth:F1} dead={health.IsDead}";
            sb.AppendLine($"[zombie] nearest='{zombie.name}' dist={distance:F2}m health={healthText}");
        }

        // ------------------------------------------------------------- resolve

        private static Unit ResolveControlledUnit(SquadManager manager)
        {
            var registry = FindType(RegistryTypeName);
            if (registry != null && ReadStaticBool(registry, "HasActive") == true &&
                ReadStaticMember(registry, "Current") is Unit current && current != null) return current;
            if (manager == null) return null;
            var selected = manager.SelectedMembers;
            return selected.Count == 1 && selected[0] != null ? selected[0].Unit : null;
        }

        private static SquadManager ResolveSquadManager()
        {
            if (SquadManager.HasInstance) return SquadManager.Instance;
            return UnityEngine.Object.FindFirstObjectByType<SquadManager>(FindObjectsInactive.Include);
        }

        private static SquadMember PickSingleMember(SquadManager manager)
        {
            SquadMember fallback = null;
            foreach (var member in manager.SquadMembers)
            {
                if (member == null || member.Unit == null || member.UnitHealth == null || member.UnitHealth.IsDead) continue;
                if (member.Unit.Role == UnitRole.Player) return member;
                fallback ??= member;
            }

            return fallback;
        }

        private static Unit FindNearestZombie(Vector3 from, out float distance)
        {
            distance = float.PositiveInfinity;
            Unit nearest = null;
            foreach (var unit in CollectUnits(UnitRole.Zombie))
            {
                if (unit == null || !unit.IsAlive) continue;
                var candidate = Vector3.Distance(from, unit.transform.position);
                if (candidate >= distance) continue;
                distance = candidate;
                nearest = unit;
            }

            if (nearest == null) distance = 0f;
            return nearest;
        }

        private static List<Unit> CollectUnits(UnitRole role)
        {
            var buffer = new List<Unit>(64);
            if (UnitManager.HasInstance) { UnitManager.Instance.GetUnitsByRole(role, buffer); return buffer; }
            foreach (var unit in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (unit != null && unit.Role == role) buffer.Add(unit);
            return buffer;
        }

        private static Vector3 ResolveWarpPosition(Vector3 unitPosition, Vector3 zombiePosition)
        {
            var fromZombie = unitPosition - zombiePosition;
            fromZombie.y = 0f;
            if (fromZombie.sqrMagnitude < 0.0001f) return zombiePosition - Vector3.forward * 1.5f;
            return zombiePosition + fromZombie.normalized * 1.5f;
        }

        private static string ResolveStateName(Animator animator, int shortNameHash)
        {
            var controller = animator.runtimeAnimatorController;
            if (controller is AnimatorOverrideController over) controller = over.runtimeAnimatorController;
            if (controller is not AnimatorController animatorController) return "<unresolved>";
            foreach (var layer in animatorController.layers)
            {
                var name = ResolveStateName(layer.stateMachine, shortNameHash);
                if (name != null) return name;
            }

            return "<unresolved>";
        }

        private static string ResolveStateName(AnimatorStateMachine stateMachine, int shortNameHash)
        {
            if (stateMachine == null) return null;
            foreach (var child in stateMachine.states)
                if (child.state != null && child.state.nameHash == shortNameHash) return child.state.name;
            foreach (var sub in stateMachine.stateMachines)
            {
                var name = ResolveStateName(sub.stateMachine, shortNameHash);
                if (name != null) return name;
            }

            return null;
        }

        // ---------------------------------------------------------- synthetic

        private static string SetSynthetic(string summary, params (string Field, object Value)[] fields)
        {
            var refusal = RequirePlayMode();
            if (refusal != null) return refusal;
            var type = FindType(SyntheticTypeName);
            if (type == null) return $"[FAIL] type '{SyntheticTypeName}' not in any loaded assembly (T3 not compiled in?)";
            foreach (var (field, value) in fields)
            {
                var info = type.GetField(field, StaticFlags);
                if (info == null) return $"[FAIL] field '{field}' not found on {SyntheticTypeName}";
                info.SetValue(null, value);
            }

            return "synthetic " + summary;
        }

        private static string RequirePlayMode() => Application.isPlaying ? null : "[FAIL] not in play mode";

        private static string Describe(SquadMember member)
        {
            if (member == null) return "<null>";
            var unit = member.Unit;
            return unit != null ? $"{unit.name}({unit.Role})" : member.name;
        }

        private static string Describe(bool? value) => value.HasValue ? value.Value.ToString() : "?";

        private static string Format(Vector3 value) => value.ToString("F2");

        private static string OneLineStatus() => BuildStatus().Replace("\r", " ").Replace("\n", " | ").Trim();

        private static string ProjectPath(string relative)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        }

        // --------------------------------------------------------- reflection

        private static Type FindType(string fullName)
        {
            Type match = null;
            var leaf = fullName.Substring(fullName.LastIndexOf('.') + 1);
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var exact = assembly.GetType(fullName, false);
                if (exact != null) return exact;
                if (match != null) continue;
                foreach (var candidate in SafeGetTypes(assembly))
                    if (candidate != null && candidate.Name == leaf) { match = candidate; break; }
            }

            return match;
        }

        private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException exception) { return Array.FindAll(exception.Types, type => type != null); }
        }

        private static object ReadStaticMember(Type type, string member)
        {
            var property = type.GetProperty(member, StaticFlags);
            if (property != null && property.CanRead) return property.GetValue(null);
            var field = type.GetField(member, StaticFlags);
            return field != null ? field.GetValue(null) : null;
        }

        private static bool? ReadStaticBool(Type type, string member) => AsBool(ReadStaticMember(type, member));

        private static bool? ReadBoolMember(object target, string member)
        {
            if (target == null) return null;
            var type = target.GetType();
            var property = type.GetProperty(member, InstanceFlags);
            if (property != null && property.CanRead) return AsBool(property.GetValue(target));
            var field = type.GetField(member, InstanceFlags);
            return field != null ? AsBool(field.GetValue(target)) : null;
        }

        private static bool? AsBool(object value) => value is bool flag ? flag : null;
    }
}
