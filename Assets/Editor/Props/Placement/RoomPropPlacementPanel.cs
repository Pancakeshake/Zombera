#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The prop placement workbench as an EMBEDDABLE PANEL: pick a building prefab, pick a room, place
    ///     its props, then save the result as a layout prefab — automatically, or after adjusting it by hand.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A PANEL AND NOT JUST A WINDOW. The tool has two entry points — its own window and, later, any
    ///     host that wants it embedded — and both must render identical code. The panel owns all the state
    ///     and all the drawing; <see cref="BuildPropPlacementWindow"/> is a thin <c>EditorWindow</c> around
    ///     it, so there is exactly one implementation of the workbench.
    ///     </para>
    ///     <para>
    ///     THE TWO SAVE PATHS ARE THE POINT. "Generate layout prefab" runs the placer and writes the
    ///     result; "Save current prop layout" writes what is in the scene, so a hand adjustment survives.
    ///     Auto-save uses the first, because re-running a deterministic placer cannot capture a
    ///     half-finished edit.
    ///     </para>
    ///     <para>
    ///     NOTHING HERE SAVES THE SCENE. The staged building lives in the Prop Studio scene, which is a
    ///     persistent workbench. That is deliberate — the active scene in this project is usually a
    ///     generated world that must never be written to disk.
    ///     </para>
    ///     <para>
    ///     SPLIT BY RESPONSIBILITY, because it outgrew one file:
    ///     this file holds the state, lifecycle and section order;
    ///     <c>RoomPropPlacementPanel.Sections.cs</c> draws the sections and only reads;
    ///     <c>RoomPropPlacementPanel.Actions.cs</c> holds everything with an effect;
    ///     <c>RoomPropPlacementPanel.PlanView.cs</c> holds the top-down framing and roof hiding.
    ///     </para>
    /// </remarks>
    public sealed partial class RoomPropPlacementPanel
    {
        private const string PrefabKey = "Zombera.PropPlacement.Prefab";
        private const string PaletteKey = "Zombera.PropPlacement.Palette";

        /// <summary>
        ///     The ROOM TYPE of the last-used palette. Stored alongside its path because the path breaks when
        ///     the asset is renamed and this does not, so the palette can be re-found.
        /// </summary>
        private const string RoomKey = "Zombera.PropPlacement.PaletteRoom";

        private const string OptionsKey = "Zombera.PropPlacement.Options";

        private GameObject _buildingPrefab;
        private RoomPropPalette _palette;
        private RoomPropPlacementTool.Session _session;
        private RoomScan.RoomCandidate _room;

        private int _roomIndex = -1;
        private bool _avoidDoorWall;
        private bool _autoSave;
        private bool _showRooms = true;
        private bool _showPalette = true;
        private bool _showOptions = true;

        private Vector2 _scroll;
        private string _lastResult = string.Empty;
        private MessageType _lastResultType = MessageType.None;
        private bool _hideRoof = true;

        /// <summary>0 means "draw a new one for every place", which is the normal way to work.</summary>
        private int _seed;

        /// <summary>The seed the last place actually used, so a room worth keeping can be reproduced.</summary>
        private int _lastSeed;

        /// <summary>
        ///     One tick per scanned room, indexed like <c>Session.Rooms</c>: a place dresses every ticked room
        ///     at once. Rebuilt whenever the room list changes rather than persisted, because a room list is a
        ///     property of the building that is staged.
        /// </summary>
        private readonly System.Collections.Generic.List<bool> _roomTicked = new();

        /// <summary>Ticked by default: dressing a whole building is the common case, not the exception.</summary>
        private bool _allRooms = true;

        /// <summary>
        ///     Palette lookups, keyed by room type, for the session they were resolved against.
        /// </summary>
        /// <remarks>
        ///     A CACHE BECAUSE OnGUI RUNS MANY TIMES A SECOND. Resolving a palette means an
        ///     <c>AssetDatabase.FindAssets</c> search, and the room list asks once per room — so a six-room
        ///     building was running six asset-database searches per repaint, which is what made the tool lag
        ///     the moment every room was listed instead of one being picked from a dropdown. Keyed on the
        ///     SESSION rather than invalidated by hand, so staging or rescanning rebuilds it without every
        ///     action having to remember to.
        /// </remarks>
        private readonly System.Collections.Generic.Dictionary<string, RoomPropPalette> _paletteCache = new();

        private RoomPropPlacementTool.Session _paletteCacheSession;

        /// <summary>The validation problems of the palette shown, recomputed only when that palette changes.</summary>
        private RoomPropPalette _validatedPalette;

        private System.Collections.Generic.List<string> _validationProblems;

        /// <summary>The palette that dresses a room type, resolved once per session.</summary>
        private RoomPropPalette PaletteFor(string roomTypeName)
        {
            if (!ReferenceEquals(_paletteCacheSession, _session))
            {
                _paletteCache.Clear();
                _paletteCacheSession = _session;
            }

            if (_paletteCache.TryGetValue(roomTypeName, out var cached))
                return cached;

            var found = FindPaletteFor(roomTypeName);
            _paletteCache[roomTypeName] = found;
            return found;
        }

        /// <summary>Forces the next press to re-resolve, for when a palette asset has just been created.</summary>
        private void InvalidatePaletteCache()
        {
            _paletteCache.Clear();
            _paletteCacheSession = null;
            _validatedPalette = null;
            _validationProblems = null;
        }

        /// <summary>The palette's own problems, computed once per palette rather than once per repaint.</summary>
        private System.Collections.Generic.List<string> ProblemsFor(RoomPropPalette palette)
        {
            if (palette == null)
                return null;

            if (ReferenceEquals(_validatedPalette, palette) && _validationProblems != null)
                return _validationProblems;

            _validatedPalette = palette;
            _validationProblems = palette.Validate();
            return _validationProblems;
        }

        /// <summary>True while a building is staged in the scene and the panel owns it.</summary>
        public bool HasSession => _session != null && _session.Root != null;

        /// <summary>Restores the last-used prefab, palette and options, so a session resumes where it left off.</summary>
        public void Load()
        {
            var prefabPath = EditorPrefs.GetString(PrefabKey, string.Empty);
            if (!string.IsNullOrEmpty(prefabPath))
                _buildingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);

            var palettePath = EditorPrefs.GetString(PaletteKey, string.Empty);
            if (!string.IsNullOrEmpty(palettePath))
                _palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(palettePath);

            // A BAKED PATH GOES STALE the moment the asset is renamed or moved, and a null palette silently
            // disables the whole Placement section — which reads as a broken tool rather than a moved file.
            // The saved ROOM TYPE is the durable half of the preference, so it is used to re-find the asset.
            if (_palette == null)
            {
                var savedRoom = EditorPrefs.GetString(RoomKey, string.Empty);
                if (!string.IsNullOrEmpty(savedRoom))
                    _palette = FindPaletteFor(savedRoom);
            }

            var options = EditorPrefs.GetString(OptionsKey, string.Empty);
            if (!string.IsNullOrEmpty(options))
            {
                var parts = options.Split('|');
                if (parts.Length >= 3)
                {
                    _avoidDoorWall = parts[0] == "1";
                    _autoSave = parts[1] == "1";

                    // parts[2] was "overwrite existing", dropped with the per-room layout path. The slot is
                    // DELIBERATELY LEFT IN PLACE rather than removed: hideRoof and seed follow it, and
                    // renumbering would read every existing preference file one field out of step.
                }

                if (parts.Length >= 4)
                    _hideRoof = parts[3] != "0";

                // Appended rather than widened in place, so an options string written by an earlier version
                // still parses and simply resumes with a fresh seed per place.
                if (parts.Length >= 5 && int.TryParse(parts[4], out var seed))
                    _seed = seed;
            }

            EditorApplication.hierarchyChanged += OnHierarchyChanged;
        }

        /// <summary>
        ///     Removes the hook. The staged building is deliberately LEFT IN PLACE: it lives in the Prop
        ///     Studio scene, which is a persistent workbench, so closing the tool must not throw away an
        ///     arrangement someone was in the middle of. "Clear Stage" is the explicit way to remove it.
        /// </summary>
        public void Dispose()
        {
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            _session = null;
            _room = null;
        }

        private void OnHierarchyChanged()
        {
            // The staged building can be deleted by hand — from the hierarchy, or by an undo. When that
            // happens the session is stale and every room in it points at destroyed objects, so it is
            // dropped rather than guarded at each use.
            if (_session != null && _session.Root == null)
            {
                _session = null;
                _room = null;
            }
        }

        private void SaveOptions()
        {
            EditorPrefs.SetString(OptionsKey,
                (_avoidDoorWall ? "1" : "0") + "|" + (_autoSave ? "1" : "0") + "|" +

                // THE THIRD SLOT IS RESERVED, not dropped. It held "overwrite existing" before the per-room
                // layout path went away; hideRoof and seed follow it, so removing the slot would shift both and
                // read every existing preference file one field out of step.
                "0|" + (_hideRoof ? "1" : "0") + "|" + _seed);
        }

        /// <summary>Draws the whole workbench. The host supplies the scroll position it wants.</summary>
        /// <remarks>
        ///     ORDER IS DELIBERATE: Building, then Options, then the things that depend on them. Choosing a
        ///     building is what makes a room list, a palette and an output folder meaningful at all, so the
        ///     options that govern the whole run sit directly under it — above the sections whose contents
        ///     they change. Buried at the bottom they were read only after the decision they affect.
        /// </remarks>
        public void Draw()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            DrawBuildingSection();
            DrawOptionsSection();
            DrawRoomSection();
            DrawPaletteSection();
            DrawActionsSection();

            if (!string.IsNullOrEmpty(_lastResult))
                EditorGUILayout.HelpBox(_lastResult, _lastResultType);

            EditorGUILayout.EndScrollView();
        }

        private void SetResult(string message, MessageType type)
        {
            _lastResult = message;
            _lastResultType = type;
        }
    }
}
#endif
