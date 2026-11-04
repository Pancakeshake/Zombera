// Pure session plan for the adopted-terrain reapply path.
//
// In an adopted session (the shipped configuration) the scene already holds every terrain, but the tile
// catalog only ever reaches TerrainReady - so TileAppliedForGameplay never fires and a loaded save's
// deltas would wait for an event that never comes. This plan decides which record-bearing tiles still
// need their heights written back, and enforces the two properties the runtime depends on:
//
//   * once per session per tile - a tile is never planned twice;
//   * the catalog path marks the tile too, so a later TileAppliedForGameplay cannot double-apply it;
//   * BeforeTileReset re-arms, so a tile that is torn down and streamed back in is planned again.
using System;
using System.Collections.Generic;

namespace Zombera.Landscaping
{
    public sealed class AdoptedTileReapplyPlan
    {
        private readonly HashSet<LandscapeTileKey> _applied = new();
        private readonly HashSet<LandscapeTileKey> _present = new();
        private readonly List<LandscapeTileKey> _records = new(16);

        /// <summary>Tiles this session has already had deltas written back (either trigger).</summary>
        public int AppliedCount => _applied.Count;

        /// <summary>
        ///     Fills <paramref name="output"/> with the record-bearing tiles that are present in the scene
        ///     and not yet applied this session. Never allocates per tile: all buffers are reused.
        /// </summary>
        public int Build(LandscapeTileRegistry registry, IReadOnlyList<LandscapeTileKey> present,
                         List<LandscapeTileKey> output)
        {
            if (registry == null)
            {
                throw new ArgumentNullException(nameof(registry));
            }

            if (output == null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            output.Clear();
            if (present == null || present.Count == 0)
            {
                return 0;
            }

            _present.Clear();
            for (int i = 0; i < present.Count; i++)
            {
                _present.Add(present[i]);
            }

            _records.Clear();
            registry.CopyRecordTiles(_records);
            for (int i = 0; i < _records.Count; i++)
            {
                LandscapeTileKey key = _records[i];
                if (!_present.Contains(key) || _applied.Contains(key))
                {
                    continue;
                }

                if (!registry.NeedsReapply(key.X, key.Z))
                {
                    continue;
                }

                output.Add(key);
            }

            return output.Count;
        }

        /// <summary>Records that any trigger has applied this tile for the session.</summary>
        public void MarkApplied(int tileX, int tileZ) => _applied.Add(new LandscapeTileKey(tileX, tileZ));

        /// <summary>Lets a reset tile be planned again when it streams back in.</summary>
        public void Rearm(int tileX, int tileZ) => _applied.Remove(new LandscapeTileKey(tileX, tileZ));

        /// <summary>
        ///     A freshly loaded save is new work: forget what a previous record set already applied. The
        ///     registry still refuses a second write for an Applied tile, so this cannot double-apply.
        /// </summary>
        public void ClearApplied() => _applied.Clear();

        public bool WasAppliedInSession(int tileX, int tileZ) =>
            _applied.Contains(new LandscapeTileKey(tileX, tileZ));
    }
}
