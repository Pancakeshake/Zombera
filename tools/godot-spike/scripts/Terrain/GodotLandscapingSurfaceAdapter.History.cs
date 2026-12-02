// GodotLandscapingSurfaceAdapter.History.cs — Bounded 16-step sparse TileDeltaStore JSON undo/redo
// stack and atomic defensive zig-zag trench + berm + shell crater preset for G8 Phase 2.

using System;
using System.Collections.Generic;
using Zombera.Landscaping;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLandscapingSurfaceAdapter
    {
        public const int MaxUndoSteps = 16;

        private readonly List<string> _undoStack = new(MaxUndoSteps + 1);
        private readonly List<string> _redoStack = new(MaxUndoSteps + 1);
        private bool _suppressUndoCapture;

        public int UndoCount => _undoStack.Count;
        public int RedoCount => _redoStack.Count;
        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;

        public void ClearHistory()
        {
            _undoStack.Clear();
            _redoStack.Clear();
        }

        public bool Undo()
        {
            if (_undoStack.Count == 0) return false;
            var currentJson = GetTerrainEditsJson();
            var targetJson = _undoStack[_undoStack.Count - 1];
            _undoStack.RemoveAt(_undoStack.Count - 1);

            PushBounded(_redoStack, currentJson);
            return ApplyTerrainEditsJsonInternal(targetJson, preserveHistory: true);
        }

        public bool Redo()
        {
            if (_redoStack.Count == 0) return false;
            var currentJson = GetTerrainEditsJson();
            var targetJson = _redoStack[_redoStack.Count - 1];
            _redoStack.RemoveAt(_redoStack.Count - 1);

            PushBounded(_undoStack, currentJson);
            return ApplyTerrainEditsJsonInternal(targetJson, preserveHistory: true);
        }

        /// <summary>
        /// Carves a defensive 12 m zig-zag trench + adjacent protective earthen berm + shell crater
        /// as a single atomic undoable earthworks operation.
        /// </summary>
        public TerrainEditOutcome ApplyDemoTrench(float cx, float cz)
        {
            CaptureUndoSnapshot();
            var prevSuppress = _suppressUndoCapture;
            _suppressUndoCapture = true;
            float cut = 0f, fill = 0f;
            double rebuildMs = 0.0;
            try
            {
                Accumulate(ApplyEdit("trench", cx - 2.9f, cz - 0.7f, 2.8f, 1.45f, -22f), ref cut, ref fill, ref rebuildMs);
                Accumulate(ApplyEdit("trench", cx + 2.9f, cz + 0.8f, 2.8f, 1.45f, 24f), ref cut, ref fill, ref rebuildMs);
                Accumulate(ApplyEdit("dig", cx, cz, 2.5f, 1.35f), ref cut, ref fill, ref rebuildMs);
                Accumulate(ApplyEdit("raise", cx - 3.1f, cz - 4.3f, 3.2f, 1.05f), ref cut, ref fill, ref rebuildMs);
                Accumulate(ApplyEdit("raise", cx, cz - 3.8f, 3.3f, 1.15f), ref cut, ref fill, ref rebuildMs);
                Accumulate(ApplyEdit("raise", cx + 3.1f, cz - 3.0f, 3.2f, 1.05f), ref cut, ref fill, ref rebuildMs);
                Accumulate(ApplyEdit("dig", cx + 8.5f, cz - 6.2f, 3.8f, 1.55f), ref cut, ref fill, ref rebuildMs);
            }
            finally
            {
                _suppressUndoCapture = prevSuppress;
            }
            return new TerrainEditOutcome(true, "demo-trench", "", cut, fill, MinDeltaY, MaxDeltaY, rebuildMs, _chunks.Count);
        }

        /// <summary>
        /// Levels an excavated soil apron, opens a surface terrain cutout, and carves a 6m x 8m x 3m
        /// subterranean survival bunker with stair ramp, worklamp, and Jolt colliders as one undo step.
        /// </summary>
        public SavedBunkerDto DigBunker(
            float x, float z,
            float width = GodotUndergroundBunkerCarver.DefaultWidth,
            float length = GodotUndergroundBunkerCarver.DefaultLength,
            float depth = GodotUndergroundBunkerCarver.DefaultDepth)
        {
            CaptureUndoSnapshot();
            var prevSuppress = _suppressUndoCapture;
            _suppressUndoCapture = true;
            try
            {
                ApplyEdit("level", x, z, MathF.Max(width, length) * 0.78f, 1.0f);
                ApplyEdit("paint", x, z, MathF.Max(width, length) * 0.84f, 1.0f);
                var surfaceY = SampleSurface(x, z).Height;
                var spec = _bunkers.CarveBunker(x, z, surfaceY, width, length, depth);
                SyncDirtyChunksInWorldRect(x - width - 2f, z - length - 2f, x + width + 2f, z + length + 2f);
                RequestRegionRebake(new WorldAabb(x - width - 2f, surfaceY - depth - 1f, z - length - 2f, x + width + 2f, surfaceY + 2f, z + length + 2f));
                return spec;
            }
            finally
            {
                _suppressUndoCapture = prevSuppress;
            }
        }

        private void CaptureUndoSnapshot()
        {
            if (_suppressUndoCapture) return;
            PushBounded(_undoStack, GetTerrainEditsJson());
            _redoStack.Clear();
        }

        private static void PushBounded(List<string> stack, string snapshot)
        {
            if (stack.Count >= MaxUndoSteps) stack.RemoveAt(0);
            stack.Add(snapshot);
        }

        private static void Accumulate(in TerrainEditOutcome res, ref float cut, ref float fill, ref double rebuildMs)
        {
            cut += res.CutM3;
            fill += res.FillM3;
            rebuildMs += res.RebuildMs;
        }
    }
}
