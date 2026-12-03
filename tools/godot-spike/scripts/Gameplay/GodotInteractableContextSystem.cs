// GodotInteractableContextSystem.cs — Mouse-over interactable raycast & 3D highlight controller,
// [E] Context Action Menu orchestration (Doors, Windows, same-room Loot Containers, Vehicles),
// room-scoped Scavenging-skill Area Loot timer, smooth window climb-through, and interior door
// walking proximity auto-open. Strictly zero per-frame GC allocations.

using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Zombera.Inventory;

namespace Zombera.GodotSpike
{
    public enum InteractableKind : byte { None = 0, Door = 1, Window = 2, LootContainer = 3, Vehicle = 4 }

    public enum InteractableActionId : byte
    {
        None = 0, DoorToggleOpen = 1, DoorToggleLock = 2, DoorBarricade = 3,
        WindowToggleOpen = 4, WindowBreak = 5, WindowClimbThrough = 6, WindowBarricade = 7,
        LootSingle = 8, LootAreaRoom = 9, VehicleEnter = 10, VehicleInspect = 11
    }

    public readonly struct InteractableActionOption
    {
        public readonly InteractableActionId ActionId;
        public readonly string Label;
        public readonly bool Enabled, IsDanger;

        public InteractableActionOption(InteractableActionId actionId, string label, bool enabled = true, bool isDanger = false)
        { ActionId = actionId; Label = label; Enabled = enabled; IsDanger = isDanger; }
    }

    public struct InteractableTarget
    {
        public InteractableKind Kind;
        public string DisplayName, Subtitle;
        public Vector3 BaseWorldPos, RayCenterPos;
        public float YawRad, PlayerDistM, VehicleHealthPct;
        public bool IsWarning, DoorIsInterior, DoorIsOpen, WindowGlassDanger;
        public int DoorIndex, BarricadePlanks;
        public float DoorWidthM, DoorHeightM, DoorSwingSide, DoorWallThickM;
        public EnterableDoorState DoorState;
        public EnterableWindowState WindowState;
        public EnterableBuildingProxy BuildingProxy;
        public EnterableDoorRecord ExteriorDoor;
        public EnterableWindowRecord WindowRecord;
        public WorldLootContainer LootContainer;
        public VehicleEnterCandidate VehicleCandidate;
    }

    public sealed partial class GodotInteractableContextSystem
    {
        public const float MaxHoverRangeM = 8.5f, MaxOutdoorLootRangeM = 7.5f, MaxFallbackRangeM = 3.2f, MaxInteractKeyFallbackRangeM = 3.6f;
        public const float DefaultRayRadiusM = 1.25f, VehicleRayRadiusM = 1.65f, MenuWalkAwayCancelDistM = 4.5f, AreaLootWalkCancelDistM = 2.2f;
        private const float WindowClimbDurationSec = 0.42f;

        private readonly GodotInteractableContextMenu _ui = new();
        private readonly List<InteractiveDoorInfo> _doorInfoScratch = new(24);
        private readonly List<WorldLootContainer> _lootScratch = new(32), _areaLootTargets = new(16), _areaPreviewScratch = new(16);
        private readonly List<InteractableActionOption> _menuOptions = new(4);
        private readonly List<Vector2> _extDoorPosScratch = new(16);

        private GodotPlaytestController _owner;
        private bool _hasHoverTarget, _hoverFromMouseRay, _areaLootActive, _areaLootIndoors, _climbActive;
        private InteractableTarget _hoverTarget, _menuTarget;
        private Vector3 _menuOpenPlayerPos, _areaLootStartPos;
        private int _areaLootScavLevel = 3;
        private float _areaLootElapsed, _areaLootDuration = 1.0f, _climbElapsed, _doorAutoOpenAudioCooldown;
        private Vector2 _climbStartXZ, _climbEndXZ;

        public bool IsMenuOpen => _ui.IsMenuVisible;
        public bool IsAreaLootInProgress => _areaLootActive;
        public bool IsWindowClimbActive => _climbActive;
        public bool HasHoveredTarget => _hasHoverTarget;

        public void Initialize(Node3D parent, GodotPlaytestController owner)
        {
            _owner = owner;
            _ui.Initialize(parent, OnMenuOptionSelected);
        }

        public void SetHidden()
        {
            CloseMenu();
            CancelAreaLoot(silent: true);
            _hasHoverTarget = false;
            _ui.HideAll();
        }

        public void CloseMenu() => _ui.CloseMenu();

        public void CancelAreaLootIfCombat()
        {
            if (_areaLootActive) CancelAreaLoot(silent: false, reason: "Area Loot interrupted by combat");
        }

        public void TickInteriorDoorAutoOpen(float dt)
        {
            if (_doorAutoOpenAudioCooldown > 0f) _doorAutoOpenAudioCooldown = MathF.Max(0f, _doorAutoOpenAudioCooldown - dt);
            if (_owner == null || IsMenuOpen || _climbActive) return;
            if (!_owner.TryGetDesiredMoveDirXZ(out var moveDirXZ)) return;
            if (_owner.HostMain?.Subsystems?.InteriorSystem is not GodotInteriorDresser dresser) return;

            var axz = _owner.GetInteractAnchorXZ();
            var playerPos = new Vector3(axz.X, _owner.SampleGroundYForInteract(axz.X, axz.Y), axz.Y);
            if (!dresser.TryAutoOpenInteriorDoorOnApproach(playerPos, moveDirXZ, out var doorToast)) return;

            if (_doorAutoOpenAudioCooldown <= 0f)
            {
                _owner.AudioBridge?.PlaySpatialCue("loot_open", playerPos);
                _doorAutoOpenAudioCooldown = 0.25f;
            }
            if (!string.IsNullOrWhiteSpace(doorToast)) _owner.SetInteractToast(doorToast);
            _owner.HostMain?.EnterableBuildings?.InvalidateSightBlockers();
        }

        public void Update(float dt, bool allowInteractive)
        {
            if (_owner == null) return;
            if (_climbActive) StepWindowClimb(dt);

            var axz = _owner.GetInteractAnchorXZ();
            var playerPos = new Vector3(axz.X, _owner.SampleGroundYForInteract(axz.X, axz.Y), axz.Y);

            if (!allowInteractive)
            {
                if (IsMenuOpen) CloseMenu();
                if (_areaLootActive) CancelAreaLoot(silent: false, reason: "Area Loot interrupted");
                _hasHoverTarget = false;
                _ui.SetHoverBadge(false, "", false, Vector2.Zero, false);
                _ui.UpdateHighlight3D(false, default, false, dt);
                _ui.UpdateAreaLootProgress(false, 0f, 0f, 0, 1, true);
                return;
            }

            TickAreaLoot(dt, playerPos);
            if (IsMenuOpen)
            {
                if (playerPos.DistanceTo(_menuOpenPlayerPos) > MenuWalkAwayCancelDistM
                    || playerPos.DistanceTo(_menuTarget.BaseWorldPos) > MaxHoverRangeM + 1.2f)
                    CloseMenu();
                else
                {
                    RefreshLiveMenuTarget();
                    var pose = BuildHighlightPose(in _menuTarget);
                    _ui.UpdateHighlight3D(true, in pose, _menuTarget.IsWarning, dt);
                }
                return;
            }

            UpdateHoverScan(playerPos, dt);
        }

        public bool HandleKey(Key code)
        {
            if (IsMenuOpen)
            {
                if (code == Key.Escape) { CloseMenu(); return true; }
                if (code == Key.E) { OnMenuOptionSelected(0); return true; }
                if (code >= Key.Key1 && code <= Key.Key4)
                {
                    var idx = (int)(code - Key.Key1);
                    if (idx < _menuOptions.Count) OnMenuOptionSelected(idx);
                    return true;
                }
                return false;
            }
            if (_areaLootActive && code == Key.Escape) { CancelAreaLoot(silent: false, reason: "Area Loot cancelled"); return true; }
            return false;
        }

        public bool HandleMouseInput(InputEvent ev)
        {
            if (!IsMenuOpen || ev is not InputEventMouseButton mb || !mb.Pressed) return false;
            if (mb.ButtonIndex == MouseButton.Right || (mb.ButtonIndex == MouseButton.Left && !_ui.ContainsMenuScreenPoint(mb.Position)))
            { CloseMenu(); return true; }
            return false;
        }

        public bool TryOpenMenuAtInteractKey()
        {
            if (_owner == null) return false;
            var axz = _owner.GetInteractAnchorXZ();
            var playerPos = new Vector3(axz.X, _owner.SampleGroundYForInteract(axz.X, axz.Y), axz.Y);

            InteractableTarget target;
            if (_hasHoverTarget) target = _hoverTarget;
            else if (!TryFindNearestInteractable(playerPos, MaxInteractKeyFallbackRangeM, out target)) return false;

            OpenMenuForTarget(in target, playerPos);
            return true;
        }

        public static void BuildOptionsForTarget(
            in InteractableTarget target, int roomContainerCount, int scavengingLevel, bool isIndoors, List<InteractableActionOption> dest)
        {
            if (dest == null) return;
            dest.Clear();
            switch (target.Kind)
            {
                case InteractableKind.Window: BuildWindowOptions(in target, dest); break;
                case InteractableKind.Door: BuildDoorOptions(in target, dest); break;
                case InteractableKind.LootContainer: BuildLootOptions(in target, roomContainerCount, scavengingLevel, isIndoors, dest); break;
                case InteractableKind.Vehicle: BuildVehicleOptions(in target, dest); break;
            }
        }

        private static void BuildWindowOptions(in InteractableTarget target, List<InteractableActionOption> dest)
        {
            switch (target.WindowState)
            {
                case EnterableWindowState.Intact:
                    if (target.WindowRecord?.Operable != false)
                        dest.Add(new InteractableActionOption(InteractableActionId.WindowToggleOpen, "Open Window"));
                    dest.Add(new InteractableActionOption(InteractableActionId.WindowBreak, "Break Window", isDanger: true));
                    dest.Add(new InteractableActionOption(InteractableActionId.WindowBarricade, "Barricade Window"));
                    break;
                case EnterableWindowState.Open:
                    dest.Add(new InteractableActionOption(InteractableActionId.WindowToggleOpen, "Close Window"));
                    if (target.WindowRecord?.HasExteriorLanding != false) dest.Add(new InteractableActionOption(InteractableActionId.WindowClimbThrough, "Climb Through Window"));
                    dest.Add(new InteractableActionOption(InteractableActionId.WindowBarricade, "Barricade Window"));
                    dest.Add(new InteractableActionOption(InteractableActionId.WindowBreak, "Break Window", isDanger: true));
                    break;
                case EnterableWindowState.Smashed:
                    if (target.WindowRecord?.Operable != false)
                        if (target.WindowRecord?.HasExteriorLanding != false) dest.Add(new InteractableActionOption(InteractableActionId.WindowClimbThrough, "Climb Through Window", isDanger: target.WindowGlassDanger));
                    dest.Add(new InteractableActionOption(InteractableActionId.WindowBarricade, "Barricade Window"));
                    break;
                default:
                    var canAdd = target.BarricadePlanks < EnterableWindowRecord.MaxPlanks;
                    dest.Add(new InteractableActionOption(InteractableActionId.WindowBarricade, $"Barricade Window ({target.BarricadePlanks}/4)", enabled: canAdd));
                    dest.Add(new InteractableActionOption(InteractableActionId.WindowBreak, "Break Window", isDanger: true));
                    break;
            }
        }

        private static void BuildDoorOptions(in InteractableTarget target, List<InteractableActionOption> dest)
        {
            if (target.DoorIsInterior) { dest.Add(new InteractableActionOption(InteractableActionId.DoorToggleOpen, target.DoorIsOpen ? "Close Door" : "Open Door")); return; }
            if (target.DoorState == EnterableDoorState.Locked)
            {
                dest.Add(new InteractableActionOption(InteractableActionId.DoorToggleOpen, "Unlock Door"));
                dest.Add(new InteractableActionOption(InteractableActionId.DoorBarricade, "Barricade Door"));
                return;
            }
            if (target.DoorState == EnterableDoorState.Barricaded)
            {
                var canAdd = target.BarricadePlanks < EnterableDoorRecord.MaxPlanks;
                dest.Add(new InteractableActionOption(InteractableActionId.DoorBarricade, $"Barricade Door ({target.BarricadePlanks}/4)", enabled: canAdd));
                return;
            }
            dest.Add(new InteractableActionOption(InteractableActionId.DoorToggleOpen, target.DoorIsOpen ? "Close Door" : "Open Door"));
            dest.Add(new InteractableActionOption(InteractableActionId.DoorToggleLock, "Lock Door"));
            dest.Add(new InteractableActionOption(InteractableActionId.DoorBarricade, "Barricade Door"));
        }

        private static void BuildLootOptions(
            in InteractableTarget target, int roomContainerCount, int scavengingLevel, bool isIndoors, List<InteractableActionOption> dest)
        {
            var labelName = string.IsNullOrWhiteSpace(target.DisplayName) ? "Container" : target.DisplayName;
            dest.Add(new InteractableActionOption(InteractableActionId.LootSingle, $"Loot {labelName}"));
            var n = Math.Max(1, roomContainerCount);
            var dur = GodotWorldLootSystem.ComputeAreaLootDurationSec(n, scavengingLevel);
            var unit = n == 1 ? "container" : "containers";
            var scope = isIndoors ? "Room" : "Nearby";
            var durStr = dur.ToString("F1", CultureInfo.InvariantCulture);
            dest.Add(new InteractableActionOption(InteractableActionId.LootAreaRoom, $"Area Loot {scope} ({n} {unit} · {durStr}s)"));
        }

        private static void BuildVehicleOptions(in InteractableTarget target, List<InteractableActionOption> dest)
        {
            var stolen = target.VehicleCandidate.IsOccupiedCivilian;
            dest.Add(new InteractableActionOption(InteractableActionId.VehicleEnter, stolen ? "Steal Vehicle" : "Enter Vehicle", isDanger: stolen));
            dest.Add(new InteractableActionOption(InteractableActionId.VehicleInspect, "Inspect Fuel & Condition"));
        }

        private void OpenMenuForTarget(in InteractableTarget target, Vector3 playerPos)
        {
            _menuTarget = target;
            _menuOpenPlayerPos = playerPos;

            var scavLv = ResolvePlayerScavengingLevel();
            var lootSys = _owner.HostMain?.WorldLoot;
            var isIndoors = lootSys != null && lootSys.ResolvePlayerBuildingIndex(playerPos) >= 0;
            var roomCount = target.Kind == InteractableKind.LootContainer && lootSys != null
                ? lootSys.CollectRoomAreaLootContainers(playerPos, _areaPreviewScratch)
                : 1;

            BuildOptionsForTarget(in target, roomCount, scavLv, isIndoors, _menuOptions);
            if (_menuOptions.Count == 0) return;

            var camCtrl = _owner.CameraCtrl;
            if (camCtrl?.IsFirstPersonMouseCaptured == true) camCtrl.ReleaseMouseCapture();
            _ui.OpenMenu(target.DisplayName, target.Subtitle, _menuOptions, ResolveMenuAnchorScreenPos(target.RayCenterPos));
            _owner.AudioBridge?.PlayCue("ui_click");
        }

        private Vector2 ResolveMenuAnchorScreenPos(Vector3 worldPos)
        {
            var cam = _owner.CameraCtrl?.Camera;
            var vp = cam?.GetViewport();
            if (cam == null || vp == null) return new Vector2(800f, 450f);
            if (_hoverFromMouseRay && _owner.CameraCtrl?.IsFirstPersonMouseCaptured != true) return vp.GetMousePosition();
            if (!cam.IsPositionBehind(worldPos)) return cam.UnprojectPosition(worldPos);
            return vp.GetVisibleRect().Size * 0.5f;
        }

        private void OnMenuOptionSelected(int optionIdx)
        {
            if (optionIdx < 0 || optionIdx >= _menuOptions.Count) { CloseMenu(); return; }
            var opt = _menuOptions[optionIdx];
            var target = _menuTarget;
            CloseMenu();
            if (opt.Enabled) ExecuteOption(opt.ActionId, in target);
        }

        private void StartRoomAreaLoot()
        {
            var loot = _owner.HostMain?.WorldLoot;
            if (loot == null) return;
            var axz = _owner.GetInteractAnchorXZ();
            var playerPos = new Vector3(axz.X, _owner.SampleGroundYForInteract(axz.X, axz.Y), axz.Y);
            var count = loot.CollectRoomAreaLootContainers(playerPos, _areaLootTargets);
            if (count <= 0) { _owner.SetInteractToast("No unsearched containers in this room"); return; }

            _areaLootScavLevel = ResolvePlayerScavengingLevel();
            _areaLootIndoors = loot.ResolvePlayerBuildingIndex(playerPos) >= 0;
            _areaLootDuration = GodotWorldLootSystem.ComputeAreaLootDurationSec(count, _areaLootScavLevel);
            _areaLootElapsed = 0f;
            _areaLootStartPos = playerPos;
            _areaLootActive = true;
            _owner.AudioBridge?.PlaySpatialCue("ui_click", playerPos);
            _owner.SetInteractToast($"Scavenging {(_areaLootIndoors ? "room" : "area")} ({count} containers · {_areaLootDuration:F1}s)...");
        }

        private void TickAreaLoot(float dt, Vector3 playerPos)
        {
            if (!_areaLootActive) { _ui.UpdateAreaLootProgress(false, 0f, 0f, 0, 1, true); return; }
            if (_owner.IsPlayerInCombatSwing || _owner.DriveController.IsActive)
            { CancelAreaLoot(silent: false, reason: "Area Loot interrupted"); return; }
            if (playerPos.DistanceTo(_areaLootStartPos) > AreaLootWalkCancelDistM)
            { CancelAreaLoot(silent: false, reason: "Area Loot cancelled — moved away"); return; }

            _areaLootElapsed += Math.Clamp(dt, 0f, 0.10f);
            var progress = Math.Clamp(_areaLootElapsed / MathF.Max(0.1f, _areaLootDuration), 0f, 1f);
            var rem = MathF.Max(0f, _areaLootDuration - _areaLootElapsed);
            _ui.UpdateAreaLootProgress(true, progress, rem, _areaLootTargets.Count, _areaLootScavLevel, _areaLootIndoors);
            if (_areaLootElapsed < _areaLootDuration) return;

            _areaLootActive = false;
            _ui.UpdateAreaLootProgress(false, 0f, 0f, 0, 1, true);
            var loot = _owner.HostMain?.WorldLoot;
            if (loot == null || _areaLootTargets.Count == 0) return;

            var scope = _areaLootIndoors ? "ROOM AREA LOOT" : "NEARBY AREA LOOT";
            var session = loot.OpenAreaLootSession(_areaLootTargets, playerPos, _areaLootScavLevel, $"{scope} ({_areaLootTargets.Count} CONTAINERS)");
            _owner.LootPanel.OpenAreaLoot(session);
            _owner.HostMain?.SquadJobs?.AwardSkillXp("player", SquadSkill.Scavenging, 4.0f * _areaLootTargets.Count);
            _owner.RefreshAfterLootChange();
            _owner.SetInteractToast($"Scavenged {_areaLootTargets.Count} container(s) ({session.Items.Count} stacks found)");
        }

        private void CancelAreaLoot(bool silent, string reason = null)
        {
            _areaLootActive = false;
            _areaLootElapsed = 0f;
            _ui.UpdateAreaLootProgress(false, 0f, 0f, 0, 1, true);
            if (!silent && !string.IsNullOrWhiteSpace(reason)) _owner?.SetInteractToast(reason);
        }

        private int ResolvePlayerScavengingLevel()
        {
            var best = 0;
            var sj = _owner?.HostMain?.SquadJobs;
            if (sj != null && sj.MemberCount > 0)
            {
                sj.GetMemberSkillReadout("player", 1, out var pDraft, out _, out _, out _);
                best = Math.Max(best, Math.Max(pDraft, sj.Level("player", SquadSkill.Scavenging)));
                sj.GetMemberSkillReadout("squad_0", 1, out var s0Draft, out _, out _, out _);
                best = Math.Max(best, Math.Max(s0Draft, sj.Level("squad_0", SquadSkill.Scavenging)));
            }
            var skills = _owner?.CachedPlaytest?.Combat?.SkillLevels;
            if (skills != null)
            {
                if (skills.TryGetValue("Scavenging", out var sv)) best = Math.Max(best, (int)MathF.Round(sv));
                if (skills.TryGetValue("Perception", out var pv)) best = Math.Max(best, (int)MathF.Round(pv));
            }
            var hh = _owner?.WorldConfig?.Household;
            if (hh != null && hh.Count > 0 && hh[0].SkillLevels is { Length: > 1 } lvls)
                best = Math.Max(best, lvls[1]);
            return Math.Clamp(best > 1 ? best : 3, 1, 100);
        }

        private void RefreshLiveMenuTarget()
        {
            if (_menuTarget.Kind == InteractableKind.Window && _menuTarget.WindowRecord != null)
            {
                _menuTarget.WindowState = _menuTarget.WindowRecord.State;
                _menuTarget.IsWarning = _menuTarget.WindowRecord.GlassShardDanger;
                return;
            }
            if (_menuTarget.Kind != InteractableKind.Door) return;
            if (!_menuTarget.DoorIsInterior)
            {
                if (_menuTarget.ExteriorDoor == null) return;
                _menuTarget.DoorState = _menuTarget.ExteriorDoor.State;
                _menuTarget.DoorIsOpen = _menuTarget.ExteriorDoor.State == EnterableDoorState.Open;
                _menuTarget.IsWarning = _menuTarget.ExteriorDoor.State == EnterableDoorState.Locked;
                return;
            }
            if (_owner.HostMain?.Subsystems?.InteriorSystem is not GodotInteriorDresser dresser) return;
            _doorInfoScratch.Clear();
            dresser.CollectNearbyInteractiveDoors(_menuTarget.BaseWorldPos, 1.0f, _doorInfoScratch);
            for (var i = 0; i < _doorInfoScratch.Count; i++)
            {
                var d = _doorInfoScratch[i];
                if (d.DoorIndex != _menuTarget.DoorIndex) continue;
                _menuTarget.BaseWorldPos = d.WorldPos; _menuTarget.YawRad = d.YawRad; _menuTarget.DoorIsOpen = d.IsOpen;
                _menuTarget.DoorWidthM = d.WidthM; _menuTarget.DoorHeightM = d.HeightM;
                _menuTarget.DoorSwingSide = d.SwingSide; _menuTarget.DoorWallThickM = d.WallThickM;
                _menuTarget.IsWarning = d.IsLocked;
                break;
            }
        }

        private static InteractableHighlightPose BuildHighlightPose(in InteractableTarget t) => t.Kind switch
        {
            InteractableKind.Door => (t.DoorIsInterior || t.ExteriorDoor == null || t.BuildingProxy == null)
                ? InteractableHighlightPose.BuildInteriorDoorPose(in t)
                : InteractableHighlightPose.BuildExteriorDoorPose(t.BuildingProxy, t.ExteriorDoor),
            InteractableKind.Window => BuildWindowHighlightPose(in t),
            InteractableKind.Vehicle => new InteractableHighlightPose(InteractableHighlightPose.MakeBox(
                Basis.FromEuler(new Vector3(0f, t.YawRad, 0f)), t.BaseWorldPos,
                new Vector3(0f, 0.78f, 0f), new Vector3(2.05f, 1.48f, 4.25f))),
            InteractableKind.LootContainer => BuildLootContainerPose(in t),
            _ => default
        };

        private static InteractableHighlightPose BuildWindowHighlightPose(in InteractableTarget t)
        {
            var w = t.WindowRecord;
            var yaw = (w != null && t.BuildingProxy != null) ? t.BuildingProxy.YawRad + w.LocalYawRad : t.YawRad;
            var origin = w != null ? w.WorldPos : t.BaseWorldPos;
            var winW = w != null && w.WidthM > 0.1f ? w.WidthM : 1.35f;
            var winH = w != null && w.HeightM > 0.1f ? w.HeightM : 1.15f;
            var sillY = w != null ? w.SillY : 0.95f;
            var wRot = Basis.FromEuler(new Vector3(0f, yaw, 0f));
            var midY = sillY + winH * 0.5f;
            var sideX = winW * 0.5f + 0.065f;
            var sideSz = new Vector3(0.09f, winH + 0.04f, 0.32f);
            return new InteractableHighlightPose(
                InteractableHighlightPose.MakeBox(wRot, origin, new Vector3(0f, midY, 0f), new Vector3(winW + 0.04f, winH + 0.04f, 0.30f)),
                InteractableHighlightPose.MakeBox(wRot, origin, new Vector3(-sideX, midY, 0f), sideSz),
                InteractableHighlightPose.MakeBox(wRot, origin, new Vector3(sideX, midY, 0f), sideSz),
                InteractableHighlightPose.MakeBox(wRot, origin, new Vector3(0f, sillY + winH + 0.065f, 0f), new Vector3(winW + 0.22f, 0.09f, 0.32f)));
        }

        private static InteractableHighlightPose BuildLootContainerPose(in InteractableTarget t)
        {
            var sz = ResolveLootContainerSize(t.LootContainer);
            var rot = Basis.FromEuler(new Vector3(0f, t.YawRad, 0f));
            return new InteractableHighlightPose(InteractableHighlightPose.MakeBox(rot, t.BaseWorldPos, new Vector3(0f, sz.Y * 0.5f, 0f), sz));
        }

        private static Vector3 ResolveLootContainerSize(WorldLootContainer c)
        {
            if (c == null) return new Vector3(0.90f, 0.85f, 0.72f);
            if (c.IsCorpse || c.Kind == ContainerKind.Corpse) return new Vector3(0.85f, 0.38f, 1.65f);
            var name = c.DisplayName ?? "";
            if (c.Kind == ContainerKind.Locker || name.Contains("Fridge", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Refrigerator", StringComparison.OrdinalIgnoreCase) || name.Contains("Bookshelf", StringComparison.OrdinalIgnoreCase))
                return new Vector3(0.85f, 1.80f, 0.80f);
            return c.Kind switch
            {
                ContainerKind.MedicineCabinet => new Vector3(0.82f, 1.45f, 0.58f),
                ContainerKind.Pantry => new Vector3(1.10f, 1.32f, 0.66f),
                ContainerKind.Workbench => new Vector3(1.16f, 0.96f, 0.66f),
                ContainerKind.Desk => new Vector3(1.10f, 0.85f, 0.68f),
                ContainerKind.KitchenCupboard => new Vector3(0.98f, 0.92f, 0.68f),
                _ => new Vector3(0.90f, 0.85f, 0.72f)
            };
        }
    }
}
