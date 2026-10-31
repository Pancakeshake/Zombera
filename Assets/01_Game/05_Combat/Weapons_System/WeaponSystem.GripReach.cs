// Per-frame support reach: slide the support target back along the weapon's axis until the left hand can
// reach it, stop at the weapon's forend/magazine limit, and fade the support weight to zero (one-handed)
// when even the limit is out of reach. Pure decisions live in SupportSlideMath; this partial only reads
// transforms and writes the existing target/weight. No scale is written here and nothing allocates.
using UnityEngine;
using UnityEngine.Animations.Rigging;
using Zombera.Combat.Firearms;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        // The grip point in weapon space, from the true-size solve. Only used to measure the authored
        // grip->support distance along the weapon axis; the slide itself is a world-space point.
        private Vector3 _gripLocalPosition;
        private string _supportItemName;
        private float _supportSlideMm;
        private bool _supportReachEngaged;
        private SupportReachResult _supportReach = new SupportReachResult { Weight = 1f };

        /// <summary>
        ///     Solves this frame's support point. <paramref name="targetWeight" /> is the caller's wish
        ///     (0 when not holding, reloading or no support rig); the reach shortfall can only reduce it.
        /// </summary>
        private void ResolveSupportReach(float targetWeight)
        {
            if (_supportConstraint == null || _supportView == null)
            {
                _supportReach = new SupportReachResult { Weight = targetWeight };
                _supportSlideMm = 0f;
                _supportReachEngaged = false;
                return;
            }

            var data = _supportConstraint.data;
            if (data.root == null || data.mid == null || data.tip == null)
            {
                // Missing bones must not produce a NaN or a fade: keep the accepted hold untouched.
                _supportReach = new SupportReachResult { Weight = targetWeight };
                _supportSlideMm = 0f;
                _supportReachEngaged = false;
                return;
            }

            var armLength = Vector3.Distance(data.root.position, data.mid.position)
                + Vector3.Distance(data.mid.position, data.tip.position);
            var supportWorld = _supportView.TransformPoint(_supportLocalPosition);
            var authoredMm = Vector3.Dot(_supportLocalPosition - _gripLocalPosition, Vector3.right) * 1000f;
            var input = new SupportReachInput
            {
                Shoulder = ToFloat3(data.root.position),
                SupportPoint = ToFloat3(supportWorld),
                Axis = ToFloat3(_supportView.TransformDirection(Vector3.right)),
                ArmLengthM = armLength,
                PalmLengthM = supportPalmOffsetRight.magnitude,
                AuthoredDistanceMm = authoredMm,
                LimitMm = SupportSlideLimits.MinSupportDistanceMm(_supportItemName),
                CurrentSlideMm = _supportSlideMm,
                DeltaSeconds = Time.deltaTime,
                TargetWeight = targetWeight,
                Engaged = _supportReachEngaged
            };

            _supportReach = SupportSlideMath.Solve(input);
            _supportSlideMm = _supportReach.SlideMm;
            _supportReachEngaged = _supportReach.Engaged;
        }

        /// <summary>The support point the wrist goal is built from, after this frame's slide.</summary>
        private Vector3 SupportPointNow()
        {
            return _supportReachEngaged
                ? new Vector3(_supportReach.Target.X, _supportReach.Target.Y, _supportReach.Target.Z)
                : _supportView.TransformPoint(_supportLocalPosition);
        }
    }
}
