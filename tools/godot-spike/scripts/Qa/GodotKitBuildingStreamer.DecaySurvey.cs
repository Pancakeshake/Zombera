// Survey the loaded city's real lots and select ordinary street frontages for repeatable play and art checks.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal readonly record struct DecaySurveySite(int Record, int Building, int Window, string Kit, float Age,
        Vector3 Pane, Vector3 Normal, float Width, float Height, Vector3 Center);
    internal enum ReviewFacade { Ivy, SheetMetal, PaintedSiding }

    public sealed partial class GodotKitBuildingStreamer
    {
        internal void SurveyWindowWeathering()
        {
            int buildings = 0;
            var ground = new PaneCensus();
            var upper = new PaneCensus();
            float futureExposure = ZomberaMain.SurfaceExposureForDay(181);
            for (int i = 0; i < _recs.Length; i++)
            {
                if (!ReviewFloor(i, out var floor, out _)) continue;
                buildings++;
                float age = WorldLotAge(_scene.Seed, i, 0f), future = WorldLotAge(_scene.Seed, i, futureExposure);
                CountFloor(ground, i, 0, floor.Windows.Length, age, future);
                foreach (var storey in floor.UpperFloors ?? Array.Empty<KitUpperFloor>())
                    CountFloor(upper, i, storey.Level, storey.Windows?.Length ?? 0, age, future);
            }
            ground.Check("ground"); upper.Check("upper");
            GD.Print($"[WorldDecay] city authoredWindowBuildings={buildings}");
        }

        private sealed class PaneCensus
        {
            internal int Total, Broken, Later, Young, YoungBroken, Old, OldBroken;
            internal void Check(string group)
            {
                if (Total == 0) return;
                if (Young == 0 || Old == 0 || OldBroken * (long)Young <= YoungBroken * (long)Old ||
                    Later <= Broken || Later >= Total) throw new InvalidOperationException(group + " window distribution failed.");
                GD.Print($"[WorldDecay] {group} panes={Total} day1Broken={Broken} day181Broken={Later} " +
                    $"young={YoungBroken}/{Young} old={OldBroken}/{Old}");
            }
        }

        private void CountFloor(PaneCensus totals, int record, int level, int count, float age, float future)
        {
            for (int w = 0; w < count; w++)
            {
                bool landmark = level == 0 && record == _decayShop && w == _decayWindow;
                bool damaged = landmark || WeatheredPaneRoll(_scene.Seed, record, PaneSlot(level, w), age);
                bool aged = landmark || WeatheredPaneRoll(_scene.Seed, record, PaneSlot(level, w), future);
                if (damaged && !aged) throw new InvalidOperationException($"Window healed as time advanced on lot {record}.");
                totals.Total++; totals.Broken += damaged ? 1 : 0; totals.Later += aged ? 1 : 0;
                if (age < 0.28f) { totals.Young++; totals.YoungBroken += damaged ? 1 : 0; }
                if (age > 0.65f) { totals.Old++; totals.OldBroken += damaged ? 1 : 0; }
            }
        }

        private bool ReviewFloor(int record, out KitGroundFloor floor, out string kit)
        {
            floor = null; kit = "";
            if (_suppressed[record] || _assign[record].Kit < 0 || DecaySceneIndexForRecord(record) < 0) return false;
            kit = _lib.Entries[_assign[record].Kit].Name;
            return _lib.GroundFloors.TryGetValue(kit, out floor) && floor.Windows is { Length: > 0 };
        }

        internal DecaySurveySite FindReviewFacade(ReviewFacade kind)
        {
            bool vine = kind == ReviewFacade.Ivy;
            float best = float.PositiveInfinity;
            int chosen = -1, window = -1;
            for (int i = 0; i < _recs.Length; i++)
            {
                if (i == _decayShop || i == _decayHouse || !ReviewFloor(i, out var floor, out var kit)) continue;
                float distance = RecordCenter(i).DistanceTo(_host.CityCenter);
                if (distance >= best || !EligibleReviewFacade(i, kit, kind)) continue;
                var reference = vine ? VineAnchor(i, floor) : floor.Doors is { Length: > 0 } ? floor.Doors[0] : null;
                if (reference == null) continue;
                int pane = ReviewPaneOnFace(i, floor, reference, vine);
                if (pane < 0) continue;
                best = distance; chosen = i; window = pane;
            }
            if (chosen < 0) throw new InvalidOperationException("No qualifying " + kind + " frontage.");
            FitEntryFoundation(chosen);
            var xf = KitTransform(chosen);
            var plan = DecayFloor(chosen);
            var opening = plan.Windows[window];
            var center = xf * new Vector3(opening.X, opening.Y + opening.Height * 0.5f, opening.Z);
            float width = opening.Width * (xf.Basis * new Vector3(opening.Nz, 0, -opening.Nx)).Length();
            return new(chosen, DecaySceneIndexForRecord(chosen), window, plan.KitId, DecayLotAge(chosen),
                center, FacadeNormal(xf, opening), width, opening.Height * xf.Basis.Y.Length(), xf.Origin);
        }

        private bool EligibleReviewFacade(int record, string kit, ReviewFacade kind)
        {
            return kind switch
            {
                ReviewFacade.Ivy => kit.StartsWith("house-", StringComparison.Ordinal) && DecayLotAge(record) > 0.64f &&
                    CanGrowWorldVine(record, _assign[record].Kit, out _),
                ReviewFacade.PaintedSiding => GodotKitLibrary.WallFinish(kit) == GodotKitLibrary.Finish.PaintedBoards &&
                    DecayLotAge(record) < 0.30f,
                _ => GodotKitLibrary.WallFinish(kit) == GodotKitLibrary.Finish.Galvanised
            };
        }

        private int ReviewPaneOnFace(int record, KitGroundFloor plan, KitEntrance face, bool broken)
        {
            for (int i = 0; i < plan.Windows.Length; i++)
            {
                var w = plan.Windows[i];
                if (w.Nx * face.Nx + w.Nz * face.Nz > 0.97f && (!broken || IsWeatheredRecordWindow(record, i))) return i;
            }
            return -1;
        }

        internal Vector3 ReviewVineCenter(int record) =>
            _vineInstances.TryGetValue(record, out var vine) && vine.Plant != null
                ? (vine.Plant.GlobalTransform * vine.Plant.GetAabb()).GetCenter()
                : throw new InvalidOperationException($"Expected a visible vine on lot {record}.");
    }
}
