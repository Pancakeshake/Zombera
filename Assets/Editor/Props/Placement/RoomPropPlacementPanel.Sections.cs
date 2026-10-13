#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The SECTION DRAWERS of <see cref="RoomPropPlacementPanel"/>: one method per collapsible section,
    ///     in the order the window shows them.
    /// </summary>
    /// <remarks>
    ///     Split out because the parent file passed 600 lines, and because this is the half of the panel
    ///     that only reads state — it decides what to show, never what to do. Every button in here is a
    ///     one-line call into <c>RoomPropPlacementPanel.Actions.cs</c>, so the two files can be read
    ///     independently.
    /// </remarks>
    public sealed partial class RoomPropPlacementPanel
    {
        /// <summary>
        ///     Opens a collapsible section heading and returns whether its contents should be drawn.
        /// </summary>
        /// <remarks>
        ///     The vertical group is opened EITHER WAY, so a collapsed section still has a matching
        ///     <see cref="EndSection"/>. Returning early on a collapsed section desynchronises the layout and
        ///     Unity throws "You are pushing more GUIClips than you are popping".
        /// </remarks>
        private static bool BeginSection(string title, bool expanded = true)
        {
            EditorGUILayout.Space(4f);
            expanded = EditorGUILayout.Foldout(expanded, title, true, EditorStyles.foldoutHeader);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            return expanded;
        }

        private static void EndSection()
        {
            EditorGUILayout.EndVertical();
        }

        // ── Sections ──────────────────────────────────────────────────────────────────────────────

        private void DrawBuildingSection()
        {
            BeginSection("Building");

            EditorGUI.BeginChangeCheck();
            _buildingPrefab = (GameObject)EditorGUILayout.ObjectField(
                new GUIContent("Prefab", "A generated building prefab. It is INSTANCED into the open " +
                                          "scene while this panel is open, and removed when it closes."),
                _buildingPrefab, typeof(GameObject), false);

            if (EditorGUI.EndChangeCheck())
            {
                // A different building invalidates the session completely: its rooms are not the same
                // rooms, and keeping them would place furniture into destroyed transforms.
                _session = null;
                _room = null;
                _roomIndex = -1;
                _lastResult = string.Empty;

                var path = _buildingPrefab == null ? string.Empty : AssetDatabase.GetAssetPath(_buildingPrefab);
                EditorPrefs.SetString(PrefabKey, path ?? string.Empty);
            }

            var pathNow = _buildingPrefab == null ? null : AssetDatabase.GetAssetPath(_buildingPrefab);
            if (!string.IsNullOrEmpty(pathNow))
                EditorGUILayout.LabelField(" ", pathNow, EditorStyles.miniLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_buildingPrefab == null))
                {
                    if (GUILayout.Button(HasSession ? "Re-stage Prefab" : "Stage Prefab"))
                        Stage();
                }

                using (new EditorGUI.DisabledScope(!HasSession))
                {
                    if (GUILayout.Button("Rescan Rooms"))
                        Rescan();

                    if (GUILayout.Button("Clear Stage"))
                        ClearStage();
                }
            }

            if (HasSession)
                EditorGUILayout.LabelField(
                    $"Staged in {System.IO.Path.GetFileName(PropStudioScene.ScenePath)}: " +
                    $"{_session.Rooms.Count} room(s)", EditorStyles.miniLabel);

            EndSection();
        }

        private void DrawRoomSection()
        {
            _showRooms = BeginSection("Room", _showRooms);

            if (_showRooms && HasSession && _session.Rooms.Count > 0)
                DrawRoomPicker();
            else if (_showRooms)
                EditorGUILayout.HelpBox(
                    "Stage a building prefab to list its rooms.\n\n" +
                    "Rooms come from RoomVolume components, which the generator emits one per cell " +
                    "rect. A prefab with none is not a generated building.",
                    MessageType.Info);

            EndSection();
        }

        private void DrawRoomPicker()
        {
            // EVERY ROOM IS LISTED AND TICKED, because a place dresses a whole building: choosing one room
            // from a dropdown meant one press per room, and the palette was a second dropdown that had to be
            // kept in step with the first. A room's palette is now resolved from its ROOM TYPE, so the only
            // choice left is which rooms to dress.
            EditorGUI.BeginChangeCheck();
            _allRooms = EditorGUILayout.ToggleLeft(
                new GUIContent("All rooms", "Dress every room below in one press. Untick to choose rooms " +
                                            "individually."),
                _allRooms);
            if (EditorGUI.EndChangeCheck())
                for (var i = 0; i < _roomTicked.Count; i++)
                    _roomTicked[i] = _allRooms;

            SyncRoomTicks();

            using (new EditorGUI.DisabledScope(_allRooms))
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                for (var i = 0; i < _session.Rooms.Count; i++)
                {
                    var room = _session.Rooms[i];
                    var palette = PaletteFor(room.RoomName);
                    var missing = palette == null ? "   (no palette for this room type)" : string.Empty;

                    _roomTicked[i] = EditorGUILayout.ToggleLeft(
                        new GUIContent(room.Label + missing,
                            palette == null
                                ? $"No RoomPropPalette has roomTypeName '{room.RoomName}', so this room " +
                                  "cannot be dressed."
                                : $"Dressed from {palette.name}."),
                        _roomTicked[i]);
                }
            }

            // The details below describe ONE room — the first ticked one — because a footprint, an opening
            // count and a camera framing are per room even when a place is not.
            var current = FirstTickedRoom();
            if (current < 0)
            {
                EditorGUILayout.HelpBox("No room is ticked, so Place has nothing to dress.", MessageType.Info);
                return;
            }

            if (current != _roomIndex)
                SelectRoom(current);

            if (_room == null)
                return;

            EditorGUILayout.LabelField("Footprint",
                $"{_room.Interior.width:F2} x {_room.Interior.height:F2} m  " +
                $"({_room.CellsX} x {_room.CellsZ} cells)", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("Openings",
                $"{_room.Doorways.Count} doorway(s), {_room.Windows.Count} window(s)",
                EditorStyles.miniLabel);

            if (_room.Doorways.Count == 0)
                EditorGUILayout.HelpBox(
                    "No doorway was detected in this room, so nothing is being kept clear at the " +
                    "entrance. Openings are found by NAME — a kit piece whose path contains \"door\", " +
                    "\"opening\", \"arch\" or \"entry\" counts as one.",
                    MessageType.Warning);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Frame In Scene"))
                    FrameRoom();
                if (GUILayout.Button("Ping Volume"))
                    EditorGUIUtility.PingObject(_room.Volume);
            }
        }

        /// <summary>Grows or trims the tick list to match the scanned rooms, keeping what is already ticked.</summary>
        /// <remarks>
        ///     Rescanning or staging a different building replaces the room list, so the ticks are rebuilt from
        ///     the "All rooms" choice rather than carried over onto rooms that no longer exist or belong to
        ///     another building.
        /// </remarks>
        private void SyncRoomTicks()
        {
            if (!HasSession)
            {
                _roomTicked.Clear();
                return;
            }

            while (_roomTicked.Count > _session.Rooms.Count)
                _roomTicked.RemoveAt(_roomTicked.Count - 1);

            while (_roomTicked.Count < _session.Rooms.Count)
                _roomTicked.Add(_allRooms);
        }

        /// <summary>The index of the first ticked room, or -1 when none is.</summary>
        private int FirstTickedRoom()
        {
            SyncRoomTicks();

            for (var i = 0; i < _roomTicked.Count; i++)
                if (_allRooms || _roomTicked[i])
                    return i;

            return -1;
        }

        /// <summary>
        ///     Every room a place should dress: all of them, or the ticked ones.
        /// </summary>
        private System.Collections.Generic.List<RoomScan.RoomCandidate> RoomsToDress()
        {
            var rooms = new System.Collections.Generic.List<RoomScan.RoomCandidate>(8);
            if (!HasSession)
                return rooms;

            SyncRoomTicks();

            for (var i = 0; i < _session.Rooms.Count; i++)
                if (_allRooms || _roomTicked[i])
                    rooms.Add(_session.Rooms[i]);

            return rooms;
        }

        private void DrawPaletteSection()
        {
            _showPalette = BeginSection("Prop palette", _showPalette);

            if (_showPalette && _palette != null)
            {
                var problems = ProblemsFor(_palette);
                if (problems.Count == 0)
                    EditorGUILayout.LabelField("Status",
                        $"{_palette.entries.Count} prop(s), requires {_palette.requiredRoles}",
                        EditorStyles.miniLabel);
                else
                    EditorGUILayout.HelpBox(
                        $"{problems.Count} problem(s):\n  " + string.Join("\n  ", problems),
                        MessageType.Warning);
            }

            if (!_showPalette)
            {
                EndSection();
                return;
            }

            // FIXED BY ROOM TYPE, NOT CHOSEN. A palette declares which room type it dresses
            // (RoomPropPalette.roomTypeName), so the pairing is data rather than a dropdown that had to be
            // kept in step with the room selection — and that had to be re-picked for every room in a
            // building. What is shown here is the mapping that will actually be used, per type, with a
            // missing entry called out before a place can fail on it.
            var types = new System.Collections.Generic.List<string>(4);
            if (HasSession)
                foreach (var room in _session.Rooms)
                    if (!types.Contains(room.RoomName))
                        types.Add(room.RoomName);

            if (types.Count == 0)
            {
                EditorGUILayout.LabelField("Palettes", "stage a building to resolve its room types",
                    EditorStyles.miniLabel);
            }

            foreach (var type in types)
            {
                var palette = PaletteFor(type);
                if (palette == null)
                {
                    EditorGUILayout.HelpBox(
                        $"No palette has roomTypeName '{type}', so {type} rooms will be left empty. Create " +
                        $"a RoomPropPalette for that type, or set its Room Type field to match.",
                        MessageType.Warning);
                    continue;
                }

                EditorGUILayout.LabelField($"{type} → {palette.name}",
                    $"{palette.entries.Count} prop(s), requires {palette.requiredRoles}",
                    EditorStyles.miniLabel);
            }

            if (_palette != null)
            {
                var problems = ProblemsFor(_palette);
                if (problems.Count > 0)
                    EditorGUILayout.HelpBox(
                        $"{_palette.name}: {problems.Count} problem(s):\n  " + string.Join("\n  ", problems),
                        MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("New Palette"))
                    CreatePalette();

                using (new EditorGUI.DisabledScope(_palette == null))
                {
                    if (GUILayout.Button("Measure From Folders"))
                        MeasurePalette();
                    if (GUILayout.Button("Select Asset"))
                        EditorGUIUtility.PingObject(_palette);
                }
            }

            EndSection();
        }

        private void DrawOptionsSection()
        {
            _showOptions = BeginSection("Options", _showOptions);
            if (!_showOptions)
            {
                EndSection();
                return;
            }

            EditorGUI.BeginChangeCheck();

            _avoidDoorWall = EditorGUILayout.Toggle(
                new GUIContent("Reserve the door's whole wall", "Off by default: the door FRAME and LEAF are " +
                                                               "always kept clear, which is what the entrance " +
                                                               "needs. On, the entire wall carrying the door " +
                                                               "is left empty as well, which wastes the wall " +
                                                               "either side of it."),
                _avoidDoorWall);

            _autoSave = EditorGUILayout.Toggle(
                new GUIContent("Auto-save layout to prefab", "Write a layout prefab as soon as the placer " +
                                                             "runs. Uses the placer's result, so it can " +
                                                             "never capture a half-finished hand edit."),
                _autoSave);

            // THE SEED IS THE ONLY WAY BACK TO A ROOM YOU LIKED. Every place draws a fresh one otherwise,
            // which is what makes pressing Place a re-roll, so the number has to be visible and re-enterable
            // rather than merely logged.
            _seed = EditorGUILayout.IntField(
                new GUIContent("Seed", "0 places a new random room every time — press Place again for another. " +
                                       "Type a seed back in to reproduce a room you kept, or to dress two " +
                                       "building copies the same way."),
                _seed);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Last placed with", _lastSeed.ToString(), EditorStyles.miniLabel);
                if (GUILayout.Button("Reuse", EditorStyles.miniButton, GUILayout.Width(56f)))
                    _seed = _lastSeed;
            }

            using (new EditorGUI.DisabledScope(!_autoSave))
                _overwrite = EditorGUILayout.Toggle(
                    new GUIContent("Overwrite existing", "Replace a layout prefab of the same name instead " +
                                                         "of writing a numbered one beside it."),
                    _overwrite);

            var hideRoof = EditorGUILayout.Toggle(
                new GUIContent("Hide roof & ceiling", "Hide the staged building's roof and ceiling, so a " +
                                                      "top-down plan view shows the rooms instead of the " +
                                                      "underside of a roof. Nothing is deleted — the " +
                                                      "staged prefab on disk is never touched."),
                _hideRoof);

            if (hideRoof != _hideRoof)
            {
                _hideRoof = hideRoof;
                ApplyRoofVisibility();
            }

            if (EditorGUI.EndChangeCheck())
                SaveOptions();

            var folder = _palette == null || _room == null
                ? "(stage a prefab and pick a palette)"
                : _palette.ResolveOutputFolder(_room.CellsX, _room.CellsZ, false);

            EditorGUILayout.LabelField("Output folder", folder, EditorStyles.miniLabel);

            if (_palette != null && _room != null)
            {
                var suggestion = RoomPropPlacementTool.DefaultLayoutName(_room, folder);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("File name", GUILayout.Width(70f));
                    _layoutName = EditorGUILayout.TextField(
                        string.IsNullOrEmpty(_layoutName) ? suggestion : _layoutName);

                    if (GUILayout.Button("Auto", GUILayout.Width(48f)))
                        _layoutName = suggestion;
                }
            }

            EndSection();
        }

        private void DrawActionsSection()
        {
            BeginSection("Placement");

            var ready = HasSession && _room != null && _palette != null;

            using (new EditorGUI.DisabledScope(!ready))
            {
                if (GUILayout.Button("Place Props", GUILayout.Height(28f)))
                    PlaceRoom();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!ready))
                {
                    if (GUILayout.Button("Clear Placed"))
                        ClearPlaced();

                    if (GUILayout.Button("Save Current Prop Layout"))
                        SaveCurrent();
                }
            }

            if (!ready)
                EditorGUILayout.HelpBox(
                    "Stage a prefab, pick a room and pick a palette to enable placement.",
                    MessageType.Info);

            EndSection();
        }

    }
}
#endif
