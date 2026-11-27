using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World
{
    // A double-ended railcar with doors on both sides and no stationary flip at a terminal.
    internal sealed partial class RegionalTrainVehicle
    {
        private readonly List<Material> _trainMaterials = new();
        private readonly List<MeshRenderer> _trainRenderers = new();
        private readonly Transform[] _doors = new Transform[2];
        private BoxCollider _trainCollider;
        private bool _trainVisible = true;

        private void BuildTrain()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (shader == null)
                return;
            var paint = TrainMaterial(shader, new Color(0.24f, 0.47f, 0.44f));
            var roof = TrainMaterial(shader, new Color(0.72f, 0.74f, 0.66f));
            var glass = TrainMaterial(shader, new Color(0.12f, 0.23f, 0.26f));
            var chassis = TrainMaterial(shader, new Color(0.14f, 0.17f, 0.16f));
            const float width = RegionalTrainLayout.WidthMeters;
            const float length = RegionalTrainLayout.LengthMeters;
            TrainPart("Chassis", new Vector3(0f, 0.59f, 0f), new Vector3(width - 0.3f, 0.28f, length - 0.8f), chassis);
            TrainPart("Lower body", new Vector3(0f, 1.21f, 0f), new Vector3(width - 0.05f, 0.69f, length), paint);
            TrainPart("Roof", new Vector3(0f, 3.16f, 0f), new Vector3(width, 0.23f, length - 0.35f), roof);
            for (var i = 0; i < 2; i++)
                BuildTrainSide(i, paint, glass, chassis);
            for (var end = -1; end <= 1; end += 2)
                BuildTrainCab(end, paint, glass);
            _trainCollider = _train.gameObject.AddComponent<BoxCollider>();
            _trainCollider.center = new Vector3(0f, 1.83f, 0f);
            _trainCollider.size = new Vector3(width - 0.05f, 2.6f, length);
            var body = _train.gameObject.AddComponent<Rigidbody>();
            body.useGravity = false;
            body.isKinematic = true;
        }

        private void BuildTrainSide(int index, Material paint, Material glass, Material chassis)
        {
            var sign = index == 0 ? -1f : 1f;
            var x = sign * (RegionalTrainLayout.WidthMeters * 0.5f - 0.05f);
            for (var direction = -1; direction <= 1; direction += 2)
            {
                TrainPart("Passenger windows", new Vector3(x, 2.31f, direction * 2.65f), new Vector3(0.1f, 1.48f, 3.95f), glass);
                AddBogieWheel(sign, direction * 2.4f, chassis);
                AddBogieWheel(sign, direction * 3.45f, chassis);
            }
            _doors[index] = TrainPart("Passenger door", new Vector3(x, 2.12f, 0f), new Vector3(0.13f, 2.06f, 1.26f), paint);
            var doorGlass = TrainPart("Door window", new Vector3(x + sign * 0.08f, 2.45f, 0f), new Vector3(0.03f, 0.74f, 0.83f), glass);
            doorGlass.SetParent(_doors[index], true);
        }

        private void BuildTrainCab(int end, Material paint, Material glass)
        {
            var nose = end * (RegionalTrainLayout.LengthMeters * 0.5f - 0.08f);
            TrainPart("Cab face", new Vector3(0f, 2.15f, nose), new Vector3(2.72f, 1.83f, 0.17f), paint);
            TrainPart("Cab windscreen", new Vector3(0f, 2.47f, nose + end * 0.1f), new Vector3(2.38f, 0.91f, 0.12f), glass);
        }

        private void AddBogieWheel(float side, float station, Material chassis)
        {
            var wheel = TrainPart("Rail wheel", new Vector3(side * 0.82f, 0.31f, station),
                new Vector3(0.62f, 0.17f, 0.62f), chassis, PrimitiveType.Cylinder);
            wheel.localRotation = Quaternion.Euler(0f, 0f, 90f);
        }

        private void UpdateTrainDoors()
        {
            if (_doors[0] == null)
                return;
            var open = Vector3.Dot(ActiveStation.BoardingPosition - _train.position, _train.right) >= 0f ? 1 : 0;
            for (var i = 0; i < _doors.Length; i++)
            {
                var point = _doors[i].localPosition;
                point.z = CanTransfer && i == open ? -1.25f : 0f;
                _doors[i].localPosition = point;
            }
        }

        private Transform TrainPart(string label, Vector3 center, Vector3 size, Material material,
            PrimitiveType kind = PrimitiveType.Cube)
        {
            var part = GameObject.CreatePrimitive(kind);
            part.name = label;
            part.transform.SetParent(_train, false);
            part.transform.localPosition = center;
            part.transform.localScale = size;
            part.GetComponent<Collider>().enabled = false;
            var paint = part.GetComponent<MeshRenderer>();
            paint.sharedMaterial = material;
            _trainRenderers.Add(paint);
            return part.transform;
        }

        private Material TrainMaterial(Shader shader, Color color)
        {
            var material = new Material(shader) { color = color };
            _trainMaterials.Add(material);
            return material;
        }

        private void SetTrainVisible(bool visible)
        {
            if (_trainVisible == visible)
                return;
            _trainVisible = visible;
            foreach (var renderer in _trainRenderers)
                renderer.enabled = visible;
            if (_trainCollider != null)
                _trainCollider.enabled = visible;
        }

        private void DisposeTrainView()
        {
            foreach (var material in _trainMaterials)
                Object.Destroy(material);
        }
    }
}
