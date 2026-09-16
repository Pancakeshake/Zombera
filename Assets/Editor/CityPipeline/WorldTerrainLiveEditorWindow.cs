#if UNITY_EDITOR
// WorldTerrainLiveEditorWindow.cs
// The hub: a list of terrain profile assets, their knobs, and one button that re-runs the world from the
// earliest stage the edited profile can affect.
//
// WHY IT IS A WINDOW AND NOT AN INSPECTOR: the expensive part of tuning is not editing a number, it is seeing
// what the number did. That requires re-running the pipeline, which requires knowing WHICH stages read the
// profile that changed - and that knowledge does not belong on any single asset's inspector.
//
// WHAT MAKES IT FAST: WorldBuildStageReplay re-runs from a snapshot and never calls ResetGeneratedWorld.
// Measured on seed 1, Large: a carve re-run is ~1.2 s of stages plus ~1.4 s of terrain bake, against 43 s for
// a full rebuild. The window reports the real number every time rather than claiming "realtime".
//
// IMGUI RULES THIS FILE OBEYS (each one is here because breaking it threw
// "Getting control N's position in a group with only N controls"):
//  1. Every OnGUI pass draws the IDENTICAL sequence of controls. Layout and Repaint are separate passes over
//     the same code, so an early return (or an `if` around a control) that depends on state which can change
//     between them desynchronises the layout group and aborts the window.
//  2. State that changes the control COUNT is captured into a local at the top of the pass, so a click that
//     changes it cannot alter what the rest of THAT pass draws.
//  3. Mutations that change the control count (adding/removing profiles) are deferred to
//     EditorApplication.delayCall, which runs outside any GUI event.
//  4. Content - strings, numbers, which profile's inspector - may change freely; only the count and type of
//     controls must be stable.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    /// <summary>Hub window: edit terrain profiles, re-run the affected stage range, watch the Scene view.</summary>
    public sealed class WorldTerrainLiveEditorWindow : EditorWindow
    {
        private const string ProfileGuidsKey = "Zombera.LiveEditor.ProfileGuids";
        private const string AutoKey = "Zombera.LiveEditor.Auto";
        private const string FromKey = "Zombera.LiveEditor.From";
        private const string ToKey = "Zombera.LiveEditor.To";

        /// <summary>Quiet period after the last edit before a re-run starts, in seconds.</summary>
        private const double AutoDelaySeconds = 0.6d;

        private static readonly WorldBuildStageId[] FromOptions = WorldBuildStageReplay.AllStages;
        private static readonly WorldBuildStageId[] ToOptions = WorldBuildStageReplay.AllStages;

        /// <summary>Popup labels cached at type-init: rebuilding them every GUI pass is needless garbage.</summary>
        private static string[] _fromLabels;
        private static string[] _toLabels;

        private readonly List<ScriptableObject> _profiles = new(12);

        private int _selected;
        private Vector2 _profileScroll;
        private Vector2 _bodyScroll;
        private Vector2 _stageScroll;

        /// <summary>Lines in <see cref="_stageLog"/>, so the log's viewport can be sized to its content.</summary>
        private int _stageLogLines;
        private WorldBuildStageId _from = WorldBuildStageId.CarveWaterFeatures;
        private WorldBuildStageId _to = WorldBuildStageId.BuildWaterSurfaces;

        /// <summary>Draft name for "save the current range as a template".</summary>
        private string _templateName = string.Empty;
        private bool _auto;
        private bool _autoPending;
        private double _autoDueAt;
        private bool _autoHooked;
        private string _result = "not run yet";
        private string _stageLog = string.Empty;
        private UnityEditor.Editor _cachedEditor;
        private ScriptableObject _cachedFor;

        [MenuItem("Tools/World/World Terrain Live Editor", priority = 50)]
        public static void Open()
        {
            var window = GetWindow<WorldTerrainLiveEditorWindow>("Terrain Live");
            window.minSize = new Vector2(440f, 640f);
            window.Show();
        }

        private void OnEnable()
        {
            _auto = EditorPrefs.GetBool(AutoKey, false);
            _from = LoadStage(FromKey, WorldBuildStageId.CarveWaterFeatures, FromOptions);
            _to = LoadStage(ToKey, WorldBuildStageId.BuildWaterSurfaces, ToOptions);
            LoadProfiles();

            // Populate on open whenever the list is EMPTY. Guarding this on EditorPrefs.HasKey was wrong:
            // an empty saved value makes HasKey true, so a window that had ever written an empty list would
            // silently stay empty forever - which is exactly the state the author found it in.
            // An empty profile list is never useful here, so showing the six terrain profiles is strictly better.
            if (_profiles.Count == 0)
                AddFromWorldProfile();

            // Read the snapshot set HERE rather than from OnGUI: the first read pulls tens of megabytes off
            // disk, and doing that inside a repaint would hitch the editor every time the window was shown.
        }

        private void OnDisable()
        {
            UnhookAuto();
            DestroyCachedEditor();
            SaveRange();
        }

        private void OnGUI()
        {
            // Rule 2: the selection drawn for this pass is fixed at the top, so a click on a different profile
            // cannot change the number of controls the rest of this pass draws.
            var selectedThisPass = _selected;

            // TWO regions, split at the drop hint:
            //   FIXED  - the toolbar and the profile list, so you can always see and switch profiles
            //   SCROLL - everything below the hint: the run readout, the run controls and the knobs, as ONE
            //            scroll region so there is a single scrollbar instead of two competing ones.
            // Splitting the info block into a scroll of its own also meant it held a fixed height it rarely
            // filled, which is where the dead space above the run controls came from.
            DrawToolbar();
            DrawProfileList();
            DrawBody(selectedThisPass);
        }

        private void DrawBody(int selectedThisPass)
        {
            // Measured from where the fixed region actually ended, so this stays correct at any window size
            // rather than relying on guessed constants. GetLastRect returns content, not a control, so it is
            // safe to call on every pass.
            var consumed = GUILayoutUtility.GetLastRect().yMax;
            var remaining = Mathf.Max(160f, position.height - consumed - 12f);

            _bodyScroll = EditorGUILayout.BeginScrollView(_bodyScroll, GUILayout.Height(remaining));
            DrawStatusLines();
            DrawTemplates();
            DrawRunControls();
            DrawProfileSection(selectedThisPass);
            EditorGUILayout.EndScrollView();
        }

        // ---------------------------------------------------------------- templates

        /// <summary>
        ///     Named stage ranges. Clicking one SETS the pickers below; it does not run - the run stays an explicit
        ///     press, so a template can never start a 20-second rebuild by accident.
        ///     <para>
        ///     Every mutation of the list is deferred through delayCall. Removing or adding a template changes the
        ///     number of controls this pass draws, which would desynchronise the layout group mid-pass and abort
        ///     the window - the same rule the profile list follows.
        ///     </para>
        /// </summary>
        private void DrawTemplates()
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Templates", EditorStyles.boldLabel);

            var templates = PipelineSectionTemplates.All;
            for (var i = 0; i < templates.Count; i++)
            {
                var template = templates[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    var label = template.Name + "   (" +
                                WorldBuildStageReplay.StageNumber(template.From) + " → " +
                                WorldBuildStageReplay.StageNumber(template.To) + ")";

                    if (GUILayout.Button(label, GUILayout.Height(20)))
                    {
                        _from = template.From;
                        _to = template.To;
                        _result = "template '" + template.Name + "': " + PipelineSectionTemplates.Describe(template) +
                                  " - press Run now";
                    }

                    if (GUILayout.Button("✕", GUILayout.Width(24), GUILayout.Height(20)))
                    {
                        var name = template.Name;
                        EditorApplication.delayCall += () =>
                        {
                            PipelineSectionTemplates.Remove(name);
                            Repaint();
                        };
                    }
                }
            }

            if (templates.Count == 0)
                EditorGUILayout.LabelField("No templates. Save the current range below, or restore the defaults.");

            using (new EditorGUILayout.HorizontalScope())
            {
                _templateName = EditorGUILayout.TextField(_templateName, GUILayout.Width(150));
                if (GUILayout.Button("Save current range as template", GUILayout.Width(220)))
                {
                    var name = _templateName;
                    var from = _from;
                    var to = _to;
                    EditorApplication.delayCall += () =>
                    {
                        PipelineSectionTemplates.Save(name, from, to);
                        _templateName = string.Empty;
                        _result = "saved template '" + name + "' = stages " +
                                  WorldBuildStageReplay.StageNumber(from) + " to " +
                                  WorldBuildStageReplay.StageNumber(to);
                        Repaint();
                    };
                }

                if (GUILayout.Button("Restore defaults", GUILayout.Width(120)))
                    EditorApplication.delayCall += () =>
                    {
                        PipelineSectionTemplates.RestoreDefaults();
                        Repaint();
                    };
            }
        }

        // ---------------------------------------------------------------- toolbar

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("Build full world (~43 s)", EditorStyles.toolbarButton, GUILayout.Width(150)))
                    RequestFullBuild();

                GUILayout.FlexibleSpace();
                GUILayout.Label("seed " + LiveWorldContext.Seed, EditorStyles.miniLabel);
            }
        }

        // ---------------------------------------------------------------- profiles

        private void DrawProfileList()
        {
            EditorGUILayout.LabelField("Profiles", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add terrain profiles from world profile"))
                    EditorApplication.delayCall += AddFromWorldProfile;

                if (GUILayout.Button("Clear list", GUILayout.Width(80)))
                    EditorApplication.delayCall += ClearProfiles;
            }

            // Sized to CONTENT so all profiles are visible: a fixed cap clipped the sixth one at the default
            // window height, which is exactly what "the profiles are getting cut off" was. The cap now only
            // engages for a list long enough to crowd out the rest of the window.
            var rowHeight = EditorGUIUtility.singleLineHeight + 3f;
            var contentHeight = _profiles.Count * rowHeight + 4f;
            var listHeight = Mathf.Clamp(contentHeight, rowHeight + 4f, Mathf.Max(rowHeight + 4f, position.height * 0.35f));
            _profileScroll = EditorGUILayout.BeginScrollView(_profileScroll, GUILayout.Height(listHeight));
            for (var i = 0; i < _profiles.Count; i++)
            {
                var profile = _profiles[i];
                var label = profile != null ? profile.name : "(missing asset)";
                if (GUILayout.Toggle(_selected == i, label, EditorStyles.miniButton) && _selected != i)
                    _selected = i;
            }

            EditorGUILayout.EndScrollView();

            // Rule 1: this drop zone is drawn whether or not the list is empty, so the control count never
            // depends on the list. The rect is reserved explicitly rather than read back after the scroll view,
            // which would return the scroll view's own rect.
            var dropRect = GUILayoutUtility.GetRect(0f, 24f, GUILayout.ExpandWidth(true));
            GUI.Label(
                dropRect,
                _profiles.Count == 0
                    ? "Drag terrain profile assets here, or press the button above."
                    : "Click a profile to show its knobs below. Drag more here.",
                EditorStyles.helpBox);
            HandleDragAndDrop(dropRect);
        }

        private void HandleDragAndDrop(Rect area)
        {
            var type = Event.current.type;
            if (type != EventType.DragUpdated && type != EventType.DragPerform)
                return;
            if (!area.Contains(Event.current.mousePosition))
                return;

            var incoming = CollectDraggedProfiles();
            DragAndDrop.visualMode = incoming.Count > 0 ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.None;
            if (type != EventType.DragPerform || incoming.Count == 0)
                return;

            DragAndDrop.AcceptDrag();
            // Rule 3: adding here would change this pass's control count. The references are only valid during
            // DragPerform, so they are copied out now and the list is mutated later.
            EditorApplication.delayCall += () => AddProfiles(incoming);
            Event.current.Use();
        }

        /// <summary>Dragged ScriptableObjects, copied out while DragAndDrop still owns them.</summary>
        private static List<ScriptableObject> CollectDraggedProfiles()
        {
            var found = new List<ScriptableObject>(4);
            var references = DragAndDrop.objectReferences;
            if (references == null)
                return found;

            for (var i = 0; i < references.Length; i++)
            {
                if (references[i] is ScriptableObject asset)
                    found.Add(asset);
            }

            return found;
        }

        private void AddProfiles(List<ScriptableObject> incoming)
        {
            for (var i = 0; i < incoming.Count; i++)
                AddUnique(incoming[i]);
            SaveProfiles();
            Repaint();
        }

        private void ClearProfiles()
        {
            _profiles.Clear();
            _selected = 0;
            // The pref is DELETED rather than saved empty, so the next open repopulates from the world profile.
            // Saving "" would persist an empty window and look like a bug.
            EditorPrefs.DeleteKey(ProfileGuidsKey);
            Repaint();
        }

        private void AddFromWorldProfile()
        {
            var world = AssetDatabase.FindAssets("t:WorldGenerationProfile");
            if (world.Length == 0)
            {
                _result = "no WorldGenerationProfile asset found";
                Repaint();
                return;
            }

            var profile = AssetDatabase.LoadAssetAtPath<WorldGenerationProfile>(
                AssetDatabase.GUIDToAssetPath(world[0]));
            if (profile == null)
                return;

            AddUnique(profile.TerrainGrid);
            AddUnique(profile.Landforms);
            AddUnique(profile.Hydrology);
            AddUnique(profile.Water);
            AddUnique(profile.Nature);
            AddUnique(profile.Environment);
            SaveProfiles();
            Repaint();
        }

        private void AddUnique(ScriptableObject asset)
        {
            if (asset != null && !_profiles.Contains(asset))
                _profiles.Add(asset);
        }

        /// <summary>
        ///     The selected profile, as plain content inside the body scroll. No scroll view of its own: two
        ///     nested scrollbars in one window is what made the previous layout awkward to use.
        /// </summary>
        private void DrawProfileSection(int selectedThisPass)
        {
            EditorGUILayout.Space(6f);

            if (selectedThisPass < 0 || selectedThisPass >= _profiles.Count)
            {
                EditorGUILayout.LabelField("No profile selected", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Add one above, then click it to edit its knobs.");
                return;
            }

            DrawProfileKnobs(_profiles[selectedThisPass]);
        }

        /// <summary>The selected asset's own inspector, so every serialized knob is editable here.</summary>
        private void DrawProfileKnobs(ScriptableObject profile)
        {
            EditorGUILayout.LabelField(
                profile != null ? profile.name + "  (" + profile.GetType().Name + ")" : "(missing asset)",
                EditorStyles.boldLabel);

            if (profile == null)
                return;

            // TerrainGrid is the one profile a replay CANNOT apply: its knobs decide the terrain allocation
            // itself, and reallocating is exactly the cost this window exists to avoid. Editing it here would
            // look like it worked and change nothing, so say so before the author wastes a run on it.
            if (profile is TerrainGridProfile)
            {
                EditorGUILayout.HelpBox(
                    "These knobs are NOT applied by a replay: TileSize/Resolution are baked into the terrain " +
                    "allocation, which only a full rebuild can redo. Press 'Build full world' to apply them.",
                    MessageType.Warning);
            }

            EditorGUI.BeginChangeCheck();
            var editor = ResolveEditor(profile);
            if (editor != null)
                editor.OnInspectorGUI();
            var edited = EditorGUI.EndChangeCheck();

            if (edited && _auto)
                ScheduleAuto();
        }

        private UnityEditor.Editor ResolveEditor(ScriptableObject profile)
        {
            if (_cachedEditor != null && _cachedFor == profile)
                return _cachedEditor;

            DestroyCachedEditor();
            _cachedEditor = UnityEditor.Editor.CreateEditor(profile);
            _cachedFor = profile;
            return _cachedEditor;
        }

        private void DestroyCachedEditor()
        {
            if (_cachedEditor == null)
                return;
            DestroyImmediate(_cachedEditor);
            _cachedEditor = null;
            _cachedFor = null;
        }

        // ---------------------------------------------------------------- run controls

        private void DrawRunControls()
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Run pipeline section", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                // No "from" selector, deliberately. A midpoint start is only equivalent to a build if every
                // artifact that stage reads can be restored exactly, and the hydrology plan's polylines are
                // edited in place by ribbon repair while city-pad heights are mutated by the carve - neither is a
                // terrain height. Rather than offer a start that silently diverges, every run begins at the first
                // stage after the reset and re-derives its own inputs. That IS the pipeline.
                // A midpoint start is only equivalent to a build while the artifacts that boundary produced are
                // still live, so the replay restores the boundary snapshot when it can and falls back to clearing
                // and rebuilding when it cannot. Either way the run line reports which path was taken.
                _from = StagePopup(_from, FromOptions, FromLabels(), 210f);
                GUILayout.Label("→", GUILayout.Width(16));
                _to = StagePopup(_to, ToOptions, ToLabels(), 210f);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                var auto = EditorGUILayout.ToggleLeft("auto on edit", _auto, GUILayout.Width(120));
                if (EditorGUI.EndChangeCheck())
                {
                    _auto = auto;
                    EditorPrefs.SetBool(AutoKey, auto);
                    if (!auto)
                        CancelAuto();
                }

                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(EditorJobQueue.IsRunning))
                {
                    if (GUILayout.Button("Run now", GUILayout.Width(110), GUILayout.Height(20)))
                        RequestReplay();
                }
            }

            // Rule 1: drawn unconditionally, with the message chosen by content rather than by an `if`.
            EditorGUILayout.HelpBox(
                "Real pipeline stages, real order, real gates. The only stage ever skipped is Reset Generated " +
                "World, which exists to destroy and reallocate the terrain that is already there. Check the run " +
                "line: it says whether a boundary snapshot was restored (fast section) or the artifacts were " +
                "cleared and rebuilt (always correct). Both paths are held to a full build by the equivalence " +
                "harness.",
                MessageType.Info);
        }

        private static string[] FromLabels() => _fromLabels ??= BuildLabels(FromOptions);

        private static string[] ToLabels() => _toLabels ??= BuildLabels(ToOptions);

        /// <summary>
        ///     Dropdown labels, numbered by POSITION IN THE PIPELINE.
        ///     <para>
        ///     The number is the stage's registry index + 1, so it is stable and means the same thing in both
        ///     pickers: 1 is always Reset, and a stage's number never changes as long as the registry order does.
        ///     That makes it referenceable - "run 5 to 10" is unambiguous, and a staged change can be described
        ///     without repeating a 30-character stage name.
        ///     </para>
        /// </summary>
        private static string[] BuildLabels(WorldBuildStageId[] options)
        {
            var labels = new string[options.Length];
            for (var i = 0; i < options.Length; i++)
                labels[i] = (i + 1) + ". " + options[i];
            return labels;
        }

        /// <summary>
        ///     Popup restricted to the stages a replay can actually use. An EnumPopup would offer all ~47 pipeline
        ///     stages, most of which the replay refuses - an invitation to pick one that cannot work.
        /// </summary>
        private static WorldBuildStageId StagePopup(
            WorldBuildStageId current,
            WorldBuildStageId[] options,
            string[] labels,
            float width)
        {
            var index = 0;
            for (var i = 0; i < options.Length; i++)
            {
                if (options[i] != current)
                    continue;
                index = i;
                break;
            }

            index = EditorGUILayout.Popup(index, labels, GUILayout.Width(width));
            return options[Mathf.Clamp(index, 0, options.Length - 1)];
        }

        // ---------------------------------------------------------------- status

        /// <summary>
        ///     The run readout, as plain content. It deliberately has no height of its own: it lives inside the
        ///     body scroll, so it takes exactly the room its lines need and the space below it belongs to the
        ///     knobs instead of sitting empty.
        /// </summary>
        private void DrawStatusLines()
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Context", LiveWorldContext.Status);
            EditorGUILayout.LabelField("Queue", EditorJobQueue.IsRunning ? EditorJobQueue.RunningJobName : "idle");
            EditorGUILayout.LabelField("Last run", _result);
            EditorGUILayout.LabelField("Auto", DescribeAuto());

            EditorGUILayout.LabelField("Per stage", EditorStyles.boldLabel);

            // The stage log gets its own scroll viewport for a layout reason, not a cosmetic one: inside a scroll
            // view vertical space is UNBOUNDED, so the multi-line label lays out at its full height and the
            // viewport scrolls over it. Drawn as a plain label in the body scroll it was clipped to a single
            // line, which is why the timings could not be read.
            //
            // The viewport is sized to the content up to a cap, so a short log needs no scrolling at all and a
            // long one does not push the knobs off the end.
            var logText = string.IsNullOrEmpty(_stageLog) ? "(no run yet)" : _stageLog;
            var contentHeight = _stageLogLines * EditorGUIUtility.singleLineHeight + 6f;
            var viewportHeight = Mathf.Clamp(
                contentHeight, EditorGUIUtility.singleLineHeight * 3f, 150f);
            _stageScroll = EditorGUILayout.BeginScrollView(
                _stageScroll, false, false, GUILayout.Height(viewportHeight));
            GUILayout.Label(logText, EditorStyles.label, GUILayout.ExpandWidth(true));
            EditorGUILayout.EndScrollView();
        }

        /// <summary>Auto state as text, so the pending countdown costs no extra control (rule 1).</summary>
        private string DescribeAuto()
        {
            if (_autoPending)
            {
                var remaining = Mathf.Max(0f, (float)(_autoDueAt - EditorApplication.timeSinceStartup));
                return "re-running in " + remaining.ToString("F1") + "s…";
            }

            return _auto ? "armed" : "off";
        }

        // ---------------------------------------------------------------- actions

        private void RequestReplay()
        {
            CancelAuto();
            if (EditorJobQueue.IsRunning)
            {
                _result = "refused: " + EditorJobQueue.RunningJobName + " is already running";
                return;
            }

            var context = LiveWorldContext.Resolve(out var contextError);
            if (context == null)
            {
                _result = "cannot re-run: " + contextError;
                return;
            }

            var from = _from;
            var to = _to;
            // Immediate: this is a button. The queue's settling delay protects a pending MCP call, and there is
            // none here - it was 1.5 s of waiting before every click.
            if (!EditorJobQueue.TryBeginImmediate(
                    "pipeline " + from + "→" + to,
                    () => RunReplay(context, from, to),
                    out var error))
                _result = "refused: " + error;
            else
                _result = "queued section " + from + "→" + to + "…";

            Repaint();
        }

        /// <summary>
        ///     Runs on the editor's update loop with no MCP request in flight, so a long run cannot time out a
        ///     client call. The result is stored BEFORE it is returned, so the window shows the run's own verdict
        ///     rather than a stale "queued".
        /// </summary>
        private EditorJobResult RunReplay(WorldBuildContext context, WorldBuildStageId from, WorldBuildStageId to)
        {
            var outcome = WorldBuildStageReplay.Run(context, from, to, reBakeTerrains: true);
            _result = outcome.Message;
            _stageLogLines = WorldBuildStageReplay.LastRunLog.Count;
            _stageLog = FormatStageLog();
            Repaint();

            // A run that failed its own gates is a FAILED JOB. The job did what it was asked - it ran the section -
            // but the section did not produce a world, and reporting that as ok=True meant the status file said
            // success while the console said the stage failed. The two are read by different people at different
            // times, and the one reading ok= is the one who cannot see the console.
            return outcome.Ok
                ? EditorJobResult.Success(outcome.Message + "\n" + _stageLog)
                : EditorJobResult.Failure(outcome.Message, _stageLog);
        }

        private static string FormatStageLog()
        {
            var log = WorldBuildStageReplay.LastRunLog;
            if (log.Count == 0)
                return string.Empty;

            var builder = new StringBuilder();
            for (var i = 0; i < log.Count; i++)
                builder.AppendLine(log[i]);
            return builder.ToString();
        }

        private void RequestFullBuild()
        {
            CancelAuto();
            if (!CoastIterationLoop.StartToWaterSurfaces(out var error))
            {
                _result = "full build refused: " + error;
                return;
            }

            // The artifacts are replaced wholesale by a rebuild, so anything cached that pointed at them is now
            // pointing at garbage.
            LiveWorldContext.Invalidate("full world rebuild queued");
            _result = "queued full world build to water surfaces (~43 s)";
            Repaint();
        }

        // ---------------------------------------------------------------- debounced auto

        private void ScheduleAuto()
        {
            _autoPending = true;
            _autoDueAt = EditorApplication.timeSinceStartup + AutoDelaySeconds;
            if (_autoHooked)
                return;
            _autoHooked = true;
            EditorApplication.update += TickAuto;
        }

        private void CancelAuto()
        {
            _autoPending = false;
            UnhookAuto();
        }

        private void UnhookAuto()
        {
            if (!_autoHooked)
                return;
            _autoHooked = false;
            EditorApplication.update -= TickAuto;
        }

        private void TickAuto()
        {
            if (!_autoPending)
            {
                UnhookAuto();
                return;
            }

            // Waiting is correct rather than dropping the request: a compile or an import in flight would
            // refuse the job, and the author would see nothing happen for the edit they just made.
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            if (EditorApplication.timeSinceStartup < _autoDueAt)
                return;

            _autoPending = false;
            UnhookAuto();
            RequestReplay();
        }

        // ---------------------------------------------------------------- persistence

        private void LoadProfiles()
        {
            _profiles.Clear();
            var stored = EditorPrefs.GetString(ProfileGuidsKey, string.Empty);
            if (string.IsNullOrEmpty(stored))
                return;

            var guids = stored.Split('|');
            for (var i = 0; i < guids.Length; i++)
            {
                if (string.IsNullOrEmpty(guids[i]))
                    continue;
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var asset = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                if (asset != null && !_profiles.Contains(asset))
                    _profiles.Add(asset);
            }
        }

        private void SaveProfiles()
        {
            var builder = new StringBuilder();
            for (var i = 0; i < _profiles.Count; i++)
            {
                if (_profiles[i] == null)
                    continue;
                var path = AssetDatabase.GetAssetPath(_profiles[i]);
                var guid = AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid))
                    continue;
                if (builder.Length > 0)
                    builder.Append('|');
                builder.Append(guid);
            }

            EditorPrefs.SetString(ProfileGuidsKey, builder.ToString());
        }

        /// <summary>
        ///     Reads a stored stage, refusing anything outside <paramref name="allowed"/>. A stage saved by an
        ///     older build of this window could otherwise come back as a value the popup cannot display, leaving
        ///     the control and the field permanently out of step.
        /// </summary>
        private static WorldBuildStageId LoadStage(
            string key,
            WorldBuildStageId fallback,
            WorldBuildStageId[] allowed)
        {
            var stored = EditorPrefs.GetString(key, string.Empty);
            if (!System.Enum.TryParse<WorldBuildStageId>(stored, out var parsed))
                return fallback;

            for (var i = 0; i < allowed.Length; i++)
            {
                if (allowed[i] == parsed)
                    return parsed;
            }

            return fallback;
        }

        private void SaveRange()
        {
            EditorPrefs.SetString(FromKey, _from.ToString());
            EditorPrefs.SetString(ToKey, _to.ToString());
        }
    }
}
#endif
