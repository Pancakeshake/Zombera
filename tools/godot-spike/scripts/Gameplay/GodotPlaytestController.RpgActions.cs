// GodotPlaytestController.RpgActions.cs — Partial wiring Tier-1 RPG/Meta actions:
// npc_talk (Social/Dialogue), trade_buy_sell (Economy buy+sell), wanted_escalate_clear (Wanted),
// and squad_order_formation (SimSquadEngine order + F6 formation / F7 job priority).

using System;
using System.Collections.Generic;
using System.Text.Json;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private static readonly string[] SimFormationsByPreset =
            { "DefensiveCircle", "Spread", "Wedge", "DefensiveCircle", "SpearWall" };

        private readonly GodotUnitHealthBars3D _unitBars = new();
        public GodotUnitHealthBars3D UnitBars => _unitBars;

        public bool IsAnyUiOverlayOpen =>
            IsBuildingDirectoryOpen ||
            _bootFlow.IsMenuActive || _buildModeActive || _crimsonUi.ActivePanelIndex >= 0
            || _coopLobby.IsOpen || _diagHelp.IsControlsOpen || _redPen.IsOpen || _lootPanel.IsOpen
            || _main?.NpcDialogueOverlay?.IsOpen == true || _main?.NpcSocialOverlay?.IsOpen == true;

        private void InitializeUnitBars(Godot.Node3D parent, bool hideHud) => _unitBars.Initialize(parent, hideHud);

        private void UpdateUnitBars(GameSimFrame frame, bool hideOverlay, float dt)
        {
            _unitBars.SetHidden(hideOverlay);
            _unitBars.Update(frame, _cachedPlaytest, _camera?.Camera, SampleWalkableGroundY, hideOverlay, dt);
        }

        public string ToggleUnitBars()
        {
            _unitBars.ShowUnitBars = !_unitBars.ShowUnitBars;
            _audio.PlayCue("ui_click");
            return _unitBars.ShowUnitBars ? "Unit Health Bars: ON" : "Unit Health Bars: OFF";
        }

        public UnitBarsSelfTestReport RunUnitBarsSelfTest(Godot.Vector2 centerXZ)
        {
            var anchor = new Godot.Vector3(centerXZ.X, SampleWalkableGroundY(centerXZ.X, centerXZ.Y), centerXZ.Y);
            return _unitBars.RunHeadlessSelfTest(anchor);
        }

        private PlaytestActionResult ExecuteNpcTalk(Dictionary<string, JsonElement> args)
        {
            var speaker = ReadStrArg(args, "speaker", "Mara Chen");
            var faction = ReadStrArg(args, "faction", "Civilians");
            var before = _simHost.GetPlaytestState();
            var beforeStanding = before?.WorldMeta?.FactionStandings != null
                && before.WorldMeta.FactionStandings.TryGetValue(faction, out var bs) ? bs : 0;

            var res = _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "meta.social", Args = args });
            var line = res?.State?.WorldMeta?.LastSocialLine ?? res?.Summary ?? "";
            var afterStanding = res?.State?.WorldMeta?.FactionStandings != null
                && res.State.WorldMeta.FactionStandings.TryGetValue(faction, out var asv) ? asv : beforeStanding;

            return new PlaytestActionResult
            {
                Ok = res != null && res.Ok && !string.IsNullOrWhiteSpace(line),
                Action = "npc_talk",
                Summary = $"{speaker} [{faction}]: {line}",
                Detail = new { speaker, faction, line, beforeStanding, afterStanding },
                State = res?.State
            };
        }

        private PlaytestActionResult ExecuteTradeBuySell(Dictionary<string, JsonElement> args)
        {
            var itemId = ReadStrArg(args, "itemId", "med_bandage");
            var qty = Math.Clamp(ReadIntArg(args, "qty", 1), 1, 10);

            var before = _simHost.GetPlaytestState();
            var beforeCash = before?.Inventory?.Cash ?? 0;
            var beforeQty = CountInventoryItem(before?.Inventory?.Items, itemId);

            var buyRes = _simHost.ExecutePlaytestAction(new PlaytestActionRequest
            {
                Action = "economy.buy",
                Args = Args(("itemId", itemId), ("qty", qty))
            });
            var afterBuyCash = buyRes?.State?.Inventory?.Cash ?? beforeCash;
            var afterBuyQty = CountInventoryItem(buyRes?.State?.Inventory?.Items, itemId);

            var sellRes = buyRes != null && buyRes.Ok
                ? _simHost.ExecutePlaytestAction(new PlaytestActionRequest
                {
                    Action = "economy.sell",
                    Args = Args(("itemId", itemId), ("qty", qty))
                })
                : buyRes;

            var afterSellCash = sellRes?.State?.Inventory?.Cash ?? afterBuyCash;
            var afterSellQty = CountInventoryItem(sellRes?.State?.Inventory?.Items, itemId);
            var ok = buyRes != null && buyRes.Ok && sellRes != null && sellRes.Ok
                && afterBuyCash < beforeCash && afterSellCash > afterBuyCash
                && afterBuyQty == beforeQty + qty && afterSellQty == beforeQty;

            return new PlaytestActionResult
            {
                Ok = ok,
                Action = "trade_buy_sell",
                Summary = ok
                    ? $"Trade verified ({itemId} x{qty}): ${beforeCash} -> ${afterBuyCash} -> ${afterSellCash}, qty {beforeQty}->{afterBuyQty}->{afterSellQty}"
                    : $"Trade failed: buy='{buyRes?.Summary}' sell='{sellRes?.Summary}'",
                Detail = new
                {
                    itemId, qty, beforeCash, afterBuyCash, afterSellCash,
                    netCashDelta = afterSellCash - beforeCash,
                    beforeQty, afterBuyQty, afterSellQty
                },
                State = sellRes?.State
            };
        }

        private PlaytestActionResult ExecuteWantedEscalateClear(Dictionary<string, JsonElement> args)
        {
            var crime = ReadStrArg(args, "crime", "Assault");
            if (!Enum.TryParse<Zombera.Wanted.CrimeKind>(crime, true, out var crimeKind))
                crimeKind = Zombera.Wanted.CrimeKind.Assault;
            _main?.FactionsWanted?.ReportCrime(crimeKind, $"Reported {crime}", ResolveActionAnchorXZ());

            var escRes = _simHost.ExecutePlaytestAction(new PlaytestActionRequest
            {
                Action = "wanted.commit",
                Args = Args(("crime", crime))
            });
            if ((escRes?.State?.WorldMeta?.WantedStars ?? 0) < 2)
                escRes = _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "wanted.commit", Args = Args(("crime", crime)) });

            var fwState = _main?.FactionsWanted?.WantedState;
            var escalatedStars = Math.Max(escRes?.State?.WorldMeta?.WantedStars ?? 0, fwState?.WantedLevel ?? 0);
            var escalatedHeat = Math.Max(escRes?.State?.WorldMeta?.WantedHeat ?? 0, fwState?.Heat ?? 0);
            var escalatedBounty = fwState?.BountyAmount ?? 0;
            var dispatch = escRes?.State?.WorldMeta?.WantedDispatchSummary ?? "";
            var officer = escRes?.State?.WorldMeta?.OfficerDecision ?? "";

            _main?.FactionsWanted?.ClearWanted("Cleared via law dispatch", syncToSimHost: false);
            var clearRes = _simHost.ExecutePlaytestAction(new PlaytestActionRequest
            {
                Action = "wanted.clear",
                Args = new Dictionary<string, JsonElement>()
            });
            var clearedStars = Math.Max(clearRes?.State?.WorldMeta?.WantedStars ?? -1, fwState?.WantedLevel ?? 0);
            var ok = escRes != null && escRes.Ok && clearRes != null && clearRes.Ok
                && escalatedStars >= 2 && clearedStars == 0;

            return new PlaytestActionResult
            {
                Ok = ok,
                Action = "wanted_escalate_clear",
                Summary = ok
                    ? $"Wanted verified ({crime}): 0* -> {escalatedStars}* (Heat {escalatedHeat}, ${escalatedBounty}, {dispatch}) -> 0* cleared"
                    : $"Wanted failed: escStars={escalatedStars} heat={escalatedHeat} clearedStars={clearedStars}",
                Detail = new { crime, escalatedStars, escalatedHeat, escalatedBounty, dispatch, officer, clearedStars },
                State = clearRes?.State
            };
        }

        private PlaytestActionResult ExecuteSquadOrderFormation(Dictionary<string, JsonElement> args)
        {
            var tac = _crimsonUi?.CaptureTacticalState() ?? new GodotTacticalSaveState();
            var beforeForm = tac.FormationPreset;
            var beforeSpacing = tac.FormationSpacing;
            var nextForm = args.ContainsKey("formation")
                ? Math.Clamp(ReadIntArg(args, "formation", (beforeForm + 1) % 5), 0, 4)
                : (beforeForm + 1) % 5;
            var nextSpacing = args.ContainsKey("spacing")
                ? Math.Clamp(ReadIntArg(args, "spacing", (beforeSpacing + 1) % 3), 0, 2)
                : (beforeSpacing + 1) % 3;

            tac.FormationPreset = nextForm;
            tac.FormationSpacing = nextSpacing;
            if (tac.JobPriorities != null && tac.JobPriorities.Length > 0)
                tac.JobPriorities[0] = (tac.JobPriorities[0] % 4) + 1;
            _crimsonUi?.ApplyTacticalState(tac);

            var simFormation = ReadStrArg(args, "formationName",
                SimFormationsByPreset[Math.Clamp(nextForm, 0, SimFormationsByPreset.Length - 1)]);
            var simOrder = ReadStrArg(args, "order", "Hold");
            var squadIdx = ReadIntArg(args, "squadIdx", _rtsOverlay.SelectedSquadIndex);
            var anchor = ResolveActionAnchorXZ();
            var frame = _simHost.Step(new GameSimStepRequest
            {
                Ticks = 1,
                FocusX = anchor.X,
                FocusZ = anchor.Y,
                SquadFormation = simFormation,
                SquadOrder = simOrder,
                SquadTargetX = anchor.X + 4f,
                SquadTargetZ = anchor.Y + 4f
            });

            var squadCount = frame?.Squad?.Count ?? 0;
            var activeForm = frame?.SquadFormation ?? "";
            var leadOrder = squadCount > 0 ? frame.Squad[0].Order : "";
            var ok = squadCount > 0
                && string.Equals(activeForm, simFormation, StringComparison.OrdinalIgnoreCase)
                && string.Equals(leadOrder, simOrder, StringComparison.OrdinalIgnoreCase);

            if (ok)
            {
                _squadVisuals.NotifySquadSelected(squadIdx);
                var formPos = new Godot.Vector3(anchor.X, SampleWalkableGroundY(anchor.X, anchor.Y), anchor.Y);
                var yaw = _actors?.PlayerRoot != null ? _actors.PlayerRoot.Rotation.Y : 0f;
                var spacingM = 2.4f + nextSpacing * 1.0f;
                _squadVisuals.ActivateFormationPreview(activeForm, leadOrder, formPos, yaw, spacingM, SampleWalkableGroundY);
            }

            return new PlaytestActionResult
            {
                Ok = ok,
                Action = "squad_order_formation",
                Summary = ok
                    ? $"Squad order '{leadOrder}' in {activeForm} (F6={nextForm}, spacing={nextSpacing}, squad={squadCount})"
                    : $"Squad order mismatch: form='{activeForm}' order='{leadOrder}' squad={squadCount}",
                Detail = new
                {
                    squadCount,
                    simFormation = activeForm,
                    squadOrder = leadOrder,
                    formationPreset = nextForm,
                    formationSpacing = nextSpacing,
                    leadJobPriority = tac.JobPriorities != null && tac.JobPriorities.Length > 0 ? tac.JobPriorities[0] : 1
                },
                State = _simHost.GetPlaytestState()
            };
        }

        private PlaytestActionResult ExecuteRtsMoveOrder(Dictionary<string, JsonElement> args)
        {
            var anchor = ResolveActionAnchorXZ();
            var tx = ReadFloatArg(args, "x", anchor.X + 8.5f);
            var tz = ReadFloatArg(args, "z", anchor.Y + 6.0f);
            var ty = SampleWalkableGroundY(tx, tz);
            var order = ReadStrArg(args, "order", "MoveTo");
            var squadIdx = ReadIntArg(args, "squadIdx", _rtsOverlay.SelectedSquadIndex);

            var frame = _rtsOverlay.IssueMoveOrder(new Godot.Vector3(tx, ty, tz), order, squadIdx, _simHost, _audio);
            var squadCount = frame?.Squad?.Count ?? 0;
            var leadOrder = squadCount > 0 ? frame.Squad[0].Order : "";
            var ok = _rtsOverlay.MarkerActive && squadCount > 0
                && string.Equals(leadOrder, order, StringComparison.OrdinalIgnoreCase);
            if (ok)
            {
                if (squadIdx == 0 || (_selectedSquadMask & 1) != 0) _directMoveTargetXZ = new Godot.Vector2(tx, tz);
                _squadVisuals.NotifySquadSelected(squadIdx);
                _squadVisuals.NotifyWaypointPulse(new Godot.Vector3(tx, ty, tz), leadOrder.Contains("Attack", StringComparison.OrdinalIgnoreCase));
                var yaw = MathF.Atan2(tx - anchor.X, tz - anchor.Y);
                _squadVisuals.ActivateFormationPreview(
                    _squadVisuals.ActiveFormation, leadOrder, new Godot.Vector3(tx, ty, tz), yaw, 3.0f, SampleWalkableGroundY);
            }

            return new PlaytestActionResult
            {
                Ok = ok,
                Action = "rts_move_order",
                Summary = ok
                    ? $"RTS {leadOrder} Squad [{squadIdx + 1}] -> ({tx:F1}, {tz:F1}) [marker active]"
                    : $"RTS move order failed: marker={_rtsOverlay.MarkerActive} order='{leadOrder}' squad={squadCount}",
                Detail = new
                {
                    targetX = MathF.Round(tx, 2),
                    targetY = MathF.Round(ty, 2),
                    targetZ = MathF.Round(tz, 2),
                    order = leadOrder,
                    squadIdx,
                    squadCount,
                    selectedSquadCount = SelectedSquadCount,
                    cameraMode = ActiveCameraControlMode.ToString(),
                    collisionSegments = CollisionSegmentCount,
                    fenceSegments = FenceCollisionSegmentCount,
                    isVaulting = IsPlayerVaulting,
                    jumpOffsetY = MathF.Round(PlayerJumpOffsetY, 2),
                    equippedWeaponKey = (_actors as GodotRealActorSystem)?.ActiveEquippedWeaponKey ?? "",
                    isMeleeEquipped = _isMeleeWeaponEquipped,
                    markerActive = _rtsOverlay.MarkerActive
                },
                State = _simHost.GetPlaytestState()
            };
        }

        private PlaytestActionResult ExecuteApplyCreatorProfile(Dictionary<string, JsonElement> args)
        {
            var current = GodotCharacterCreatorBridge.CaptureActiveProfile(_actors, _bootFlow?.WorldConfig);
            var reqProfile = new CharacterAppearanceProfile
            {
                Name = ReadStrArg(args, "name", current.Name),
                Gender = ReadStrArg(args, "gender", current.Gender),
                OutfitPreset = ReadStrArg(args, "outfit", ReadStrArg(args, "outfitPreset", current.OutfitPreset)),
                JacketIdx = ReadIntArg(args, "jacketIdx", current.JacketIdx),
                PantsIdx = ReadIntArg(args, "pantsIdx", current.PantsIdx),
                SkinTintIdx = ReadIntArg(args, "skinTintIdx", current.SkinTintIdx),
                HairTintIdx = ReadIntArg(args, "hairTintIdx", current.HairTintIdx),
                SkinTintHex = ReadStrArg(args, "skinTint", ReadStrArg(args, "skinTintHex", current.SkinTintHex)),
                HairTintHex = ReadStrArg(args, "hairTint", ReadStrArg(args, "hairTintHex", current.HairTintHex)),
                ClothingTintHex = ReadStrArg(args, "clothingTint", ReadStrArg(args, "clothingTintHex", current.ClothingTintHex)),
                BodyDna = current.BodyDna
            };

            var applied = GodotCharacterCreatorBridge.ApplyToLiveRig(
                reqProfile, _actors, _bootFlow?.WorldConfig, _crimsonUi);
            var realActors = _actors as GodotRealActorSystem;
            var rigIsFemale = realActors != null && realActors.PlayerIsFemale;
            var attachedGarments = realActors?.AttachedPlayerGarmentCount ?? 0;
            var wantFemale = string.Equals(applied.Gender, "Female", StringComparison.OrdinalIgnoreCase);
            var genderOk = realActors == null || !realActors.PlayerGlbLoaded || rigIsFemale == wantFemale;
            var ok = !string.IsNullOrWhiteSpace(applied.Name) && genderOk;

            return new PlaytestActionResult
            {
                Ok = ok,
                Action = "apply_creator_profile",
                Summary = ok
                    ? $"Applied Creator Rig: {applied.Name} ({applied.Gender}, {applied.OutfitPreset}, {applied.ClothingTintHex}, {attachedGarments} garments)"
                    : $"Creator profile mismatch: wantFemale={wantFemale} rigIsFemale={rigIsFemale}",
                Detail = new
                {
                    name = applied.Name,
                    gender = applied.Gender,
                    rigIsFemale,
                    outfitPreset = applied.OutfitPreset,
                    skinTintHex = applied.SkinTintHex,
                    hairTintHex = applied.HairTintHex,
                    clothingTintHex = applied.ClothingTintHex,
                    attachedGarments,
                    playerGlbLoaded = realActors?.PlayerGlbLoaded ?? false
                },
                State = _simHost.GetPlaytestState()
            };
        }

        private PlaytestActionResult ExecuteDriveVehicleStep(Dictionary<string, JsonElement> args)
        {
            var throttle = ReadFloatArg(args, "throttle", 1.0f);
            var steer = ReadFloatArg(args, "steer", 0.25f);
            var seconds = ReadFloatArg(args, "seconds", 0.6f);
            var boost = ReadBoolArg(args, "boost", false);

            var snap = _simHost.GetPlaytestState();
            if (snap?.WorldMeta?.InVehicle != true && snap?.WorldMeta?.MountedHorse != true)
            {
                var mountRes = _simHost.ExecutePlaytestAction(new PlaytestActionRequest
                {
                    Action = "vehicle.enter",
                    Args = new Dictionary<string, JsonElement>()
                });
                snap = mountRes?.State ?? _simHost.GetPlaytestState();
            }

            var anchor = ResolveActionAnchorXZ();
            var anchorYaw = _actors?.PlayerRoot != null ? _actors.PlayerRoot.Rotation.Y : 0f;
            var sampler = (_actors as GodotRealActorSystem)?.WalkableSurface;
            _driveCtrl.SyncMountState(snap?.WorldMeta, anchor, anchorYaw, SampleWalkableGroundY(anchor.X, anchor.Y));
            _worldRenderer.SyncFromSnapshot(snap, _scene);

            var rep = _driveCtrl.StepProgrammatic(
                throttle, steer, seconds, boost, _simHost, _scene?.Terrain, sampler, _camera, _audio);
            _worldRenderer.ApplyDrivenPose(_driveCtrl);

            var ok = rep.DistanceMovedM > 2.5f && rep.GroundDeltaM <= 0.15f;
            return new PlaytestActionResult
            {
                Ok = ok,
                Action = "drive_vehicle_step",
                Summary = ok
                    ? $"Drove {rep.DistanceMovedM:F2}m @ {rep.SpeedKmh:F1} km/h (pitch {rep.PitchDeg:F1}°, roll {rep.RollDeg:F1}°, groundDelta {rep.GroundDeltaM:F3}m)"
                    : $"Drive step insufficient: dist={rep.DistanceMovedM:F2}m groundDelta={rep.GroundDeltaM:F3}m",
                Detail = new
                {
                    startX = MathF.Round(rep.StartX, 2),
                    startZ = MathF.Round(rep.StartZ, 2),
                    endX = MathF.Round(rep.EndX, 2),
                    endY = MathF.Round(rep.EndY, 2),
                    endZ = MathF.Round(rep.EndZ, 2),
                    distanceMovedM = MathF.Round(rep.DistanceMovedM, 2),
                    speedKmh = MathF.Round(rep.SpeedKmh, 1),
                    pitchDeg = MathF.Round(rep.PitchDeg, 1),
                    rollDeg = MathF.Round(rep.RollDeg, 1),
                    groundDeltaM = MathF.Round(rep.GroundDeltaM, 3),
                    headlightsOn = rep.HeadlightsOn,
                    isBraking = rep.IsBraking
                },
                State = _simHost.GetPlaytestState()
            };
        }

        public bool TrySwitchUiScreen(string screenKey)
        {
            if (string.IsNullOrWhiteSpace(screenKey)) return false;
            var key = screenKey.Trim().ToLowerInvariant();
            if (_diagHelp.TryHandleUiScreen(key, EnsurePlayingState, _crimsonUi.ClosePanel)) return true;
            if (key == "coop_lobby" || key == "coop")
            {
                EnsurePlayingState();
                _crimsonUi.ClosePanel();
                _coopLobby.Open();
                return true;
            }
            _coopLobby.Close();
            if (key == "pause")
            {
                _crimsonUi.ClosePanel();
                _bootFlow.OpenPauseMenu();
                return true;
            }
            if (key == "load_save" || key == "load")
            {
                _crimsonUi.ClosePanel();
                _bootFlow.OpenLoadSaveBrowser(true);
                return true;
            }
            if (key == "creator")
            {
                _crimsonUi.ClosePanel();
                _bootFlow.OpenCharacterCreator();
                return true;
            }
            if (key == "hud" || key == "close")
            {
                EnsurePlayingState();
                _crimsonUi.SetVisible(true);
                _crimsonUi.ClosePanel();
                return true;
            }
            if (key == "trade")
            {
                EnsurePlayingState();
                _crimsonUi.SetVisible(true);
                if (_crimsonUi.ActivePanelIndex != 8) _crimsonUi.ToggleTradePanel();
                return true;
            }
            if (key.Length >= 2 && key[0] == 'f' && int.TryParse(key.Substring(1), out var fn) && fn >= 1 && fn <= 8)
            {
                EnsurePlayingState();
                _crimsonUi.SetVisible(true);
                if (_crimsonUi.ActivePanelIndex != fn - 1) _crimsonUi.TogglePanel(fn - 1);
                return true;
            }
            return false;
        }

        private static int CountInventoryItem(List<PlaytestInventoryItemDto> items, string itemId)
        {
            var total = 0;
            if (items == null) return 0;
            for (var i = 0; i < items.Count; i++)
                if (string.Equals(items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
                    total += items[i].Quantity;
            return total;
        }
    }
}
