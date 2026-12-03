// GodotPlaytestController.Actions.cs — Partial handling all 12 live Tier-1 survival actions
// (place_wall, place_generator, plant_crop, ignite_fire, combat_attack, vehicle_toggle,
// heal_wound, craft_item, loot_container, extinguish_fire, equip_weapon, save_and_reload)
// shared identically across HTTP /playtest/action, Crimson UI panels, and gameplay hotkeys.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private Node3D _combatFeedbackRootCache;

        public PlaytestActionResult ExecuteBridgePlaytestAction(PlaytestActionRequest req)
        {
            if (_simHost == null)
                return new PlaytestActionResult { Ok = false, Action = req?.Action ?? "", Summary = "SimHost unavailable" };

            var rawAction = (req?.Action ?? "").Trim().ToLowerInvariant();
            var args = req?.Args ?? new Dictionary<string, JsonElement>();
            if (string.IsNullOrEmpty(rawAction))
                return new PlaytestActionResult { Ok = false, Action = "", Summary = "Missing action name" };

            var ownsShotFlag = false;
            try
            {
                PlaytestActionResult result = rawAction switch
                {
                    "place_wall" => ExecutePlaceWall(args),
                    "place_generator" => ExecuteAlias("power.add", MergeDefaults(args, ("kind", "generator"))),
                    "plant_crop" => ExecuteAlias("farm.plant", MergeDefaults(args, ("cropId", "potato"), ("plotId", 2L))),
                    "ignite_fire" => ExecuteAlias("fire.ignite", MergeDefaults(args, ("fuel", 3f))),
                    "extinguish_fire" or "fire.extinguish" => ExecuteExtinguishFire(args),
                    "combat_attack" or "combat.fire" or "combat.melee" => ExecuteCombatAttack(rawAction, args, out ownsShotFlag),
                    "vehicle_toggle" => ExecuteAlias("vehicle.enter", args),
                    "heal_wound" => ExecuteAlias("health.heal", MergeDefaults(args, ("kind", "bandage"), ("part", "LeftLeg"))),
                    "craft_item" => ExecuteCraftItem(args),
                    "loot_container" or "inventory.loot" => ExecuteLootContainer(args),
                    "equip_weapon" => ExecuteEquipWeapon(args),
                    "inventory.equip" => ExecuteInventoryEquip(args),
                    "npc_talk" => ExecuteNpcTalk(args),
                    "trade_buy_sell" => ExecuteTradeBuySell(args),
                    "wanted_escalate_clear" => ExecuteWantedEscalateClear(args),
                    "squad_order_formation" => ExecuteSquadOrderFormation(args),
                    "rts_move_order" => ExecuteRtsMoveOrder(args),
                    "apply_creator_profile" => ExecuteApplyCreatorProfile(args),
                    "drive_vehicle_step" => ExecuteDriveVehicleStep(args),
                    "save_and_reload" => ExecuteSaveAndReload(args),
                    _ => TryExecuteExpandedParityAction(rawAction, args, out var expanded) ? expanded : ExecuteRawTier1(rawAction, args)
                };

                TriggerAudioForAction(rawAction, result);
                EmitCombatFeedbackForAction(rawAction, result);
                ApplyPlaytestActionResult(rawAction, result);
                return result;
            }
            finally { if (ownsShotFlag) _hasLiveShotResult = false; }
        }

        public CombatFeedbackSelfTestReport RunCombatFeedbackSelfTest(Vector2 centerXZ)
        {
            var anchor = new Vector3(centerXZ.X, SampleWalkableGroundY(centerXZ.X, centerXZ.Y), centerXZ.Y);
            return _combatFeedback.RunHeadlessSelfTest(_squadVisuals, anchor);
        }

        private PlaytestActionResult ExecutePlaceWall(Dictionary<string, JsonElement> args)
        {
            var pieceId = ReadStrArg(args, "pieceId", "wall");
            var tier = ReadIntArg(args, "tier", 1);
            var anchor = ResolveActionAnchorXZ();
            var px = ReadFloatArg(args, "x", anchor.X + 4.5f);
            var pz = ReadFloatArg(args, "z", anchor.Y + 1.5f);
            var py = ReadFloatArg(args, "y", SampleWalkableGroundY(px, pz));
            var yawDeg = ReadFloatArg(args, "yawDeg", _buildYawDeg);
            var free = ReadBoolArg(args, "free", true);

            _physicsNav.AddBarricadeObstacle(new Vector3(px, py, pz), BuildPieceSizes[0], Mathf.DegToRad(yawDeg));
            var merged = Args(("pieceId", pieceId), ("tier", tier), ("x", px), ("y", py), ("z", pz), ("yawDeg", yawDeg), ("free", free));
            return _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "build.place", Args = merged });
        }

        private PlaytestActionResult ExecuteCombatAttack(string requestedAction, Dictionary<string, JsonElement> args, out bool ownsShotFlag)
        {
            ownsShotFlag = false;
            Vector3? aimPt = null;
            var reqTargetId = ReadIntArg(args, "targetId", -1);
            if (reqTargetId >= 0) _squadVisuals.PinCombatTarget(reqTargetId);
            var pXZ = _directPoseInitialized ? _directPosXZ : (_main?.LastFrame?.Player != null ? new Vector2(_main.LastFrame.Player.X, _main.LastFrame.Player.Z) : _directPosXZ);
            if (_main?.LastFrame != null) _squadVisuals.StabilizeEngagedZombies(_main.LastFrame, pXZ, 0f);
            if ((args != null && args.ContainsKey("aimX") && args.ContainsKey("aimZ")) || reqTargetId >= 0)
            {
                float ax = ReadFloatArg(args, "aimX", pXZ.X), az = ReadFloatArg(args, "aimZ", pXZ.Y);
                if (TryResolveLiveEngagedZombiePos(reqTargetId, ax, az, out var zx, out var zz)) { ax = zx; az = zz; }
                aimPt = new Vector3(ax, SampleWalkableGroundY(ax, az), az);
                FaceTowardWorldPoint(aimPt.Value);
            }
            var snap = _simHost.GetPlaytestState();
            var isMelee = requestedAction == "combat.melee"
                || (requestedAction != "combat.fire" && (snap?.Combat?.IsMelee == true || IsLikelyMeleeWeapon(snap?.Combat?.EquippedWeaponId, snap?.Combat?.EquippedWeaponName)));
            if (!_hasLiveShotResult)
            {
                if (_actors?.PlayerRoot != null && !aimPt.HasValue) _directVisualYaw = _actors.PlayerRoot.Rotation.Y;
                ResolveLiveShotHitscan(aimPt, isMelee);
                ownsShotFlag = true;
                var realActors = _actors as GodotRealActorSystem;
                var wKey = !string.IsNullOrWhiteSpace(snap?.Combat?.EquippedWeaponId) ? snap.Combat.EquippedWeaponId : (snap?.Combat?.EquippedWeaponName ?? "");
                if (isMelee) { _meleeSwingAnimTimer = 0.42f; realActors?.TriggerCombatOneShot("melee", wKey, _meleeComboSeq++); }
                else realActors?.TriggerCombatOneShot("fire", wKey);
            }
            if (_actors?.PlayerRoot != null) _actors.PlayerRoot.Rotation = new Vector3(0f, _directVisualYaw, 0f);

            var dir = _liveShotImpactPos - _liveShotMuzzlePos;
            var aimYaw = dir.LengthSquared() > 1e-4f ? MathF.Atan2(dir.X, dir.Z) : _directVisualYaw;
            var shotArgs = MergeDefaults(args, ("aimYaw", aimYaw), ("aimX", _liveShotImpactPos.X), ("aimZ", _liveShotImpactPos.Z), ("targetId", reqTargetId));
            var targetAction = isMelee ? "combat.melee" : "combat.fire";
            var res = _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = targetAction, Args = shotArgs });
            if (!res.Ok && !isMelee && requestedAction == "combat_attack")
            {
                _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "combat.reload", Args = new Dictionary<string, JsonElement>() });
                res = _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "combat.melee", Args = shotArgs });
                isMelee = true;
            }
            if (isMelee) TriggerLiveMeleeSlashRibbon(aimYaw);
            else if (res.Ok) _main?.Ballistics?.FireVisualShot(_liveShotMuzzlePos, dir, Math.Clamp(dir.Length(), 4f, 48f));
            return res;
        }

        private void TriggerLiveMeleeSlashRibbon(float aimYaw)
        {
            if (_main?.Subsystems?.CombatSystem is not GodotCombatVisualBridge combatBridge) return;
            var playerPos = _actors?.PlayerRoot != null
                ? _actors.PlayerRoot.GlobalPosition
                : new Vector3(_directPosXZ.X, SampleWalkableGroundY(_directPosXZ.X, _directPosXZ.Y), _directPosXZ.Y);
            var swingSeq = Math.Max(0, _meleeComboSeq - 1);
            var clipId = combatBridge.NextPlayerMeleeArcClipId(swingSeq);
            combatBridge.NotifyMeleeSwingStarted(clipId, playerPos, aimYaw, isHeavyOrFinisher: swingSeq % 3 != 2);
        }

        private PlaytestActionResult ExecuteCraftItem(Dictionary<string, JsonElement> args)
        {
            var recipeId = ReadStrArg(args, "recipeId", "med_bandage");
            var autoGrant = !args.ContainsKey("autoGrant") || ReadBoolArg(args, "autoGrant", true);
            var station = ReadStrArg(args, "station", "");
            if (!string.IsNullOrWhiteSpace(station))
                _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "craft.station", Args = Args(("station", station)) });

            var craftArgs = Args(("recipeId", recipeId), ("autoGrant", autoGrant));
            return _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "craft.execute", Args = craftArgs });
        }

        private PlaytestActionResult ExecuteLootContainer(Dictionary<string, JsonElement> args)
        {
            var instanceId = ReadLongArg(args, "instanceId", 0L);
            if (instanceId <= 0L)
            {
                var nearby = _simHost.GetPlaytestState()?.Inventory?.NearbyLoot;
                if (nearby == null || nearby.Count == 0)
                {
                    _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.refill_loot", Args = Args(("label", "Supply Footlocker")) });
                    nearby = _simHost.GetPlaytestState()?.Inventory?.NearbyLoot;
                }
                if (nearby != null && nearby.Count > 0) instanceId = nearby[0].InstanceId;
            }
            var res = _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.loot", Args = Args(("instanceId", instanceId)) });
            if (res.Ok) _worldRenderer.MarkContainerOpened(true);
            return res;
        }

        private PlaytestActionResult ExecuteExtinguishFire(Dictionary<string, JsonElement> args)
        {
            var fires = _simHost.GetPlaytestState()?.Base?.Fires; var hasLit = false;
            if (fires != null) for (var i = 0; i < fires.Count; i++) if (fires[i].Lit) { hasLit = true; break; }
            if (!hasLit && ReadBoolArg(args, "ensureLit", false))
                _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "fire.ignite", Args = Args(("fuel", 2f)) });
            return _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "fire.extinguish", Args = args });
        }

        private PlaytestActionResult ExecuteEquipWeapon(Dictionary<string, JsonElement> args)
        {
            var snap = _simHost.GetPlaytestState();
            var requestedId = ReadStrArg(args, "itemId", "");
            var requestedInst = ReadLongArg(args, "instanceId", 0L);
            var items = snap?.Inventory?.Items;
            if (requestedInst > 0L)
            {
                var byInst = FindInventoryItem(items, requestedInst, "");
                return byInst != null
                    ? EquipWeaponAndActivateSlot(byInst)
                    : _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.equip", Args = Args(("instanceId", requestedInst)) });
            }

            var target = ResolveTargetWeaponItem(items, requestedId, ResolveActiveWeaponItemId(snap?.Inventory?.EquippedSlots), snap?.Combat?.EquippedWeaponId ?? "");
            if (target == null)
                return new PlaytestActionResult { Ok = false, Action = "equip_weapon", Summary = "No alternate weapon in inventory", State = snap };
            return EquipWeaponAndActivateSlot(target);
        }

        private PlaytestActionResult ExecuteInventoryEquip(Dictionary<string, JsonElement> args)
        {
            var snap = _simHost.GetPlaytestState();
            var target = FindInventoryItem(snap?.Inventory?.Items, ReadLongArg(args, "instanceId", 0L), ReadStrArg(args, "itemId", ""));
            if (target != null && (target.IsWeapon || IsLikelyMeleeWeapon(target.ItemId, target.DisplayName)))
                return EquipWeaponAndActivateSlot(target);
            return _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.equip", Args = args });
        }

        private PlaytestActionResult EquipWeaponAndActivateSlot(PlaytestInventoryItemDto target)
        {
            if (IsLikelyMeleeWeapon(target.ItemId, target.DisplayName))
            {
                _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.unequip", Args = Args(("slot", "Primary")) });
                _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.unequip", Args = Args(("slot", "Secondary")) });
                _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.unequip", Args = Args(("slot", "Holster")) });
            }
            else if (IsHolsterSidearm(target.ItemId, target.DisplayName))
            {
                _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.unequip", Args = Args(("slot", "Primary")) });
                _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.unequip", Args = Args(("slot", "Secondary")) });
            }
            return _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.equip", Args = Args(("instanceId", target.InstanceId)) });
        }

        private static PlaytestInventoryItemDto FindInventoryItem(List<PlaytestInventoryItemDto> items, long instId, string itemId)
        {
            if (items == null) return null;
            for (var i = 0; i < items.Count; i++)
            {
                if (instId > 0L && items[i].InstanceId == instId) return items[i];
                if (instId <= 0L && !string.IsNullOrEmpty(itemId) && string.Equals(items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase)) return items[i];
            }
            return null;
        }

        private PlaytestActionResult ExecuteSaveAndReload(Dictionary<string, JsonElement> args)
        {
            var slot = ReadStrArg(args, "slot", "save_g6_roundtrip");
            return GodotPlaytestPersistence.ExecuteSaveAndReloadRoundTrip(
                _simHost, _crimsonUi, _camera, slot, _actors, _bootFlow?.WorldConfig);
        }

        private void TriggerAudioForAction(string action, PlaytestActionResult res)
        {
            if (res == null || !res.Ok) return;
            var cue = action switch
            {
                "place_wall" or "build.place" or "place_generator" or "power.add" => "build_place",
                "craft_item" or "craft.execute" => "craft_done", "loot_container" or "inventory.loot" => "loot_open",
                "extinguish_fire" or "fire.extinguish" => "fire_extinguish", "wanted_escalate_clear" or "wanted.commit" => "wanted_alert",
                "combat.melee" => "melee_hit", "combat.fire" => "gunshot",
                "combat_attack" => (_isMeleeWeaponEquipped || res.State?.Combat?.IsMelee == true) ? "melee_hit" : "gunshot",
                _ => "ui_click"
            };
            if (cue is "build_place" or "loot_open" or "fire_extinguish" or "melee_hit" or "gunshot")
            { var a = ResolveActionAnchorXZ(); _audio.PlaySpatialCue(cue, new Vector3(a.X, SampleWalkableGroundY(a.X, a.Y) + 1.2f, a.Y)); return; }
            _audio.PlayCue(cue);
        }

        private void EmitCombatFeedbackForAction(string action, PlaytestActionResult res)
        {
            if (res == null || !res.Ok || _main?.HideHud == true) return;
            var anchor = ResolveActionAnchorXZ();
            var groundY = SampleWalkableGroundY(anchor.X, anchor.Y);
            var headPos = new Vector3(anchor.X, groundY + 2.25f, anchor.Y);

            switch (action)
            {
                case "combat_attack" or "combat.melee" or "combat.fire":
                    EmitCombatAttackPopup(headPos, res);
                    _unitBars.TriggerLeaderAction((_isMeleeWeaponEquipped || res.State?.Combat?.IsMelee == true) ? "STRIKE" : "FIRING", 1.8f, new Color(0.98f, 0.44f, 0.24f, 0.96f));
                    break;
                case "combat.block":
                    (_actors as GodotRealActorSystem)?.TriggerCombatOneShot("block", "");
                    _combatFeedback.SpawnDefense(headPos + new Vector3(1.5f, 0.2f, 0f), blocked: true);
                    _unitBars.TriggerLeaderAction("BLOCKING", 1.6f, new Color(0.45f, 0.78f, 0.98f, 0.96f));
                    break;
                case "combat.dodge":
                    (_actors as GodotRealActorSystem)?.TriggerCombatOneShot("dodge", "");
                    _combatFeedback.SpawnDefense(headPos + new Vector3(1.5f, 0.2f, 0f), blocked: false);
                    _unitBars.TriggerLeaderAction("DODGING", 1.2f, new Color(0.75f, 0.86f, 0.96f, 0.96f));
                    break;
                case "combat.reload":
                    (_actors as GodotRealActorSystem)?.TriggerCombatOneShot("reload", "");
                    _unitBars.TriggerLeaderAction("RELOADING", 1.8f, new Color(0.98f, 0.78f, 0.24f, 0.96f));
                    break;
                case "heal_wound" or "health.heal":
                    _combatFeedback.SpawnHeal(headPos + new Vector3(-2.3f, 0.1f, -0.6f), "+35 HP BANDAGED");
                    _combatFeedback.SpawnHeal(headPos + new Vector3(-2.4f, 1.15f, -0.4f), "BLEED STOPPED");
                    _unitBars.TriggerLeaderAction("BANDAGING", 2.0f, new Color(0.22f, 0.92f, 0.54f, 0.96f));
                    break;
                case "loot_container" or "inventory.loot":
                    _combatFeedback.SpawnLootOrCraft(headPos + new Vector3(1.4f, 0.2f, -0.8f), "+1 Bandage");
                    break;
                case "craft_item" or "craft.execute":
                    _combatFeedback.SpawnLootOrCraft(headPos + new Vector3(-1.4f, 0.2f, 0.8f), "CRAFTED");
                    break;
                case "squad_order_formation":
                    var formTag = string.IsNullOrWhiteSpace(_squadVisuals.ActiveFormation) ? "HOLD" : _squadVisuals.ActiveFormation.ToUpperInvariant();
                    _combatFeedback.SpawnOrder(headPos + new Vector3(0.2f, 1.55f, -1.1f), formTag);
                    break;
                case "rts_move_order":
                    ClearCompetingMoveOrderLabels();
                    var movePos = _rtsOverlay.MarkerActive ? _rtsOverlay.ActiveTargetWorld + new Vector3(0f, 1.50f, 0f) : headPos;
                    _combatFeedback.SpawnOrder(movePos, "MOVE ORDER");
                    break;
            }
        }

        private bool TryResolveLiveEngagedZombiePos(int targetId, float hintX, float hintZ, out float zx, out float zz)
        {
            zx = hintX; zz = hintZ;
            var zombies = _main?.LastFrame?.Zombies;
            if (zombies == null || zombies.Count == 0) return false;
            var bestSq = 12f * 12f; var found = false;
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                if (targetId >= 0 && z.Id == targetId) { zx = z.X; zz = z.Z; return true; }
                float dx = z.X - hintX, dz = z.Z - hintZ, d2 = dx * dx + dz * dz;
                if (d2 < bestSq) { bestSq = d2; zx = z.X; zz = z.Z; found = true; }
            }
            return found;
        }

        private void ClearCompetingMoveOrderLabels()
        {
            if (_combatFeedbackRootCache == null || !GodotObject.IsInstanceValid(_combatFeedbackRootCache))
                _combatFeedbackRootCache = _main?.GetNodeOrNull<Node3D>("GodotCombatFeedback3D");
            if (_combatFeedbackRootCache == null) return;
            for (var i = 0; i < _combatFeedbackRootCache.GetChildCount(); i++)
                if (_combatFeedbackRootCache.GetChild(i) is Label3D lbl && lbl.Visible && string.Equals(lbl.Text, "MOVE ORDER", StringComparison.Ordinal))
                { lbl.Visible = false; lbl.Text = ""; }
        }

        private void EmitCombatAttackPopup(Vector3 headPos, PlaytestActionResult res)
        {
            var isMelee = _isMeleeWeaponEquipped || res.State?.Combat?.IsMelee == true;
            var sum = res.Summary ?? "";
            if (_hasLiveShotResult)
            {
                // Ranged muzzle flash + thin tracer are owned by GodotFirearmsBallisticsSystem at the live Glock barrel; the old
                // eye-height CombatFeedback orb/beam duplicated it (Probe 07). Keep only the melee impact puff here.
                if (isMelee) _combatFeedback.SpawnImpactPuff(_liveShotImpactPos, _liveShotHitEnemy);
                if (!_liveShotHitEnemy) return;
                if (sum.Contains("block", StringComparison.OrdinalIgnoreCase)) { _combatFeedback.SpawnDefense(_liveShotHitEnemyHeadPos, blocked: true); return; }
                var liveCrit = isMelee || (_combatFeedback.TotalPopupsSpawned % 2 == 1);
                _combatFeedback.SpawnDamage(_liveShotHitEnemyHeadPos, liveCrit ? 64 : 28, liveCrit);
                return;
            }
            if (sum.Contains("no target", StringComparison.OrdinalIgnoreCase) || sum.Contains("empty", StringComparison.OrdinalIgnoreCase) || sum.Contains("reloading", StringComparison.OrdinalIgnoreCase)) return;
            var dmgPos = headPos + new Vector3(2.3f, 0.15f, 0.45f);
            if (sum.Contains("block", StringComparison.OrdinalIgnoreCase)) { _combatFeedback.SpawnDefense(dmgPos, blocked: true); return; }
            if (sum.Contains("dodge", StringComparison.OrdinalIgnoreCase) || sum.Contains("miss", StringComparison.OrdinalIgnoreCase)) return;
            var isCrit = isMelee || (_combatFeedback.TotalPopupsSpawned % 2 == 1);
            _combatFeedback.SpawnDamage(dmgPos, isCrit ? 64 : 28, isCrit);
        }

        private PlaytestActionResult ExecuteAlias(string canonicalAction, Dictionary<string, JsonElement> args) =>
            _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = canonicalAction, Args = args });

        private PlaytestActionResult ExecuteRawTier1(string action, Dictionary<string, JsonElement> args)
        {
            if (action == "inventory.refill_loot") _worldRenderer.MarkContainerOpened(false);
            return _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = action, Args = args });
        }

        private void ApplyPlaytestActionResult(string action, PlaytestActionResult res)
        {
            if (res?.State != null)
            {
                _cachedPlaytest = res.State;
                AlignCombatRecentFxToLiveShot(_cachedPlaytest.RecentFx);
                SyncActiveWeaponStateFromSnapshot(_cachedPlaytest);
                SyncCameraProfileFromMeta(_cachedPlaytest.WorldMeta, true);
                _worldRenderer.SyncFromSnapshot(_cachedPlaytest, _scene);
                if ((action == "vehicle.enter" || action == "vehicle_toggle") && _driveCtrl.IsActive && _cachedPlaytest.WorldMeta?.InVehicle != true)
                {
                    var axz = ResolveActionAnchorXZ();
                    _driveCtrl.SyncMountState(_cachedPlaytest.WorldMeta, axz, _directVisualYaw, SampleWalkableGroundY(axz.X, axz.Y));
                    _worldRenderer.ApplyDrivenPose(_driveCtrl);
                    if (_driveCtrl.JustExitedVehicle) _directPosXZ = new Vector2(_driveCtrl.LastExitPosition.X, _driveCtrl.LastExitPosition.Z);
                }
            }
            _lastActionToast = string.IsNullOrWhiteSpace(res?.Summary) ? action : res.Summary;
            _crimsonUi.Refresh(null, _cachedPlaytest, _physicsNav, _buildModeActive, _followPlayerCamera, _lastActionToast);
            SyncCameraModeButtonLabel();
        }

        private Vector2 ResolveActionAnchorXZ() =>
            _actors?.PlayerRoot != null ? new Vector2(_actors.PlayerRoot.GlobalPosition.X, _actors.PlayerRoot.GlobalPosition.Z) : (_camera != null ? _camera.TargetXZ : Vector2.Zero);

        private float SampleWalkableGroundY(float x, float z) =>
            ResolveInteriorFloorY(x, z, (_actors as GodotRealActorSystem)?.WalkableSurface is { } s ? s.SampleGroundY(_scene?.Terrain, x, z) : (_scene?.Terrain != null ? _scene.Terrain.Sample(x, z) : 0f));

        private static string ResolveActiveWeaponItemId(Dictionary<string, string> slots)
        {
            if (slots == null) return "";
            if (slots.TryGetValue("Primary", out var p) && !string.IsNullOrWhiteSpace(p)) return p;
            if (slots.TryGetValue("Secondary", out var s) && !string.IsNullOrWhiteSpace(s)) return s;
            if (slots.TryGetValue("Holster", out var h) && !string.IsNullOrWhiteSpace(h)) return h;
            return slots.TryGetValue("Melee", out var m) && !string.IsNullOrWhiteSpace(m) ? m : "";
        }

        private static PlaytestInventoryItemDto ResolveTargetWeaponItem(List<PlaytestInventoryItemDto> items, string requestedId, string activeItemId, string activeWeaponId)
        {
            if (items == null || items.Count == 0) return null;
            if (!string.IsNullOrWhiteSpace(requestedId)) for (var i = 0; i < items.Count; i++) if (string.Equals(items[i].ItemId, requestedId, StringComparison.OrdinalIgnoreCase)) return items[i];
            PlaytestInventoryItemDto fallback = null;
            for (var i = 0; i < items.Count; i++)
            {
                var it = items[i]; if (!it.IsWeapon) continue; fallback ??= it;
                var matchesItem = !string.IsNullOrWhiteSpace(activeItemId) && string.Equals(it.ItemId, activeItemId, StringComparison.OrdinalIgnoreCase);
                var matchesWep = !string.IsNullOrWhiteSpace(activeWeaponId) && activeWeaponId.StartsWith(it.ItemId, StringComparison.OrdinalIgnoreCase);
                if (!matchesItem && !matchesWep) return it;
            }
            return fallback;
        }

        private static readonly string[] MeleeKeywords = { "axe", "knife", "spear", "bat", "machete", "crowbar", "sword", "katana", "sledge", "hammer", "cue", "pan", "club" };
        private static readonly string[] HolsterSidearmKeywords = { "glock", "pistol", "revolver", "9mm", "handgun" };

        private static bool ContainsAnyKeyword(string a, string b, string[] keywords)
        {
            var s = $"{a} {b}";
            for (var i = 0; i < keywords.Length; i++) if (s.Contains(keywords[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool IsLikelyMeleeWeapon(string itemId, string displayName) => ContainsAnyKeyword(itemId, displayName, MeleeKeywords);
        private static bool IsHolsterSidearm(string itemId, string displayName) => ContainsAnyKeyword(itemId, displayName, HolsterSidearmKeywords);

        private static Dictionary<string, JsonElement> MergeDefaults(Dictionary<string, JsonElement> src, params (string Key, object Val)[] defaults)
        {
            var dict = src != null ? new Dictionary<string, JsonElement>(src, StringComparer.OrdinalIgnoreCase) : new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < defaults.Length; i++)
                if (!dict.ContainsKey(defaults[i].Key)) dict[defaults[i].Key] = JsonSerializer.SerializeToElement(defaults[i].Val);
            return dict;
        }

        private static string ReadStrArg(Dictionary<string, JsonElement> a, string key, string def) => a != null && a.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? def) : def;
        private static int ReadIntArg(Dictionary<string, JsonElement> a, string key, int def) => a != null && a.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var r) ? r : def;
        private static long ReadLongArg(Dictionary<string, JsonElement> a, string key, long def) => a != null && a.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var r) ? r : def;
        private static float ReadFloatArg(Dictionary<string, JsonElement> a, string key, float def) => a != null && a.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var r) ? r : def;
        private static bool ReadBoolArg(Dictionary<string, JsonElement> a, string key, bool def) => a != null && a.TryGetValue(key, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : def;

        private void BuildGhostPreview(Node3D parent)
        {
            _ghostValidMat = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.85f, 0.42f, 0.45f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            _ghostInvalidMat = new StandardMaterial3D { AlbedoColor = new Color(0.88f, 0.18f, 0.22f, 0.48f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            _ghostBox = new BoxMesh { Size = BuildPieceSizes[_selectedPieceIdx] };
            _ghostMesh = new MeshInstance3D { Name = "BuildGhostPreview", Mesh = _ghostBox, MaterialOverride = _ghostValidMat, Visible = false };
            parent.AddChild(_ghostMesh);
        }

        private void UpdateGhostGeometrySize() { if (_ghostBox != null) _ghostBox.Size = BuildPieceSizes[_selectedPieceIdx]; }

        private void UpdateGhostDefaultAheadOfCamera()
        {
            var focus = _camera != null ? _camera.TargetXZ : Vector2.Zero;
            _ghostWorldPos = new Vector3(focus.X, SampleWalkableGroundY(focus.X, focus.Y), focus.Y);
            _ghostValid = !_physicsNav.IsPlacementBlocked(_ghostWorldPos, BuildPieceSizes[_selectedPieceIdx] * 0.5f); SyncGhostVisualTransform();
        }

        private void UpdateBuildGhostFromScreenPos(Vector2 screenPos)
        {
            var cam = _camera?.Camera; if (cam == null) return;
            var from = cam.ProjectRayOrigin(screenPos);
            if (!_physicsNav.TryRaycastWorld(from, from + cam.ProjectRayNormal(screenPos) * BuildRayLength, out var hitPos, out _, out _)) return;
            _ghostWorldPos = hitPos; _ghostValid = !_physicsNav.IsPlacementBlocked(_ghostWorldPos, BuildPieceSizes[_selectedPieceIdx] * 0.5f); SyncGhostVisualTransform();
        }

        private void SyncGhostVisualTransform()
        {
            if (_buildGhost != null) { _buildGhost.SetPieceFootprint(BuildPieceSizes[_selectedPieceIdx]); _buildGhost.UpdatePreview(_ghostWorldPos, _buildYawDeg, _ghostValid, _blueprintBuild.FormatSelectedPieceIngredients(BuildPieceIds[_selectedPieceIdx])); }
            if (_ghostMesh != null) _ghostMesh.Visible = false;
        }

        private void TryPlaceBarricadeAtGhost()
        {
            if (!_ghostValid) { _lastActionToast = "Placement blocked by structure or obstacle"; return; }
            _blueprintBuild.PlaceBlueprint(BuildPieceIds[_selectedPieceIdx], _ghostWorldPos, _buildYawDeg, _bootFlow.WorldConfig);
        }

        private void OnBlueprintCompleted(ActiveBuildBlueprint bp)
        {
            if (bp == null) return;
            var recipe = GodotBlueprintCatalog.GetRecipe(bp.PieceId);
            _worldRenderer.AddConstructedBlueprintPiece(bp.PieceId, bp.Position, bp.YawDeg, bp.ResultQuality);
            _physicsNav.AddBarricadeObstacle(bp.Position, recipe.Size, Mathf.DegToRad(bp.YawDeg));
            DispatchPlaytest("build.place", Args(("pieceId", bp.PieceId), ("tier", 1), ("x", bp.Position.X), ("y", bp.Position.Y), ("z", bp.Position.Z), ("yawDeg", bp.YawDeg), ("free", true)));
        }
    }
}
