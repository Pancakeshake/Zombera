#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.Visibility;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Unity-bound gate application: the cached renderer/animator cache hides without deactivating the
    ///     instance, restores the animator's prior culling mode, and the pool release forgets the id.
    ///     Not compiled offline (the view is a Unity-side class).
    /// </summary>
    [TestFixture]
    public sealed class AgentVisualViewTests
    {
        [Test]
        public void SetHidden_TogglesRenderersAndAnimator_RestoresOnShow()
        {
            var root = new GameObject("AgentVisualView_SetHidden");
            try
            {
                var renderer = root.AddComponent<MeshRenderer>();
                var animator = root.AddComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                var view = new AgentVisualView(root);

                view.SetHidden(true);

                Assert.IsTrue(renderer.forceRenderingOff);
                Assert.AreEqual(AnimatorCullingMode.CullCompletely, animator.cullingMode);

                view.SetHidden(false);

                Assert.IsFalse(renderer.forceRenderingOff);
                Assert.AreEqual(AnimatorCullingMode.CullUpdateTransforms, animator.cullingMode);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Release_ShowsAHiddenInstance_AndForgetsTheAgentId()
        {
            var root = new GameObject("AgentVisualView_Release");
            try
            {
                var renderer = root.AddComponent<MeshRenderer>();
                var view = new AgentVisualView(root);
                var gate = new RecordingGate();

                view.SetHidden(true);
                view.Release(gate, AgentVisualKind.Rider, 7);

                Assert.IsFalse(renderer.forceRenderingOff);
                Assert.AreEqual(1, gate.ForgetCount);
                Assert.AreEqual(AgentVisualKind.Rider, gate.LastKind);
                Assert.AreEqual(7, gate.LastId);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Refresh_CachesARendererAddedAfterTheFirstBind()
        {
            var root = new GameObject("AgentVisualView_Refresh");
            try
            {
                var view = new AgentVisualView(root);
                var child = new GameObject("Body");
                child.transform.SetParent(root.transform, false);
                var renderer = child.AddComponent<MeshRenderer>();

                view.Refresh();
                view.SetHidden(true);

                Assert.IsTrue(renderer.forceRenderingOff, "a body built after bind must join the cache");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private sealed class RecordingGate : IAgentVisualGate
        {
            public int ForgetCount;
            public AgentVisualKind LastKind;
            public int LastId;

            public bool IsVisible(AgentVisualKind kind, int agentId, Vector3 worldPos) => true;

            public void Forget(AgentVisualKind kind, int agentId)
            {
                ForgetCount++;
                LastKind = kind;
                LastId = agentId;
            }
        }
    }
}
#endif
