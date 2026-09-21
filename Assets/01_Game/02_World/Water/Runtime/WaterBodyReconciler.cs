using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// A body produced by one build pass, paired with the mesh host it created.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The body and its host travel together because they have different lifetimes during reconciliation: a body whose
    ///     fingerprint is unchanged keeps the host it already has, one that changed replaces its host, and one that is no
    ///     longer wanted has its host destroyed. Passing them as a pair is what lets the reconciler make that decision
    ///     without reaching into scene state.
    ///     </para>
    ///     <para>
    ///     <see cref="MeshData"/> is retained rather than discarded after the mesh is uploaded so the mesh can be rebuilt
    ///     if the host survives but its renderer needs re-materialising - which happens when the quality tier or a
    ///     material changes without any geometry changing.
    ///     </para>
    /// </remarks>
    public sealed class GeneratedBody
    {
        public readonly WaterBodyRuntime Body;

        /// <summary>Host GameObject for this body's mesh, or null when the body has no mesh.</summary>
        public readonly GameObject Host;

        /// <summary>The CPU geometry the host's mesh was built from.</summary>
        public readonly WaterMeshData MeshData;

        public GeneratedBody(WaterBodyRuntime body, GameObject host, WaterMeshData meshData)
        {
            Body = body;
            Host = host;
            MeshData = meshData;
        }
    }

    /// <summary>
    /// Reconciles one body kind across builds by stable id and fingerprint, rebuilding only what changed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The identity contract is <c>(kind, stableId)</c> and the change contract is the fingerprint. Together they
    ///     answer both questions a rebuild has to ask: which existing body is this new one (identity), and does it need
    ///     regenerating at all (fingerprint). Separating them matters - a body can keep its identity while its geometry
    ///     changes completely, as when a river's course is re-routed by a new city pad, and it can keep its geometry
    ///     while its identity is re-derived from hydrology.
    ///     </para>
    ///     <para>
    ///     Built as a pure function over two lists so it is testable without a scene: the caller supplies the desired
    ///     bodies and their new hosts, and receives counts plus a destroy list. <c>WaterBodyReconciliationTests</c> drives
    ///     it directly to pin idempotency, stable ids, and that an untouched body is not regenerated.
    ///     </para>
    /// </remarks>
    public static class WaterBodyReconciler
    {
        /// <summary>Outcome of one reconcile pass, including the hosts that must now be destroyed.</summary>
        public struct Result
        {
            public int Created;
            public int Updated;
            public int Unchanged;
            public int Removed;

            public bool IsNoOp => Created == 0 && Updated == 0 && Removed == 0;

            public override string ToString() =>
                $"created={Created} updated={Updated} unchanged={Unchanged} removed={Removed}";
        }

        /// <summary>
        ///     Merges <paramref name="desired"/> into <paramref name="existing"/> in place, destroying the hosts of bodies
        ///     that are no longer wanted.
        /// </summary>
        /// <param name="kind">Kind being reconciled. Ids are only unique within a kind.</param>
        /// <param name="existing">
        ///     The bodies of this kind from the previous build. Pruned and repopulated in place with the surviving set.
        /// </param>
        /// <param name="desired">Bodies this build wants, with their freshly generated hosts.</param>
        /// <param name="destroy">Receives the hosts to destroy. Cleared first.</param>
        /// <param name="generatedScratch">
        ///     Scratch list reused for the merged result, to keep a rebuild allocation-free.
        /// </param>
        public static Result Reconcile(
            WaterBodyKind kind,
            List<WaterBodyRuntime> existing,
            IReadOnlyList<GeneratedBody> desired,
            List<GameObject> destroy,
            List<WaterBodyRuntime> generatedScratch)
        {
            destroy?.Clear();
            generatedScratch?.Clear();
            var result = new Result();
            if (existing == null || desired == null || destroy == null || generatedScratch == null)
                return result;

            // An id seen this pass, so a stale body with the same id is removed rather than left behind. Membership is
            // tracked in a set rather than by scanning the merged list, because a build with thousands of river runs
            // would otherwise be quadratic in body count.
            var seen = new HashSet<ulong>();

            for (var i = 0; i < desired.Count; i++)
            {
                var candidate = desired[i];
                if (candidate?.Body == null || !candidate.Body.IsValid)
                    continue;
                if (!seen.Add(candidate.Body.StableId))
                {
                    // A duplicate id inside one build is a hydrology bug, not something the reconciler can resolve: two
                    // bodies would answer the same query with different geometry. Keep the first and report the other as
                    // an invalid skip by simply not adding it.
                    continue;
                }

                var previous = FindById(existing, candidate.Body.StableId);
                if (previous == null)
                {
                    result.Created++;
                    candidate.Body.MeshHost = candidate.Host;
                    generatedScratch.Add(candidate.Body);
                    continue;
                }

                // A FINGERPRINT MATCH IS NOT ENOUGH WHEN THE PREVIOUS HOST IS GONE. The caller recreates each generated
                // folder once per build (WorldWaterSystem.EnsureGeneratedFolder), and that destroys every host beneath
                // it BEFORE this reconciler runs. Keeping a body whose host is already gone therefore registers a body
                // that answers volume queries while nothing at all renders - measured on a real build as
                // `bodies ocean=1 lake=1 river=1 skips=0` against an EMPTY Rivers folder, its host destroyed twice over:
                // once with the folder, then again by DestroyHost below.
                //
                // Unity's null test reports a destroyed Object as null, so a body whose host is gone must fall through
                // to the Updated path, which adopts the freshly built host instead of discarding it.
                //
                // A BODY WITH NO MESH IS NOT THAT CASE, and the `candidate.Host == null` arm is what separates them. A
                // body that legitimately produced no mesh carries a null host on BOTH sides, and must stay Unchanged -
                // treating it as updated would re-run and re-count it on every rebuild, which is exactly the
                // fingerprint gate's whole purpose and what `Reconcile_...UnchangedBodyIdempotent` pins.
                if (previous.Fingerprint == candidate.Body.Fingerprint &&
                    (previous.MeshHost != null || candidate.Host == null))
                {
                    // Geometry is identical, so the EXISTING body and host are kept. Adopting the new host here would
                    // leak the old one and make an unchanged body cost a full mesh upload, which is the whole cost the
                    // fingerprint exists to avoid.
                    result.Unchanged++;
                    generatedScratch.Add(previous);
                    DestroyHost(destroy, candidate.Host);
                    continue;
                }

                result.Updated++;
                candidate.Body.MeshHost = candidate.Host;
                generatedScratch.Add(candidate.Body);
                DestroyHost(destroy, previous.MeshHost);
            }

            for (var i = 0; i < existing.Count; i++)
            {
                var body = existing[i];
                if (body == null || body.Kind != kind || seen.Contains(body.StableId))
                    continue;
                result.Removed++;
                DestroyHost(destroy, body.MeshHost);
            }

            existing.Clear();
            existing.AddRange(generatedScratch);
            return result;
        }

        private static WaterBodyRuntime FindById(List<WaterBodyRuntime> bodies, ulong stableId)
        {
            for (var i = 0; i < bodies.Count; i++)
            {
                if (bodies[i] != null && bodies[i].StableId == stableId)
                    return bodies[i];
            }

            return null;
        }

        /// <summary>
        ///     Queues a host for destruction, tolerating a null and refusing to queue the same object twice.
        /// </summary>
        /// <remarks>
        ///     The duplicate guard matters because a single reconcile pass can legitimately reach the same host from two
        ///     directions - a body replaced in the desired loop and its stale twin removed in the sweep - and
        ///     <c>Destroy</c> on an already-destroyed object raises a Unity warning that obscures the real log line.
        /// </remarks>
        private static void DestroyHost(List<GameObject> destroy, GameObject host)
        {
            if (host == null || destroy.Contains(host))
                return;
            destroy.Add(host);
        }
    }
}
