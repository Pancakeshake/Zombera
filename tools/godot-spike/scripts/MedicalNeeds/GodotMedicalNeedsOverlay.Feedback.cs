// GodotMedicalNeedsOverlay.Feedback.cs — L17 zero-allocation screen-edge bleeding/bandaging/
// stamina/hunger/thirst visual feedback vignette strips & non-overlapping bottom-right alert pill.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotMedicalNeedsOverlay
    {
        public const float AlertPillOffsetLeft = -318f;
        public const float AlertPillOffsetRight = -18f;
        public const float AlertPillOffsetTop = -152f;
        public const float AlertPillOffsetBottom = -118f;

        private static readonly Color ColBleedVignette = new(0.88f, 0.08f, 0.12f, 1f);
        private static readonly Color ColBandageVignette = new(0.18f, 0.84f, 0.62f, 1f);
        private static readonly Color ColStaminaVignette = new(0.92f, 0.66f, 0.18f, 1f);
        private static readonly Color ColThirstVignette = new(0.22f, 0.72f, 0.92f, 1f);
        private static readonly Color ColHypoVignette = new(0.38f, 0.78f, 0.98f, 1f);
        private static readonly Color ColInfectVignette = new(0.68f, 0.24f, 0.88f, 1f);

        private readonly ColorRect[] _edgeBars = new ColorRect[4];
        private StyleBoxFlat _fridgeBoxOn, _fridgeBoxOff;
        private StyleBoxFlat _alertBoxCritical, _alertBoxWarn, _alertBoxBandage, _alertBoxHeat;

        private int _lastAlertBoxBucket = -1;
        private int _lastAlertSignature = int.MinValue;
        private int _lastHeatKey = int.MinValue;
        private bool _lastHeatFound;
        private bool _lastFridgePowerState;
        private bool _fridgeStyleApplied;
        private float _drawerRefreshAccumSec;
        private int _lastDrawerHash = int.MinValue;

        public bool IsAlertPillClearOfHudDecks =>
            _alertPill == null || !GodotObject.IsInstanceValid(_alertPill)
                ? AlertPillOffsetBottom <= -114f
                : _alertPill.AnchorLeft >= 0.99f && _alertPill.OffsetBottom <= -114f;

        public float ActiveVignetteAlpha { get; private set; }

        private void InitCachedStylesAndEdgeFeedback(CanvasLayer parent)
        {
            _fridgeBoxOn = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelCard, GodotCrimsonTheme.HpGood, 1, 2, 8, 5, leftSlashW: 3);
            _fridgeBoxOff = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelCard, GodotCrimsonTheme.CrimsonBright, 1, 2, 8, 5, leftSlashW: 3);
            _alertBoxCritical = GodotCrimsonTheme.MakeBox(new Color(0.20f, 0.04f, 0.06f, 0.95f), GodotCrimsonTheme.CrimsonBright, 2, 2, 8, 4, leftSlashW: 3);
            _alertBoxWarn = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.AmberWarn, 1, 2, 8, 4, leftSlashW: 3);
            _alertBoxBandage = GodotCrimsonTheme.MakeBox(new Color(0.05f, 0.16f, 0.12f, 0.95f), GodotCrimsonTheme.HpGood, 1, 2, 8, 4, leftSlashW: 3);
            _alertBoxHeat = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, 1, 2, 8, 4, leftSlashW: 3);

            // 4 ultra-thin mouse-ignoring viewport edge strips for bleeding / bandaging / needs feedback
            _edgeBars[0] = MakeEdgeStrip("MedEdgeTop", 0f, 1f, 0f, 0f, 0f, 0f, 0f, 10f);
            _edgeBars[1] = MakeEdgeStrip("MedEdgeBottom", 0f, 1f, 1f, 1f, 0f, 0f, -10f, 0f);
            _edgeBars[2] = MakeEdgeStrip("MedEdgeLeft", 0f, 0f, 0f, 1f, 0f, 10f, 0f, 0f);
            _edgeBars[3] = MakeEdgeStrip("MedEdgeRight", 1f, 1f, 0f, 1f, -10f, 0f, 0f, 0f);
            for (var i = 0; i < 4; i++) parent.AddChild(_edgeBars[i]);
        }

        private static ColorRect MakeEdgeStrip(
            string name, float al, float ar, float at, float ab, float ol, float or_, float ot, float ob) =>
            new()
            {
                Name = name, Visible = false,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                AnchorLeft = al, AnchorRight = ar, AnchorTop = at, AnchorBottom = ab,
                OffsetLeft = ol, OffsetRight = or_, OffsetTop = ot, OffsetBottom = ob,
                Color = new Color(0f, 0f, 0f, 0f)
            };

        private void HideEdgeFeedback()
        {
            ActiveVignetteAlpha = 0f;
            for (var i = 0; i < 4; i++)
                if (_edgeBars[i] != null && GodotObject.IsInstanceValid(_edgeBars[i])) _edgeBars[i].Visible = false;
        }

        private void UpdateEdgeFeedback(bool visible)
        {
            if (!visible || _system == null) { HideEdgeFeedback(); return; }
            var cue = _system.FeedbackCue;
            var alpha = cue.VignetteAlpha;
            ActiveVignetteAlpha = alpha;
            if (alpha <= 0.01f) { HideEdgeFeedback(); return; }

            var baseCol = cue.ActiveAlert switch
            {
                MedicalAlertKind.Bleeding => ColBleedVignette,
                MedicalAlertKind.Bandaging => ColBandageVignette,
                MedicalAlertKind.Dehydrated => ColThirstVignette,
                MedicalAlertKind.Hypothermic => ColHypoVignette,
                MedicalAlertKind.Infected => ColInfectVignette,
                _ => ColStaminaVignette
            };
            var col = new Color(baseCol.R, baseCol.G, baseCol.B, alpha);
            for (var i = 0; i < 4; i++)
            {
                if (_edgeBars[i] == null || !GodotObject.IsInstanceValid(_edgeBars[i])) continue;
                _edgeBars[i].Color = col;
                _edgeBars[i].Visible = true;
            }
        }

        private void SyncHeatSourceZeroAlloc(Vector3 playerPos)
        {
            _nearHeatSource = GodotCampfireCookingVfx.TryFindNearestHeatSourceNoAlloc(
                _host, playerPos, out _nearestHeatPos, out var distM, out var outpostIdx, out var isFireCell);
            var distHalfM = _nearHeatSource ? (int)MathF.Round(distM * 2f) : -1;
            var heatKey = (outpostIdx << 12) ^ (isFireCell ? 0x400 : 0) ^ (distHalfM & 0x3FF);
            if (heatKey == _lastHeatKey && _nearHeatSource == _lastHeatFound) return;
            _lastHeatKey = heatKey;
            _lastHeatFound = _nearHeatSource;
            _heatSourceLabel = _nearHeatSource
                ? GodotCampfireCookingVfx.FormatHeatSourceLabel(_host, outpostIdx, isFireCell, distHalfM * 0.5f)
                : "NO HEAT SOURCE";
        }

        private void UpdateCompactAlertPillZeroAlloc()
        {
            if (_alertPill == null || !GodotObject.IsInstanceValid(_alertPill) || _system == null) return;
            var cue = _system.FeedbackCue;
            var hasAlert = cue.ActiveAlert != MedicalAlertKind.None || _system.Needs.FoodPoisoningSec > 0f;
            var show = hasAlert || _nearHeatSource;
            _alertPill.Visible = show;
            if (!show) return;

            var bucket = cue.IsCritical ? 3
                : cue.ActiveAlert == MedicalAlertKind.Bandaging ? 2
                : hasAlert ? 1 : 0;
            if (bucket != _lastAlertBoxBucket)
            {
                _lastAlertBoxBucket = bucket;
                var box = bucket switch
                {
                    3 => _alertBoxCritical,
                    2 => _alertBoxBandage,
                    1 => _alertBoxWarn,
                    _ => _alertBoxHeat
                };
                _alertPill.AddThemeStyleboxOverride("panel", box);
            }

            var sig = ComputeAlertTextSignature(cue);
            if (sig == _lastAlertSignature) return;
            _lastAlertSignature = sig;
            _alertBtn.Text = FormatAlertPillLabel(cue);
        }

        private int ComputeAlertTextSignature(in MedicalFeedbackCue cue)
        {
            var n = _system.Needs;
            var sig = ((int)cue.ActiveAlert << 20) ^ (_nearHeatSource ? 1 << 19 : 0) ^ (_lastHeatKey & 0x3FF);
            sig ^= ((int)MathF.Round(n.Hunger) & 0x7F) << 12;
            sig ^= ((int)MathF.Round(n.Thirst) & 0x7F) << 5;
            sig ^= ((int)MathF.Round(n.Stamina) & 0x1F);
            return sig;
        }

        private string FormatAlertPillLabel(in MedicalFeedbackCue cue)
        {
            var n = _system.Needs;
            if (cue.ActiveAlert == MedicalAlertKind.Bleeding) return "[CTRL+M] BLEEDING — APPLY BANDAGE";
            if (cue.ActiveAlert == MedicalAlertKind.Infected) return "[CTRL+M] INFECTION — USE ANTIBIOTICS";
            if (cue.ActiveAlert == MedicalAlertKind.Fracture) return "[CTRL+M] FRACTURE — APPLY SPLINT";
            if (cue.ActiveAlert == MedicalAlertKind.Hypothermic) return $"[CTRL+M] HYPOTHERMIA ({n.BodyTempC:F1}°C)";
            if (n.FoodPoisoningSec > 0f) return "[CTRL+M] FOOD POISONING";
            if (cue.ActiveAlert == MedicalAlertKind.Dehydrated) return $"[CTRL+M] DEHYDRATED ({n.Thirst:F0}%)";
            if (cue.ActiveAlert == MedicalAlertKind.Hungry) return $"[CTRL+M] HUNGRY ({n.Hunger:F0}%)";
            if (cue.ActiveAlert == MedicalAlertKind.StaminaLow) return $"[CTRL+M] WINDED · STAMINA {n.Stamina:F0}%";
            if (cue.ActiveAlert == MedicalAlertKind.Bandaging) return "[CTRL+M] BANDAGED — RECOVERING";
            return $"[CTRL+M] {_heatSourceLabel} · COOK/BOIL";
        }

        private int ComputeDrawerStateHash()
        {
            var n = _system.Needs;
            var h = ((int)_selectedZone << 24) ^ (_system.GridPowerAvailable ? 1 << 23 : 0) ^ (_lastHeatKey & 0xFF);
            h = (h * 31) ^ (int)MathF.Round(n.Hunger) ^ ((int)MathF.Round(n.Thirst) << 7) ^ ((int)MathF.Round(n.Stamina) << 14);
            h = (h * 31) ^ (int)MathF.Round(n.Fatigue) ^ ((int)MathF.Round(n.Morale) << 7) ^ ((int)MathF.Round(_system.Vitals.Blood) << 14);
            h = (h * 31) ^ _system.Pantry.Count ^ (_lastFeedback.GetHashCode() & 0xFFFF);
            for (var i = 0; i < GodotMedicalAndSurvivalSystem.ZoneCount; i++)
            {
                var z = _system.Zones[i];
                h = (h * 31) ^ (int)MathF.Round(z.Hp) ^ ((int)z.Conditions << 8) ^ (z.Bandaged ? 1 << 16 : 0) ^ (z.Splinted ? 1 << 17 : 0);
            }
            return h;
        }
    }
}
