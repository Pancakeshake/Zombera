// Scope: the per-press description of who is interacting, with what pointer, and how far they reach.
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Interaction
{
    public struct InteractionQuery
    {
        public Unit Actor;
        public Vector3 ActorPosition;
        public Vector3 ActorForward;
        public bool DirectMode;
        public Ray PointerRay;
        public bool PointerValid;
        public float Reach;
    }
}
