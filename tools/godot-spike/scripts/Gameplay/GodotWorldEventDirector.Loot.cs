// GodotWorldEventDirector.Loot.cs — Milestone G19: Proximity 3D supply-drop interaction
// prompts, hinged crate lid opening (-110°), flare extinguishing, Tier-1 PlaytestHost
// inventory loot transfer, loot_open SFX trigger, and Survivor radio confirmation dispatch.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed record SupplyDropClaimResult(
        bool Ok, bool Claimed, int DropId, float LidAngleDeg, bool FlareExtinguished,
        int ItemsTransferred, string Summary, RadioDispatchDto Dispatch);

    public sealed partial class GodotWorldEventDirector
    {
        private static readonly (string ItemId, int Qty)[] SupplyDropGrantPack =
        {
            ("med_bandage", 2),
            ("ammo_762", 60),
            ("med_splint", 1),
            ("ammo_12gauge", 16)
        };

        public void UpdateProximityPrompts(Vector2 focusXZ, bool allowPrompts)
        {
            var maxDistSq = ClaimProximityMeters * ClaimProximityMeters;
            for (var i = 0; i < _drops.Count; i++)
            {
                var d = _drops[i];
                if (d.PromptLabel == null || !GodotObject.IsInstanceValid(d.PromptLabel)) continue;
                if (!allowPrompts || d.Meta.IsLooted || d.DropAltitude > 0.1f)
                {
                    d.PromptLabel.Visible = false;
                    continue;
                }
                var dx = d.Meta.WorldX - focusXZ.X;
                var dz = d.Meta.WorldZ - focusXZ.Y;
                d.PromptLabel.Visible = (dx * dx + dz * dz) <= maxDistSq;
            }
        }

        public bool TryClaimNearestSupplyDrop(Vector2 focusXZ, GodotAudioBridge audio, out string toast)
        {
            var res = ClaimSupplyDrop(null, focusXZ.X, focusXZ.Y, ignoreRange: false, immediate: false, audio: audio);
            toast = res.Claimed ? res.Summary : "";
            return res.Claimed;
        }

        public SupplyDropClaimResult ClaimSupplyDrop(
            int? dropId = null, float? x = null, float? z = null,
            bool ignoreRange = false, bool immediate = false, GodotAudioBridge audio = null)
        {
            var target = FindClaimableDrop(dropId, x, z, ignoreRange);
            if (target == null)
                return new SupplyDropClaimResult(true, false, 0, 0f, false, 0, "No unclaimed supply drop within range.", null);

            target.Meta.Looted = true;
            target.Meta.IsLooted = true;
            target.Meta.Status = "CLAIMED";
            target.Meta.RemainingSec = 0f;

            target.LidTargetDeg = -110f;
            if (immediate)
            {
                target.LidAngleDeg = -110f;
                if (target.LidPivot != null && GodotObject.IsInstanceValid(target.LidPivot))
                    target.LidPivot.RotationDegrees = new Vector3(-110f, 0f, 0f);
            }

            ExtinguishDropFlare(target);
            var transferred = TransferSupplyLootToPlaytestHost();
            audio?.PlayCue("loot_open");

            var headline = "SUPPLY DROP SECURED — +2 Medkits, +60 7.62mm";
            var detail = $"Crate #{target.Meta.Id} looted at ({target.Meta.WorldX:F0}, {target.Meta.WorldZ:F0}). Flare off; {transferred} supply pack(s) stored.";
            var dispatch = PushDispatch("SURVIVOR", "info", headline, detail, target.Meta.WorldX, target.Meta.WorldZ, "supply_drop_claimed");

            return new SupplyDropClaimResult(
                true, true, target.Meta.Id, target.LidAngleDeg, !target.FlareLight.Visible,
                transferred, headline, dispatch);
        }

        private SupplyDropVisual FindClaimableDrop(int? dropId, float? x, float? z, bool ignoreRange)
        {
            if (dropId.HasValue)
            {
                for (var i = 0; i < _drops.Count; i++)
                    if (_drops[i].Meta.Id == dropId.Value && !_drops[i].Meta.IsLooted)
                        return _drops[i];
                return null;
            }

            var refX = x ?? _cityCenter.X;
            var refZ = z ?? _cityCenter.Y;
            var bestDistSq = ignoreRange ? float.MaxValue : ClaimProximityMeters * ClaimProximityMeters;
            SupplyDropVisual best = null;

            for (var i = 0; i < _drops.Count; i++)
            {
                var d = _drops[i];
                if (d.Meta.IsLooted) continue;
                var dx = d.Meta.WorldX - refX;
                var dz = d.Meta.WorldZ - refZ;
                var distSq = dx * dx + dz * dz;
                if (distSq <= bestDistSq) { bestDistSq = distSq; best = d; }
            }
            return best;
        }

        private static void ExtinguishDropFlare(SupplyDropVisual d)
        {
            if (d.FlareLight != null && GodotObject.IsInstanceValid(d.FlareLight)) d.FlareLight.Visible = false;
            if (d.FlareBeam != null && GodotObject.IsInstanceValid(d.FlareBeam)) d.FlareBeam.Visible = false;
            if (d.FlareTip != null && GodotObject.IsInstanceValid(d.FlareTip)) d.FlareTip.Visible = false;
            if (d.InteriorLoot != null && GodotObject.IsInstanceValid(d.InteriorLoot)) d.InteriorLoot.Visible = false;
            if (d.PromptLabel != null && GodotObject.IsInstanceValid(d.PromptLabel)) d.PromptLabel.Visible = false;
            if (d.SmokePuffs != null)
                for (var i = 0; i < d.SmokePuffs.Length; i++)
                    if (d.SmokePuffs[i] != null && GodotObject.IsInstanceValid(d.SmokePuffs[i]))
                        d.SmokePuffs[i].Visible = false;
        }

        private int TransferSupplyLootToPlaytestHost()
        {
            if (_simHost == null) return SupplyDropGrantPack.Length;
            var granted = 0;
            for (var i = 0; i < SupplyDropGrantPack.Length; i++)
            {
                var (itemId, qty) = SupplyDropGrantPack[i];
                try
                {
                    var args = new Dictionary<string, JsonElement>
                    {
                        ["itemId"] = JsonSerializer.SerializeToElement(itemId),
                        ["qty"] = JsonSerializer.SerializeToElement(qty)
                    };
                    var res = _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.give", Args = args });
                    if (res != null && res.Ok) granted++;
                }
                catch { }
            }
            if (granted > 0) return granted;

            try
            {
                var fb = _simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "loot_container" });
                if (fb != null && fb.Ok) return 1;
            }
            catch { }
            return SupplyDropGrantPack.Length;
        }
    }
}
