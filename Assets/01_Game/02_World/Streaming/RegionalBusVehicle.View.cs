using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World
{
    // Build the shuttle footprint shared with the offline stop maps.
    internal sealed partial class RegionalBusVehicle
    {
        private readonly List<Material> _busMaterials = new();
        private readonly List<MeshRenderer> _busRenderers = new();
        private readonly Transform[] _doors = new Transform[2];
        private BoxCollider _bodyCollider;
        private bool _busVisible = true;

        private void BuildBus()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (shader == null)
                return;
            var paint = MakeMaterial(shader, new Color(0.80f, 0.60f, 0.17f));
            var roof = MakeMaterial(shader, new Color(0.94f, 0.87f, 0.66f));
            var glass = MakeMaterial(shader, new Color(0.14f, 0.26f, 0.29f));
            var tire = MakeMaterial(shader, new Color(0.09f, 0.10f, 0.10f));
            const float width = RegionalBusVehicleLayout.WidthMeters;
            const float length = RegionalBusVehicleLayout.LengthMeters;
            Part("Lower body", new Vector3(0f, 0.91f, 0f), new Vector3(width - 0.08f, 1.05f, length), paint);
            Part("Roof", new Vector3(0f, 2.84f, 0f), new Vector3(width, 0.2f, length - 0.12f), roof);
            Part("Windscreen", new Vector3(0f, 2.08f, 4.12f), new Vector3(2.25f, 1.29f, 0.12f), glass);
            Part("Rear window", new Vector3(0f, 2.08f, -4.12f), new Vector3(2.25f, 1.29f, 0.12f), glass);
            for (var side = 0; side < _doors.Length; side++)
                BuildSide(side, paint, glass, tire);
            _bodyCollider = _bus.gameObject.AddComponent<BoxCollider>();
            _bodyCollider.center = new Vector3(0f, 1.6f, 0f);
            _bodyCollider.size = new Vector3(width - 0.08f, 2.5f, length);
            var body = _bus.gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
        }

        private void BuildSide(int index, Material paint, Material glass, Material tire)
        {
            const float door = RegionalBusVehicleLayout.DoorForwardMeters;
            var side = index == 0 ? -1f : 1f;
            var x = side * (RegionalBusVehicleLayout.WidthMeters * 0.5f - 0.045f);
            Part("Side windows", new Vector3(x, 2.08f, -1.43f), new Vector3(0.09f, 1.31f, 5.4f), glass);
            Part("Cab window", new Vector3(x, 2.08f, 3.29f), new Vector3(0.09f, 1.31f, 1.65f), glass);
            _doors[index] = Part("Passenger door", new Vector3(x, 1.72f, door), new Vector3(0.09f, 2.0f, 1.08f), paint);
            Part("Door glazing", new Vector3(x + side * 0.05f, 2.12f, door), new Vector3(0.01f, 0.8f, 0.82f), glass)
                .SetParent(_doors[index], true);
            AddWheel(x, 2.63f, tire);
            AddWheel(x, -2.63f, tire);
        }

        private void AddWheel(float x, float z, Material tire)
        {
            var wheel = Part("Wheel", new Vector3(x * 0.85f, 0.48f, z), new Vector3(0.96f, 0.17f, 0.96f),
                tire, PrimitiveType.Cylinder);
            wheel.localRotation = Quaternion.Euler(0f, 0f, 90f);
        }

        private void UpdateDoors()
        {
            if (_doors[0] == null)
                return;
            var platform = ActiveStop.Platform;
            var door = RegionalBusVehicleLayout.PassengerDoorXZ(_pose, platform);
            var right = new Vector2(_pose.ForwardXZ.y, -_pose.ForwardXZ.x);
            var openIndex = Vector2.Dot(door - _pose.PositionXZ, right) >= 0f ? 1 : 0;
            for (var i = 0; i < _doors.Length; i++)
            {
                var position = _doors[i].localPosition;
                position.z = RegionalBusVehicleLayout.DoorForwardMeters + (CanTransfer && i == openIndex ? -1.1f : 0f);
                _doors[i].localPosition = position;
            }
        }

        private Transform Part(string name, Vector3 center, Vector3 size, Material material,
            PrimitiveType shape = PrimitiveType.Cube)
        {
            var detail = GameObject.CreatePrimitive(shape);
            detail.name = name;
            detail.transform.SetParent(_bus, false);
            detail.transform.localPosition = center;
            detail.transform.localScale = size;
            detail.GetComponent<Collider>().enabled = false;
            var renderer = detail.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            _busRenderers.Add(renderer);
            return detail.transform;
        }

        private Material MakeMaterial(Shader shader, Color color)
        {
            var material = new Material(shader) { color = color };
            _busMaterials.Add(material);
            return material;
        }

        private void SetBusVisible(bool visible)
        {
            if (_busVisible == visible)
                return;
            _busVisible = visible;
            foreach (var renderer in _busRenderers)
                renderer.enabled = visible;
            if (_bodyCollider != null)
                _bodyCollider.enabled = visible;
        }

        private void DisposeBus()
        {
            foreach (var material in _busMaterials)
                Object.Destroy(material);
        }
    }
}
