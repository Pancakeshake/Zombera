using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Zombera.Vfx.Runtime;

namespace Zombera.Tests.Vfx
{
    /// <summary>The 96-slot URP DBuffer decal ring recycles its oldest slot and never grows.</summary>
    public sealed class VfxDecalRingTests
    {
        [Test]
        public void Ring_ReusesOldestSlotAfter96()
        {
            var ring = new DecalRing();
            Assert.AreEqual(96, ring.Capacity);
            for (var i = 0; i < 96; i++)
            {
                Assert.AreEqual(i, ring.Allocate());
            }

            Assert.AreEqual(0, ring.Allocate());
            Assert.AreEqual(96, ring.Count);
        }

        [Test]
        public void DecalMaterial_IsUrpDecalShader()
        {
            var material = VfxSettings.Load().DecalMaterial;
            Assert.IsNotNull(material);
            Assert.AreEqual("Shader Graphs/Decal", material.shader.name);
            Assert.IsTrue(material.shader.isSupported);
            Assert.IsNotNull(material.GetTexture("Base_Map"), "decal atlas not bound; stamps render as solid rectangles");
        }

        [Test]
        public void Pool_KeepsAtMost96ActiveProjectors()
        {
            var root = new GameObject("VfxDecalRingTests");
            try
            {
                var pool = new VfxDecalPool(root.transform, VfxSettings.Load().DecalMaterial);
                for (var i = 0; i < 200; i++)
                {
                    pool.Write(new Vector3(i, 0f, 0f), Vector3.up, 0.4f);
                }

                var projectors = root.GetComponentsInChildren<DecalProjector>(true);
                var active = 0;
                foreach (var projector in projectors)
                {
                    if (projector.gameObject.activeSelf) active++;
                }

                Assert.AreEqual(96, projectors.Length);
                Assert.AreEqual(96, active);
                Assert.AreEqual(new Vector2(0.25f, 0.25f), projectors[5].uvScale);
                Assert.AreEqual(new Vector2(0.25f, 0.25f), projectors[5].uvBias);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Scorch_ScalesWithBlastRadiusAndUsesSootCell()
        {
            var settings = VfxSettings.Load();
            Assert.AreEqual(3f, settings.ScorchSize(6f), 1e-4f, "6 m rocket blast");
            Assert.AreEqual(3f, settings.ScorchSize(60f), 1e-4f, "clamped to the max");
            Assert.AreEqual(0.6f, settings.ScorchSize(0f), 1e-4f, "unknown blast keeps the floor");

            var root = new GameObject("VfxScorchTests");
            try
            {
                var pool = new VfxDecalPool(root.transform, settings.DecalMaterial);
                pool.WriteScorch(Vector3.zero, Vector3.up, 3f);
                pool.Write(Vector3.zero, Vector3.up, 0.4f);
                var projectors = root.GetComponentsInChildren<DecalProjector>(true);
                Assert.AreEqual(new Vector3(3f, 3f, 6f), projectors[0].size);
                Assert.AreEqual(new Vector2(0.75f, 0.75f), projectors[0].uvBias, "soot cell 15");
                Assert.AreEqual(new Vector2(0.25f, 0f), projectors[1].uvBias, "hole cell 1");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
