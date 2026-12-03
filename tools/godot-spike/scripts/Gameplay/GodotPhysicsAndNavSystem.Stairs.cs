// Place nearby navigation links on the same real landings as the player, including the turns of dogleg stairs.
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPhysicsAndNavSystem
    {
        private GodotKitBuildingStreamer _buildingKits;
        private readonly List<NavigationLink3D> _kitLinks = new(MaxStairLinks);
        private readonly List<(float Distance, int Building)> _stairCandidates = new();
        private int _enabledKitLinks;

        private void BuildMultiStoreyStairLinks(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            if (scene?.Buildings == null || _buildingKits == null) return;
            _stairCandidates.Clear();
            for (int i=0; i<scene.Buildings.Count; i++)
            {
                var b = scene.Buildings[i];
                float d = focusXZ.DistanceSquaredTo(new Vector2(b.X, b.Z));
                if (d <= 110f * 110f) _stairCandidates.Add((d, i));
            }
            _stairCandidates.Sort();
            int externalLinks = StairLinkCount - _enabledKitLinks;
            int count = 0;
            foreach (var item in _stairCandidates)
            {
                if (count == MaxStairLinks) break;
                if (!_buildingKits.TryGetArchitecture(item.Building, out var floor, out var xf, out _) ||
                    floor.Stairs is not { Length: > 0 }) continue;
                count = FitKitLinks(KitStairPaths.For(floor), xf, count);
            }
            for (int i=count; i<_kitLinks.Count; i++) _kitLinks[i].Enabled = false;
            _enabledKitLinks = count;
            StairLinkCount = externalLinks + count;
        }

        private int FitKitLinks(KitStairPaths paths, Transform3D xf, int count)
        {
            foreach (var run in paths.Runs)
            {
                if (count == MaxStairLinks) break;
                var start = xf * OnLanding(run.Bottom, run.BottomLanding);
                var end = xf * OnLanding(run.Top, run.TopLanding);
                if (count == _kitLinks.Count) _kitLinks.Add(AddStairLink(start, end));
                var link = _kitLinks[count++];
                link.StartPosition = start;
                link.EndPosition = end;
                link.Enabled = true;
            }
            return count;
        }

        private static Vector3 OnLanding(float[] edge, float[] rect)
        {
            var p = new Vector2(edge[0], edge[2]);
            if (rect is { Length: 4 })
                p = p.MoveToward(new Vector2((rect[0]+rect[2])*.5f, (rect[1]+rect[3])*.5f), .28f);
            return new Vector3(p.X, edge[1], p.Y);
        }
    }
}
