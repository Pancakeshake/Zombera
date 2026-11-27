using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World
{
    // Procedural passenger launch built from the plan outline used in offline review.
    internal sealed partial class RegionalFerryBoat
    {
        private readonly List<Material> _launchMaterials = new();
        private Mesh _launchMesh;
        private GameObject _gangway;
        private static Shader LaunchShader => Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        private void BuildLaunch()
        {
            var shader = LaunchShader;
            if (shader == null)
                return;
            var hull = MaterialFor(shader, "Hull blue", new Color(0.10f, 0.32f, 0.40f));
            var metal = MaterialFor(shader, "Marine steel", new Color(0.79f, 0.79f, 0.70f));
            var deck = MaterialFor(shader, "Deck boards", new Color(0.47f, 0.36f, 0.24f));
            var glass = MaterialFor(shader, "Pilothouse glass", new Color(0.13f, 0.26f, 0.30f));
            var stripe = MaterialFor(shader, "Safety stripe", new Color(0.86f, 0.57f, 0.19f));
            BuildHull(hull, deck);
            AddBox("Wheelhouse", new Vector3(0f, 1.57f, 1.10f), new Vector3(2.10f, 1.64f, 1.95f), metal);
            AddBox("Wheelhouse roof", new Vector3(0f, 2.48f, 1.10f), new Vector3(2.32f, 0.19f, 2.16f), metal);
            AddBox("Forward window", new Vector3(0f, 1.92f, 2.083f), new Vector3(1.80f, 0.63f, 0.08f), glass);
            AddBox("Port window", new Vector3(-1.05f, 1.92f, 1.14f), new Vector3(0.08f, 0.63f, 1.45f), glass);
            AddBox("Starboard window", new Vector3(1.05f, 1.92f, 1.14f), new Vector3(0.08f, 0.63f, 1.45f), glass);
            AddBox("Mast", new Vector3(0.62f, 2.77f, 1.60f), new Vector3(0.10f, 0.72f, 0.10f), metal);
            AddDeckRails(metal, stripe);
            _gangway = AddBox("Stern gangway", new Vector3(0f, 0.70f, -3.99f),
                new Vector3(1.22f, 0.10f, 1.26f), metal);
            _gangway.GetComponent<Collider>().enabled = true;
        }

        private void BuildHull(Material hull, Material deck)
        {
            var outline = RegionalFerryBoatLayout.HullOutline;
            var count = outline.Count;
            var level = RegionalFerryBoatLayout.DeckAboveWaterMeters;
            var vertices = new Vector3[count * 2];
            var walls = new List<int>(count * 6);
            var surface = new List<int>((count - 2) * 3);
            for (var i = 0; i < count; i++)
            {
                var point = outline[i];
                vertices[i] = new Vector3(point.x * 0.70f, -0.48f, point.y * 0.89f);
                vertices[i + count] = new Vector3(point.x, level, point.y);
                var next = (i + 1) % count;
                walls.AddRange(new[] { i, next, next + count, i, next + count, i + count });
                if (i > 0 && i < count - 1)
                    surface.AddRange(new[] { count, i + count, i + 1 + count });
            }
            _launchMesh = new Mesh { name = "Passenger launch hull", vertices = vertices, subMeshCount = 2 };
            _launchMesh.SetTriangles(walls, 0);
            _launchMesh.SetTriangles(surface, 1);
            _launchMesh.RecalculateNormals();
            _hull.gameObject.AddComponent<MeshFilter>().sharedMesh = _launchMesh;
            _hull.gameObject.AddComponent<MeshRenderer>().sharedMaterials = new[] { hull, deck };
            var collider = _hull.gameObject.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, 0.55f, 0f);
            collider.size = new Vector3(2.8f, 0.40f, 6.9f);
            var motion = _hull.gameObject.AddComponent<Rigidbody>();
            motion.isKinematic = true;
            motion.useGravity = false;
        }

        private void AddDeckRails(Material steel, Material stripe)
        {
            foreach (var side in new[] { -1f, 1f })
            {
                for (var i = 0; i < 3; i++)
                    AddBox("Rail post", new Vector3(side * 1.32f, 1.13f, -3.1f + 1.25f * i),
                        new Vector3(0.09f, 0.77f, 0.09f), steel);
                AddBox("Deck rail", new Vector3(side * 1.32f, 1.50f, -1.85f),
                    new Vector3(0.08f, 0.09f, 2.62f), steel);
                AddBox("Stern threshold", new Vector3(side * 1.06f, 0.78f, -3.47f),
                    new Vector3(0.72f, 0.055f, 0.18f), stripe);
            }
        }

        private Material MaterialFor(Shader shader, string name, Color color)
        {
            var material = new Material(shader) { name = name, color = color };
            _launchMaterials.Add(material);
            return material;
        }

        private GameObject AddBox(string name, Vector3 center, Vector3 size, Material material)
        {
            var detail = GameObject.CreatePrimitive(PrimitiveType.Cube);
            detail.name = name;
            detail.transform.SetParent(_hull, false);
            detail.transform.localPosition = center;
            detail.transform.localScale = size;
            detail.GetComponent<Collider>().enabled = false;
            detail.GetComponent<MeshRenderer>().sharedMaterial = material;
            return detail;
        }

        private void DisposeLaunch()
        {
            foreach (var material in _launchMaterials)
                Object.Destroy(material);
            if (_launchMesh != null)
                Object.Destroy(_launchMesh);
        }
    }
}
