#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The BUTTON HANDLERS of <see cref="RoomPropPlacementPanel"/>: everything that changes a scene, an
    ///     asset or the panel's own result message.
    /// </summary>
    /// <remarks>
    ///     Split out because the parent file passed 600 lines, and because this is the half of the panel
    ///     that has effects — staging, placing, saving, measuring. The section drawers only call into it.
    /// </remarks>
    public sealed partial class RoomPropPlacementPanel
    {
        // ── Actions ───────────────────────────────────────────────────────────────────────────────

        private void Stage()
        {
            var path = AssetDatabase.GetAssetPath(_buildingPrefab);
            var session = RoomPropPlacementTool.Stage(
                path, RoomPropPlacementTool.DefaultCellSize, clearPrevious: true, out var studioMessage);

            if (session == null)
            {
                SetResult(studioMessage ?? "Could not stage " + path, MessageType.Warning);
                return;
            }

            _session = session;
            _room = null;
            _roomIndex = -1;

            // Applies the saved roof/ceiling choice to the building that was just staged, so the studio
            // opens in the state the plan view needs rather than with a roof over everything.
            ApplyRoofVisibility();

            if (_session.Rooms.Count > 0)
                SelectRoom(0);

            SetResult($"{studioMessage}\n\nStaged {_buildingPrefab.name}: {_session.Rooms.Count} " +
                      $"room(s).\n\n{_session.Report}",
                _session.Rooms.Count > 0 ? MessageType.Info : MessageType.Warning);
        }

        /// <summary>Removes the staged building but leaves the studio scene open.</summary>
        private void ClearStage()
        {
            // The covers are references to objects inside the staged root, so they have to be released
            // BEFORE it is destroyed or the next stage would try to re-activate destroyed objects.
            RoomPropPlacementTool.ShowRoofAndCeiling();
            RoomPropPlacementTool.Discard();

            _session = null;
            _room = null;
            _roomIndex = -1;
            SetResult("Cleared the staged building. The Prop Studio scene is still open.",
                MessageType.Info);
            SceneView.RepaintAll();
        }

        private void Rescan()
        {
            if (!HasSession)
                return;

            _session.Rooms.Clear();
            _session.Rooms.AddRange(RoomScan.FindRooms(
                _session.Root, RoomPropPlacementTool.DefaultCellSize));
            _session.Report = RoomScan.Describe(_session.Rooms);

            _room = null;
            _roomIndex = -1;
            if (_session.Rooms.Count > 0)
                SelectRoom(0);

            SetResult(_session.Report, MessageType.Info);
        }

        /// <summary>Selects a room and, when the palette does not already match, picks the one that does.</summary>
        private void SelectRoom(int index)
        {
            if (!HasSession || index < 0 || index >= _session.Rooms.Count)
                return;

            _roomIndex = index;
            _room = _session.Rooms[index];

            // Auto-pick only when the palette is for a DIFFERENT room type. Overriding a deliberate choice
            // because the user clicked a different room of the same type would be hostile.
            if (_palette == null ||
                !string.Equals(_palette.roomTypeName, _room.RoomName, System.StringComparison.OrdinalIgnoreCase))
            {
                var match = FindPaletteFor(_room.RoomName);
                if (match != null)
                {
                    _palette = match;

                    // Persisted together, so reopening the tool restores the pairing even if the asset has
                    // been renamed in the meantime — the path breaks, the room type does not.
                    EditorPrefs.SetString(PaletteKey, AssetDatabase.GetAssetPath(_palette) ?? string.Empty);
                    EditorPrefs.SetString(RoomKey, _palette.roomTypeName ?? string.Empty);
                }
            }
        }

        private static RoomPropPalette FindPaletteFor(string roomTypeName)
        {
            var guids = AssetDatabase.FindAssets("t:RoomPropPalette");
            for (var i = 0; i < guids.Length; i++)
            {
                var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
                    AssetDatabase.GUIDToAssetPath(guids[i]));

                if (palette != null &&
                    string.Equals(palette.roomTypeName, roomTypeName, System.StringComparison.OrdinalIgnoreCase))
                    return palette;
            }

            return null;
        }

        /// <summary>
        ///     Dresses EVERY ticked room, each with the palette for its own room type and its own seed.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A SEED PER ROOM, not one for the batch. Two bathrooms of the same size are the case the whole
        ///     randomisation exists for, and handing them the same seed would dress them identically — the
        ///     "stamped row of houses" this tool was built to avoid.
        ///     </para>
        ///     <para>
        ///     ONE ROOM'S FAILURE DOES NOT STOP THE REST. A palette with no entry for a room type, or a room
        ///     the placer declines, is reported and the loop carries on, because a building with nine dressed
        ///     rooms and one bare is a better starting point than one press that did nothing.
        ///     </para>
        /// </remarks>
        private void PlaceRoom()
        {
            var rooms = RoomsToDress();
            if (rooms.Count == 0)
            {
                SetResult("No room is ticked — tick a room, or All rooms, and place again.",
                    MessageType.Warning);
                return;
            }

            var total = 0;
            var dressed = 0;
            var problems = new List<string>(4);
            var seeds = new List<int>(rooms.Count);

            foreach (var room in rooms)
            {
                var palette = FindPaletteFor(room.RoomName);
                if (palette == null)
                {
                    problems.Add($"{room.Label}: no palette for room type '{room.RoomName}'");
                    continue;
                }

                palette.ValidateAndLog();

                // A FRESH SEED PER ROOM AND PER PRESS, so a place is a re-roll: the room that comes out is
                // reported, and typing its seed back into the Seed field reproduces it.
                var seed = _seed != 0 ? _seed : RoomPropPlacementTool.NewSeed();
                var result = RoomPropPlacementTool.PlaceFromPanel(_session, room, palette, _avoidDoorWall, seed);
                if (!result.Ok)
                {
                    problems.Add($"{room.Label}: {result.Reason}");
                    continue;
                }

                _lastSeed = seed;
                _palette = palette;
                dressed++;
                total += result.Placed;
                seeds.Add(seed);
            }

            // AUTO-SAVE WRITES THE WHOLE HOUSE, ONCE, AFTER EVERY ROOM IS DRESSED. It used to run inside the
            // loop and write one LAYOUT PREFAB PER ROOM. A generated building is the unit that gets placed in
            // the world, so its furniture belongs in IT — a per-room asset under Prop_Placement/<Room>/<size>
            // dresses whatever room of that size is stamped later, coupling two unrelated buildings through a
            // shared asset. Saving after the loop is also the only point at which the whole house exists.
            if (_autoSave && dressed > 0)
            {
                // The roof and ceiling are hidden for plan-view editing and that state lives on the objects, so
                // they are restored for the save and re-hidden after — see SaveCurrent.
                RoomPropPlacementTool.ShowRoofAndCeiling();
                try
                {
                    var auto = RoomPropPlacementTool.SaveStageToSourcePrefab(_session);
                    if (!auto.StartsWith("Saved", System.StringComparison.Ordinal))
                        problems.Add($"auto-save: {auto}");
                }
                finally
                {
                    ApplyRoofVisibility();
                }
            }

            var message = dressed == rooms.Count
                ? $"Placed {total} prop(s) into {dressed} room(s)."
                : $"Placed {total} prop(s) into {dressed} of {rooms.Count} room(s).";

            if (seeds.Count > 0)
                message += $"\nseeds: {string.Join(", ", seeds)}";

            if (problems.Count > 0)
                message += "\n\n" + string.Join("\n", problems);

            SetResult(message, problems.Count == 0 ? MessageType.Info : MessageType.Warning);
            SceneView.RepaintAll();
        }

        /// <summary>Clears the placement in every ticked room, so Clear matches what Place would dress.</summary>
        private void ClearPlaced()
        {
            var rooms = RoomsToDress();
            if (rooms.Count == 0)
                return;

            foreach (var room in rooms)
                RoomPropPlacementTool.ClearPlaced(_session, room);

            SetResult(rooms.Count == 1
                    ? $"Cleared the placement for {rooms[0].Label}."
                    : $"Cleared the placement in {rooms.Count} room(s).",
                MessageType.Info);
            SceneView.RepaintAll();
        }

        private void SaveCurrent()
        {
            if (!HasSession)
                return;

            // THE WHOLE HOUSE, ONTO THE PREFAB BEING EDITED. A generated building is the unit that gets placed
            // in the world, so its furniture belongs inside it rather than in a per-room layout asset that a
            // later stamp would share between unrelated buildings.
            //
            // THE ROOF AND CEILING ARE HIDDEN FOR PLAN-VIEW EDITING, and that hidden state lives on the objects
            // themselves — saving with them hidden would bake "roof off" into the building prefab and into every
            // instance placed afterwards. Restored for the save, re-hidden immediately after.
            RoomPropPlacementTool.ShowRoofAndCeiling();
            try
            {
                var saved = RoomPropPlacementTool.SaveStageToSourcePrefab(_session);

                SetResult(saved, saved.StartsWith("Saved", System.StringComparison.Ordinal)
                    ? MessageType.Info
                    : MessageType.Warning);
            }
            finally
            {
                ApplyRoofVisibility();
            }
        }

        private void CreatePalette()
        {
            // The default file name leads with the ROOM. A folder of palettes should read as a list of rooms,
            // and one named the other way round is the odd one out the moment there are two of them.
            var path = EditorUtility.SaveFilePanelInProject(
                "New Room Prop Palette", "Room_RoomPropPalette", "asset",
                "Name it <Room>_RoomPropPalette — e.g. Bathroom_RoomPropPalette — so the room reads first.",
                "Assets/02_Shared/ScriptableObjects/Buildings/Props");

            if (string.IsNullOrEmpty(path))
                return;

            var asset = ScriptableObject.CreateInstance<RoomPropPalette>();
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();

            _palette = asset;

            // The room list caches its per-type lookups, so a palette created after it was built would not be
            // seen until the building was staged again.
            InvalidatePaletteCache();
            SetResult($"Created {path}. Set its room type and prop folders, then 'Measure From Folders'.",
                MessageType.Info);
        }

        /// <summary>
        ///     Re-measures the palette from disk: the room's own folder recursively, then any extra props
        ///     that name a folder of their own.
        /// </summary>
        /// <remarks>
        ///     Two passes, because the extras are a different kind of statement. The room folder says "this
        ///     is the room's furniture set"; an extra entry says "and also this prop from over there". Both
        ///     end up in the same list, because the placer draws from one module set.
        /// </remarks>
        private void MeasurePalette()
        {
            var problems = new List<string>(8);
            var measured = RoomPropMeasure.MeasureFolder(
                _palette.roomPropFolder, _palette.entries, problems);

            var extraFolders = new List<string>(4);
            if (_palette.entries != null)
                for (var i = 0; i < _palette.entries.Count; i++)
                {
                    var folder = _palette.entries[i]?.sourceFolder;
                    if (!string.IsNullOrEmpty(folder) && !extraFolders.Contains(folder))
                        extraFolders.Add(folder);
                }

            if (extraFolders.Count > 0)
                measured.AddRange(RoomPropMeasure.MeasureFolders(extraFolders, _palette.entries, problems));

            _palette.entries.Clear();
            _palette.entries.AddRange(measured);
            EditorUtility.SetDirty(_palette);
            AssetDatabase.SaveAssets();

            var message = $"Measured {measured.Count} prop(s): room folder " +
                          $"'{_palette.roomPropFolder}'" +
                          (extraFolders.Count > 0
                              ? $" plus {extraFolders.Count} extra folder(s)."
                              : " (scanned recursively).");

            var paletteProblems = _palette.Validate();
            if (paletteProblems.Count > 0)
                message += "\n\nStill to resolve:\n  " + string.Join("\n  ", paletteProblems);

            if (problems.Count > 0)
                message += "\n\nMeasurement notes:\n  " + string.Join("\n  ", problems);

            SetResult(message, paletteProblems.Count > 0 ? MessageType.Warning : MessageType.Info);
            GUIUtility.ExitGUI();
        }
    }
}
#endif
