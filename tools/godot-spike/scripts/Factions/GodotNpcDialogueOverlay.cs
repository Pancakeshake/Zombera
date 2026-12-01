// GodotNpcDialogueOverlay.cs — Milestone G36 Crimson Containment branching NPC dialogue modal
// ([T]/[N] near friendly NPC/guard/trader or programmatic API) with portrait frame, faction badge,
// reputation bar, [1]..[4] clickable responses, and compact top-right Wanted Star / Bail HUD.

using System;
using Godot;
using Zombera.Economy;

namespace Zombera.GodotSpike
{
    public sealed class GodotNpcDialogueOverlay
    {
        private const float DefaultTalkRadiusM = 16f;
        private const int MaxChoiceButtons = 4;

        private GodotFactionPatrolAndWantedSystem _system;
        private string _repoRoot = @"A:\Zombera";

        private CanvasLayer _layer;
        private PanelContainer _modal, _promptBar, _wantedBox, _factionPill, _portraitFrame;
        private TextureRect _portraitImg;
        private Label _portraitMonogram, _npcNameLbl, _npcRoleLbl, _factionLbl, _repLbl, _bodyLbl, _outcomeLbl, _promptLbl, _wantedStarsLbl, _wantedMetaLbl;
        private ProgressBar _repBar;
        private Button _bailBtn, _surrenderBtn, _escapeBtn;
        private readonly Button[] _choiceBtns = new Button[MaxChoiceButtons];

        private DialogueNpcProfile _activeNpc;
        private DialogueNode _activeNode;
        private float _pulseAccum;

        public bool IsOpen => _modal != null && GodotObject.IsInstanceValid(_modal) && _modal.Visible && _activeNpc != null;
        public string ActiveNpcId => _activeNpc?.NpcId ?? "";
        public string ActiveNodeId => _activeNode?.NodeId ?? "";
        public string LastOutcomeSummary { get; private set; } = "";

        public void Initialize(Node3D parent, GodotFactionPatrolAndWantedSystem system, string repoRoot)
        {
            if (parent == null || system == null || _layer != null) return;
            _system = system;
            _repoRoot = string.IsNullOrWhiteSpace(repoRoot) ? @"A:\Zombera" : repoRoot;

            _layer = new CanvasLayer { Name = "CrimsonFactionDialogueLayer", Layer = 13 };
            _layer.TreeExiting += DisposeUiRefs;
            parent.AddChild(_layer);

            BuildDialogueModal(_layer);
            BuildProximityPrompt(_layer);
            BuildWantedStarHud(_layer);
        }

        public void Dispose()
        {
            if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
            DisposeUiRefs();
        }

        public bool OpenDialogue(string npcId)
        {
            var npc = _system?.GetNpc(npcId);
            if (npc == null || !npc.Nodes.TryGetValue(npc.RootNodeId, out var root)) return false;
            _activeNpc = npc;
            _activeNode = root;
            LastOutcomeSummary = "";
            if (_modal != null && GodotObject.IsInstanceValid(_modal)) _modal.Visible = true;
            if (_promptBar != null && GodotObject.IsInstanceValid(_promptBar)) _promptBar.Visible = false;
            RefreshModalContent();
            return true;
        }

        public bool TryOpenNearestNpc(Vector3 playerPos, float maxDistM = DefaultTalkRadiusM)
        {
            var npc = _system?.FindNearestNpc(playerPos, maxDistM, friendlyOnly: true);
            return npc != null && OpenDialogue(npc.NpcId);
        }

        public DialogueOutcomeResult SelectChoice(int choiceIndex)
        {
            if (_activeNpc == null || _activeNode == null || _system == null)
                return new DialogueOutcomeResult { Success = false, Summary = "No active dialogue" };

            var res = _system.ResolveDialogueChoice(_activeNpc.NpcId, _activeNode.NodeId, choiceIndex);
            LastOutcomeSummary = res.Summary;
            if (res.Outcome == DialogueOutcomeKind.Close || string.IsNullOrEmpty(res.NextNodeId)) { Close(); return res; }
            if (_activeNpc.Nodes.TryGetValue(res.NextNodeId, out var nextNode)) _activeNode = nextNode;
            RefreshModalContent();
            return res;
        }

        public void Close()
        {
            _activeNpc = null;
            _activeNode = null;
            if (_modal != null && GodotObject.IsInstanceValid(_modal)) _modal.Visible = false;
        }

        public bool HandleInput(InputEvent @event, bool isPlaying, Vector3 playerPos)
        {
            if (@event is not InputEventKey key || !key.Pressed || key.Echo) return false;
            if (IsOpen)
            {
                if (key.Keycode == Key.Escape) { Close(); return true; }
                var idx = MapChoiceKey(key.Keycode);
                if (idx >= 0) { SelectChoice(idx); return true; }
                return false;
            }
            return isPlaying && (key.Keycode == Key.T || key.Keycode == Key.N) && TryOpenNearestNpc(playerPos);
        }

        public void UpdateHud(float dt, Vector3 playerPos, bool isPlaying, bool hideHud)
        {
            _pulseAccum += dt;
            UpdatePromptBar(playerPos, isPlaying && !hideHud && !IsOpen);
            UpdateWantedBadge(isPlaying && !hideHud);
        }

        private void BuildDialogueModal(CanvasLayer parent)
        {
            _modal = new PanelContainer
            {
                Name = "NpcDialogueModal", Visible = false,
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1.0f, AnchorBottom = 1.0f,
                OffsetLeft = -340, OffsetRight = 340, OffsetTop = -390, OffsetBottom = -36
            };
            _modal.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, 1, 2, 16, 14, leftSlashW: 4));

            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 10);
            _modal.AddChild(vbox);
            vbox.AddChild(BuildHeaderRow());
            vbox.AddChild(GodotCrimsonTheme.MakeHairline());

            _bodyLbl = GodotCrimsonTheme.MakeLabel("", 14, GodotCrimsonTheme.Bone);
            _bodyLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _bodyLbl.CustomMinimumSize = new Vector2(0, 62);
            vbox.AddChild(_bodyLbl);

            _outcomeLbl = GodotCrimsonTheme.MakeLabel("", 12, GodotCrimsonTheme.AmberWarn);
            _outcomeLbl.Visible = false;
            vbox.AddChild(_outcomeLbl);

            var choicesBox = new VBoxContainer();
            choicesBox.AddThemeConstantOverride("separation", 6);
            vbox.AddChild(choicesBox);
            for (var i = 0; i < MaxChoiceButtons; i++)
            {
                var captured = i;
                var btn = GodotCrimsonTheme.MakeNavButton("", primary: i == 0, fontSize: 13);
                btn.CustomMinimumSize = new Vector2(0, 34);
                btn.Pressed += () => SelectChoice(captured);
                _choiceBtns[i] = btn;
                choicesBox.AddChild(btn);
            }
            parent.AddChild(_modal);
        }

        private HBoxContainer BuildHeaderRow()
        {
            var header = new HBoxContainer();
            header.AddThemeConstantOverride("separation", 12);

            _portraitFrame = new PanelContainer { CustomMinimumSize = new Vector2(72, 72) };
            _portraitFrame.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelCard, GodotCrimsonTheme.Hairline, 1, 2, 2, 2));
            _portraitImg = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, Visible = false };
            _portraitMonogram = GodotCrimsonTheme.MakeLabel("NP", 22, GodotCrimsonTheme.Bone, HorizontalAlignment.Center);
            _portraitMonogram.VerticalAlignment = VerticalAlignment.Center;
            _portraitFrame.AddChild(_portraitImg);
            _portraitFrame.AddChild(_portraitMonogram);
            header.AddChild(_portraitFrame);

            var meta = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            meta.AddThemeConstantOverride("separation", 4);
            var nameRow = new HBoxContainer();
            nameRow.AddThemeConstantOverride("separation", 8);

            _npcNameLbl = GodotCrimsonTheme.MakeLabel("NPC", 18, GodotCrimsonTheme.Bone);
            _npcNameLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _factionPill = new PanelContainer();
            _factionLbl = GodotCrimsonTheme.MakeLabel("FACTION", 11, Colors.White, HorizontalAlignment.Center);
            _factionPill.AddChild(_factionLbl);
            nameRow.AddChild(_npcNameLbl);
            nameRow.AddChild(_factionPill);
            meta.AddChild(nameRow);

            _npcRoleLbl = GodotCrimsonTheme.MakeLabel("Role", 12, GodotCrimsonTheme.Muted);
            meta.AddChild(_npcRoleLbl);

            var repRow = new HBoxContainer();
            repRow.AddThemeConstantOverride("separation", 8);
            _repLbl = GodotCrimsonTheme.MakeLabel("REP +0", 11, GodotCrimsonTheme.AmberWarn);
            _repLbl.CustomMinimumSize = new Vector2(142, 0);
            _repBar = new ProgressBar { MinValue = -100, MaxValue = 100, Value = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(140, 10) };
            _repBar.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _repBar.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            repRow.AddChild(_repLbl);
            repRow.AddChild(_repBar);
            meta.AddChild(repRow);
            header.AddChild(meta);
            return header;
        }

        private void BuildProximityPrompt(CanvasLayer parent)
        {
            _promptBar = new PanelContainer
            {
                Name = "NpcTalkPromptBar", Visible = false,
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1.0f, AnchorBottom = 1.0f,
                OffsetLeft = -210, OffsetRight = 210, OffsetTop = -126, OffsetBottom = -92
            };
            _promptBar.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 1, 2, 12, 6, leftSlashW: 3));
            _promptLbl = GodotCrimsonTheme.MakeLabel("[T]/[N] Talk", 13, GodotCrimsonTheme.Bone, HorizontalAlignment.Center);
            _promptBar.AddChild(_promptLbl);
            parent.AddChild(_promptBar);
        }

        private void BuildWantedStarHud(CanvasLayer parent)
        {
            _wantedBox = new PanelContainer
            {
                Name = "WantedStarHud", Visible = false,
                AnchorLeft = 1.0f, AnchorRight = 1.0f, AnchorTop = 0.0f, AnchorBottom = 0.0f,
                OffsetLeft = -274, OffsetRight = -16, OffsetTop = 64, OffsetBottom = 152
            };
            _wantedBox.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, 1, 2, 10, 8, leftSlashW: 3));

            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 4);
            _wantedBox.AddChild(vbox);

            _wantedStarsLbl = GodotCrimsonTheme.MakeLabel("☆☆☆☆☆", 18, GodotCrimsonTheme.CrimsonBright, HorizontalAlignment.Right);
            _wantedMetaLbl = GodotCrimsonTheme.MakeLabel("CLEAR", 11, GodotCrimsonTheme.Bone, HorizontalAlignment.Right);
            vbox.AddChild(_wantedStarsLbl);
            vbox.AddChild(_wantedMetaLbl);

            var btns = new HBoxContainer();
            btns.AddThemeConstantOverride("separation", 6);
            _surrenderBtn = GodotCrimsonTheme.MakeCompactButton("SURRENDER", false, 11, 24);
            _surrenderBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _surrenderBtn.Pressed += () => _system?.SurrenderOrArrest();
            _escapeBtn = GodotCrimsonTheme.MakeCompactButton("ESCAPE", false, 11, 24);
            _escapeBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _escapeBtn.Pressed += () => _system?.AttemptPrisonEscape();
            _bailBtn = GodotCrimsonTheme.MakeCompactButton("PAY BAIL", true, 11, 24);
            _bailBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _bailBtn.Pressed += () => _system?.PayBail();
            btns.AddChild(_surrenderBtn);
            btns.AddChild(_escapeBtn);
            btns.AddChild(_bailBtn);
            vbox.AddChild(btns);
            parent.AddChild(_wantedBox);
        }

        private void RefreshModalContent()
        {
            if (_activeNpc == null || _activeNode == null || _modal == null || !GodotObject.IsInstanceValid(_modal)) return;
            var rep = _system.GetReputation(_activeNpc.FactionId);
            var facCol = FactionRoster.GetBannerColor(_activeNpc.FactionId);

            _npcNameLbl.Text = _activeNpc.Name.ToUpperInvariant();
            _npcRoleLbl.Text = $"{_activeNpc.RoleTitle}  ·  CASH ${CashFormat.Compact(_system.PlayerCash)}";
            _factionLbl.Text = _activeNpc.FactionId.ToUpperInvariant();
            _factionPill.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(facCol.Darkened(0.25f), facCol, 1, 2, 8, 3));
            _repLbl.Text = $"REP {(rep >= 0 ? "+" : "")}{rep} ({FactionRoster.FormatStandingLabel(rep)})";
            _repLbl.AddThemeColorOverride("font_color", FactionRoster.GetStandingColor(rep));
            _repBar.Value = rep;

            var tex = GodotCrimsonTheme.LoadArt(_repoRoot, $"Portraits/{_activeNpc.PortraitFile}");
            _portraitImg.Texture = tex;
            _portraitImg.Visible = tex != null;
            _portraitMonogram.Visible = tex == null;
            _portraitMonogram.Text = _activeNpc.Name.Length >= 2 ? _activeNpc.Name.Substring(0, 2).ToUpperInvariant() : "NP";

            _bodyLbl.Text = _activeNode.Text;
            _outcomeLbl.Visible = !string.IsNullOrWhiteSpace(LastOutcomeSummary);
            _outcomeLbl.Text = LastOutcomeSummary;

            for (var i = 0; i < MaxChoiceButtons; i++)
            {
                var has = i < _activeNode.Choices.Length;
                _choiceBtns[i].Visible = has;
                if (!has) continue;
                var c = _activeNode.Choices[i];
                var suffix = c.Outcome == DialogueOutcomeKind.PayBounty && _system.WantedState.BountyAmount > 0 ? $" ({_system.WantedState.FormatBountyCash()})" : "";
                _choiceBtns[i].Text = $"[{i + 1}] {c.Label}{suffix}";
            }
        }

        private void UpdatePromptBar(Vector3 playerPos, bool allowVisible)
        {
            if (_promptBar == null || !GodotObject.IsInstanceValid(_promptBar)) return;
            if (!allowVisible || _system == null) { _promptBar.Visible = false; return; }
            var near = _system.FindNearestNpc(playerPos, DefaultTalkRadiusM, friendlyOnly: true);
            if (near == null) { _promptBar.Visible = false; return; }
            _promptLbl.Text = $"[T]/[N] Talk to {near.Name} [{near.FactionId.ToUpperInvariant()}]";
            _promptBar.Visible = true;
        }

        private void UpdateWantedBadge(bool allowVisible)
        {
            if (_wantedBox == null || !GodotObject.IsInstanceValid(_wantedBox) || _system == null) return;
            var w = _system.WantedState;
            var show = allowVisible && (w.WantedLevel > 0 || w.IsImprisoned);
            _wantedBox.Visible = show;
            if (!show) return;

            var stars = Math.Clamp(w.WantedLevel, 0, 5);
            _wantedStarsLbl.Text = new string('★', stars) + new string('☆', 5 - stars);
            var flash = w.HasLineOfSight && ((int)(_pulseAccum * 3.5f) % 2 == 0);
            _wantedStarsLbl.AddThemeColorOverride("font_color", flash ? GodotCrimsonTheme.AmberWarn : GodotCrimsonTheme.CrimsonBright);
            _wantedMetaLbl.Text = w.IsImprisoned
                ? $"IN CUSTODY · {w.SentenceSec:F0}s · BAIL {w.FormatBailCash()}"
                : $"{w.ResponseTier.ToString().ToUpperInvariant()} · BOUNTY {w.FormatBountyCash()} · {(w.HasLineOfSight ? "LOS" : $"EVADE {w.LosCooldownSec:F0}s")}";
            _surrenderBtn.Visible = !w.IsImprisoned && w.WantedLevel > 0;
            _escapeBtn.Visible = w.IsImprisoned;
            _bailBtn.Text = w.IsImprisoned ? $"PAY BAIL ({w.FormatBailCash()})" : $"PAY BOUNTY ({w.FormatBountyCash()})";
        }

        private static int MapChoiceKey(Key code) => code switch { Key.Key1 => 0, Key.Key2 => 1, Key.Key3 => 2, Key.Key4 => 3, _ => -1 };

        private void DisposeUiRefs()
        {
            _layer = null; _modal = null; _promptBar = null; _wantedBox = null;
            _activeNpc = null; _activeNode = null;
        }
    }
}
