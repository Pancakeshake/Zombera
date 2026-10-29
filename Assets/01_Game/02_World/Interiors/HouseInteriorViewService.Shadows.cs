// Shadow half of HouseInteriorViewService. Kept in its own partial so the host file stays under the 500-line
// rule: the cutaway hides the shell visually but must keep the house blocking direct sun, so the roof chunk,
// upper storeys and focus-storey ceilings stay in the shadow pass while the visible walls cast two-sided.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.Interiors;
using Zombera.World.City.Interiors;

namespace Zombera.World.Interiors
{
    public sealed partial class HouseInteriorViewService
    {
        /// <summary>One shell renderer's pre-cutaway state, so leaving the house restores exactly what was there.</summary>
        private readonly struct ShellRendererState
        {
            public readonly Renderer Renderer;
            public readonly bool ForceRenderingOff;
            public readonly ShadowCastingMode ShadowMode;

            public ShellRendererState(Renderer renderer)
            {
                Renderer = renderer;
                ForceRenderingOff = renderer.forceRenderingOff;
                ShadowMode = renderer.shadowCastingMode;
            }
        }

        private readonly List<ShellRendererState> _shellRenderers = new(8);

        private void HideShell(int houseId, int storey)
        {
            RestoreShell();
            if (!HouseIdentity.TryGetHouse(houseId, out var identity)) return;

            ResolveShellCoverage(houseId, storey, out var hasRoofChunk, out var hasCeiling);
            Debug.Log("[HouseInteriorViewService] cutaway shadows house=" + houseId +
                      " storey=" + storey +
                      " roofChunk=" + hasRoofChunk +
                      " ceiling=" + hasCeiling +
                      " shellCasts=" + !HouseShadowPolicy.ShellMayStopCasting(hasRoofChunk, hasCeiling), this);

            identity.GetComponentsInChildren(true, _scanBuffer);
            for (var i = 0; i < _scanBuffer.Count; i++)
            {
                var renderer = _scanBuffer[i];
                if (renderer == null) continue;

                _shellRenderers.Add(new ShellRendererState(renderer));
                ApplyRendererMode(renderer,
                    HouseShadowPolicy.ProxyMode(renderer.name, hasRoofChunk, hasCeiling));
            }

            _shellHouseId = houseId;
        }

        /// <summary>
        ///     A roof chunk and the focus storey's ceilings are what replace the proxy shell as the sun block.
        ///     Resolve both from the plan prefabs before any renderer is touched.
        /// </summary>
        private void ResolveShellCoverage(int houseId, int storey, out bool hasRoofChunk, out bool hasCeiling)
        {
            hasRoofChunk = false;
            hasCeiling = false;
            if (!TryGetPlan(houseId, out var plan, out _)) return;

            hasRoofChunk = PrefabHasRenderer(plan.RoofChunk);
            var chunks = plan.StoreyChunks;
            if (storey < 0 || storey >= chunks.Count) return;

            hasCeiling = PrefabHasCeiling(chunks[storey]);
        }

        private bool PrefabHasRenderer(GameObject prefab)
        {
            if (prefab == null) return false;

            _scanBuffer.Clear();
            prefab.GetComponentsInChildren(true, _scanBuffer);
            return _scanBuffer.Count > 0;
        }

        private bool PrefabHasCeiling(GameObject prefab)
        {
            if (prefab == null) return false;

            _scanBuffer.Clear();
            prefab.GetComponentsInChildren(true, _scanBuffer);
            for (var i = 0; i < _scanBuffer.Count; i++)
            {
                var renderer = _scanBuffer[i];
                if (renderer == null) continue;
                if (HouseCeilingClassifier.IsCeiling(BuildChunkPath(renderer.transform, prefab.transform)))
                    return true;
            }

            return false;
        }

        private void RestoreShell()
        {
            for (var i = 0; i < _shellRenderers.Count; i++)
            {
                var state = _shellRenderers[i];
                if (state.Renderer == null) continue;

                state.Renderer.forceRenderingOff = state.ForceRenderingOff;
                state.Renderer.shadowCastingMode = state.ShadowMode;
            }

            _shellRenderers.Clear();
            _shellHouseId = 0;
        }

        /// <summary>
        ///     The roof chunk is never drawn, but it must be loaded while focused so the house still blocks the
        ///     sun from above. Storeys beyond the controller's neighbour window stay unloaded.
        /// </summary>
        private HouseChunkRender EffectiveChunkState(int index)
        {
            if (index == _controller.StoreyCount) return HouseChunkRender.ShadowsOnly;
            return _controller.ChunkRenderAt(index);
        }

        private void ApplyChunkState(GameObject instance, HouseChunkRender state, int chunkIndex)
        {
            var plan = GetRendererPlan(instance);
            RecordHiddenChunkColliders(plan, instance, state);
            if (state == HouseChunkRender.Visible)
            {
                ApplyVisible(plan);
                return;
            }

            var mode = HouseShadowPolicy.HiddenChunkMode(
                chunkIndex, _controller.Storey, chunkIndex == _controller.StoreyCount);
            for (var i = 0; i < plan.Renderers.Length; i++)
                ApplyRendererMode(plan.Renderers[i], mode);
        }

        /// <summary>
        ///     The focus storey keeps its walls and floor but loses its ceiling: otherwise a single-storey
        ///     house (or the top storey) draws its cap over the cutaway and reads as a flat slab. The ceiling
        ///     stays a shadow caster, and the walls cast from both faces so a wall lit from behind still blocks.
        /// </summary>
        private static void ApplyVisible(RendererPlan plan)
        {
            for (var i = 0; i < plan.Renderers.Length; i++)
            {
                var mode = HouseShadowPolicy.FocusPieceMode(plan.Ceilings[i], plan.Walls[i]);
                ApplyRendererMode(plan.Renderers[i], mode);
            }
        }

        private static void ApplyRendererMode(Renderer renderer, HouseRendererMode mode)
        {
            if (renderer == null) return;

            switch (mode)
            {
                case HouseRendererMode.RenderersOff:
                    renderer.forceRenderingOff = true;
                    break;
                case HouseRendererMode.ShadowsOnly:
                    renderer.forceRenderingOff = false;
                    renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                    break;
                case HouseRendererMode.TwoSided:
                    renderer.forceRenderingOff = false;
                    renderer.shadowCastingMode = ShadowCastingMode.TwoSided;
                    break;
                default:
                    renderer.forceRenderingOff = false;
                    renderer.shadowCastingMode = ShadowCastingMode.On;
                    break;
            }
        }

        /// <summary>Puts a chunk back to the modes it had when first classified, before it is pooled or destroyed.</summary>
        private void RestoreChunkRenderers(GameObject instance)
        {
            if (!_rendererPlans.TryGetValue(instance, out var plan)) return;

            for (var i = 0; i < plan.Renderers.Length; i++)
            {
                var renderer = plan.Renderers[i];
                if (renderer == null) continue;

                renderer.forceRenderingOff = plan.ForceRenderingOff[i];
                renderer.shadowCastingMode = plan.ShadowModes[i];
            }
        }
    }
}
