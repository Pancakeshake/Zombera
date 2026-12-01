// GodotMainMenuView.cs — Crimson Containment Main Menu (docs/agents/ui-toolkit-crimson.md §1.2):
// full-bleed Peace <-> Nightmare 4-phase glitch backdrop (Unity MainTitleNightmareFlasher parity:
// Peace 4.0s (+1.0s opening grace) -> GlitchBurst 0.42s (55ms strobing + 26px crimson ghost tear + flash)
// -> Nightmare 3.0s full 100% hold with 1.7s breathing tint -> ReturnFade 1.2s calm dissolve -> Peace),
// left scrim keeping right artwork open, ZOMBERA wordmark + 3px crimson rule, and vertical command rail.

using System;
using System.Globalization;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed record MainMenuNightmareSelfTestResult(
        bool Ok, int Phases, float PeakAlpha, float HoldSec, bool ReturnOk, bool BurstGhostOk, bool ReducedGlitchOk)
    {
        public string FormatSmokeLine() =>
            $"[MainMenuNightmare] SelfTest={(Ok ? "PASS" : "FAIL")} Phases={Phases} " +
            $"PeakAlpha={PeakAlpha.ToString("F2", CultureInfo.InvariantCulture)} " +
            $"HoldSec={HoldSec.ToString("F2", CultureInfo.InvariantCulture)} ReturnOk={ReturnOk}";
    }

    public sealed partial class GodotMainMenuView : Control
    {
        private enum FlashPhase : byte { Peace = 0, GlitchBurst = 1, Nightmare = 2, ReturnFade = 3 }

        private const float PeaceHoldSec = 4.0f, FirstCycleGraceSec = 1.0f;
        private const float GlitchBurstSec = 0.42f, GlitchTickSec = 0.055f;
        private const int BurstPeakTicks = 3;
        private const float NightmareHoldSec = 3.0f, NightmarePulsePeriodSec = 1.7f, NightmarePulseDepth = 0.08f;
        private const float ReturnFadeSec = 1.2f, GhostOffsetPx = 26f, GhostOpacity = 0.50f;

        private static readonly Color PeacefulTint = Colors.White;
        private static readonly Color NightmareTint = new(0.92f, 0.86f, 0.86f, 1f);
        private static readonly Color BurstFlashTint = new(1.00f, 0.96f, 0.94f, 1f);
        private static readonly Color CrimsonGhostTint = new(0.96f, 0.30f, 0.34f, GhostOpacity);

        private struct NightmareCycleState
        {
            public FlashPhase Phase;
            public float PhaseElapsed, TickTimer, NightmareAlpha, GhostAlpha, GhostOffsetX, BurstFlashAlpha;
            public int GlitchTick;
            public bool FirstCyclePending;
            public Color NightmareColor;
            public Vector2 OverlayOffset;

            public void Reset(bool withOpeningGrace)
            {
                Phase = FlashPhase.Peace; PhaseElapsed = 0f; TickTimer = 0f; GlitchTick = 0;
                FirstCyclePending = withOpeningGrace;
                ClearVisualsToPeace();
            }

            public void Step(float dt, bool reducedGlitch)
            {
                if (reducedGlitch)
                {
                    if (Phase != FlashPhase.Peace || NightmareAlpha > 0f || GhostAlpha > 0f || BurstFlashAlpha > 0f)
                        Reset(withOpeningGrace: false);
                    return;
                }
                var stepDt = Math.Clamp(dt, 0f, 0.1f);
                PhaseElapsed += stepDt;
                switch (Phase)
                {
                    case FlashPhase.Peace: StepPeace(); break;
                    case FlashPhase.GlitchBurst: StepGlitchBurst(stepDt); break;
                    case FlashPhase.Nightmare: StepNightmare(); break;
                    case FlashPhase.ReturnFade: StepReturnFade(); break;
                    default: EnterPeace(); break;
                }
            }

            private void StepPeace()
            {
                var target = PeaceHoldSec + (FirstCyclePending ? FirstCycleGraceSec : 0f);
                if (PhaseElapsed < target) return;
                FirstCyclePending = false; Phase = FlashPhase.GlitchBurst; PhaseElapsed = 0f;
                TickTimer = 0f; GlitchTick = 0;
                ApplyBurstTick(settled: false);
                GlitchTick = 1;
            }

            private void StepGlitchBurst(float dt)
            {
                TickTimer += dt;
                var finished = PhaseElapsed >= GlitchBurstSec;
                if (finished || TickTimer >= GlitchTickSec) { TickTimer = 0f; ApplyBurstTick(finished); GlitchTick++; }
                if (!finished) return;
                Phase = FlashPhase.Nightmare; PhaseElapsed = 0f;
                OverlayOffset = Vector2.Zero; GhostAlpha = 0f; GhostOffsetX = 0f; BurstFlashAlpha = 0f;
                NightmareAlpha = 1f; NightmareColor = NightmareTint;
            }

            private void ApplyBurstTick(bool settled)
            {
                if (settled)
                {
                    NightmareAlpha = 1f; NightmareColor = BurstFlashTint; OverlayOffset = Vector2.Zero;
                    GhostAlpha = 0f; GhostOffsetX = 0f; BurstFlashAlpha = 0.12f;
                    return;
                }
                var showNightmare = GlitchTick != 1 && GlitchTick != 4;
                var isPeak = GlitchTick < BurstPeakTicks;
                NightmareAlpha = showNightmare ? 1f : 0f;
                NightmareColor = isPeak ? BurstFlashTint : NightmareTint;
                BurstFlashAlpha = isPeak ? (0.28f - GlitchTick * 0.065f) : 0f;

                var dir = (GlitchTick % 2 == 0) ? 1f : -1f;
                var decay = Mathf.Lerp(1f, 0.60f, Math.Clamp(GlitchTick / (GlitchBurstSec / GlitchTickSec), 0f, 1f));
                OverlayOffset = new Vector2(dir * 6f * decay, ((GlitchTick % 3) - 1) * 3f * decay);

                var hasGhost = (GlitchTick % 3) != 2;
                GhostAlpha = hasGhost ? GhostOpacity : 0f;
                GhostOffsetX = hasGhost ? dir * GhostOffsetPx * decay : 0f;
            }

            private void StepNightmare()
            {
                var pulse = MathF.Sin(PhaseElapsed * Mathf.Tau / NightmarePulsePeriodSec) * 0.5f + 0.5f;
                NightmareAlpha = 1f;
                NightmareColor = NightmareTint.Lerp(PeacefulTint, pulse * NightmarePulseDepth);
                OverlayOffset = Vector2.Zero; GhostAlpha = 0f; GhostOffsetX = 0f; BurstFlashAlpha = 0f;
                if (PhaseElapsed < NightmareHoldSec) return;
                Phase = FlashPhase.ReturnFade; PhaseElapsed = 0f;
            }

            private void StepReturnFade()
            {
                var p = Math.Clamp(PhaseElapsed / ReturnFadeSec, 0f, 1f);
                NightmareAlpha = MathF.Pow(1f - p, 1.35f);
                NightmareColor = NightmareTint.Lerp(PeacefulTint, p);
                OverlayOffset = Vector2.Zero; GhostAlpha = 0f; GhostOffsetX = 0f; BurstFlashAlpha = 0f;
                if (p >= 1f) EnterPeace();
            }

            private void EnterPeace() { Phase = FlashPhase.Peace; PhaseElapsed = 0f; ClearVisualsToPeace(); }

            private void ClearVisualsToPeace()
            {
                NightmareAlpha = 0f; NightmareColor = PeacefulTint;
                OverlayOffset = Vector2.Zero; GhostAlpha = 0f; GhostOffsetX = 0f; BurstFlashAlpha = 0f;
            }
        }

        private string _repoRoot = "";
        private TextureRect _peaceBackdrop, _nightmareOverlay, _ghostOverlay;
        private ColorRect _burstFlash;
        private Button _continueBtn, _newWorldBtn;
        private bool _hasExistingSave, _artLoaded;
        private NightmareCycleState _cycle;

        public event Action ContinueRequested;
        public event Action NewWorldRequested;
        public event Action LoadWorldRequested;
        public event Action SettingsRequested;
        public event Action QuitRequested;

        public void Initialize(string repoRoot, bool hasExistingSave, bool reducedGlitch = false)
        {
            Name = "MainMenuView";
            SetAnchorsPreset(LayoutPreset.FullRect);
            MouseFilter = MouseFilterEnum.Stop;
            _hasExistingSave = hasExistingSave;
            _cycle.Reset(withOpeningGrace: !reducedGlitch);

            BuildBackdrop(repoRoot);
            BuildCommandRail();
            BuildFooterTag();
            SetContinueEnabled(hasExistingSave);
            ApplyCycleVisuals();
        }

        public void SetContinueEnabled(bool enabled)
        {
            _hasExistingSave = enabled;
            if (_continueBtn != null)
            {
                _continueBtn.Disabled = !enabled;
                GodotCrimsonTheme.ApplyButtonTheme(_continueBtn, enabled, 14);
                _continueBtn.Modulate = enabled ? Colors.White : new Color(0.62f, 0.62f, 0.64f, 0.68f);
            }
            if (_newWorldBtn != null) GodotCrimsonTheme.ApplyButtonTheme(_newWorldBtn, !enabled, 14);
        }

        public void TickGlitch(float dt, bool reducedGlitch)
        {
            if (_nightmareOverlay == null || !Visible) return;
            _cycle.Step(dt, reducedGlitch);
            ApplyCycleVisuals();
        }

        public void EnsureArtLoaded()
        {
            if (!_artLoaded)
            {
                _artLoaded = true;
                var peace = GodotCrimsonTheme.LoadArt(_repoRoot, "MainMenu/main_peace.jpg");
                var nightmare = GodotCrimsonTheme.LoadArt(_repoRoot, "MainMenu/main_nightmare.jpg");
                if (_peaceBackdrop != null) _peaceBackdrop.Texture = peace;
                if (_nightmareOverlay != null) _nightmareOverlay.Texture = nightmare;
                if (_ghostOverlay != null) _ghostOverlay.Texture = nightmare;
            }
            _cycle.Reset(withOpeningGrace: true);
            ApplyCycleVisuals();
        }

        public static MainMenuNightmareSelfTestResult RunHeadlessSelfTest()
        {
            var st = new NightmareCycleState();
            st.Reset(withOpeningGrace: true);
            bool sawBurst = false, sawNightmare = false, sawReturn = false, returnedPeace = false, burstGhostOk = false;
            float peakAlpha = 0f, holdSec = 0f;
            const float dt = 0.02f;

            for (var i = 0; i < 600; i++)
            {
                st.Step(dt, reducedGlitch: false);
                if (st.Phase == FlashPhase.GlitchBurst)
                {
                    sawBurst = true;
                    if (MathF.Abs(st.GhostOffsetX) >= 10f && st.GhostAlpha > 0.2f) burstGhostOk = true;
                }
                else if (st.Phase == FlashPhase.Nightmare)
                {
                    sawNightmare = true;
                    if (st.NightmareAlpha > peakAlpha) peakAlpha = st.NightmareAlpha;
                    if (st.NightmareAlpha >= 0.99f && st.GhostAlpha == 0f && st.OverlayOffset == Vector2.Zero) holdSec += dt;
                }
                else if (st.Phase == FlashPhase.ReturnFade) sawReturn = true;
                else if (st.Phase == FlashPhase.Peace && sawReturn && st.NightmareAlpha == 0f && st.GhostAlpha == 0f)
                { returnedPeace = true; break; }
            }

            var rg = new NightmareCycleState();
            rg.Reset(withOpeningGrace: true);
            var reducedOk = true;
            for (var i = 0; i < 400; i++) { rg.Step(0.025f, reducedGlitch: true); if (rg.NightmareAlpha > 0f) reducedOk = false; }

            var phases = 1 + (sawBurst ? 1 : 0) + (sawNightmare ? 1 : 0) + (sawReturn ? 1 : 0);
            var ok = phases == 4 && peakAlpha >= 0.99f && holdSec >= 2.95f && returnedPeace && burstGhostOk && reducedOk;
            return new MainMenuNightmareSelfTestResult(ok, phases, peakAlpha, holdSec, returnedPeace, burstGhostOk, reducedOk);
        }

        private void ApplyCycleVisuals()
        {
            if (_nightmareOverlay != null)
            {
                var c = _cycle.NightmareColor;
                _nightmareOverlay.Modulate = new Color(c.R, c.G, c.B, _cycle.NightmareAlpha);
                _nightmareOverlay.OffsetLeft = _cycle.OverlayOffset.X; _nightmareOverlay.OffsetRight = _cycle.OverlayOffset.X;
                _nightmareOverlay.OffsetTop = _cycle.OverlayOffset.Y; _nightmareOverlay.OffsetBottom = _cycle.OverlayOffset.Y;
            }
            if (_ghostOverlay != null)
            {
                _ghostOverlay.Modulate = new Color(CrimsonGhostTint.R, CrimsonGhostTint.G, CrimsonGhostTint.B, _cycle.GhostAlpha);
                _ghostOverlay.OffsetLeft = _cycle.GhostOffsetX; _ghostOverlay.OffsetRight = _cycle.GhostOffsetX;
            }
            if (_burstFlash != null)
                _burstFlash.Color = new Color(BurstFlashTint.R, BurstFlashTint.G, BurstFlashTint.B, _cycle.BurstFlashAlpha);
        }

        private void BuildBackdrop(string repoRoot)
        {
            _repoRoot = repoRoot ?? "";
            var baseFill = new ColorRect { Name = "ObsidianFill", Color = GodotCrimsonTheme.Obsidian, MouseFilter = MouseFilterEnum.Ignore };
            baseFill.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(baseFill);

            _peaceBackdrop = GodotCrimsonTheme.CreateFullBleedBackdrop(this, null, "PeaceBackdrop");
            _nightmareOverlay = GodotCrimsonTheme.CreateFullBleedBackdrop(this, null, "NightmareOverlay");
            _ghostOverlay = GodotCrimsonTheme.CreateFullBleedBackdrop(this, null, "NightmareGhostOverlay");
            _burstFlash = new ColorRect { Name = "NightmareBurstFlash", Color = new Color(1f, 0.96f, 0.94f, 0f), MouseFilter = MouseFilterEnum.Ignore };
            _burstFlash.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(_burstFlash);
            GodotCrimsonTheme.CreateLeftScrim(this, 0.82f, 0.28f);
        }

        private void BuildCommandRail()
        {
            var rail = new VBoxContainer
            {
                Name = "CommandRail", AnchorLeft = 0f, AnchorRight = 0f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = 64f, OffsetRight = 404f, OffsetTop = -220f, OffsetBottom = 210f
            };
            rail.AddThemeConstantOverride("separation", 10);
            AddChild(rail);

            var title = GodotCrimsonTheme.MakeLabel("ZOMBERA", 54, GodotCrimsonTheme.Bone);
            title.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.78f));
            title.AddThemeConstantOverride("shadow_offset_x", 2);
            title.AddThemeConstantOverride("shadow_offset_y", 3);
            rail.AddChild(title);
            rail.AddChild(new ColorRect { Name = "CrimsonRule", Color = GodotCrimsonTheme.Crimson, CustomMinimumSize = new Vector2(0f, 3f), MouseFilter = MouseFilterEnum.Ignore });
            rail.AddChild(new Control { CustomMinimumSize = new Vector2(0f, 16f), MouseFilter = MouseFilterEnum.Ignore });

            _continueBtn = AddRailButton(rail, "CONTINUE", _hasExistingSave, () => ContinueRequested?.Invoke());
            _newWorldBtn = AddRailButton(rail, "NEW WORLD", !_hasExistingSave, () => NewWorldRequested?.Invoke());
            AddRailButton(rail, "LOAD WORLD", false, () => LoadWorldRequested?.Invoke());
            AddRailButton(rail, "SETTINGS", false, () => SettingsRequested?.Invoke());

            var divWrap = new MarginContainer();
            divWrap.AddThemeConstantOverride("margin_top", 4);
            divWrap.AddThemeConstantOverride("margin_bottom", 4);
            divWrap.AddChild(GodotCrimsonTheme.MakeHairline());
            rail.AddChild(divWrap);
            AddRailButton(rail, "QUIT TO DESKTOP", false, () => QuitRequested?.Invoke());
        }

        private static Button AddRailButton(VBoxContainer rail, string text, bool primary, Action onClick)
        {
            var btn = GodotCrimsonTheme.MakeNavButton(text, primary, null, 14);
            btn.Pressed += onClick;
            rail.AddChild(btn);
            return btn;
        }

        private void BuildFooterTag()
        {
            var tag = GodotCrimsonTheme.MakeLabel("GODOT 4.7.2 FORWARD+ // CRIMSON CONTAINMENT", 11, GodotCrimsonTheme.Muted);
            tag.AnchorLeft = 0f; tag.AnchorRight = 0f; tag.AnchorTop = 1f; tag.AnchorBottom = 1f;
            tag.OffsetLeft = 64f; tag.OffsetRight = 460f; tag.OffsetTop = -34f; tag.OffsetBottom = -14f;
            tag.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(tag);
        }
    }
}
