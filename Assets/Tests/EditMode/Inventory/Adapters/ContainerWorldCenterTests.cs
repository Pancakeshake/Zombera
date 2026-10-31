using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     Unity-only coverage for <see cref="ContainerBehaviour.TryResolveWorldCenter" />: the interaction
    ///     pick must follow the body's centre, not the root, because fitted cabinets have pivots at
    ///     opposite ends of the same body.
    /// </summary>
    public sealed class ContainerWorldCenterTests
    {
        private readonly List<GameObject> _objects = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _objects.Count; i++)
            {
                if (_objects[i] != null) Object.DestroyImmediate(_objects[i]);
            }

            _objects.Clear();
        }

        [Test]
        public void ResolveWorldCenter_UsesTheBodyCentre_AtRootHeight()
        {
            var root = CreateRoot("ContainerRoot", new Vector3(10f, 2f, 5f));
            CreateCube(root.transform, new Vector3(10.4f, 2.5f, 5f));

            Assert.IsTrue(ContainerBehaviour.TryResolveWorldCenter(root.transform, out var center));

            Assert.AreEqual(10.4f, center.x, 0.0001f, "x must follow the body");
            Assert.AreEqual(5f, center.z, 0.0001f, "z must follow the body");
            Assert.AreEqual(2f, center.y, 0.0001f, "y must stay at the root's height");
        }

        [Test]
        public void ResolveWorldCenter_FallsBackToTheRoot_WithNoRenderer()
        {
            var root = CreateRoot("EmptyRoot", new Vector3(1f, 2f, 3f));

            var resolved = ContainerBehaviour.TryResolveWorldCenter(root.transform, out var center);

            Assert.IsFalse(resolved, "no active renderer must report false");
            Assert.AreEqual(new Vector3(1f, 2f, 3f), center);
        }

        [Test]
        public void ResolveWorldCenter_NeighbouringRoots_SeparateByTheirBodies()
        {
            var leftRoot = CreateRoot("LeftRoot", new Vector3(5f, 0f, 0f));
            var rightRoot = CreateRoot("RightRoot", new Vector3(5.006f, 0f, 0f));
            var left = leftRoot.transform.position;
            var right = rightRoot.transform.position;
            CreateCube(leftRoot.transform, new Vector3(left.x - 0.4f, 0.5f, 0f));
            CreateCube(rightRoot.transform, new Vector3(right.x + 0.4f, 0.5f, 0f));

            Assert.IsTrue(ContainerBehaviour.TryResolveWorldCenter(leftRoot.transform, out var leftCenter));
            Assert.IsTrue(ContainerBehaviour.TryResolveWorldCenter(rightRoot.transform, out var rightCenter));

            Assert.AreEqual(0.006f, right.x - left.x, 0.0001f, "the roots must almost touch");
            Assert.Greater(Mathf.Abs(rightCenter.x - leftCenter.x), 0.5f,
                "opposite-end pivots put the two bodies more than half a metre apart");
        }

        [Test]
        public void TryResolveWorldCenter_IgnoresAnInactiveRenderer()
        {
            var root = CreateRoot("InactiveBodyRoot", new Vector3(10f, 2f, 5f));
            CreateCube(root.transform, new Vector3(10.4f, 2.5f, 5f));
            var inactive = CreateCube(root.transform, new Vector3(50f, 2.5f, 5f));
            inactive.SetActive(false);

            var resolved = ContainerBehaviour.TryResolveWorldCenter(root.transform, out var center);

            Assert.IsTrue(resolved);
            Assert.AreEqual(10.4f, center.x, 0.0001f, "the inactive body must be ignored");
        }

        private GameObject CreateRoot(string name, Vector3 position)
        {
            var go = new GameObject(name);
            go.transform.position = position;
            _objects.Add(go);
            return go;
        }

        private GameObject CreateCube(Transform parent, Vector3 worldPosition)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = parent.name + "_Body";
            cube.transform.SetParent(parent, true);
            cube.transform.position = worldPosition;
            _objects.Add(cube);
            return cube;
        }
    }
}
