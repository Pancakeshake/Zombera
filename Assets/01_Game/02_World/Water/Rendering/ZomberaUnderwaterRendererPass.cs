using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
// The blit utilities live in a sub-namespace, not in RenderGraphModule itself.
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// The render-graph pass that applies the underwater blend to the camera colour.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A blit rather than a mesh: the effect is a full-screen grade of what was already rendered, so there is nothing
    ///     to rasterise. The pass reads the camera colour, runs the underwater shader over it, and writes it back.
    ///     </para>
    ///     <para>
    ///     The pass holds no state between frames other than the values the feature hands it through
    ///     <see cref="SetFields"/>, which keeps it safe to re-record every frame - which the render graph requires.
    ///     </para>
    /// </remarks>
    public sealed class ZomberaUnderwaterRendererPass : ScriptableRenderPass
    {
        private static readonly int BlitTextureId = Shader.PropertyToID("_BlitTexture");
        private static readonly int TransitionId = Shader.PropertyToID("_Transition");
        private static readonly int WaterlineDepthId = Shader.PropertyToID("_WaterlineDepth");

        /// <summary>Blit shader pass index. The underwater shader has a single pass.</summary>
        private const int BlitPassIndex = 0;

        private Material _material;
        private float _transition;
        private float _waterlineDepthMeters;

        public ZomberaUnderwaterRendererPass(RenderPassEvent passEvent)
        {
            renderPassEvent = passEvent;
        }

        /// <summary>Hands the pass this frame's material and blend values.</summary>
        public void SetFields(Material material, float transition, float waterlineDepthMeters)
        {
            _material = material;
            _transition = Mathf.Clamp01(transition);
            _waterlineDepthMeters = Mathf.Max(0f, waterlineDepthMeters);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (_material == null)
                return;

            var resourceData = frameData.Get<UniversalResourceData>();
            if (resourceData.isActiveTargetBackBuffer)
            {
                // The back buffer cannot be both read and written by one pass, and blitting into it directly is not
                // supported. Skipping is correct: the effect is presentation only, so a build configured this way still
                // renders - just without the underwater grade.
                return;
            }

            var source = resourceData.activeColorTexture;
            var destinationDesc = renderGraph.GetTextureDesc(source);
            destinationDesc.name = "ZomberaUnderwaterColor";
            destinationDesc.clearBuffer = false;
            destinationDesc.msaaSamples = MSAASamples.None;
            destinationDesc.bindTextureMS = false;
            var destination = renderGraph.CreateTexture(destinationDesc);

            _material.SetTexture(BlitTextureId, source);
            _material.SetFloat(TransitionId, _transition);
            _material.SetFloat(WaterlineDepthId, _waterlineDepthMeters);

            // BlitMaterialParameters is a NESTED type on RenderGraphUtils, not a top-level one in the Util namespace.
            var blitParameters = new RenderGraphUtils.BlitMaterialParameters(
                source, destination, _material, BlitPassIndex);
            var builder = renderGraph.AddBlitPass(blitParameters, "Zombera Underwater");
            // The pass must run even though nothing downstream reads the destination explicitly: the camera colour is
            // reassigned below, which the graph cannot always see through.
            builder.AllowPassCulling(false);
            builder.Dispose();

            resourceData.cameraColor = destination;
        }
    }
}
