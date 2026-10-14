#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Per-room-type furniture budget: which prop folders a room may draw from, which roles it must
    ///     fill, and the clearances its placer works to.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY AN ASSET PER ROOM rather than one shared table. Rooms were previously differentiated by a
    ///     hard-coded catalog and a hard-coded role order inside the packer, so adding a second room type
    ///     meant editing code. Everything a room needs to differ about is DATA here, which is what lets
    ///     the placement tool offer a room dropdown that actually changes what gets placed.
    ///     </para>
    ///     <para>
    ///     ONE PALETTE PER ROOM TYPE, named <c>&lt;Room&gt;_RoomPropPalette</c> —
    ///     <c>Bathroom_RoomPropPalette</c> for <c>RoomType.Bathroom</c>. The ROOM leads deliberately: a
    ///     folder of palettes then sorts and reads as a list of rooms, which is how they are looked for.
    ///     The room dropdown lists palettes, and the generator can look a room's palette up by name.
    ///     </para>
    ///     <para>
    ///     THE FOLDER LIST IS THE SEARCH ROOT, NOT A FILTER. A folder is scanned for prefabs; the
    ///     <see cref="entries"/> list then says which of the prefabs found are usable and what they are
    ///     for. That is deliberately two steps: a folder is a bulk statement ("everything in Props/Bathroom
    ///     is bathroom furniture") while an entry is a measured claim about one prefab, and a prefab with
    ///     no entry is reported rather than silently placed with guessed geometry.
    ///     </para>
    /// </remarks>
    [CreateAssetMenu(
        fileName = "RoomPropPalette",
        menuName = "Zombera/Props/Room Prop Palette",
        order = 210)]
    public sealed class RoomPropPalette : ScriptableObject
    {
        [Header("Room")]
        [Tooltip("RoomType name this palette dresses, e.g. Bathroom. Matched case-insensitively.")]
        public string roomTypeName = "Bathroom";

        [Tooltip("Where placements are saved. {room} and {size} are substituted, size as 3x3 from " +
                 "the room's cell footprint rounded up to whole cells.")]
        public string outputFolderPattern = "Assets/02_Shared/Prefabs/Prop_Placement/{room}/{size}";

        [Header("Prop source")]
        [Tooltip("THE room's prop folder — everything under it is this room's furniture, scanned " +
                 "recursively so subfolders like Bathroom/Tubs or Bathroom/Toilets are all included. " +
                 "This is the normal way to pick the prop set.")]
        public string roomPropFolder = "Assets/02_Shared/Prefabs/Props Library/Bathroom";

        [Tooltip("Extra props from anywhere, on top of the room folder. For one-offs that do not belong " +
                 "to this room's set — a shared chair, a crossover prop. Leave empty when the room folder " +
                 "already covers everything.")]
        public List<RoomPropPaletteEntry> entries = new();

        [Header("Required roles")]
        [Tooltip("Roles a room must fill, comma separated, in the order they are placed. A room that " +
                 "cannot seat every one of these is left EMPTY rather than half-furnished. " +
                 "Example: Bathing,Sanitary,Washing")]
        public string requiredRoles = "Bathing,Sanitary,Washing";

        [Tooltip("Roles optional. Placed after the required set into whatever run is left.")]
        public string optionalRoles = "Accessory";

        [Tooltip("Roles placed at the MIDDLE of their wall run rather than against the end of it, comma separated " +
                 "by role name. Use for the piece the room is ARRANGED AROUND — a table with a television on it, " +
                 "a dining table — because a corner is not a focal point and the seating that faces it then has " +
                 "nowhere to go. Example: Table")]
        public string centredRoles = string.Empty;

        [Tooltip("Least distance (m) a centred role keeps from EITHER end of its run. A screen wants an equal run " +
                 "either side of it to seat a lounge against, so about 1 m is where a chair still fits beside it. " +
                 "It is a floor, not a target: a long wall still centres the piece.")]
        [Min(0f)] public float cornerClearance = 1f;

        [Tooltip("A role to FILL AS A GROUP around a placed module — chairs around a table. The count comes " +
                 "from the anchor's size, the seats go on its two long sides and face it, and one that will " +
                 "not fit is dropped rather than forced into a wall. Leave blank for a room that is just " +
                 "fixtures against walls.")]
        public string seatRole = string.Empty;

        [Tooltip("The role the seats are arranged around, e.g. Table.")]
        public string seatAnchorRole = string.Empty;

        [Tooltip("Children a placed prop spawns — a basin on a vanity, a TV on a stand.")]
        public List<RoomPropPaletteChild> children = new();

        [Tooltip("Pieces this room wants ONE OF EACH, placed before anything that chooses for it, and declined " +
                 "freely if they will not fit. Rows separated by ';', each 'Role:Prefix|Prefix[:min-max]' — " +
                 "'Sanitary:Toilet; Bathing:BathTub; Accessory:Towel*1-2' asks for one toilet, one bath, and one " +
                 "to two towel rails. This is what makes a bathroom hold a bath AND a shower rather than whichever " +
                 "of the two the Bathing role happened to pick.")]
        public string preferredGroups = "";

        [Tooltip("Pieces that stand BESIDE another placed piece rather than wherever there is room — a " +
                 "toilet-roll holder next to a toilet. A role, not a room-wide guarantee of one.")]
        public List<RoomPropPaletteAttachment> attachments = new();

        [Header("Clearances")]
        [Tooltip("Half-width (m) of the zone kept clear around a doorway. Must not exceed the prop " +
                 "table's interiorDoorClearanceRadius or the two systems will disagree.")]
        [Min(0f)] public float doorBand = 0.7f;

        [Tooltip("Half-width (m) of the zone wall clutter must stay out of around a window.")]
        [Min(0f)] public float windowBand = 0.7f;

        [Tooltip("Clear space (m) left between two adjacent props along a wall run.")]
        [Min(0f)] public float moduleGap = 0.10f;

        [Tooltip("Space (m) kept between a prop and a room corner.")]
        [Min(0f)] public float endInset = 0.05f;

        [Tooltip("Gap (m) between a freestanding prop and the wall behind it.")]
        [Min(0f)] public float freestandingGap = 0.05f;

        [Tooltip("Clearance (m) between a wall-backed prop's back and the wall face.")]
        [Min(0f)] public float wallBackGap = 0.02f;

        [Tooltip("Most accessories placed once the required roles are seated. More reads as clutter.")]
        [Min(0)] public int maxAccessories = 2;

        [Header("Room budget")]
        [Tooltip("Keep furniture off the walls that carry a doorway. A bedroom's door is how you get in, and a " +
                 "wardrobe against it is the first thing anyone meets; the whole wall is reserved rather than " +
                 "just the opening, because leaving the rest of the wall free still allows a chest hard against " +
                 "the frame. Set here rather than only on the tool window so a ROOM TYPE can require it whatever " +
                 "the window's toggle says.")]
        public bool avoidDoorWalls;
        [Tooltip("Most props this room may hold IN TOTAL, counted after every phase, or 0 for no limit. A room " +
                 "whose required set is one module per role comes out with a token three pieces however large it " +
                 "is; a budget is what lets a big room be furnished without letting it be packed to the walls.")]
        [Min(0)] public int propBudget;

        [Tooltip("Roles the fill phase may place REPEATEDLY, along each wall, to spend the budget once the " +
                 "required and optional sets are down. Separate from optionalRoles, which places at most one per " +
                 "free stretch and is capped by maxAccessories. Blank means no fill phase, which is every room " +
                 "type that has not asked for one. Example: Storage")]
        public string fillRoles = "";

        [Header("Bedside pair")]
        [Tooltip("A piece to stand AGAINST EACH SIDE of an anchor — a bedside table either side of a double bed. " +
                 "Matched by prefab-name prefix. Four names in one: this one, and bedsideAnchorPrefix below. A " +
                 "side with no room goes without rather than moving the piece somewhere else. Example: Lowboy")]
        public string bedsidePrefix = "";

        [Tooltip("The prefab-name prefix of the piece the bedside pair flanks. Only a room whose anchor is " +
                 "present gets a pair, so a room given a single bed and this set to Bed_Large simply has none. " +
                 "Example: Bed_Large")]
        public string bedsideAnchorPrefix = "";

        [Header("Fitted run (kitchens)")]
        [Tooltip("Build ONE continuous fitted run along one wall instead of scattering the roles over several " +
                 "walls. Every Counter and Appliance goes into a single unbroken line and is chained socket to " +
                 "socket, which is what a kitchen is; the per-role spread is what a bathroom wants and is " +
                 "actively wrong here. Storage that will not fit the run still goes on the remaining walls.")]
        public bool fittedRun;

        [Tooltip("Run-axis length (m) two socket-chained pieces SHARE at a joint. Negative, because the run-axis " +
                 "sockets are inset 5 mm from each face, so mating them interpenetrates by 10 mm. The planner " +
                 "must be told this or it lays a run out 10 mm per joint longer than the chain builds it.")]
        public float jointOverlap = -0.010f;

        [Tooltip("Depth (m) of the fitted run, used to decide whether an island leaves room to walk past it.")]
        [Min(0f)] public float runDepth = 0.60f;

        [Tooltip("RANDOMISE THE LAYOUT on every placement: which walls the run uses (a straight wall or an L " +
                 "around a corner), the door-style colour, the cupboard mixture, and which fridge, oven, hob, " +
                 "hood and basin are chosen. Off, every kitchen of a given size comes out the same; a seed " +
                 "reproduces a layout that was accepted.")]
        public bool randomiseLayout;

        private List<RoomPropRole> _requiredScratch;
        private List<RoomPropRole> _optionalScratch;
        private List<RoomPropRole> _fillScratch;

        /// <summary>
        ///     The named pieces this room wants, parsed from <see cref="preferredGroups"/>.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A ROOM-SPECIFIC DEMAND, NOT A ROLE. A role says what a piece is FOR and lets the placer choose
        ///     which; a group names the piece. That distinction is the whole reason a bathroom could be asked for
        ///     "a bathtub, a shower, a vanity and a basin" and come out with a shower instead of a bath and no
        ///     vanity at all — every one of those is one of two roles, and a role seats ONE module.
        ///     </para>
        ///     <para>
        ///     ROWS ARE `Role:Prefix|Prefix[:min-max]`, separated by ';'. Prefixes are matched with
        ///     <c>StartsWith</c>, which is how every other name-based rule in this pack works, so a group keeps
        ///     matching when the folder gains a variant. A malformed row is SKIPPED rather than defaulted: a typo
        ///     that silently asked for one wardrobe would be worse than a room without one.
        ///     </para>
        /// </remarks>
        public List<RoomPlacementRequest.PreferredGroup> BuildPreferredGroups()
        {
            var groups = new List<RoomPlacementRequest.PreferredGroup>(4);
            if (string.IsNullOrWhiteSpace(preferredGroups))
                return groups;

            foreach (var row in preferredGroups.Split(';'))
            {
                var parts = row.Trim().Split(':');
                if (parts.Length < 2)
                    continue;

                if (!System.Enum.TryParse(parts[0].Trim(), true, out RoomPropRole role))
                    continue;

                var prefixes = parts[1].Split('|');
                for (var i = 0; i < prefixes.Length; i++)
                    prefixes[i] = prefixes[i].Trim();

                var min = 1;
                var max = 1;
                if (parts.Length >= 3 && !ParseCount(parts[2], ref min, ref max))
                    continue;

                groups.Add(new RoomPlacementRequest.PreferredGroup(role, min, max, prefixes));
            }

            return groups;
        }

        /// <summary>Reads a <c>min-max</c> or <c>count</c> field. False when it is neither.</summary>
        private static bool ParseCount(string field, ref int min, ref int max)
        {
            var bounds = field.Trim().Split('-');
            if (bounds.Length == 1 && int.TryParse(bounds[0], out var one))
            {
                min = one;
                max = one;
                return true;
            }

            if (bounds.Length != 2)
                return false;

            if (!int.TryParse(bounds[0], out min) || !int.TryParse(bounds[1], out max))
                return false;

            return max >= min;
        }

        /// <summary>The attachment rules this room declares, in placer terms.</summary>
        public List<RoomPlacementRequest.Attachment> BuildAttachments()
        {
            var rules = new List<RoomPlacementRequest.Attachment>(2);
            if (attachments == null)
                return rules;

            for (var i = 0; i < attachments.Count; i++)
            {
                var a = attachments[i];
                if (a == null)
                    continue;

                if (!System.Enum.TryParse(a.role, true, out RoomPropRole role) ||
                    !System.Enum.TryParse(a.anchorRole, true, out RoomPropRole anchorRole))
                    continue;

                var prefixes = (a.prefixes ?? string.Empty).Split('|');
                for (var p = 0; p < prefixes.Length; p++)
                    prefixes[p] = prefixes[p].Trim();

                if (prefixes.Length == 0 || prefixes[0].Length == 0)
                    continue;

                rules.Add(new RoomPlacementRequest.Attachment(
                    role, prefixes, anchorRole, Mathf.Max(0f, a.gap), Mathf.Max(0.1f, a.reach)));
            }

            return rules;
        }

        /// <summary>Required roles, parsed once per call. Empty when the field is blank or unparseable.</summary>
        public IReadOnlyList<RoomPropRole> RequiredRoles => ParseRoles(requiredRoles, ref _requiredScratch);

        /// <summary>
        ///     Roles the fill phase may repeat, parsed once per call.
        /// </summary>
        /// <remarks>
        ///     EMPTY WHEN UNPARSEABLE RATHER THAN A DEFAULT, unlike the required set: a room type that never asked
        ///     for a fill phase must get none, and a typo in this field silently leaving the room at its old prop
        ///     count is far better than a typo filling it with the wrong role.
        /// </remarks>
        public IReadOnlyList<RoomPropRole> FillRoles => ParseRoles(fillRoles, ref _fillScratch);

        /// <summary>Optional roles, parsed once per call.</summary>
        public IReadOnlyList<RoomPropRole> OptionalRoles => ParseRoles(optionalRoles, ref _optionalScratch);

        /// <summary>
        ///     The module list the placer consumes, with the scalar clearances already baked in.
        /// </summary>
        public List<RoomPropModule> BuildModules()
        {
            var modules = new List<RoomPropModule>(entries?.Count ?? 0);
            if (entries == null)
                return modules;

            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null || !e.IsUsable)
                    continue;

                modules.Add(new RoomPropModule(
                    e.prefabName, e.role, e.run, e.protrusion,
                    e.behindPivot, e.belowPivot, e.wallBacked, e.mountHeight, e.guid,
                    e.minAlongRun, e.maxAlongRun, e.minDepth, e.maxDepth, e.frontIsNegativeZ, e.freestanding));
            }

            return modules;
        }

        /// <summary>
        ///     The folders a prop may be loaded from, most specific first.
        /// </summary>
        /// <remarks>
        ///     The room's own folder comes LAST as the catch-all, because an entry that names its own
        ///     <see cref="RoomPropPaletteEntry.sourceFolder"/> is making a deliberate statement about where
        ///     that prop lives and should win over a same-named prefab sitting in the room set.
        /// </remarks>
        public List<string> BuildSearchFolders()
        {
            var folders = new List<string>(4);

            if (entries != null)
                for (var i = 0; i < entries.Count; i++)
                {
                    var folder = entries[i]?.sourceFolder;
                    if (!string.IsNullOrEmpty(folder) && !folders.Contains(folder))
                        folders.Add(folder);
                }

            if (!string.IsNullOrEmpty(roomPropFolder) && !folders.Contains(roomPropFolder))
                folders.Add(roomPropFolder);

            return folders;
        }

        /// <summary>
        ///     Pairs each usable module with the folder its prefab should be loaded from.
        /// </summary>
        /// <remarks>
        ///     Used by the placement tool when it resolves and instantiates props. The placer itself deals
        ///     in names, so the mapping from name to folder has to travel alongside rather than inside the
        ///     module — a module that carried its folder would be free to disagree with the entry it came
        ///     from once either is edited.
        /// </remarks>
        public List<(RoomPropModule Module, string Folder)> BuildSourcedModules()
        {
            var found = new List<(RoomPropModule, string)>(entries?.Count ?? 0);
            if (entries == null)
                return found;

            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null || !e.IsUsable)
                    continue;

                var folder = string.IsNullOrEmpty(e.sourceFolder) ? roomPropFolder : e.sourceFolder;
                found.Add((new RoomPropModule(
                    e.prefabName, e.role, e.run, e.protrusion,
                    e.behindPivot, e.belowPivot, e.wallBacked, e.mountHeight, e.guid,
                    e.minAlongRun, e.maxAlongRun, e.minDepth), folder));
            }

            return found;
        }

        /// <summary>
        ///     Every child rule whose parent matches, so the caller can attach basins to vanities.
        /// </summary>
        /// <remarks>
        ///     MATCHED BY PREFIX, not by exact name, which is how every other name-based rule in this pack works.
        ///     Exact matching made a basin-on-vanity rule unwritable: there are seven vanities, so "a basin on the
        ///     vanity" needed seven rules naming seven prefabs, and the eighth vanity added to the folder would
        ///     silently get none. A full name is a prefix of itself, so a rule that does name one prefab still
        ///     matches exactly that one.
        /// </remarks>
        public List<RoomPropPaletteChild> ChildrenFor(string parentPrefab)
        {
            var found = new List<RoomPropPaletteChild>(2);
            if (children == null || string.IsNullOrEmpty(parentPrefab))
                return found;

            for (var i = 0; i < children.Count; i++)
            {
                var c = children[i];
                if (c == null || string.IsNullOrEmpty(c.parentPrefab))
                    continue;

                if (parentPrefab.StartsWith(c.parentPrefab, System.StringComparison.Ordinal))
                    found.Add(c);
            }

            return found;
        }

        /// <summary>
        ///     Every child rule attached to a ROLE rather than to one prefab, so a cushion can go on any seat.
        /// </summary>
        /// <remarks>
        ///     Looked up alongside <see cref="ChildrenFor"/>, not instead of it: a basin names its exact vanity,
        ///     because only some vanities take one, while a cushion belongs on anything you sit on and writing
        ///     that rule once per prefab is not something an author will do.
        /// </remarks>
        public List<RoomPropPaletteChild> ChildrenForRole(RoomPropRole parentRole)
        {
            var found = new List<RoomPropPaletteChild>(2);
            if (children == null)
                return found;

            for (var i = 0; i < children.Count; i++)
            {
                var c = children[i];
                if (c == null || !string.IsNullOrEmpty(c.parentPrefab) || string.IsNullOrEmpty(c.parentRole))
                    continue;

                if (System.Enum.TryParse<RoomPropRole>(c.parentRole.Trim(), true, out var role) &&
                    role == parentRole)
                    found.Add(c);
            }

            return found;
        }

        private static IReadOnlyList<RoomPropRole> ParseRoles(string csv, ref List<RoomPropRole> scratch)
        {
            if (scratch == null)
                scratch = new List<RoomPropRole>(4);
            else
                scratch.Clear();

            if (string.IsNullOrWhiteSpace(csv))
                return scratch;

            foreach (var token in csv.Split(','))
            {
                var trimmed = token.Trim();
                if (trimmed.Length == 0)
                    continue;

                // Parsed by NAME rather than by index: an index would silently re-point every palette the
                // day a role is inserted into the middle of the enum, which is how a bathroom starts
                // asking for a bed.
                if (System.Enum.TryParse(trimmed, true, out RoomPropRole role) &&
                    !scratch.Contains(role))
                    scratch.Add(role);
            }

            return scratch;
        }

        /// <summary>
        ///     Reports what this palette would fail to place, without touching the scene.
        /// </summary>
        /// <remarks>
        ///     Run before trusting a palette. The two failure modes it catches both present at runtime as
        ///     "the room is empty", which is expensive to debug from a generated building: a required role
        ///     with no entry, and an entry whose prefab is gone or whose measurement was never taken.
        /// </remarks>
        public List<string> Validate()
        {
            var problems = new List<string>(8);
            Notes.Clear();

            if (string.IsNullOrWhiteSpace(roomTypeName))
                problems.Add("roomTypeName is blank, so no room can match this palette.");

            if (string.IsNullOrEmpty(roomPropFolder))
                problems.Add("roomPropFolder is empty, so there is no prop set to measure or place.");

            var required = RequiredRoles;
            if (required.Count == 0)
                problems.Add("requiredRoles is empty, so any placement would be accepted as complete.");

            for (var i = 0; i < required.Count; i++)
            {
                var role = required[i];
                var hasEntry = false;

                if (entries != null)
                    for (var j = 0; j < entries.Count; j++)
                        if (entries[j] != null && entries[j].role == role && entries[j].IsUsable)
                        {
                            hasEntry = true;
                            break;
                        }

                if (!hasEntry)
                    problems.Add($"required role {role} has no usable entry, so every {roomTypeName} " +
                                 "would be left empty.");
            }

            if (entries == null || entries.Count == 0)
            {
                problems.Add("entries is empty — run 'Measure From Folders' to fill it.");
                return problems;
            }

            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null)
                {
                    problems.Add($"entry {i} is null.");
                    continue;
                }

                // A DISABLED ENTRY IS NOT A PROBLEM. It is how an author says "not this piece" — a coffee table
                // the dining room must not pick, a cushion that belongs on a seat rather than the floor — and
                // reporting it made the palette "not placeable", so Place refused the whole room. Measured: five
                // measured palettes carried 12-50 of these against the hand-authored bathroom's zero, and only
                // the bathroom got props because of it.
                if (!e.enabled)
                    continue;

                if (!e.IsUsable)
                {
                    problems.Add($"entry {i} ('{e.prefabName}') has no usable geometry — measure it or drop it.");
                    continue;
                }

                if (!e.wallBacked && !e.IsAccessory && e.protrusion <= 0.01f)
                    problems.Add($"entry '{e.prefabName}' is freestanding with protrusion {e.protrusion:F2} m, " +
                                 "so it cannot be held off the wall — measure it again.");

                // A FLOOR OBJECT GUESSED AS AN ACCESSORY. The measurer names a role from the prefab's name, and
                // it has no way to know a closet, a cooker or a dumpster stands on the floor — so it files them
                // as accessory, whose rule is wall clutter at a height. Reported as a note, not as a fault: the
                // palette still places, and the fix is to give the entry its real role.
                if (e.IsAccessory && e.mountHeight <= 0f)
                    Notes.Add($"accessory '{e.prefabName}' has mountHeight 0 and will be placed as a " +
                              "floor-standing prop; give it its real role if that is wrong.");

                // BOTH SEATING FLAGS SET. They answer different questions — "does the back touch the wall" and
                // "does it own a wall at all" — and the second is the stronger, so the placement follows it and
                // the entry reads as if it were wall-backed while behaving as if it were not. A note rather
                // than a fault: the placement is still a valid one, it is the RECORD that is ambiguous.
                if (e.freestanding && e.wallBacked && !e.IsAccessory)
                    Notes.Add($"'{e.prefabName}' is marked BOTH free-standing and wall-backed; it will stand " +
                              "clear of the walls and reserve no run. Clear wallBacked if that is intended.");
            }

            return problems;
        }

        /// <summary>
        ///     Advisory notes from the last <see cref="Validate"/>: things worth fixing that do NOT stop a room
        ///     being dressed. Kept apart from <see cref="Validate"/>'s problems because the tool refuses a room
        ///     outright on a problem, and a mis-guessed role is not a reason to leave a room empty.
        /// </summary>
        public List<string> Notes = new();

        /// <summary>Validates and logs. Returns true when the palette is placeable.</summary>
        public bool ValidateAndLog()
        {
            var problems = Validate();
            if (problems.Count == 0)
                return true;

            for (var i = 0; i < problems.Count; i++)
                Debug.LogWarning($"[{name}] {problems[i]}");

            return false;
        }

        /// <summary>Resolves the output folder for a room footprint, creating it when asked.</summary>
        public string ResolveOutputFolder(int cellsX, int cellsZ, bool create)
        {
            var folder = (outputFolderPattern ?? string.Empty)
                .Replace("{room}", roomTypeName ?? "Room")
                .Replace("{size}", $"{Mathf.Max(1, cellsX)}x{Mathf.Max(1, cellsZ)}");

            return create ? EnsureFolders(folder) : folder;
        }

        /// <summary>Creates every level of an <c>Assets/</c>-rooted path that does not exist yet.</summary>
        public static string EnsureFolders(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !folder.StartsWith("Assets/"))
                return folder;

            if (AssetDatabase.IsValidFolder(folder))
                return folder;

            var parts = folder.Split('/');
            var current = parts[0];

            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }

            return folder;
        }
    }

    /// <summary>
    ///     One measured prefab in a <see cref="RoomPropPalette"/>. Every number is a MEASUREMENT of the
    ///     prefab's renderer bounds with the prefab at the origin and no rotation — see
    ///     <see cref="RoomPropMeasure"/> for the derivation and the axis convention.
    /// </summary>
    [System.Serializable]
    public sealed class RoomPropPaletteEntry
    {
        [Tooltip("Prefab file name without extension, resolved against the palette's prop folders.")]
        public string prefabName;

        [Tooltip("Folder this EXTRA prop is loaded from. Empty means the room's own prop folder. " +
                 "Set this for a prop that lives outside the room's set.")]
        public string sourceFolder;

        [Tooltip("Asset GUID, used to confirm the resolved file is the one that was measured.")]
        public string guid;

        [Tooltip("What this prop is FOR. Only the roles the palette requires are guaranteed placement.")]
        public RoomPropRole role = RoomPropRole.Accessory;

        [Tooltip("Extent along the wall (X), in metres.")]
        public float run;

        [Tooltip("Measured extent of the geometry BEHIND the pivot along the wall. Negative is behind.")]
        public float minAlongRun;

        [Tooltip("Measured extent of the geometry AHEAD of the pivot along the wall.")]
        public float maxAlongRun;

        [Tooltip("Signed depth minimum (min.z). Negative when geometry extends behind the pivot.")]
        public float minDepth;

        [Tooltip("Signed depth maximum (max.z). Positive when geometry reaches ahead of the pivot.")]
        public float maxDepth;

        [Tooltip("Extent away from the wall (Z), in metres — the floor area this prop occupies.")]
        public float protrusion;

        [Tooltip("Extent BEHIND the pivot (|min.z|). Places a wall-backed prop's back edge on the wall.")]
        public float behindPivot;

        [Tooltip("Extent BELOW the pivot (|min.y|). Lifts a prop whose geometry hangs under its origin.")]
        public float belowPivot;

        [Tooltip("True when the prop's back must touch the wall. False for a freestanding tub or tray.")]
        public bool wallBacked = true;

        [Tooltip("True when the prop STANDS CLEAR OF THE WALL — arranged in the room, reserving no wall run at " +
                 "all. Defaults from the role when the entry is first measured: Seating and Island are " +
                 "free-standing. Clear it for a piece of that role that belongs at a wall, e.g. a counter stool.")]
        public bool freestanding;

        [Tooltip("Mounting height for wall clutter; 0 for anything standing on the floor.")]
        public float mountHeight;

        /// <summary>
        ///     True when this prop's front is its local -Z. MEASURED, never assumed: see
        ///     <see cref="RoomPropModule.FrontIsNegativeZ"/> for why the prefabs disagree.
        /// </summary>
        public bool frontIsNegativeZ;

        [Tooltip("Untick to keep the measurement but stop the placer using this prop.")]
        public bool enabled = true;

        /// <summary>True when this entry has the minimum geometry needed to be placed.</summary>
        public bool IsUsable => enabled && !string.IsNullOrEmpty(prefabName) && run > 0f;

        /// <summary>True when the entry is wall clutter, which is mounted by height and avoided at windows.</summary>
        public bool IsAccessory => role == RoomPropRole.Accessory;
    }

    /// <summary>A prop spawned as a child of another placed prop, at a fixed height above the floor.</summary>
    [System.Serializable]
    public sealed class RoomPropPaletteChild
    {
        [Tooltip("Prefab name of the prop this child attaches to.")]
        public string parentPrefab;

        [Tooltip("A ROLE to attach to instead of one prefab, e.g. Seating. A cushion belongs on any seat and " +
                 "there are a hundred seat prefabs, so a rule per prefab is not writable. Used when " +
                 "parentPrefab is blank.")]
        public string parentRole;

        [Tooltip("Prefab name of the child.")]
        public string prefabName;

        [Tooltip("Height above floor level, taken from the parent's authored child height. IGNORED when " +
                 "parentSocket and childSocket are both set, because the sockets give the child a height AND " +
                 "a facing.")]
        public float height = 0.8f;

        [Tooltip("Socket on the PARENT to connect to, e.g. SnapSocket_Top. Every socket whose name STARTS " +
                 "WITH this is used, so SnapSocket_Seat puts one child on each seat of a sofa.")]
        public string parentSocket;

        [Tooltip("Socket on the CHILD that connects, e.g. SnapSocket_Base.")]
        public string childSocket;
    }

    /// <summary>
    ///     A piece to stand BESIDE another placed piece, on the same wall and within reach of it.
    /// </summary>
    /// <remarks>
    ///     Distinct from <see cref="RoomPropPaletteChild"/>, which sits a prop ON its parent: a basin stands on a
    ///     vanity and takes the vanity's pose, while a toilet-roll holder stands BESIDE a toilet and claims its own
    ///     stretch of wall. The placer has to reserve that stretch, which is why this goes through the request
    ///     rather than being attached at instantiation.
    /// </remarks>
    [System.Serializable]
    public sealed class RoomPropPaletteAttachment
    {
        [Tooltip("Role of the piece that attaches, e.g. Accessory.")]
        public string role = "Accessory";

        [Tooltip("Prefab-name prefix(es) that satisfy it, '|' separated. Example: Tissue")]
        public string prefixes = "Tissue";

        [Tooltip("Role of the piece it stands beside, e.g. Sanitary for a toilet.")]
        public string anchorRole = "Sanitary";

        [Tooltip("How far it stands off the anchor, in metres.")]
        public float gap = 0.10f;

        [Tooltip("How far along the wall it may look for room, in metres.")]
        public float reach = 0.80f;
    }
}
#endif
