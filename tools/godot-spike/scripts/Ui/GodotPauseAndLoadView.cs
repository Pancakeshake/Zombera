// GodotPauseAndLoadView.cs — Crimson Containment Pause menu, Save/Load World browser
// (user://zombera_saves/*.json + built-in playable seeds), and World Loading progress overlay.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotTacticalSaveState
    {
        public int FormationPreset { get; set; } = 2;
        public int FormationSpacing { get; set; } = 1;
        public int FormationFacing { get; set; } = 1;
        public int FormationDoctrine { get; set; } = 1;
        public int[] JobPriorities { get; set; }
        public int[] ShiftSchedule { get; set; }
        public float CameraFocusX { get; set; }
        public float CameraFocusZ { get; set; }
        public bool HasCameraFocus { get; set; }
    }

    public sealed partial class GodotPauseAndLoadView : Control
    {
        internal string SaveDirectory { get; set; } = ProjectSettings.GlobalizePath("user://zombera_saves/");
        private static readonly string[] FormTags = { "DEF", "SPR", "WDG", "CIR", "SPW" };

        private static readonly (string SeedId, string Label, string Desc)[] BuiltInSeeds =
        {
            ("seed-1", "SEED-1 // WESTBRIDGE SUBURBS", "Balanced suburban town, river bridge & industrial yard"),
            ("seed-2", "SEED-2 // PINEHURST CROSSROADS", "Highway junction, strip commercial & dense wooded ridge"),
            ("seed-3", "SEED-3 // CEDAR HARBOR", "Coastal bay port, multi-block downtown & dockside depots"),
            ("seed-7", "SEED-7 // CASCADE CORRIDOR", "Mountain valley highway, rail spurs & fortified outposts"),
            ("seed-42", "SEED-42 // METROPOLIS SECTOR", "High-density urban core, arterial rings & staging lots")
        };

        private sealed class SaveSlotRecord
        {
            public string SeedId { get; set; } = "seed-1"; public string ScenarioTitle { get; set; } = "Lone Survivor";
            public int DayNumber { get; set; } = 1; public string ClockText { get; set; } = "08:30";
            public WorldWindowSave WindowChanges { get; set; }
            [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
            public ShopWindowRepairSave ShopWindowRepair { get; set; }
            public float FocusX { get; set; } public float FocusZ { get; set; } public string SavedUtc { get; set; } = "";
            public float CameraFocusX { get; set; } public float CameraFocusZ { get; set; } public bool HasCameraFocus { get; set; }
            public int FormationPreset { get; set; } = 2; public int FormationSpacing { get; set; } = 1;
            public int FormationFacing { get; set; } = 1; public int FormationDoctrine { get; set; } = 1;
            public int[] JobPriorities { get; set; } public int[] ShiftSchedule { get; set; }
        }

        private readonly record struct BrowserEntry(string SeedId, string SaveFile, string ArchiveSlot, string Title, string Subtitle, bool IsUserSave);

        private readonly List<BrowserEntry> _entries = new(16);
        private readonly List<Button> _entryButtons = new(16);

        private string _repoRoot = "";
        private GodotWorldSaveArchive _archive;
        private AtlasUiParity.GodotArtIconsAndPortraitStudio _artCatalog;
        private Control _pauseView, _loadView, _loadingView;
        private TextureRect _pauseArt, _loadArt, _loadingArt;
        private Label _pauseMetaLabel, _saveToastLabel, _loadCountLabel, _loadToastLabel;
        private VBoxContainer _slotListBox;
        private Button _loadSelectedBtn, _deleteSaveBtn;
        private Label _loadingTitleLabel, _loadingStageLabel, _loadingPctLabel;
        private ProgressBar _loadingBar;
        private int _selectedIndex = -1;
        private bool _loadReturnToPause;

        public event Action ResumeRequested;
        public event Action SaveRequested;
        public event Action OpenLoadRequested;
        public event Action OpenCoopLobbyRequested;
        public event Action OpenSettingsRequested;
        public event Action MainMenuRequested;
        public event Action QuitRequested;
        public event Action<string, string> LoadSlotRequested;
        public event Action<string> LoadArchiveSlotRequested;
        public event Action CloseLoadRequested;

        public bool LoadReturnToPause => _loadReturnToPause;
        public void BindWorldSaveArchive(GodotWorldSaveArchive archive) => _archive = archive;
        public void BindArtCatalog(AtlasUiParity.GodotArtIconsAndPortraitStudio art) => _artCatalog = art;

        public void Initialize(string repoRoot)
        {
            _repoRoot = repoRoot ?? "";
            Name = "PauseAndLoadView";
            SetAnchorsPreset(LayoutPreset.FullRect);
            MouseFilter = MouseFilterEnum.Ignore;

            BuildPauseView();
            BuildLoadView();
            BuildLoadingView(null);
            HideAll();
        }

        public void ShowPause(string worldSeed, string clockText, int dayNum, string toast = null)
        {
            _pauseArt.Texture ??= GodotCrimsonTheme.LoadArt(_repoRoot, "Pause/pause_01_safehouse.jpg");
            SetActiveSubView(_pauseView);
            var seed = string.IsNullOrWhiteSpace(worldSeed) ? "seed-1" : worldSeed.ToUpperInvariant();
            _pauseMetaLabel.Text = $"WORLD: {seed}  ·  DAY {Math.Max(1, dayNum)}  ·  {(string.IsNullOrWhiteSpace(clockText) ? "08:30" : clockText)}";
            _saveToastLabel.Text = toast ?? "";
        }

        public void ShowLoadWorld(bool returnToPause)
        {
            _loadReturnToPause = returnToPause;
            _loadArt.Texture ??= GodotCrimsonTheme.LoadArt(_repoRoot, "Pause/load_archive.jpg");
            SetActiveSubView(_loadView);
            RebuildBrowserEntries();
        }

        public void BeginLoading(string title, string stageText, Texture2D scenarioArt)
        {
            SetActiveSubView(_loadingView);
            _loadingArt.Texture = scenarioArt ?? _artCatalog?.TryLoadRandomLoadingTexture()
                ?? GodotCrimsonTheme.LoadArt(_repoRoot, "MainMenu/main_peace.jpg");
            ShowLoading(title, stageText, 0.15f);
        }

        public void ShowLoading(string title, string stageText, float progress01)
        {
            var pct = Math.Clamp(progress01, 0f, 1f);
            _loadingTitleLabel.Text = string.IsNullOrWhiteSpace(title) ? "DEPLOYING WORLD" : title.ToUpperInvariant();
            _loadingStageLabel.Text = string.IsNullOrWhiteSpace(stageText) ? "Initializing world systems..." : stageText;
            _loadingBar.Value = pct * 100f;
            _loadingPctLabel.Text = $"{Mathf.RoundToInt(pct * 100f)}%";
        }

        public void HideAll()
        {
            if (_pauseView != null) _pauseView.Visible = false;
            if (_loadView != null) _loadView.Visible = false;
            if (_loadingView != null) _loadingView.Visible = false;
            Visible = false;
        }

        public bool HasAnySavedWorld()
        {
            if (_archive != null && _archive.ListSlots().Count > 0) return true;
            var dir = SaveDirectory;
            return Directory.Exists(dir) && Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly).Length > 0;
        }

        public bool SaveCurrentWorld(
            string seedId, string scenarioTitle, int dayNum, string clockText, Vector2 focusXZ, out string savedName,
            GodotTacticalSaveState tactical = null)
        {
            savedName = "";
            try
            {
                var dir = SaveDirectory;
                Directory.CreateDirectory(dir);
                var seed = string.IsNullOrWhiteSpace(seedId) ? "seed-1" : seedId;
                savedName = $"save_{SanitizeFileToken(seed)}_day{Math.Max(1, dayNum)}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json";
                var camX = tactical is { HasCameraFocus: true } ? tactical.CameraFocusX : focusXZ.X;
                var camZ = tactical is { HasCameraFocus: true } ? tactical.CameraFocusZ : focusXZ.Y;
                var rec = new SaveSlotRecord
                {
                    SeedId = seed, ScenarioTitle = string.IsNullOrWhiteSpace(scenarioTitle) ? "Lone Survivor" : scenarioTitle,
                    DayNumber = Math.Max(1, dayNum), ClockText = string.IsNullOrWhiteSpace(clockText) ? "08:30" : clockText,
                    WindowChanges = _archive?.CaptureWindowChanges(),
                    FocusX = camX, FocusZ = camZ, CameraFocusX = camX, CameraFocusZ = camZ, HasCameraFocus = true,
                    FormationPreset = tactical?.FormationPreset ?? 2, FormationSpacing = tactical?.FormationSpacing ?? 1,
                    FormationFacing = tactical?.FormationFacing ?? 1, FormationDoctrine = tactical?.FormationDoctrine ?? 1,
                    JobPriorities = tactical?.JobPriorities, ShiftSchedule = tactical?.ShiftSchedule,
                    SavedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'")
                };
                File.WriteAllText(Path.Combine(dir, savedName), JsonSerializer.Serialize(rec, new JsonSerializerOptions { WriteIndented = true }));
                SetSaveStatus($"WORLD SAVED // {savedName}", false);
                return true;
            }
            catch (Exception ex) { SetSaveStatus($"SAVE FAILED: {ex.Message}", true); return false; }
        }

        public string GetLatestSaveFilePath()
        {
            var dir = SaveDirectory;
            if (!Directory.Exists(dir)) return "";
            var files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly);
            if (files.Length == 0) return "";
            Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
            return files[0];
        }

        public bool TryLoadSaveState(string saveFilePath, out GodotTacticalSaveState state, out string seedId, out string scenarioTitle)
            => TryLoadSaveState(saveFilePath, out state, out seedId, out scenarioTitle, out _);

        internal bool TryRestoreSaveState(string path, out GodotTacticalSaveState state, out string seed, out string scenario)
        {
            if (!TryLoadSaveState(path, out state, out seed, out scenario, out var saved)) return false;
            _archive?.RestoreCalendarAndWindows(saved.Day, saved.Hour, saved.Windows, saved.OldShop);
            return true;
        }

        private bool TryLoadSaveState(string saveFilePath, out GodotTacticalSaveState state, out string seedId,
            out string scenarioTitle, out (int Day, float? Hour, WorldWindowSave Windows, ShopWindowRepairSave OldShop) savedWorld)
        {
            state = null; seedId = "seed-1"; scenarioTitle = "Lone Survivor";
            savedWorld = default;
            if (string.IsNullOrWhiteSpace(saveFilePath) || !File.Exists(saveFilePath)) return false;
            try
            {
                var rec = JsonSerializer.Deserialize<SaveSlotRecord>(File.ReadAllText(saveFilePath));
                if (rec == null) return false;
                savedWorld = (rec.DayNumber, ParseSaveHour(rec.ClockText), rec.WindowChanges, rec.ShopWindowRepair);
                seedId = string.IsNullOrWhiteSpace(rec.SeedId) ? "seed-1" : rec.SeedId;
                scenarioTitle = string.IsNullOrWhiteSpace(rec.ScenarioTitle) ? "Lone Survivor" : rec.ScenarioTitle;
                var hasCam = rec.HasCameraFocus || MathF.Abs(rec.FocusX) > 0.01f || MathF.Abs(rec.FocusZ) > 0.01f;
                state = new GodotTacticalSaveState
                {
                    FormationPreset = Math.Clamp(rec.FormationPreset, 0, 4),
                    FormationSpacing = Math.Clamp(rec.FormationSpacing, 0, 2),
                    FormationFacing = Math.Clamp(rec.FormationFacing, 0, 2),
                    FormationDoctrine = Math.Clamp(rec.FormationDoctrine, 0, 2),
                    JobPriorities = rec.JobPriorities, ShiftSchedule = rec.ShiftSchedule,
                    CameraFocusX = rec.HasCameraFocus ? rec.CameraFocusX : rec.FocusX,
                    CameraFocusZ = rec.HasCameraFocus ? rec.CameraFocusZ : rec.FocusZ,
                    HasCameraFocus = hasCam
                };
                return true;
            }
            catch { return false; }
        }

        private static float? ParseSaveHour(string text)
        {
            if (!TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                return null;
            // Stay inside the saved minute when the simulation wraps and floors the floating-point hour.
            return (float)((time.ToTimeSpan().TotalSeconds + 0.5) / 3600.0);
        }

        public void SetSaveStatus(string message, bool isError)
        {
            if (_saveToastLabel == null) return;
            _saveToastLabel.Text = message ?? "";
            _saveToastLabel.AddThemeColorOverride("font_color", isError ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.HpGood);
        }

        private void SetActiveSubView(Control target)
        {
            Visible = true;
            _pauseView.Visible = target == _pauseView;
            _loadView.Visible = target == _loadView;
            _loadingView.Visible = target == _loadingView;
        }

        private void BuildPauseView()
        {
            _pauseView = CreateSubRoot("PauseView", null, 0.84f, 0.38f, out _pauseArt);
            var card = AddGlassCard(_pauseView, "PauseCard", 0.5f, 0.5f, 64f, 444f, -255f, 255f, GodotCrimsonTheme.Crimson);
            var box = CreateVBox(card, 10);
            box.AddChild(GodotCrimsonTheme.MakeLabel("PAUSED", 30, GodotCrimsonTheme.Bone));
            box.AddChild(new ColorRect { Color = GodotCrimsonTheme.Crimson, CustomMinimumSize = new Vector2(0, 2) });
            _pauseMetaLabel = GodotCrimsonTheme.MakeLabel("WORLD: SEED-1  ·  DAY 1  ·  08:30", 12, GodotCrimsonTheme.Muted);
            box.AddChild(_pauseMetaLabel);
            box.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });

            AddNavBtn(box, "RESUME", true, () => ResumeRequested?.Invoke());
            AddNavBtn(box, "SAVE WORLD", false, () => SaveRequested?.Invoke());
            AddNavBtn(box, "LOAD WORLD", false, () => OpenLoadRequested?.Invoke());
            AddNavBtn(box, "CO-OP LOBBY [F9]", false, () => OpenCoopLobbyRequested?.Invoke());
            AddNavBtn(box, "SETTINGS", false, () => OpenSettingsRequested?.Invoke());
            box.AddChild(GodotCrimsonTheme.MakeHairline());
            AddNavBtn(box, "RETURN TO MAIN MENU", false, () => MainMenuRequested?.Invoke());
            AddNavBtn(box, "QUIT TO DESKTOP", false, () => QuitRequested?.Invoke());

            _saveToastLabel = GodotCrimsonTheme.MakeLabel("", 12, GodotCrimsonTheme.HpGood);
            _saveToastLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            box.AddChild(_saveToastLabel);
        }

        private void BuildLoadView()
        {
            _loadView = CreateSubRoot("LoadWorldView", null, 0.88f, 0.44f, out _loadArt);
            var panel = AddGlassCard(_loadView, "LoadBrowserCard", 0f, 1f, 64f, 804f, 48f, -48f, GodotCrimsonTheme.Hairline);
            var root = CreateVBox(panel, 10);

            var hdr = new HBoxContainer();
            root.AddChild(hdr);
            var title = GodotCrimsonTheme.MakeLabel("LOAD SAVE // WORLD ARCHIVE", 26, GodotCrimsonTheme.Bone);
            title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            hdr.AddChild(title);
            _loadCountLabel = GodotCrimsonTheme.MakeLabel("0 SAVES · 5 SEEDS", 12, GodotCrimsonTheme.Muted);
            hdr.AddChild(_loadCountLabel);
            root.AddChild(new ColorRect { Color = GodotCrimsonTheme.Crimson, CustomMinimumSize = new Vector2(0, 2) });

            var scroll = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            root.AddChild(scroll);
            _slotListBox = CreateVBox(scroll, 6);
            _slotListBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;

            _loadToastLabel = GodotCrimsonTheme.MakeLabel("", 12, GodotCrimsonTheme.HpGood);
            root.AddChild(_loadToastLabel);

            root.AddChild(GodotCrimsonTheme.MakeHairline());
            var footer = new HBoxContainer();
            footer.AddThemeConstantOverride("separation", 10);
            root.AddChild(footer);

            AddCompactBtn(footer, "BACK", false, () => CloseLoadRequested?.Invoke());
            AddCompactBtn(footer, "SAVE CURRENT", false, SaveCurrentArchiveSlot);
            footer.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            _deleteSaveBtn = AddCompactBtn(footer, "DELETE", false, DeleteSelectedSave);
            _loadSelectedBtn = AddCompactBtn(footer, "LOAD", true, TriggerLoadSelected);
        }

        private void BuildLoadingView(Texture2D peaceTex)
        {
            _loadingView = new Control { Name = "LoadingView", MouseFilter = MouseFilterEnum.Stop };
            _loadingView.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(_loadingView);

            var fill = new ColorRect { Color = GodotCrimsonTheme.Obsidian, MouseFilter = MouseFilterEnum.Ignore };
            fill.SetAnchorsPreset(LayoutPreset.FullRect);
            _loadingView.AddChild(fill);
            _loadingArt = GodotCrimsonTheme.CreateFullBleedBackdrop(_loadingView, peaceTex, "LoadingArt");
            GodotCrimsonTheme.CreateLeftScrim(_loadingView);

            var block = new VBoxContainer { Name = "LoadingProgressBlock", AnchorLeft = 0f, AnchorRight = 0.56f, AnchorTop = 1f, AnchorBottom = 1f, OffsetLeft = 64f, OffsetTop = -146f, OffsetBottom = -48f };
            block.AddThemeConstantOverride("separation", 8);
            _loadingView.AddChild(block);
            _loadingTitleLabel = GodotCrimsonTheme.MakeLabel("DEPLOYING WORLD", 26, GodotCrimsonTheme.Bone);
            block.AddChild(_loadingTitleLabel);

            var row = new HBoxContainer();
            block.AddChild(row);
            _loadingStageLabel = GodotCrimsonTheme.MakeLabel("Streaming sector terrain...", 13, GodotCrimsonTheme.Muted);
            _loadingStageLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(_loadingStageLabel);
            _loadingPctLabel = GodotCrimsonTheme.MakeLabel("0%", 13, GodotCrimsonTheme.CrimsonBright, HorizontalAlignment.Right);
            row.AddChild(_loadingPctLabel);

            _loadingBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 12) };
            _loadingBar.AddThemeStyleboxOverride("background", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 2, 0, 0));
            _loadingBar.AddThemeStyleboxOverride("fill", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.Crimson, GodotCrimsonTheme.CrimsonBright, 0, 2, 0, 0));
            block.AddChild(_loadingBar);
        }

        private void RebuildBrowserEntries()
        {
            _entries.Clear();
            _entryButtons.Clear();
            foreach (var child in _slotListBox.GetChildren()) child.QueueFree();

            var saveCount = LoadUserSaveEntries();
            for (var i = 0; i < BuiltInSeeds.Length; i++)
                _entries.Add(new BrowserEntry(BuiltInSeeds[i].SeedId, "", "", BuiltInSeeds[i].Label, BuiltInSeeds[i].Desc, false));

            _loadCountLabel.Text = $"{saveCount} SAVES · {BuiltInSeeds.Length} SEEDS";
            for (var i = 0; i < _entries.Count; i++)
            {
                var idx = i;
                var e = _entries[i];
                var tag = !string.IsNullOrEmpty(e.ArchiveSlot) ? "[ARCHIVE]" : (e.IsUserSave ? "[SAVE]" : "[SEED]");
                var btn = GodotCrimsonTheme.MakeNavButton($"{tag}  {e.Title}\n{e.Subtitle}", false, null, 13);
                btn.CustomMinimumSize = new Vector2(0, 56);
                btn.Pressed += () => SelectEntry(idx);
                _slotListBox.AddChild(btn);
                _entryButtons.Add(btn);
            }
            SelectEntry(_entries.Count > 0 ? 0 : -1);
        }

        private int LoadUserSaveEntries()
        {
            var added = 0;
            if (_archive != null)
            {
                var slots = _archive.ListSlots();
                for (var i = 0; i < slots.Count; i++)
                {
                    var s = slots[i];
                    var sm = s.Summary ?? new WorldSaveSummaryDto();
                    var peakPct = Mathf.RoundToInt(sm.OutbreakPeakHeat * 100f);
                    var kb = MathF.Max(0.1f, s.Bytes / 1024f);
                    _entries.Add(new BrowserEntry(
                        s.Seed, s.Path, s.Slot,
                        $"{s.Slot.ToUpperInvariant()} // {s.Seed.ToUpperInvariant()}  ·  DAY {s.Day} {s.Clock}  ·  {s.Weather.ToUpperInvariant()}",
                        $"{s.SavedUtc} · Base {sm.BasePieces} pcs · Terrain {sm.CarvedTerrainChunks} ch ({sm.Bunkers} bnk) · Outbreak Peak {peakPct}% · {kb:F1} KB",
                        true));
                    added++;
                }
            }
            var dir = SaveDirectory;
            if (!Directory.Exists(dir)) return added;

            var files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
            for (var i = 0; i < files.Length; i++)
            {
                try
                {
                    var rec = JsonSerializer.Deserialize<SaveSlotRecord>(File.ReadAllText(files[i]));
                    if (rec == null) continue;
                    var seed = string.IsNullOrWhiteSpace(rec.SeedId) ? "seed-1" : rec.SeedId;
                    var fTag = FormTags[Math.Clamp(rec.FormationPreset, 0, FormTags.Length - 1)];
                    _entries.Add(new BrowserEntry(seed, files[i], "",
                        $"{rec.ScenarioTitle.ToUpperInvariant()} // {seed.ToUpperInvariant()} (DAY {rec.DayNumber} {rec.ClockText} · {fTag})",
                        $"{Path.GetFileName(files[i])} · {rec.SavedUtc}", true));
                    added++;
                }
                catch { /* Skip malformed user save */ }
            }
            return added;
        }

        private void SaveCurrentArchiveSlot()
        {
            if (_archive == null) { SaveRequested?.Invoke(); return; }
            var res = _archive.SaveSlot($"slot_{DateTime.UtcNow:yyyyMMdd_HHmmss}");
            if (_loadToastLabel != null)
            {
                _loadToastLabel.Text = res.Ok ? $"ARCHIVED // {res.Slot}.zombera.json ({res.Bytes / 1024.0:F1} KB)" : $"SAVE FAILED: {res.Error}";
                _loadToastLabel.AddThemeColorOverride("font_color", res.Ok ? GodotCrimsonTheme.HpGood : GodotCrimsonTheme.CrimsonBright);
            }
            RebuildBrowserEntries();
        }

        private void SelectEntry(int idx)
        {
            _selectedIndex = (idx >= 0 && idx < _entries.Count) ? idx : -1;
            for (var i = 0; i < _entryButtons.Count; i++) GodotCrimsonTheme.ApplyButtonTheme(_entryButtons[i], i == _selectedIndex, 13);
            var hasSel = _selectedIndex >= 0;
            var isUser = hasSel && _entries[_selectedIndex].IsUserSave;
            _loadSelectedBtn.Disabled = !hasSel;
            _deleteSaveBtn.Disabled = !isUser;
            _deleteSaveBtn.Modulate = isUser ? Colors.White : new Color(0.6f, 0.6f, 0.62f, 0.55f);
        }

        private void DeleteSelectedSave()
        {
            if (_selectedIndex < 0 || _selectedIndex >= _entries.Count || !_entries[_selectedIndex].IsUserSave) return;
            var e = _entries[_selectedIndex];
            if (!string.IsNullOrEmpty(e.ArchiveSlot) && _archive != null) _archive.DeleteSlot(e.ArchiveSlot);
            else try { if (File.Exists(e.SaveFile)) File.Delete(e.SaveFile); } catch { }
            if (_loadToastLabel != null) _loadToastLabel.Text = $"DELETED // {(string.IsNullOrEmpty(e.ArchiveSlot) ? Path.GetFileName(e.SaveFile) : e.ArchiveSlot)}";
            RebuildBrowserEntries();
        }

        private void TriggerLoadSelected()
        {
            if (_selectedIndex < 0 || _selectedIndex >= _entries.Count) return;
            var e = _entries[_selectedIndex];
            if (!string.IsNullOrEmpty(e.ArchiveSlot)) LoadArchiveSlotRequested?.Invoke(e.ArchiveSlot);
            else LoadSlotRequested?.Invoke(e.SeedId, e.SaveFile);
        }

        private Control CreateSubRoot(string name, Texture2D bg, float leftA, float midA, out TextureRect artRect)
        {
            var c = new Control { Name = name, MouseFilter = MouseFilterEnum.Stop };
            c.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(c);
            artRect = GodotCrimsonTheme.CreateFullBleedBackdrop(c, bg, name + "Art");
            GodotCrimsonTheme.CreateLeftScrim(c, leftA, midA);
            return c;
        }

        private static PanelContainer AddGlassCard(Control parent, string name, float aTop, float aBot, float l, float r, float t, float b, Color border)
        {
            var p = new PanelContainer { Name = name, AnchorLeft = 0f, AnchorRight = 0f, AnchorTop = aTop, AnchorBottom = aBot, OffsetLeft = l, OffsetRight = r, OffsetTop = t, OffsetBottom = b };
            p.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelBg, border, 1, 2, 24, 20, leftSlashW: 3));
            parent.AddChild(p);
            return p;
        }

        private static VBoxContainer CreateVBox(Control parent, int sep) { var v = new VBoxContainer(); v.AddThemeConstantOverride("separation", sep); parent.AddChild(v); return v; }
        private static void AddNavBtn(VBoxContainer p, string text, bool pri, Action cb) { var b = GodotCrimsonTheme.MakeNavButton(text, pri, null, 14); b.Pressed += cb; p.AddChild(b); }
        private static Button AddCompactBtn(HBoxContainer p, string text, bool act, Action cb) { var b = GodotCrimsonTheme.MakeCompactButton(text, act, 13, 36); b.Pressed += cb; p.AddChild(b); return b; }

        private static string SanitizeFileToken(string raw)
        {
            var chars = raw.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '-' && chars[i] != '_') chars[i] = '_';
            return new string(chars);
        }
    }
}
