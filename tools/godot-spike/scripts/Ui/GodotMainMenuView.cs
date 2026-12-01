// GodotMainMenuView.cs — Crimson Containment Main Menu (docs/agents/ui-toolkit-crimson.md §1.2):
// full-bleed dog-free Peace <-> Nightmare glitch backdrop, left scrim keeping survivor/campfire/SUV
// open on the right, clean ZOMBERA wordmark + 3px crimson rule (no eyebrow/subline/LIVE FEED),
// and left-anchored vertical command rail.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotMainMenuView : Control
    {
        private static readonly float[] GlitchIntervals = { 5.4f, 6.6f, 5.8f, 6.9f };

        private string _repoRoot = "";
        private TextureRect _peaceBackdrop;
        private TextureRect _nightmareOverlay;
        private Button _continueBtn;
        private Button _newWorldBtn;

        private bool _hasExistingSave;
        private bool _artLoaded;
        private bool _glitchActive;
        private float _glitchTimer;
        private float _glitchElapsed;
        private float _nextGlitchAt = 5.4f;
        private int _intervalCursor;
        private float _lastOverlayAlpha;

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
            _glitchActive = false;
            _glitchTimer = 0f;
            _glitchElapsed = 0f;
            _nextGlitchAt = GlitchIntervals[0];

            BuildBackdrop(repoRoot);
            BuildCommandRail();
            BuildFooterTag();
            SetContinueEnabled(hasExistingSave);

            if (reducedGlitch)
                SetOverlayAlpha(0f);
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

            if (_newWorldBtn != null)
                GodotCrimsonTheme.ApplyButtonTheme(_newWorldBtn, !enabled, 14);
        }

        public void TickGlitch(float dt, bool reducedGlitch)
        {
            if (_nightmareOverlay == null || !Visible) return;

            if (reducedGlitch)
            {
                _glitchActive = false;
                _glitchTimer = 0f;
                SetOverlayAlpha(0f);
                return;
            }

            const float pulseDuration = 0.35f;
            if (!_glitchActive)
            {
                _glitchTimer += dt;
                if (_glitchTimer < _nextGlitchAt) return;

                _glitchTimer = 0f;
                _glitchElapsed = 0f;
                _glitchActive = true;
                _intervalCursor = (_intervalCursor + 1) % GlitchIntervals.Length;
                _nextGlitchAt = GlitchIntervals[_intervalCursor];
            }

            _glitchElapsed += dt;
            if (_glitchElapsed >= pulseDuration)
            {
                _glitchActive = false;
                SetOverlayAlpha(0f);
                return;
            }

            var t = _glitchElapsed / pulseDuration;
            var envelope = MathF.Sin(t * MathF.PI);
            var flicker = (t > 0.36f && t < 0.46f) ? 0.42f : 1.0f;
            SetOverlayAlpha(Math.Clamp(envelope * flicker * 0.85f, 0f, 0.85f));
        }

        public void EnsureArtLoaded()
        {
            if (_artLoaded) return;
            _artLoaded = true;
            if (_peaceBackdrop != null) _peaceBackdrop.Texture = GodotCrimsonTheme.LoadArt(_repoRoot, "MainMenu/main_peace.jpg");
            if (_nightmareOverlay != null) _nightmareOverlay.Texture = GodotCrimsonTheme.LoadArt(_repoRoot, "MainMenu/main_nightmare.jpg");
        }

        private void BuildBackdrop(string repoRoot)
        {
            _repoRoot = repoRoot ?? "";
            var baseFill = new ColorRect
            {
                Name = "ObsidianFill",
                Color = GodotCrimsonTheme.Obsidian,
                MouseFilter = MouseFilterEnum.Ignore
            };
            baseFill.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(baseFill);

            _peaceBackdrop = GodotCrimsonTheme.CreateFullBleedBackdrop(this, null, "PeaceBackdrop");
            _nightmareOverlay = GodotCrimsonTheme.CreateFullBleedBackdrop(this, null, "NightmareOverlay");
            _nightmareOverlay.Modulate = new Color(1f, 1f, 1f, 0f);
            _lastOverlayAlpha = 0f;

            GodotCrimsonTheme.CreateLeftScrim(this, 0.82f, 0.28f);
        }

        private void BuildCommandRail()
        {
            var rail = new VBoxContainer
            {
                Name = "CommandRail",
                AnchorLeft = 0f, AnchorRight = 0f,
                AnchorTop = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = 64f, OffsetRight = 404f,
                OffsetTop = -220f, OffsetBottom = 210f
            };
            rail.AddThemeConstantOverride("separation", 10);
            AddChild(rail);

            var title = GodotCrimsonTheme.MakeLabel("ZOMBERA", 54, GodotCrimsonTheme.Bone);
            title.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.78f));
            title.AddThemeConstantOverride("shadow_offset_x", 2);
            title.AddThemeConstantOverride("shadow_offset_y", 3);
            rail.AddChild(title);

            var accentRule = new ColorRect
            {
                Name = "CrimsonRule",
                Color = GodotCrimsonTheme.Crimson,
                CustomMinimumSize = new Vector2(0f, 3f),
                MouseFilter = MouseFilterEnum.Ignore
            };
            rail.AddChild(accentRule);

            var spacer = new Control
            {
                CustomMinimumSize = new Vector2(0f, 16f),
                MouseFilter = MouseFilterEnum.Ignore
            };
            rail.AddChild(spacer);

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
            var tag = GodotCrimsonTheme.MakeLabel(
                "GODOT 4.7.2 FORWARD+ // CRIMSON CONTAINMENT", 11, GodotCrimsonTheme.Muted);
            tag.AnchorLeft = 0f;
            tag.AnchorRight = 0f;
            tag.AnchorTop = 1f;
            tag.AnchorBottom = 1f;
            tag.OffsetLeft = 64f;
            tag.OffsetRight = 460f;
            tag.OffsetTop = -34f;
            tag.OffsetBottom = -14f;
            tag.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(tag);
        }

        private void SetOverlayAlpha(float alpha)
        {
            if (MathF.Abs(alpha - _lastOverlayAlpha) < 0.002f) return;
            _lastOverlayAlpha = alpha;
            _nightmareOverlay.Modulate = new Color(1f, 1f, 1f, alpha);
        }
    }
}
