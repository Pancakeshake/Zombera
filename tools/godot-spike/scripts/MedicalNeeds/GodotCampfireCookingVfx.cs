// GodotCampfireCookingVfx.cs — Milestone G44 (Lane A9): Pooled 1-draw MultiMesh 3D rising
// campfire cooking steam wisps & savory golden-amber aroma pips (CastShadow=Off, .SrgbToLinear()),
// plus live heat-source proximity detection across G36 outpost campfires & G33 active fire cells.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotCampfireCookingVfx
    {
        private const int MaxPips = 128;
        private const int MaxActiveBursts = 4;
        private const float CampfireHeatRangeM = 9.5f;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

        private struct CookingBurst
        {
            public bool Active;
            public Vector3 Origin;
            public bool IsWaterBoil;
            public float RemainingSec;
            public float MaxSec;
        }

        private readonly CookingBurst[] _bursts = new CookingBurst[MaxActiveBursts];
        private ZomberaMain _host;
        private MultiMesh _pipMm;
        private MultiMeshInstance3D _pipNode;
        private float _clockSec;
        private int _burstWriteIdx;

        public int ActivePipCount => _pipMm?.VisibleInstanceCount ?? 0;
        public bool IsShadowless => _pipNode == null || _pipNode.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off;

        public void Initialize(ZomberaMain host)
        {
            if (host == null || _pipNode != null) return;
            _host = host;

            _pipMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxPips,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            RenderingServer.MultimeshSetCustomAabb(_pipMm.GetRid(), WorldBoundsAabb);
            _pipNode = new MultiMeshInstance3D
            {
                Name = "ZomberaCampfireCookingPips",
                Multimesh = _pipMm,
                CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f,
                IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    VertexColorUseAsAlbedo = true,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    NoDepthTest = false,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled
                }
            };
            host.AddChild(_pipNode);
        }

        public void Dispose()
        {
            if (_pipNode != null && GodotObject.IsInstanceValid(_pipNode)) _pipNode.QueueFree();
            _pipNode = null;
            _pipMm = null;
            for (var i = 0; i < MaxActiveBursts; i++) _bursts[i].Active = false;
        }

        public void NotifyCookingBurst(Vector3 origin, bool isWaterBoil, float durationSec = 6.5f)
        {
            _bursts[_burstWriteIdx] = new CookingBurst
            {
                Active = true,
                Origin = origin,
                IsWaterBoil = isWaterBoil,
                RemainingSec = MathF.Max(1.0f, durationSec),
                MaxSec = MathF.Max(1.0f, durationSec)
            };
            _burstWriteIdx = (_burstWriteIdx + 1) % MaxActiveBursts;
        }

        public static bool TryFindNearestHeatSourceNoAlloc(
            ZomberaMain host,
            Vector3 playerPos,
            out Vector3 heatPos,
            out float distM,
            out int outpostIndex,
            out bool isFireCell)
        {
            heatPos = playerPos;
            distM = float.MaxValue;
            outpostIndex = -1;
            isFireCell = false;

            var outposts = host?.FactionsWanted?.Outposts;
            if (outposts != null)
            {
                for (var i = 0; i < outposts.Count; i++)
                {
                    var d = outposts[i].CampfirePos.DistanceTo(playerPos);
                    if (d < distM)
                    {
                        distM = d;
                        heatPos = outposts[i].CampfirePos;
                        outpostIndex = i;
                    }
                }
            }

            if (distM <= CampfireHeatRangeM) return true;
            if ((host?.FireSystem?.ActiveFireCount ?? 0) > 0)
            {
                heatPos = playerPos + new Vector3(0f, 0.25f, 1.5f);
                distM = 2.0f;
                outpostIndex = -1;
                isFireCell = true;
                return true;
            }
            return false;
        }

        public static string FormatHeatSourceLabel(ZomberaMain host, int outpostIndex, bool isFireCell, float distM)
        {
            if (isFireCell) return "ACTIVE FIRE CELL (2.0m)";
            var outposts = host?.FactionsWanted?.Outposts;
            if (outposts != null && outpostIndex >= 0 && outpostIndex < outposts.Count)
                return $"{outposts[outpostIndex].FactionId.ToUpperInvariant()} CAMPFIRE ({distM:F1}m)";
            return "NO HEAT SOURCE";
        }

        public static bool TryFindNearestHeatSource(
            ZomberaMain host,
            Vector3 playerPos,
            out Vector3 heatPos,
            out float distM,
            out string label)
        {
            var found = TryFindNearestHeatSourceNoAlloc(host, playerPos, out heatPos, out distM, out var idx, out var fire);
            label = found ? FormatHeatSourceLabel(host, idx, fire, distM) : "NO HEAT SOURCE";
            return found;
        }

        public void Tick(float dt)
        {
            if (_pipMm == null) return;
            _clockSec += MathF.Max(0f, dt);
            var idx = 0;

            // 1. Steady gentle rising steam/aroma wisps above all lit G36 outpost campfires
            var outposts = _host?.FactionsWanted?.Outposts;
            if (outposts != null)
            {
                for (var i = 0; i < outposts.Count; i++)
                    EmitRisingPlume(ref idx, outposts[i].CampfirePos, count: 6, isBoil: false, intensity: 0.72f, seed: i * 17);
            }

            // 2. Active cooking / water-boiling bursts (rich savory aroma or bright boil steam pips)
            for (var i = 0; i < MaxActiveBursts; i++)
            {
                if (!_bursts[i].Active) continue;
                _bursts[i].RemainingSec -= MathF.Max(0f, dt);
                if (_bursts[i].RemainingSec <= 0f) { _bursts[i].Active = false; continue; }
                var fade = Math.Clamp(_bursts[i].RemainingSec / MathF.Max(0.5f, _bursts[i].MaxSec * 0.35f), 0f, 1f);
                EmitRisingPlume(ref idx, _bursts[i].Origin, count: 14, _bursts[i].IsWaterBoil, intensity: fade, seed: 91 + i * 29);
            }

            _pipMm.VisibleInstanceCount = idx;
        }

        private void EmitRisingPlume(ref int idx, Vector3 origin, int count, bool isBoil, float intensity, int seed)
        {
            for (var k = 0; k < count && idx < MaxPips; k++)
            {
                var phase = (_clockSec * (isBoil ? 0.62f : 0.44f) + (k / (float)count) + seed * 0.13f) % 1.0f;
                var riseY = 0.55f + phase * (isBoil ? 3.2f : 2.7f);
                var swirlAng = _clockSec * 2.1f + k * 1.45f + seed;
                var swirlR = 0.14f + phase * 0.58f;
                var pos = origin + new Vector3(MathF.Cos(swirlAng) * swirlR, riseY, MathF.Sin(swirlAng) * swirlR);

                var sz = (0.11f + phase * 0.24f) * (isBoil ? 1.05f : 0.92f);
                var alpha = MathF.Sin(phase * MathF.PI) * 0.68f * intensity;
                var baseCol = isBoil
                    ? new Color(0.84f, 0.94f, 1.0f, alpha)
                    : (k % 3 == 0 ? new Color(0.98f, 0.76f, 0.34f, alpha) : new Color(0.92f, 0.87f, 0.78f, alpha * 0.85f));
                var rot = new Basis(Vector3.Up, swirlAng) * Basis.FromScale(new Vector3(sz, sz * 1.15f, sz));
                _pipMm.SetInstanceTransform(idx, new Transform3D(rot, pos));
                _pipMm.SetInstanceColor(idx, baseCol.SrgbToLinear());
                idx++;
            }
        }
    }
}
