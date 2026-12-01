using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public struct UtilitiesSelfTestResult
    {
        public bool Pass;
        public int PowerNodes;
        public bool SolarOk, CropHarvestOk, RainWaterOk, ShutoffOk;
    }

    // G38: pooled batched 3D power grid + multi-stage farming + Day-X city utility shutoffs. Zero GPU, zero GC in Tick.
    public sealed class GodotPowerAndFarmingSystem
    {
        readonly List<PowerNode> _nodes = new();
        readonly List<PowerWire> _wires = new();
        readonly List<CropPlot> _crops = new();
        readonly UtilityState _state = new();

        Node3D _root;
        MultiMesh _nodeMM, _wireMM, _soilMM, _cropMM, _ledMM;
        bool _dirty;
        float _lastSimHours = -1f;

        const int WireSegs = 4; // sag segments per wire span

        public UtilityState Grid => _state;
        public event Action<bool, bool> UtilityShutoff; // (powerActive, waterActive) on Day-X transition

        public void Initialize(Node3D parent, Vector3 origin)
        {
            _root = new Node3D { Name = "G38Utilities" };
            parent.AddChild(_root);
            _nodeMM = CreatePool("Power", new BoxMesh { Size = new Vector3(1f, 1.4f, 1f) }, 64);
            _wireMM = CreatePool("Wires", new BoxMesh { Size = Vector3.One }, 256);
            _soilMM = CreatePool("Soil", new BoxMesh { Size = new Vector3(1.4f, 0.1f, 1.4f) }, 64);
            _cropMM = CreatePool("Crops", new BoxMesh { Size = new Vector3(0.6f, 0.8f, 0.6f) }, 64);
    _ledMM = CreatePool("Status", new BoxMesh { Size = new Vector3(0.22f, 0.22f, 0.22f) }, 64);

            _nodes.Add(new PowerNode { Kind = PowerNodeKind.Generator, Pos = origin, Fuel = 100f, Capacity = 6f });
            _nodes.Add(new PowerNode { Kind = PowerNodeKind.SolarPanel, Pos = origin + new Vector3(3f, 0f, 0f), Capacity = 3f });
            _nodes.Add(new PowerNode { Kind = PowerNodeKind.BatteryBank, Pos = origin + new Vector3(6f, 0f, 0f), Capacity = 4f });
            _nodes.Add(new PowerNode { Kind = PowerNodeKind.Floodlight, Pos = origin + new Vector3(9f, 0f, 0f), Capacity = 1f });
            for (int i = 0; i < 3; i++) _wires.Add(new PowerWire { From = i, To = i + 1 });
            for (int i = 0; i < 6; i++)
                _crops.Add(new CropPlot { Kind = (CropKind)(i % 4), Pos = origin + new Vector3(i * 1.8f, 0f, 4f), Hydration = 0.6f });
            _dirty = true;
        }

        MultiMesh CreatePool(string name, Mesh mesh, int capacity)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
                Mesh = mesh,
            };
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.85f };
            _root.AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            return mm;
        }

        public void Tick(float dt, float simHours, int day, WeatherPreset weather)
        {
            if (_root == null) return;
            float dtHours = _lastSimHours < 0f ? 0f : simHours - _lastSimHours;
            if (dtHours < 0f) dtHours += 24f; // midnight wrap
            _lastSimHours = simHours;

            ApplyShutoff(_state, day, UtilityShutoff);
            bool generation = false;
            foreach (var n in _nodes)
            {
                AdvanceNode(n, dtHours, simHours, weather);
                generation |= n.Output > 0f;
            }
            bool grid = _state.PowerGridActive && generation;
            foreach (var n in _nodes)
                if (n.Kind >= PowerNodeKind.Floodlight) n.Powered = grid; // consumers follow the grid

            foreach (var c in _crops)
            {
                var before = c.Stage;
                AdvanceCrop(c, dtHours, _state.WaterGridActive, weather);
                if (c.Stage != before) _dirty = true;
            }
            if (_dirty) RebuildVisuals();
        }

        static void ApplyShutoff(UtilityState s, int day, Action<bool, bool> onChange)
        {
            bool p = s.PowerGridActive, w = s.WaterGridActive;
            if (day >= UtilityState.PowerShutoffDay) s.PowerGridActive = false;
            if (day >= UtilityState.WaterShutoffDay) s.WaterGridActive = false;
            if ((p != s.PowerGridActive || w != s.WaterGridActive))
                onChange?.Invoke(s.PowerGridActive, s.WaterGridActive);
        }

        static void AdvanceNode(PowerNode n, float dtHours, float simHours, WeatherPreset weather)
        {
            switch (n.Kind)
            {
                case PowerNodeKind.SolarPanel:
                    n.Output = n.Capacity * UtilitiesTuning.SolarFactor(simHours, weather);
                    n.Powered = n.Output > 0f;
                    break;
                case PowerNodeKind.Generator:
                    n.Fuel = Mathf.Max(0f, n.Fuel - UtilitiesTuning.GeneratorBurnPerHour * dtHours);
                    n.Powered = n.Fuel > 0f;
                    n.Output = n.Powered ? n.Capacity : 0f;
                    break;
                default:
                    n.Output = 0f; // battery/consumers: powered set from grid in Tick
                    break;
            }
        }

        // waterOn: false after the Day-X water shutoff disables mains auto-top-up; rain still waters.
        static void AdvanceCrop(CropPlot c, float dtHours, bool waterOn, WeatherPreset weather)
        {
            if (weather == WeatherPreset.Storm) c.Hydration = 1f; // rain auto-watering
            else c.Hydration = Mathf.Max(0f, c.Hydration - UtilitiesTuning.HydrationDrainPerHour * dtHours);
            if (c.Hydration > 0f && c.Growth < 1f)
                c.Growth = Mathf.Min(1f, c.Growth + UtilitiesTuning.CropGrowthPerHour * dtHours);
            c.Stage = UtilitiesTuning.StageFor(c.Growth, c.Hydration);
        }

        // ----- Player APIs -----
        public int PlaceGenerator(Vector3 pos)
        {
            _nodes.Add(new PowerNode { Kind = PowerNodeKind.Generator, Pos = pos, Fuel = 100f, Capacity = 6f });
            _dirty = true;
            return _nodes.Count - 1;
        }

        public void RefuelGenerator(int index, float liters)
        {
            if (index >= 0 && index < _nodes.Count) _nodes[index].Fuel = Mathf.Clamp(_nodes[index].Fuel + liters, 0f, 100f);
        }

        public int PlantCrop(CropKind kind, Vector3 pos)
        {
            _crops.Add(new CropPlot { Kind = kind, Pos = pos, Hydration = 0.5f });
            _dirty = true;
            return _crops.Count - 1;
        }

        public void WaterCrop(int index)
        {
            if (index >= 0 && index < _crops.Count) _crops[index].Hydration = 1f;
        }

        public int HarvestCrop(int index)
        {
            if (index < 0 || index >= _crops.Count) return 0;
            var c = _crops[index];
            int yield = UtilitiesTuning.HarvestYield(c);
            if (yield > 0) { c.Growth = 0f; c.Stage = CropStage.Seed; _dirty = true; }
            return yield;
        }

        static Color StatusColor(PowerNode n)
        {
            if (!n.Powered) return new Color(0.9f, 0.1f, 0.08f);
            if (n.Kind == PowerNodeKind.Generator && n.Fuel < UtilitiesTuning.GeneratorBurnPerHour * 4f) return new Color(0.95f, 0.65f, 0.08f);
            return new Color(0.1f, 0.9f, 0.2f);
        }

        void RebuildVisuals()
        {
            _dirty = false;
            for (int i = 0; i < _nodes.Count; i++)
            {
                var tilt = _nodes[i].Kind == PowerNodeKind.SolarPanel ? Basis.Identity.Rotated(Vector3.Right, -0.6f) : Basis.Identity;
                _nodeMM.SetInstanceTransform(i, new Transform3D(tilt, _nodes[i].Pos + new Vector3(0f, 0.7f, 0f)));
                _nodeMM.SetInstanceColor(i, UtilitiesTuning.PowerColor(_nodes[i].Kind).SrgbToLinear());
                _ledMM.SetInstanceTransform(i, new Transform3D(Basis.Identity, _nodes[i].Pos + new Vector3(0f, 1.55f, 0f)));
                _ledMM.SetInstanceColor(i, StatusColor(_nodes[i]).SrgbToLinear());
            }
            _nodeMM.VisibleInstanceCount = _nodes.Count;
            _ledMM.VisibleInstanceCount = _nodes.Count;

            int w = 0;
            foreach (var wire in _wires)
            {
                var a = _nodes[wire.From].Pos + new Vector3(0f, 1.4f, 0f);
                var b = _nodes[wire.To].Pos + new Vector3(0f, 1.4f, 0f);
                for (int k = 0; k < WireSegs && w < 256; k++, w++)
                {
                    _wireMM.SetInstanceTransform(w, SegTransform(SagPoint(a, b, k), SagPoint(a, b, k + 1)));
                    _wireMM.SetInstanceColor(w, new Color(0.08f, 0.08f, 0.09f).SrgbToLinear());
                }
            }
            _wireMM.VisibleInstanceCount = w;

            for (int i = 0; i < _crops.Count; i++)
            {
                _soilMM.SetInstanceTransform(i, new Transform3D(Basis.Identity, _crops[i].Pos));
                _soilMM.SetInstanceColor(i, new Color(0.3f, 0.22f, 0.13f).Lerp(new Color(0.11f, 0.08f, 0.05f), Mathf.Clamp(_crops[i].Hydration, 0f, 1f)).SrgbToLinear());
                var grow = Mathf.Clamp((float)(int)_crops[i].Stage / (int)CropStage.Mature, 0.12f, 1f);
                _cropMM.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(new Vector3(1f, grow, 1f)), _crops[i].Pos + new Vector3(0f, 0.45f * grow, 0f)));
                _cropMM.SetInstanceColor(i, UtilitiesTuning.CropColor(_crops[i].Stage).SrgbToLinear());
            }
            _soilMM.VisibleInstanceCount = _crops.Count;
            _cropMM.VisibleInstanceCount = _crops.Count;
        }

        static Vector3 SagPoint(Vector3 a, Vector3 b, int seg)
        {
            float t = seg / (float)WireSegs;
            return a.Lerp(b, t) - new Vector3(0f, 0.6f * 4f * t * (1f - t), 0f); // parabolic droop
        }

        static Transform3D SegTransform(Vector3 a, Vector3 b)
        {
            var diff = b - a;
            float len = Mathf.Max(0.1f, diff.Length());
            var dir = diff / len;
            var up = Mathf.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up;
            var right = up.Cross(dir).Normalized();
            var orthoUp = dir.Cross(right).Normalized();
            return new Transform3D(new Basis(right * 0.05f, orthoUp * 0.05f, dir * len), (a + b) * 0.5f);
        }

        public UtilitiesSelfTestResult RunHeadlessSelfTest()
        {
            var r = new UtilitiesSelfTestResult { PowerNodes = 4 };

            var gen = new PowerNode { Kind = PowerNodeKind.Generator, Fuel = 50f, Capacity = 5f };
            AdvanceNode(gen, 1f, 12f, WeatherPreset.Clear);
            bool powerOk = gen.Fuel < 50f && gen.Powered;

            var sun = new PowerNode { Kind = PowerNodeKind.SolarPanel, Capacity = 3f };
            AdvanceNode(sun, 0f, 12f, WeatherPreset.Clear); float midday = sun.Output;
            AdvanceNode(sun, 0f, 0f, WeatherPreset.Clear); float night = sun.Output;
            r.SolarOk = midday > 0f && night <= 0f;

            var crop = new CropPlot { Kind = CropKind.Wheat, Hydration = 1f };
            for (int h = 0; h < 40; h++) AdvanceCrop(crop, 1f, true, WeatherPreset.Clear);
            r.CropHarvestOk = crop.Stage == CropStage.Mature && UtilitiesTuning.HarvestYield(crop) > 0;

            var dry = new CropPlot { Kind = CropKind.Herbs, Hydration = 0.1f };
            AdvanceCrop(dry, 1f, false, WeatherPreset.Storm);
            r.RainWaterOk = dry.Hydration > 0.1f;

            var st = new UtilityState();
            ApplyShutoff(st, UtilityState.PowerShutoffDay, null);
            r.ShutoffOk = !st.PowerGridActive && !st.WaterGridActive;

            r.Pass = powerOk && r.SolarOk && r.CropHarvestOk && r.RainWaterOk && r.ShutoffOk;
            return r;
        }

        public void Dispose()
        {
            if (GodotObject.IsInstanceValid(_root)) _root.QueueFree();
            _root = null;
        }
    }
}
