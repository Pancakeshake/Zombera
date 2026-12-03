// Bakes fence lines against streamed lot triangles. Each stripe owns its height cache, posts and corner welds.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private readonly record struct FenceRun(int Style, float Piece, Vector3[] Points);

        private sealed class FenceBatch
        {
            public GodotRoadShoulderGround Ground;
            public readonly int CapProto;
            public readonly Dictionary<long, List<Vector3>> Corners = new(256);
            public readonly List<Prop> Props = new();
            public readonly List<Panel> Panels = new();
            public readonly List<Vector2> AccessCuts = new(4);
            public readonly Dictionary<string, int> Counts = new();

            public FenceBatch(GodotRoadShoulderGround ground, int capProto)
            {
                Ground = ground;
                CapProto = capProto;
            }

            public Vector3 GroundPoint(Vector3 p) => new(p.X, Ground.HeightAt(p.X, p.Z), p.Z);
            public void Count(string reason) => Counts[reason] = Counts.GetValueOrDefault(reason) + 1;
        }

        private void AddFences(List<RawLine> lines)
        {
            if (_lotSurface == null || lines.Count == 0) return;
            var stripes = new Dictionary<int, List<FenceRun>>();
            foreach (var line in lines)
            {
                int style = FenceStyle(SelectBoundary(line.Prefab, line.Points));
                if (style < 0) { Skip(line.Prefab); continue; }
                int stripe = FenceStripe(line.Points);
                if (!stripes.TryGetValue(stripe, out var runs)) stripes[stripe] = runs = new();
                runs.Add(new FenceRun(style, MathF.Max(0.8f, line.Piece), line.Points));
            }
            var tasks = new List<List<FenceRun>>(stripes.Values);
            var results = new FenceBatch[tasks.Count];
            int cap = FencePostCapProto();
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(8, System.Environment.ProcessorCount) };
            Parallel.For(0, tasks.Count, options, i =>
            {
                var batch = new FenceBatch(_lotSurface.NewWorker(48), cap);
                foreach (var run in tasks[i]) BakeFenceRun(batch, run);
                batch.Ground = null;
                batch.Corners.Clear();
                results[i] = batch;
            });
            foreach (var batch in results) MergeFenceBatch(batch);
        }

        // Runs within a metre of a stripe boundary share the same weld grid as other boundary runs.
        private static int FenceStripe(Vector3[] points)
        {
            if (points.Length == 0) return int.MinValue;
            float low = points[0].X, high = low;
            foreach (var p in points) { low = Math.Min(low, p.X); high = Math.Max(high, p.X); }
            int stripe = Mathf.FloorToInt((low - 1f) / CellM);
            return stripe == Mathf.FloorToInt((high + 1f) / CellM) ? stripe : int.MinValue;
        }

        private void MergeFenceBatch(FenceBatch batch)
        {
            foreach (var prop in batch.Props) { CellAt(prop.X, prop.Z).Props.Add(prop); PropCount++; }
            foreach (var panel in batch.Panels)
            {
                var center = (panel.A + panel.B) * 0.5f;
                CellAt(center.X, center.Z).Panels.Add(panel);
            }
            foreach (var count in batch.Counts) _skipped[count.Key] = _skipped.GetValueOrDefault(count.Key) + count.Value;
        }

        private void BakeFenceRun(FenceBatch batch, FenceRun run)
        {
            var points = run.Points;
            if (points.Length == 2 && PlanarLength(points[0], points[1]) < MathF.Max(2.35f, run.Piece * 0.62f))
            { batch.Count("fence-stub"); return; }
            bool kept = false;
            var last = Vector3.Zero;
            float lastLevel = float.MinValue;
            for (var i = 1; i < points.Length; i++)
            {
                var a = SnapFenceCorner(points[i - 1], batch.Corners);
                var b = SnapFenceCorner(points[i], batch.Corners);
                LayOutsideAccess(batch, run, a, b, i > 1, ref kept, ref last, ref lastLevel);
            }
            if (kept) AddFencePost(batch, run.Style, last, lastLevel, true);
        }

        private void LayOutsideAccess(FenceBatch batch, FenceRun run, Vector3 a, Vector3 b, bool corner,
            ref bool kept, ref Vector3 last, ref float level)
        {
            // Square piers can present a corner to an oblique driveway or footpath.
            var pierHalfDiagonal = _fenceStyles[run.Style].PierWidth * (MathF.Sqrt(2f) * 0.5f);
            var clearance = MathF.Max(0.28f, pierHalfDiagonal + 0.05f);
            _residentialAccess?.GetOpenings(new(a.X,a.Z),new(b.X,b.Z),clearance,batch.AccessCuts);
            float t = 0f;
            foreach (var cut in batch.AccessCuts)
            {
                if (cut.X > t)
                    LayFenceSegment(batch,run,a.Lerp(b,t),a.Lerp(b,cut.X),corner && t == 0f,ref kept,ref last,ref level);
                if (kept) AddFencePost(batch,run.Style,last,level,true);
                kept = false;
                t = cut.Y;
            }
            if (t < 1f) LayFenceSegment(batch,run,a.Lerp(b,t),b,corner && t == 0f,ref kept,ref last,ref level);
        }

        private static float PlanarLength(Vector3 a, Vector3 b) => new Vector2(b.X - a.X, b.Z - a.Z).Length();

        private void LayFenceSegment(FenceBatch batch, FenceRun run, Vector3 a, Vector3 b, bool corner,
            ref bool lastKept, ref Vector3 lastB, ref float lastLevel)
        {
            float length = PlanarLength(a, b);
            if (length < 1f)
            {
                if (lastKept) AddFencePost(batch, run.Style, lastB, lastLevel, true);
                lastKept = false;
                return;
            }
            int count = Math.Clamp((int)MathF.Round(length / MathF.Max(1f, run.Piece)), 1, (int)length);
            float panelLength = length / count;
            var inset = new Vector3(b.X - a.X, 0, b.Z - a.Z) * (MathF.Min(_fenceStyles[run.Style].PostWidth * 0.40f, panelLength * 0.18f) / length);
            var post = batch.GroundPoint(a);
            for (var k = 0; k < count; k++)
            {
                var next = batch.GroundPoint(a.Lerp(b, (k + 1f) / count));
                var reject = FenceRejection(post, next, panelLength);
                if (reject == null)
                {
                    float level = MathF.Min(post.Y, next.Y);
                    AddFencePost(batch, run.Style, post, lastKept ? MathF.Max(lastLevel, level) : level, !lastKept || (corner && k == 0));
                    batch.Panels.Add(new Panel { Style = run.Style, A = batch.GroundPoint(post + inset), B = batch.GroundPoint(next - inset) });
                    batch.Count("kept-fence-panel");
                    lastLevel = level;
                }
                else
                {
                    batch.Count(reject);
                    if (lastKept) AddFencePost(batch, run.Style, lastB, lastLevel, true);
                }
                lastKept = reject == null;
                post = lastB = next;
            }
        }

        private string FenceRejection(Vector3 a, Vector3 b, float length)
        {
            if (length < 0.85f) return "fence-sliver";
            float dy = MathF.Abs(b.Y - a.Y);
            if (dy > FenceMaxDy || dy > FenceMaxSlope * length) return "fence-slope";
            var mid = (a + b) * 0.5f;
            if (_fields.RoadEdgeDist(mid.X, mid.Z) < FenceRoadPadM) return "fence-road";
            if (InDriveway(mid.X, mid.Z)) return "fence-driveway";
            return _fields.InsideBuilding(mid.X, mid.Z, 0.25f) ? "fence-building" : null;
        }

        private void AddFencePost(FenceBatch batch, int style, Vector3 foot, float level, bool pier)
        {
            var def = _fenceStyles[style];
            float bottom = foot.Y - 0.45f, top = MathF.Max(foot.Y, level) + def.H + 0.10f;
            float postWidth = pier ? def.PierWidth : def.PostWidth, capWidth = postWidth + 0.04f;
            batch.Props.Add(new Prop { Proto = def.Post, X = foot.X, Y = (bottom + top) * 0.5f, Z = foot.Z,
                Sx = postWidth, Sy = top - bottom, Sz = postWidth });
            if (def.SeparateCap) batch.Props.Add(new Prop { Proto = batch.CapProto, X = foot.X, Y = top + 0.035f, Z = foot.Z,
                Sx = capWidth, Sy = 0.07f, Sz = capWidth });
            var key = GridKey(foot.X, foot.Z, 2f);
            if (!batch.Corners.TryGetValue(key, out var contacts)) batch.Corners[key] = contacts = new List<Vector3>(2);
            if (contacts.Count < 4) contacts.Add(foot);
        }
    }
}
