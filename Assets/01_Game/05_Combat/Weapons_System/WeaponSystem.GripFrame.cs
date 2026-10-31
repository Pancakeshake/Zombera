// The in-hand weapon FRAME helpers and the support-arm rig. Split out of WeaponSystem.GripAttach.cs to keep
// each file under the repo's 500-line limit; it is the same partial class.
//
// Two conventions live here, both taken from the accepted P1 sheets:
//  1. The catalog pose is hand-local and was solved against ONE hand pose: the aim clip's FIRST frame
//     (GripSheetRender builds a one-clip PlayableGraph and calls graph.Evaluate(0f)). The animator must
//     therefore present that same hand pose; a looping pose state samples the clip at an arbitrary phase and
//     the rigidly attached gun inherits the whole difference. AddFirearmLayer freezes the pose states at 0.
//  2. Animation Rigging only collects constraints that are CHILDREN of the Rig object
//     (RigUtils.GetConstraints -> rig.GetComponentsInChildren<IRigConstraint>()). A constraint added to the
//     upper-arm bone is never collected and does nothing - which is exactly what the play test measured:
//     support weight 1, left hand in the air.
using UnityEngine;
using UnityEngine.Animations.Rigging;
using Zombera.Combat.Firearms;
using Zombera.Gameplay;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        private Animator _rigAnimator;
        private RuntimeAnimatorController _rigController;

        private Transform ResolveRightHand()
        {
            var animator = GetComponentInChildren<Animator>();
            return animator != null && animator.isHuman
                ? animator.GetBoneTransform(HumanBodyBones.RightHand)
                : null;
        }

        private static Float3 ToFloat3(Vector3 value) => new Float3(value.x, value.y, value.z);

        // ── Support hand (two-handed guns) ───────────────────────────────────────────────

        private void EnsureSupportRig(GameObject view, in WeaponGripCatalog.Entry entry)
        {
            var animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman) return;

            var upperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var lowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            if (upperArm == null || lowerArm == null || hand == null) return;
            if (lowerArm.parent != upperArm || hand.parent != lowerArm) return;

            // A UMA rebuild replaces the bones; reusing the constraint then leaves it driving destroyed
            // transforms, so the rig is only kept when it still drives the CURRENT bones.
            if (_supportConstraint != null && _supportConstraint.data.root != upperArm) TeardownSupportRig();
            if (_supportConstraint == null) BuildSupportRig(animator, upperArm, lowerArm, hand);

            if (_supportTarget == null || _supportTarget.parent != view.transform)
            {
                // A new view (re-equip) needs a new target, and the BAKED job still holds the old handle.
                if (_supportTarget != null) DestroySupportTarget(_supportTarget.gameObject);
                var target = new GameObject("WeaponSupportTarget").transform;
                target.SetParent(view.transform, false);
                _supportTarget = target;
                _supportTargetBound = null;
            }

            _supportTarget.localPosition = entry.supportLocalPosition;
            _supportTarget.localRotation = Quaternion.identity;
            _supportView = view.transform;
            BindSupportTarget();
        }

        /// <summary>
        ///     Gives the constraint the REAL forend target and rebuilds the rig graph.
        ///     TwoBoneIKConstraintJobBinder.Create binds root/mid/tip/target/hint into transform handles at
        ///     RigBuilder.Build() time (TwoBoneIKConstraintJob.cs:113-119); assigning data.target afterwards
        ///     changes the inspector value but not the running job. Slot 5 built with data.target = hint (the
        ///     elbow pole, ~430 mm below/left of the shoulder) and only then assigned the forend target, so the
        ///     hand was driven to the POLE (189 mm from the chest, 673 mm from the forend). Binding before Build
        ///     is the fix; the guard keeps an unchanged target from rebuilding every refresh.
        /// </summary>
        private void BindSupportTarget()
        {
            if (_supportConstraint == null || _supportTarget == null) return;
            if (_supportTargetBound == _supportTarget) return;

            var data = _supportConstraint.data;
            data.target = _supportTarget;
            data.hint = _supportHint;
            _supportConstraint.data = data;

            var builder = gameObject.GetComponent<RigBuilder>();
            if (builder != null) builder.Build();
            _supportTargetBound = _supportTarget;
            if (_rigAnimator == null) _rigAnimator = GetComponentInChildren<Animator>();
            _rigController = _rigAnimator != null ? _rigAnimator.runtimeAnimatorController : null;
        }

        private void BuildSupportRig(Animator animator, Transform upperArm, Transform lowerArm, Transform hand)
        {
            var rigObject = new GameObject("WeaponSupportRig");
            rigObject.transform.SetParent(transform, false);
            _supportRig = rigObject.AddComponent<Rig>();
            _supportRig.weight = 1f;

            // P1's pole is "elbow down and out to the character's left" (GripSheetRender.AimTwoBone), so the
            // hint must use the BODY frame, not world left, and be body-sized: the old fixed 0.35 m world drop
            // is 0.66 m in this 0.5306-scaled rig (a pole near the knee).
            var hint = new GameObject("SupportElbowHint").transform;
            hint.SetParent(rigObject.transform, false);
            var shoulder = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            var reach = Vector3.Distance(upperArm.position, lowerArm.position) +
                        Vector3.Distance(lowerArm.position, hand.position);
            var pole = (-animator.transform.right * 0.5f) + Vector3.down;
            pole.Normalize();
            hint.position = (shoulder != null ? shoulder.position : upperArm.position) + (pole * reach);
            _supportHint = hint;

            // THE CONSTRAINT MUST BE UNDER THE RIG - see the file header.
            var constraintObject = new GameObject("LeftArmTwoBoneIK");
            constraintObject.transform.SetParent(rigObject.transform, false);
            var constraint = constraintObject.AddComponent<TwoBoneIKConstraint>();

            var data = constraint.data;
            data.root = upperArm;
            data.mid = lowerArm;
            data.tip = hand;
            // No target yet: BindSupportTarget assigns it and is the ONLY place that calls Build(). Binding a
            // placeholder here is exactly the slot-5 bug (the job keeps the placeholder handle forever).
            data.hint = hint;
            data.targetPositionWeight = 1f;
            data.targetRotationWeight = 0f; // the renderer's analytic IK never rotates the wrist
            data.hintWeight = 1f;
            constraint.data = data;
            constraint.weight = 0f;
            _supportConstraint = constraint;

            var builder = gameObject.GetComponent<RigBuilder>();
            if (builder == null) builder = gameObject.AddComponent<RigBuilder>();
            if (builder.layers == null) builder.layers = new System.Collections.Generic.List<RigLayer>(2);
            // Another rig (the katana offhand) may already own a layer: append, never replace.
            LayerMergeRule.AppendIfMissing(builder.layers, new RigLayer(_supportRig),
                layer => layer != null ? layer.rig : null);
            _rigAnimator = animator;
            _rigController = animator.runtimeAnimatorController;
        }

        /// <summary>
        ///     RigBuilder bakes its graph once. Assigning a new runtimeAnimatorController (the runtime
        ///     AnimatorOverrideController, or a UMA rebuild) replaces the Animator's graph and leaves the baked
        ///     rig driving nothing - a constraint at weight 1 with the hand still in the air. Rebuild when the
        ///     controller it was baked against changes; one property read otherwise.
        /// </summary>
        private void EnsureRigGraphCurrent()
        {
            if (_supportRig == null || _rigAnimator == null) return;

            var current = _rigAnimator.runtimeAnimatorController;
            if (_rigController == current) return;

            _rigController = current;
            var builder = gameObject.GetComponent<RigBuilder>();
            if (builder != null) builder.Build();
        }

        /// <summary>Destroys the support rig (and its layer) so a rebuild cannot leave it driving dead bones.</summary>
        private void TeardownSupportRig()
        {
            var builder = gameObject.GetComponent<RigBuilder>();
            var removedLayer = false;
            if (builder != null && builder.layers != null && _supportRig != null)
            {
                for (var i = builder.layers.Count - 1; i >= 0; i--)
                {
                    if (builder.layers[i] != null && builder.layers[i].rig != _supportRig)
                    {
                        continue;
                    }

                    if (builder.layers[i] != null) removedLayer = true;
                    builder.layers.RemoveAt(i);
                }
            }

            if (builder != null && removedLayer)
            {
                // The graph is a COPY of the layer list taken at Build time
                // (RigBuilder.cs:140 m_RuntimeRigLayers = layers.ToArray()), so removing the entry alone
                // leaves the graph executing the destroyed constraint. Rebuild it while the rig object is
                // still alive: Build() -> Clear() (RigBuilder.cs:133) resets m_RuntimeRigLayers (:187-193),
                // so a destroyed rig must not still be in that array. Zero layers is safe - Clear() runs
                // before the layers.Count == 0 return (:136-137), so the stale graph is destroyed and no
                // graph is created. A katana offhand layer still in builder.layers is rebuilt with it (:140),
                // not lost. Nothing here runs per frame: this method is called from OnUmaCharacterChanged
                // and from EnsureSupportRig when the constraint drives replaced bones.
                builder.Build();
            }

            if (_supportRig != null)
            {
                if (Application.isPlaying) Destroy(_supportRig.gameObject);
                else DestroyImmediate(_supportRig.gameObject);
            }

            _supportRig = null;
            _supportConstraint = null;
            _supportHint = null;
            _supportView = null;
            _supportTarget = null;
            _supportTargetBound = null;
            _supportWeight = 0f;
            _debugSupportWeight = -1f;
        }

        private static void DestroySupportTarget(GameObject target)
        {
            if (target == null) return;
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }
    }
}
