#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    // PlaceDeck stretches the 10 m deck by L/10, so a socket span error far from the origin becomes the abutment miss.
    public sealed class InfrastructureKitSocketsPrecisionTests
    {
        [Test]
        public void MidSocketSpanIsExactFarFromOrigin()
        {
            var mesh = new Mesh { vertices = new[] { new Vector3(-7.28f, -0.55f, -10f), new Vector3(7.28f, 1.15f, 0f), Vector3.zero }, triangles = new[] { 0, 1, 2 } };
            var deck = new GameObject("Deck");
            try
            {
                deck.AddComponent<MeshFilter>().sharedMesh = mesh;
                deck.transform.SetPositionAndRotation(new Vector3(9779.9f, 101.85f, 4212.1f), Quaternion.LookRotation(new Vector3(-21.2f, 0.5f, 21.2f)));
                InfrastructureKitSockets.EnsureMidSockets(deck);
                var span = deck.transform.Find(InfrastructureKitSockets.SocketEnd).localPosition.z - deck.transform.Find(InfrastructureKitSockets.SocketStart).localPosition.z;
                Assert.That(span, Is.EqualTo(10f).Within(1e-5f), "a 600 m deck misses its abutment by (span - 10) * 60");
            }
            finally
            {
                Object.DestroyImmediate(deck);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
#endif
