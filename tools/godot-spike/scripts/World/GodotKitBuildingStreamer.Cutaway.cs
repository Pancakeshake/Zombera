// GodotKitBuildingStreamer.Cutaway.cs — roof cutaway (pulls one building out of its pool and shows the full
// interior mesh clipped above a floor) and the unit shell box used for distant buildings.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private const float FloorHeightM = 3.1f;
        private const float CutawayWaistHeightM = 1.28f; // cleanly above desks/counters (~1.1 m), opens all right-hand tiled rooms

        // sceneBuildingIndex indexes LoadedWorldSimScene.Buildings; int.MaxValue or a negative index restores.
        public void SetRoofCutaway(LoadedWorldSimScene scene, int sceneBuildingIndex, int maxVisibleFloor)
        {
            _cutNode?.QueueFree();
            _cutNode = null;
            var restore = maxVisibleFloor == int.MaxValue || sceneBuildingIndex < 0 || scene?.Buildings == null
                          || sceneBuildingIndex >= scene.Buildings.Count;
            _cutIndex = restore ? -1 : FindRecord(scene.Buildings[sceneBuildingIndex].X, scene.Buildings[sceneBuildingIndex].Z);
            if (_cutIndex >= 0 && _assign[_cutIndex].Kit >= 0) ShowCut(_cutIndex, maxVisibleFloor);
            Update(_lastFocus, force: true);
        }

        // G24 destructible-buildings hook: hide/show a static kit building when a proxy takes it over or is cleared.
        public void SetProxyExcluded(int buildingIndex, bool excluded)
        {
            if (!(excluded ? _proxyExcluded.Add(buildingIndex) : _proxyExcluded.Remove(buildingIndex))) return;
            Update(_lastFocus, force: true);
        }

        private void ShowCut(int i, int maxVisibleFloor)
        {
            var mesh = _lib.Full(_assign[i].Kit);
            if (mesh == null) return;
            var floors = Math.Max(1, _recs[i].Floors);
            var storey = MathF.Max(2.6f, MathF.Min(FloorHeightM * KitTransform(i).Basis.Scale.Y, _recs[i].H / floors));
            _cutNode = new MeshInstance3D { Name = "Cutaway", Mesh = mesh, MaterialOverride = _mat, Transform = KitTransform(i) };
            _root.AddChild(_cutNode);
            var tint = BuildingKitMatcher.ResolveWallTint(_assign[i].Tint);
            _cutNode.SetInstanceShaderParameter("tint_override", new Vector3(tint.R, tint.G, tint.B));
            var visibleFloor = Math.Clamp(maxVisibleFloor, 0, floors - 1);
            var clip = _assign[i].FloorY + visibleFloor * storey + CutawayWaistHeightM;
            _cutNode.SetInstanceShaderParameter("clip_y", clip);
        }

        private int FindRecord(float x, float z)
        {
            var best = -1;
            var bestD = 400f; // within 20 m
            for (var i = 0; i < _recs.Length; i++)
            {
                float dx = _recs[i].Cx - x, dz = _recs[i].Cz - z;
                var d = dx * dx + dz * dz;
                if (d >= bestD) continue;
                bestD = d;
                best = i;
            }
            return best;
        }

        // Unit box with base at y=0: walls are tintable (COLOR.a = 1), the roof cap is a dark slate.
        private static ArrayMesh BuildShellBox()
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            var wall = new Color(0.62f, 0.60f, 0.55f).SrgbToLinear();
            var roof = new Color(0.24f, 0.25f, 0.27f).SrgbToLinear();
            AddFace(st, new Color(wall.R, wall.G, wall.B, 1f), Vector3.Right);
            AddFace(st, new Color(wall.R, wall.G, wall.B, 1f), Vector3.Left);
            AddFace(st, new Color(wall.R, wall.G, wall.B, 1f), Vector3.Back);
            AddFace(st, new Color(wall.R, wall.G, wall.B, 1f), Vector3.Forward);
            AddFace(st, new Color(roof.R, roof.G, roof.B, 0f), Vector3.Up);
            return st.Commit();
        }

        private static void AddFace(SurfaceTool st, Color c, Vector3 n)
        {
            var u = MathF.Abs(n.Y) > 0.5f ? Vector3.Right : Vector3.Up;
            var v = n.Cross(u);
            var center = new Vector3(n.X * 0.5f, 0.5f + n.Y * 0.5f, n.Z * 0.5f);
            Vector3 P(float a, float b) => center + u * (a * 0.5f) + v * (b * 0.5f);
            var quad = new[] { P(-1, -1), P(1, 1), P(1, -1), P(-1, -1), P(-1, 1), P(1, 1) }; // clockwise = Godot front face
            st.SetColor(c);
            st.SetUV(new Vector2(0.88f, 0f));
            st.SetNormal(n);
            foreach (var p in quad) st.AddVertex(p);
        }
    }
}
