// Exercises contact heights, edited ground, dirty window updates and streaming eviction without uploading test textures.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class GodotTerrainContactMap
    {
        internal static (bool Ok, string Detail) RunContactSelfTest()
        {
            var map = new GodotTerrainContactMap();
            try
            {
                var points = new Vector3[TileSide * TileSide];
                for (var i = TileSide * 2; i < points.Length; i++)
                    points[i] = Vector3.Up * (i % 137 - 22f);
                points[TileSide + 1] = Vector3.Up * 8f;
                var normals = new Vector3[points.Length];
                Array.Fill(normals, new Vector3(0.6f, 0.8f, 0f));
                map.RememberTile(0, 0, points, normals);
                var focus = new Vector2(96f, 96f);
                map.RefreshSamples(focus);
                var triangles = map.Probe(1, 1).X == 0f && map.Probe(3, 3).X == 4f && Mathf.IsEqualApprox(map.Probe(3, 3).Y, 0.6f);
                var edits = map.ProbeSurfaceEdit(focus);
                var coverage = map.ProbeEditCoverage();
                map.RememberTile(9, 9, points, normals);
                var stationary = !map.RefreshSamples(focus + Vector2.One);
                var moved = map.ProbeShifts(focus, out var recenterMs);
                map.ForgetTile(0, 0);
                map.RefreshSamples(focus);
                var evicted = map.Probe(3, 3).W < 0f;
                return (triangles && stationary && moved && edits && coverage && evicted,
                    $"TriangleHeights={triangles} Editable={edits} EditCoverage={coverage} StableWindow={stationary} Recenter={moved} Eviction={evicted} RecenterCpuMs={recenterMs:F2}");
            }
            finally { map.Free(); }
        }

        private bool ProbeShifts(Vector2 focus, out double firstMoveMs)
        {
            firstMoveMs = 0;
            var steps = new[] { new Vector2(1, 0), new Vector2(-2, 1), new Vector2(3, -2), new Vector2(-2, 1), new Vector2(20, 0) };
            foreach (var step in steps)
            {
                focus += step * SnapM;
                var sw = Stopwatch.StartNew();
                if (!RefreshSamples(focus)) return false;
                sw.Stop();
                if (firstMoveMs == 0) firstMoveMs = sw.Elapsed.TotalMilliseconds;
                var result = (byte[])_pixels.Clone();
                _dirty = true;
                RefreshSamples(focus);
                if (!result.AsSpan().SequenceEqual(_pixels.AsSpan())) return false;
            }
            return true;
        }

        private bool ProbeSurfaceEdit(Vector2 focus)
        {
            var chunk = new GodotEditableTerrainChunk(0, 0);
            chunk.Initialize(this, (_, _) => (12f, 1f, (byte)255), this);
            RefreshEdit(chunk);
            RefreshSamples(focus);
            var raised = Probe(3, 3);
            chunk.RebuildDirtyWorldRect(0, 0, 8, 8, (_, _) => (-3f, -1f, (byte)255));
            RefreshEdit(chunk);
            RefreshSamples(focus);
            var trench = Probe(3, 3);
            ClearEdits();
            RefreshSamples(focus);
            return raised.X == 12f && raised.W == 1f && Mathf.IsEqualApprox(raised.Y, 0.6f)
                && trench.X == -3f && trench.W == 1f && Probe(3, 3).X == 4f;
        }

        private bool ProbeEditCoverage()
        {
            _editableSize = new Vector2I(15, 3);
            for (var x = 2; x < 14; x++) MarkEditableCell(new Vector2I(x, 1));
            var beyondEight = _editableCells.GetPixel(13, 1).R > 0.5f && _editableCells.GetPixel(1, 1).R == 0f;
            ClearEditableCells();
            var cleared = _editableCells.GetPixel(13, 1).R == 0f;
            _editableCells.Dispose();
            _editableCells = null;
            return beyondEight && cleared;
        }

        private Vector4 Probe(int x, int z) =>
            MemoryMarshal.Cast<byte, Vector4>(_pixels.AsSpan())[(z - _origin.Y) * Side + x - _origin.X];
    }
}
