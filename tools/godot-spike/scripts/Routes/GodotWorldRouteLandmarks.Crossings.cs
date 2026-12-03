// Builds bank-to-bank decks and open tunnel barrels at the loaded world's exported road cuts.
using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldRouteLandmarks
    {
        private GodotWorldSceneData _crossingData;
        private int _crossingTriangles;

        private void BuildBridgesAndTunnelPortals(Node3D parent, WorldTerrainSampler terrain)
        {
            _crossingData = ((parent as ZomberaMain)?.Subsystems.WorldBuilder as ZomberaSceneBuilder)?.SceneData;
            if (_crossingData == null || terrain == null) return;
            var concrete = GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Walls/concrete_wall/concrete_wall.tres");
            var asphalt = GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Ground/asphalt/asphalt_crossing.tres");
            var lining = MakeBoreMaterial(concrete);
            var deck = MakeBoreMaterial(asphalt);
            var barrierSteel = GD.Load<Material>("res://assets/shared_surface_library/Metal/galvanised/galvanised_fence.tres");
            var guides = TunnelGuideMesh();
            var lamps = TunnelGuideMesh();
            var housing = (ShaderMaterial)lamps.Material;
            housing.SetShaderParameter("delineator",false);
            housing.SetShaderParameter("luminaire",true);
            _tunnelFinishes = new[] {lining,deck,(ShaderMaterial)guides.Material,housing};
            SetTunnelPower((parent as ZomberaMain)?.UtilitiesSystem?.Grid?.PowerGridActive ?? true);
            var shoulderGround = new GodotRoadShoulderGround(terrain, GodotTerrainAndWaterBuilder.ActiveGrader, 8);
            var root = new Node3D { Name = "RoadCrossings" };
            parent.AddChild(root);
            _crossingTriangles = 0;
            foreach (var bridge in _crossingData.RoadBridges)
            {
                AddStructure(bridge, false);
                BridgeCount++;
            }
            foreach (var tunnel in _crossingData.RoadTunnels)
            {
                AddStructure(tunnel, true);
                TunnelPortalCount += 2;
            }

            void AddStructure(RoadCrossing span, bool tunnel)
            {
                using var builder = new GodotCrossingMesh(span, shoulderGround.HeightAt) { BoreConcrete = lining, BoreAsphalt = deck, Steel = barrierSteel };
                var mesh = builder.Build(tunnel, terrain, concrete, asphalt, _crossingData.BankRamps);
                var node = new MeshInstance3D
                {
                    Name = $"{(tunnel ? "Tunnel" : "Bridge")}_{span.RoadId}",
                    Position = span.A,
                    Mesh = mesh
                };
                root.AddChild(node, true);
                if (tunnel)
                {
                    SetPortalDistances(node, span);
                    AddTunnelGuides(node, span, guides);
                    AddTunnelLamps(node,span,lamps);
                }
                node.CreateTrimeshCollision();
                for (int i = 0; i < mesh.GetSurfaceCount(); i++) _crossingTriangles += mesh.SurfaceGetArrayLen(i) / 3;
            }
        }

        private static ShaderMaterial MakeBoreMaterial(ShaderMaterial source)
        {
            var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/route_tunnel.gdshader") };
            foreach (var parameter in new[] { "surface_color", "surface_normal", "surface_mask", "carriageway" })
                material.SetShaderParameter(parameter, source.GetShaderParameter(parameter));
            return material;
        }

        private static void SetPortalDistances(GeometryInstance3D node, RoadCrossing span)
        {
            var flat = span.End - span.Start;
            float horizontalLength = flat.Length();
            float length = span.A.DistanceTo(span.B);
            var axis = flat * (length / (horizontalLength * horizontalLength));
            float area = span.Width * (GodotCrossingMesh.Spring + MathF.PI * GodotCrossingMesh.Vault * 0.25f);
            node.SetInstanceShaderParameter("tunnel_span",new Vector4(axis.X, axis.Y, length, MathF.Sqrt(area / MathF.PI)));
            node.SetInstanceShaderParameter("tunnel_origin",span.Start);
            node.SetInstanceShaderParameter("tunnel_section",new Vector4(span.Width*0.5f,(span.B.Y-span.A.Y)/length,
                span.A.Y,length/LampBays(length)));
        }

        private bool CrossingsMatchScene()
        {
            if (_crossingData == null) return BridgeCount == 0 && TunnelPortalCount == 0;
            if (BridgeCount != _crossingData.RoadBridges.Count || TunnelPortalCount != _crossingData.RoadTunnels.Count * 2) return false;
            if (BridgeCount + TunnelPortalCount > 0 && _crossingTriangles == 0) return false;
            foreach (var span in _crossingData.RoadBridges)
            {
                var mid = span.Start.Lerp(span.End, 0.5f);
                float sampled = _crossingData.WithBridgeDeck(mid.X, mid.Y, float.NegativeInfinity);
                if (!float.IsFinite(sampled) || sampled + 0.01f < Mathf.Lerp(span.A.Y, span.B.Y, 0.5f)) return false;
            }
            foreach (var span in _crossingData.RoadTunnels)
            {
                var mid = span.Start.Lerp(span.End, 0.5f);
                float expected = Mathf.Lerp(span.A.Y, span.B.Y, 0.5f);
                if (!_crossingData.TryTunnelFloor(mid, expected, out float y) || MathF.Abs(y - expected) > 0.02f) return false;
            }
            return true;
        }
    }
}
