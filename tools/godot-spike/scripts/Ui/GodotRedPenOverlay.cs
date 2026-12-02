// GodotRedPenOverlay.cs — Milestone G25: Interactive in-game Red-Pen QA Annotation Overlay
// ([F12] / [Shift+F9], plus [F9] in --redpen-mode, plus top-bar button & POST /redpen/open).
// Freezes live viewport frame, draws numbered Critical/Major/Minor boxes, tags & notes, and saves
// raw.png + annotated.png + issue.json straight into artifacts/godot-factory/user-redpen-inbox/.

using System;
using System.Collections.Generic;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotRedPenOverlay
    {
        private static readonly string[] Severities = { "CRITICAL", "MAJOR", "MINOR" };
        private static readonly (string Label, string Code)[] Lanes =
        {
            ("AUTO", "AUTO"), ("LANE A", "lane-a-world-gfx"), ("LANE B", "lane-b-actors-combat-interiors"),
            ("LANE C", "lane-c-ui-hud"), ("LANE F", "lane-f-game-starts"), ("NEW LANE", "NEW_LANE")
        };
        private static readonly string[] QuickTags =
            { "Floating", "Clipping", "Road", "Shopfront", "Lighting", "Zombie", "Interior", "Destruction", "UI", "Perf" };

        private readonly List<RedPenAnnotation> _boxes = new(16);
        private readonly HashSet<string> _activeTags = new(StringComparer.OrdinalIgnoreCase);
        private readonly Button[] _sevBtns = new Button[Severities.Length];
        private readonly Button[] _laneBtns = new Button[Lanes.Length];
        private readonly Button[] _tagBtns = new Button[QuickTags.Length];
        private readonly GodotVideoClipRecorder _clipRecorder = new();

        private ZomberaMain _host;
        private GodotAudioBridge _audio;
        private CanvasLayer _layer, _toastLayer;
        private Control _root;
        private TextureRect _frozenBg;
        private AnnotationCanvas _canvas;
        private LineEdit _noteEdit;
        private Label _statusLbl, _toastLbl;
        private Button _hudTriggerBtn, _recHudTriggerBtn;

        private Image _frozenImage;
        private RedPenWorldContext _capturedCtx;
        private bool _isOpen, _dragging, _prevPaused, _f9DirectMode;
        private int _sevIdx, _laneIdx, _selectedBoxIdx = -1;
        private Vector2 _dragStart, _dragCur;
        private float _toastTimer;
        private string _lastSavedFolder = "";

        public bool IsOpen => _isOpen;
        public bool IsRecordingClip => _clipRecorder.IsRecording;
        public GodotVideoClipRecorder ClipRecorder => _clipRecorder;
        public int BoxCount => _boxes.Count;
        public string LastSavedFolder => _lastSavedFolder;
        public bool F9DirectMode => _f9DirectMode;
        public bool TryTriggerClipRecord(float durationSec = 8.0f) => _clipRecorder.ToggleRecording(durationSec);
        public bool TryStartQaClipRecord(float durationSec, string outDir, string probeId) =>
            _clipRecorder.StartRecording(durationSec, outDir, probeId, silentQaMode: true);

        public void Initialize(Node3D parent, ZomberaMain host, GodotAudioBridge audio, bool f9DirectMode)
        {
            if (parent == null || _layer != null) return;
            _host = host; _audio = audio; _f9DirectMode = f9DirectMode;

            _layer = new CanvasLayer { Name = "CrimsonRedPenLayer", Layer = 14, Visible = false };
            _layer.TreeExiting += Shutdown;
            parent.AddChild(_layer);

            _root = new Control { Name = "RedPenRoot", MouseFilter = Control.MouseFilterEnum.Stop };
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _layer.AddChild(_root);

            _frozenBg = new TextureRect { Name = "FrozenFrame", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore };
            _frozenBg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(_frozenBg);

            _canvas = new AnnotationCanvas(this) { Name = "RedPenDrawCanvas", MouseFilter = Control.MouseFilterEnum.Stop, MouseDefaultCursorShape = Control.CursorShape.Cross };
            _canvas.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.AddChild(_canvas);

            BuildTopToolbar(_root);
            BuildBottomNoteBar(_root);
            BuildToastOverlay(parent);
            MountTopBarButton(parent);
            _clipRecorder.Initialize(parent, host, audio, ShowToast);
            RefreshChipThemes();
        }

        public void Shutdown()
        {
            _clipRecorder.Shutdown();
            ReleaseFrozenFrame();
        }

        public bool HandleKeyInput(InputEventKey key)
        {
            if (key == null || !key.Pressed || key.Echo) return false;
            if (key.Keycode == Key.F8 && !key.CtrlPressed && !key.AltPressed && !IsTextInputFocused())
            {
                if (_isOpen) Close();
                _clipRecorder.ToggleRecording();
                return true;
            }
            if (key.Keycode == Key.F12 || (key.Keycode == Key.F9 && (key.ShiftPressed || _f9DirectMode)))
            {
                if (_isOpen) Close(); else Open();
                return true;
            }
            if (!_isOpen) return false;
            if (key.Keycode == Key.Escape) { Close(); return true; }
            if (key.Keycode == Key.S && key.CtrlPressed) { SaveCurrentIssue(); return true; }
            if (key.Keycode == Key.Z && key.CtrlPressed) { UndoLastBox(); return true; }
            return true;
        }

        public void Open()
        {
            if (_layer == null || _isOpen) return;
            ReleaseFrozenFrame();
            _boxes.Clear(); _selectedBoxIdx = -1; _dragging = false;
            if (_noteEdit != null) _noteEdit.Text = "";

            var img = _host?.GetViewport()?.GetTexture()?.GetImage();
            if (img == null) { img = Image.CreateEmpty(1280, 720, false, Image.Format.Rgba8); img.Fill(CT.Obsidian); }
            _frozenImage = img;
            _frozenBg.Texture = ImageTexture.CreateFromImage(_frozenImage);
            _capturedCtx = GodotRedPenExporter.CaptureWorldContext(_host);

            _prevPaused = _host?.GetPerfSnapshot().Paused == true;
            if (!_prevPaused) _host?.SetPausedFromOverlay(true);
            _isOpen = true; _layer.Visible = true;
            _audio?.PlayCue("ui_click");
            UpdateStatusLine();
            _canvas?.QueueRedraw();
        }

        public void Close()
        {
            if (!_isOpen) return;
            _isOpen = false; _dragging = false;
            if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.Visible = false;
            if (!_prevPaused) _host?.SetPausedFromOverlay(false);
            ReleaseFrozenFrame();
        }

        public void Tick(float dt)
        {
            _clipRecorder.Tick(dt);
            if (_hudTriggerBtn != null && GodotObject.IsInstanceValid(_hudTriggerBtn))
                _hudTriggerBtn.Visible = _host?.HideHud != true;
            if (_recHudTriggerBtn != null && GodotObject.IsInstanceValid(_recHudTriggerBtn))
                _recHudTriggerBtn.Visible = _f9DirectMode && _host?.HideHud != true;
            if (_toastTimer <= 0f) return;
            _toastTimer -= dt;
            if (_toastTimer <= 0f && _toastLayer != null && GodotObject.IsInstanceValid(_toastLayer)) _toastLayer.Visible = false;
        }

        public RedPenSaveResult SaveCurrentIssue()
        {
            if (!_isOpen || _frozenImage == null)
                return new RedPenSaveResult(false, "", "", "", "", "", 0, "Red-Pen not open");
            if (_boxes.Count == 0) AddBox(new Rect2(_canvas.Size * 0.35f, _canvas.Size * 0.30f));

            var res = GodotRedPenExporter.SaveIssue(_frozenImage, new List<RedPenAnnotation>(_boxes), _capturedCtx);
            if (res.Ok)
            {
                _lastSavedFolder = res.FolderPath;
                _audio?.PlayCue("craft_done");
                Close();
                ShowToast($"SAVED {res.AnnotationCount} MARK(S) -> user-redpen-inbox/{res.IssueId}");
            }
            else ShowToast($"SAVE FAILED: {res.Error}");
            return res;
        }

        private void BuildTopToolbar(Control parent)
        {
            var bar = new PanelContainer { AnchorLeft = 0f, AnchorRight = 1f, AnchorTop = 0f, AnchorBottom = 0f, OffsetBottom = 78f };
            bar.AddThemeStyleboxOverride("panel", CT.MakeBox(new Color(0.05f, 0.055f, 0.07f, 0.94f), CT.Crimson, 1, 0, 12, 6));
            parent.AddChild(bar);

            var v = new VBoxContainer(); v.AddThemeConstantOverride("separation", 4); bar.AddChild(v);
            var row1 = new HBoxContainer(); row1.AddThemeConstantOverride("separation", 6); v.AddChild(row1);
            row1.AddChild(CT.MakeLabel("RED PEN QA //", 12, CT.CrimsonBright));
            for (var i = 0; i < Severities.Length; i++)
            {
                var idx = i; var b = CT.MakeCompactButton(Severities[i], i == _sevIdx, 10, 26);
                b.Pressed += () => { _sevIdx = idx; SyncSelectedBoxMeta(); RefreshChipThemes(); };
                _sevBtns[i] = b; row1.AddChild(b);
            }
            row1.AddChild(CT.MakeLabel("|", 12, CT.Muted));
            for (var i = 0; i < Lanes.Length; i++)
            {
                var idx = i; var b = CT.MakeCompactButton(Lanes[i].Label, i == _laneIdx, 10, 26);
                b.Pressed += () => { _laneIdx = idx; SyncSelectedBoxMeta(); RefreshChipThemes(); };
                _laneBtns[i] = b; row1.AddChild(b);
            }
            row1.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

            var rec = CT.MakeCompactButton("REC 8s [F8]", false, 10, 26); rec.Pressed += () => { Close(); _clipRecorder.StartRecording(); }; row1.AddChild(rec);
            var undo = CT.MakeCompactButton("UNDO", false, 10, 26); undo.Pressed += UndoLastBox; row1.AddChild(undo);
            var clr = CT.MakeCompactButton("CLEAR", false, 10, 26); clr.Pressed += ClearAllBoxes; row1.AddChild(clr);
            var esc = CT.MakeCompactButton("CANCEL [ESC]", false, 10, 26); esc.Pressed += Close; row1.AddChild(esc);
            var save = CT.MakeCompactButton("SAVE TO INBOX [CTRL+S]", true, 11, 26); save.Pressed += () => SaveCurrentIssue(); row1.AddChild(save);

            var row2 = new HBoxContainer(); row2.AddThemeConstantOverride("separation", 5); v.AddChild(row2);
            row2.AddChild(CT.MakeLabel("TAGS:", 10, CT.Muted));
            for (var i = 0; i < QuickTags.Length; i++)
            {
                var tag = QuickTags[i]; var b = CT.MakeCompactButton(tag, false, 10, 24);
                b.Pressed += () => ToggleTag(tag); _tagBtns[i] = b; row2.AddChild(b);
            }
        }

        private void BuildBottomNoteBar(Control parent)
        {
            var bar = new PanelContainer { AnchorLeft = 0f, AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f, OffsetTop = -52f, OffsetBottom = 0f };
            bar.AddThemeStyleboxOverride("panel", CT.MakeBox(new Color(0.05f, 0.055f, 0.07f, 0.94f), CT.Hairline, 1, 0, 14, 8));
            parent.AddChild(bar);

            var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 10); bar.AddChild(row);
            row.AddChild(CT.MakeLabel("NOTE:", 11, CT.CrimsonBright));
            _noteEdit = new LineEdit { PlaceholderText = "Click & drag to draw red-pen box (or single-click pin), then type note...", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 32) };
            _noteEdit.AddThemeStyleboxOverride("normal", CT.MakeBox(CT.PanelDeep, CT.Hairline, 1, 2, 10, 4));
            _noteEdit.AddThemeColorOverride("font_color", CT.Bone);
            _noteEdit.TextChanged += txt => { if (_selectedBoxIdx >= 0 && _selectedBoxIdx < _boxes.Count) { _boxes[_selectedBoxIdx].Note = txt; _canvas?.QueueRedraw(); } };
            row.AddChild(_noteEdit);
            _statusLbl = CT.MakeLabel("0 mark(s)", 11, CT.Muted);
            row.AddChild(_statusLbl);
        }

        private void BuildToastOverlay(Node3D parent)
        {
            _toastLayer = new CanvasLayer { Name = "RedPenToastLayer", Layer = 15, Visible = false };
            parent.AddChild(_toastLayer);
            var wrap = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
            wrap.SetAnchorsPreset(Control.LayoutPreset.FullRect); _toastLayer.AddChild(wrap);
            var card = new PanelContainer { AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0f, AnchorBottom = 0f, OffsetLeft = -270f, OffsetRight = 270f, OffsetTop = 52f, OffsetBottom = 88f, MouseFilter = Control.MouseFilterEnum.Ignore };
            card.AddThemeStyleboxOverride("panel", CT.MakeBox(new Color(0.12f, 0.03f, 0.05f, 0.96f), CT.CrimsonBright, 2, 3, 14, 6));
            _toastLbl = CT.MakeLabel("", 12, Colors.White, HorizontalAlignment.Center);
            card.AddChild(_toastLbl); wrap.AddChild(card);
        }

        private void MountTopBarButton(Node3D parent)
        {
            var topBar = parent.GetNodeOrNull<CanvasLayer>("CrimsonContainmentUi")?.FindChild("TopCommandBar", true, false);
            var hbox = topBar != null && topBar.GetChildCount() > 0 ? topBar.GetChild(0) as HBoxContainer : null;
            if (hbox == null) return;
            _hudTriggerBtn = CT.MakeCompactButton($"RED PEN {(_f9DirectMode ? "[F9]" : "[F12]")}", true, 10, 28);
            _hudTriggerBtn.Pressed += Open;
            hbox.AddChild(_hudTriggerBtn);
            hbox.MoveChild(_hudTriggerBtn, Math.Max(0, hbox.GetChildCount() - 2));
            if (_f9DirectMode)
            {
                _recHudTriggerBtn = CT.MakeCompactButton("REC 8s [F8]", false, 10, 28);
                _recHudTriggerBtn.Pressed += () => _clipRecorder.ToggleRecording();
                hbox.AddChild(_recHudTriggerBtn);
                hbox.MoveChild(_recHudTriggerBtn, Math.Max(0, hbox.GetChildCount() - 2));
            }
        }

        private bool IsTextInputFocused()
        {
            var focus = _host?.GetViewport()?.GuiGetFocusOwner();
            return focus is LineEdit or TextEdit;
        }

        private void ToggleTag(string tag)
        {
            if (!_activeTags.Remove(tag)) _activeTags.Add(tag);
            if (_selectedBoxIdx >= 0 && _selectedBoxIdx < _boxes.Count)
            {
                _boxes[_selectedBoxIdx].Tags = new List<string>(_activeTags);
                if (string.IsNullOrWhiteSpace(_noteEdit.Text)) _noteEdit.Text = string.Join(", ", _activeTags);
                _boxes[_selectedBoxIdx].Note = _noteEdit.Text;
            }
            RefreshChipThemes();
            _canvas?.QueueRedraw();
        }

        private void SyncSelectedBoxMeta()
        {
            if (_selectedBoxIdx < 0 || _selectedBoxIdx >= _boxes.Count) return;
            _boxes[_selectedBoxIdx].Severity = Severities[_sevIdx];
            _boxes[_selectedBoxIdx].Lane = Lanes[_laneIdx].Code;
            _canvas?.QueueRedraw();
        }

        private void UndoLastBox() { if (_boxes.Count == 0) return; _boxes.RemoveAt(_boxes.Count - 1); _selectedBoxIdx = _boxes.Count - 1; UpdateStatusLine(); _canvas?.QueueRedraw(); }
        private void ClearAllBoxes() { _boxes.Clear(); _selectedBoxIdx = -1; UpdateStatusLine(); _canvas?.QueueRedraw(); }

        private void HandleCanvasInput(InputEvent ev)
        {
            if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed) { _dragging = true; _dragStart = mb.Position; _dragCur = mb.Position; }
                else if (_dragging)
                {
                    _dragging = false;
                    var rect = (_dragCur - _dragStart).Length() < 10f
                        ? new Rect2(_dragStart - new Vector2(30f, 30f), new Vector2(60f, 60f))
                        : new Rect2(new Vector2(MathF.Min(_dragStart.X, _dragCur.X), MathF.Min(_dragStart.Y, _dragCur.Y)),
                                    new Vector2(MathF.Abs(_dragCur.X - _dragStart.X), MathF.Abs(_dragCur.Y - _dragStart.Y)));
                    AddBox(rect);
                }
                _canvas?.QueueRedraw();
            }
            else if (ev is InputEventMouseMotion mm && _dragging) { _dragCur = mm.Position; _canvas?.QueueRedraw(); }
        }

        private void AddBox(Rect2 pxRect)
        {
            var sz = _canvas.Size; if (sz.X < 4f || sz.Y < 4f) sz = new Vector2(1920f, 1080f);
            var x1 = Math.Clamp((int)(pxRect.Position.X * 1000f / sz.X), 0, 995);
            var y1 = Math.Clamp((int)(pxRect.Position.Y * 1000f / sz.Y), 0, 995);
            var x2 = Math.Clamp((int)(pxRect.End.X * 1000f / sz.X), x1 + 4, 1000);
            var y2 = Math.Clamp((int)(pxRect.End.Y * 1000f / sz.Y), y1 + 4, 1000);

            _boxes.Add(new RedPenAnnotation
            {
                Id = _boxes.Count + 1, Severity = Severities[_sevIdx], Lane = Lanes[_laneIdx].Code,
                Tags = new List<string>(_activeTags), Bbox = new[] { x1, y1, x2, y2 },
                Note = string.IsNullOrWhiteSpace(_noteEdit?.Text) ? string.Join(", ", _activeTags) : _noteEdit.Text.Trim()
            });
            _selectedBoxIdx = _boxes.Count - 1;
            _audio?.PlayCue("ui_click");
            UpdateStatusLine();
        }

        private void DrawAnnotations(Control c)
        {
            var sz = c.Size;
            for (var i = 0; i < _boxes.Count; i++)
            {
                var a = _boxes[i];
                var col = GodotRedPenExporter.ResolveSeverityColor(a.Severity);
                var r = new Rect2(a.Bbox[0] * sz.X / 1000f, a.Bbox[1] * sz.Y / 1000f, (a.Bbox[2] - a.Bbox[0]) * sz.X / 1000f, (a.Bbox[3] - a.Bbox[1]) * sz.Y / 1000f);
                if (i == _selectedBoxIdx) c.DrawRect(r, new Color(col.R, col.G, col.B, 0.14f), true);
                c.DrawRect(r, new Color(0.04f, 0.04f, 0.06f, 0.9f), false, 5f);
                c.DrawRect(r, col, false, 3f);
                var badge = new Rect2(r.Position.X, MathF.Max(80f, r.Position.Y - 22f), 28f, 22f);
                c.DrawRect(badge, col, true);
                c.DrawString(ThemeDB.FallbackFont, badge.Position + new Vector2(5f, 16f), $"#{a.Id}", HorizontalAlignment.Left, -1, 13, Colors.White);
                if (!string.IsNullOrWhiteSpace(a.Note))
                    c.DrawString(ThemeDB.FallbackFont, badge.Position + new Vector2(34f, 16f), a.Note, HorizontalAlignment.Left, -1, 12, Colors.White);
            }
            if (!_dragging) return;
            var dr = new Rect2(new Vector2(MathF.Min(_dragStart.X, _dragCur.X), MathF.Min(_dragStart.Y, _dragCur.Y)),
                new Vector2(MathF.Abs(_dragCur.X - _dragStart.X), MathF.Abs(_dragCur.Y - _dragStart.Y)));
            c.DrawRect(dr, GodotRedPenExporter.ResolveSeverityColor(Severities[_sevIdx]), false, 2.5f);
        }

        private void RefreshChipThemes()
        {
            for (var i = 0; i < _sevBtns.Length; i++) CT.ApplyButtonTheme(_sevBtns[i], i == _sevIdx, 10, 8, 3);
            for (var i = 0; i < _laneBtns.Length; i++) CT.ApplyButtonTheme(_laneBtns[i], i == _laneIdx, 10, 8, 3);
            for (var i = 0; i < _tagBtns.Length; i++) CT.ApplyButtonTheme(_tagBtns[i], _activeTags.Contains(QuickTags[i]), 10, 7, 3);
        }

        private void UpdateStatusLine()
        {
            if (_statusLbl == null) return;
            var cam = _capturedCtx?.CameraPos ?? new float[3];
            _statusLbl.Text = $"{_boxes.Count} mark(s) · Cam ({cam[0]:F0},{cam[1]:F0},{cam[2]:F0}) · Bldg #{_capturedCtx?.NearestBuildingIndex ?? -1}";
        }

        private void ShowToast(string msg) { if (_toastLayer == null || _toastLbl == null) return; _toastLbl.Text = msg; _toastLayer.Visible = true; _toastTimer = 2.6f; }

        private void ReleaseFrozenFrame()
        {
            if (_frozenBg != null && GodotObject.IsInstanceValid(_frozenBg)) _frozenBg.Texture = null;
            _frozenImage?.Dispose();
            _frozenImage = null;
        }

        private sealed partial class AnnotationCanvas : Control
        {
            private readonly GodotRedPenOverlay _owner;
            public AnnotationCanvas() { }
            public AnnotationCanvas(GodotRedPenOverlay owner) { _owner = owner; }
            public override void _Draw() => _owner?.DrawAnnotations(this);
            public override void _GuiInput(InputEvent ev) { _owner?.HandleCanvasInput(ev); AcceptEvent(); }
        }
    }
}
