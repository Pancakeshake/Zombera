// Pure, Unity-free math for ONE world-true weapon size.
//
// The rule: a weapon keeps its authored real-world size whoever holds it. A UMA hand bone carries a
// lossy scale (0.531 / 0.88 / 0.968 / ...), and a child of that bone is drawn at that scale. So the
// view writes localScale = 1 / handLossyScale per axis, and its geometry is then drawn at its model
// size. Scaling about the weapon ROOT would move a rifle's grip 326 mm out of the palm (the M14 grip
// is 0.694 m from its prefab root), so the GRIP POINT is what gets pinned: the view's local position
// is re-solved so the grip point stays on the same hand-local palm point the accepted catalog pose
// already used.
//
// The grip point in weapon space is DERIVED, never authored: the catalog's handLocalPosition and
// handLocalRotation were solved with the grip in the palm, so
//     palmHandLocal = handLocalPosition + Rc * gripLocal
// and the offset the CATALOG was solved with, (-0.07, 0, -0.02), IS that palm point in hand-local
// units. Therefore gripLocal = Rc^-1 * (palm - handLocalPosition). This reproduces
// solved-grips.json's gripPointWeapon for every entry, so the catalog needs no new field.
//
// CatalogPalmOffset is deliberately a constant, NOT WeaponSystem.supportPalmOffsetRight: that field is
// per-instance and a scene/prefab may override it (the support wrist goal legitimately uses it), and
// deriving the grip from a changed value would move every entry's grip point. Only this constant is
// the palm the solver used.
//
// Composition used throughout (Unity's child rule with a parent scale):
//     world = handPos + Rh * ( handLossy ⊙ ( localPos + Rc * ( localScale ⊙ localPoint ) ) )
// Setting localScale = 1/handLossy makes every point independent of the hand's scale, and
//     localPos = palm - Rc * ( localScale ⊙ gripLocal )
// puts gripLocal exactly on the palm for ANY hand scale. Both are closed-form, so re-applying is
// idempotent: a second solve reads the catalog, never the previous result.
using System;

namespace Zombera.Combat.Firearms
{
    public static class TrueSizeGripMath
    {
        // A zero/negative lossy axis cannot be cancelled; clamp instead of dividing by zero.
        public const float MinLossyScale = 0.05f;

        /// <summary>
        ///     The hand-local palm point every catalog pose was solved with. Fixed: it is solver input, not a
        ///     per-instance runtime setting, so it must not follow WeaponSystem.supportPalmOffsetRight.
        /// </summary>
        public static readonly Float3 CatalogPalmOffset = new Float3(-0.07f, 0f, -0.02f);

        /// <summary>localScale that cancels the parent's lossy scale on every axis (world size = model size).</summary>
        public static Float3 WorldTrueLocalScale(in Float3 parentLossyScale)
        {
            return new Float3(
                InverseScale(parentLossyScale.X),
                InverseScale(parentLossyScale.Y),
                InverseScale(parentLossyScale.Z));
        }

        /// <summary>localScale that keeps an authored local scale's world size under a scaled socket.</summary>
        public static Float3 AuthoredWorldTrueLocalScale(in Float3 authoredLocalScale, in Float3 parentLossyScale)
        {
            return new Float3(
                authoredLocalScale.X * InverseScale(parentLossyScale.X),
                authoredLocalScale.Y * InverseScale(parentLossyScale.Y),
                authoredLocalScale.Z * InverseScale(parentLossyScale.Z));
        }

        /// <summary>
        ///     The grip point in weapon space, recovered from the accepted catalog pose. The catalog pose was
        ///     solved with the grip in the palm, so the offset from the weapon root to the grip is the rotated
        ///     remainder between the palm and the root position.
        /// </summary>
        public static Float3 GripLocalFromCatalog(
            in Float3 catalogHandLocalPosition,
            in Quat4 catalogHandLocalRotation,
            in Float3 palmOffsetHandLocal)
        {
            return RotateInverse(palmOffsetHandLocal - catalogHandLocalPosition, catalogHandLocalRotation);
        }

        /// <summary>The hand-local palm point the catalog pose pins the grip to.</summary>
        public static Float3 PalmFromCatalog(
            in Float3 catalogHandLocalPosition,
            in Quat4 catalogHandLocalRotation,
            in Float3 gripLocal)
        {
            return catalogHandLocalPosition + GripAttachMath.Rotate(gripLocal, catalogHandLocalRotation);
        }

        /// <summary>
        ///     The hand-local position to write for a world-true view whose grip must stay on the palm. At
        ///     <paramref name="weaponLocalScale" /> = one this returns the catalog position verbatim (the
        ///     accepted pose), which is the regression that p2l broke by dividing the position.
        /// </summary>
        public static Float3 PinnedHandLocalPosition(
            in Float3 catalogHandLocalPosition,
            in Quat4 catalogHandLocalRotation,
            in Float3 weaponLocalScale,
            in Float3 gripLocal)
        {
            var palm = PalmFromCatalog(catalogHandLocalPosition, catalogHandLocalRotation, gripLocal);
            var scaledGrip = new Float3(
                gripLocal.X * weaponLocalScale.X,
                gripLocal.Y * weaponLocalScale.Y,
                gripLocal.Z * weaponLocalScale.Z);
            return palm - GripAttachMath.Rotate(scaledGrip, catalogHandLocalRotation);
        }

        /// <summary>
        ///     The point of an authored-offset view that sits on the palm today, in weapon space, from the
        ///     authored offset alone: <c>pointLocal = (Rc⁻¹ (palm - authoredPos)) / authoredScale</c>. This is
        ///     the point a scale change must keep on the palm for a hand item with no catalog entry.
        /// </summary>
        public static Float3 AuthoredPointLocal(
            in Float3 authoredPosition,
            in Quat4 authoredRotation,
            in Float3 authoredScale,
            in Float3 palmOffsetHandLocal)
        {
            var delta = palmOffsetHandLocal - authoredPosition;
            var unscaled = new Float3(
                DivideAuthored(delta.X, authoredScale.X),
                DivideAuthored(delta.Y, authoredScale.Y),
                DivideAuthored(delta.Z, authoredScale.Z));
            return RotateInverse(unscaled, authoredRotation);
        }

        /// <summary>
        ///     The hand-local position to write for a no-catalog hand item: keep the authored point that is
        ///     on the palm today pinned to the palm for the new scale. At
        ///     <paramref name="newLocalScale" /> = <paramref name="authoredScale" /> this returns
        ///     <paramref name="authoredPosition" /> exactly (the authored placement is unchanged at hand 1).
        /// </summary>
        public static Float3 PinnedAuthoredHandLocalPosition(
            in Float3 authoredPosition,
            in Quat4 authoredRotation,
            in Float3 authoredScale,
            in Float3 newLocalScale,
            in Float3 palmOffsetHandLocal)
        {
            var pointLocal = AuthoredPointLocal(
                authoredPosition, authoredRotation, authoredScale, palmOffsetHandLocal);
            var scaledPoint = new Float3(
                pointLocal.X * newLocalScale.X,
                pointLocal.Y * newLocalScale.Y,
                pointLocal.Z * newLocalScale.Z);
            return palmOffsetHandLocal - GripAttachMath.Rotate(scaledPoint, authoredRotation);
        }

        /// <summary>Distance from the pinned grip to the palm in hand-local units (0 when the solve is exact).</summary>
        public static float GripPalmError(
            in Float3 pinnedHandLocalPosition,
            in Quat4 catalogHandLocalRotation,
            in Float3 weaponLocalScale,
            in Float3 gripLocal,
            in Float3 palmOffsetHandLocal)
        {
            var scaledGrip = new Float3(
                gripLocal.X * weaponLocalScale.X,
                gripLocal.Y * weaponLocalScale.Y,
                gripLocal.Z * weaponLocalScale.Z);
            var grip = pinnedHandLocalPosition + GripAttachMath.Rotate(scaledGrip, catalogHandLocalRotation);
            return (grip - palmOffsetHandLocal).Length;
        }

        /// <summary>
        ///     World length of a model axis under the true-size solve: S(handLossy) * Rc * S(1/handLossy).
        ///     It is exactly the model length for a uniform hand. A slightly non-uniform hand (the female
        ///     0.876/0.883/0.890) leaves a residual similarity error bounded by
        ///     (maxLossy/minLossy - 1), because S(s) Rc S(1/s) differs from Rc by that eigenvalue spread.
        /// </summary>
        public static float DrawnAxisLength(
            in Float3 modelAxis,
            in Quat4 catalogHandLocalRotation,
            in Float3 parentLossyScale)
        {
            var localScale = WorldTrueLocalScale(parentLossyScale);
            var scaledAxis = new Float3(
                modelAxis.X * localScale.X,
                modelAxis.Y * localScale.Y,
                modelAxis.Z * localScale.Z);
            var rotated = GripAttachMath.Rotate(scaledAxis, catalogHandLocalRotation);
            var stretched = new Float3(
                rotated.X * parentLossyScale.X,
                rotated.Y * parentLossyScale.Y,
                rotated.Z * parentLossyScale.Z);
            return stretched.Length;
        }

        /// <summary>Worst-case relative length error of the per-axis cancellation for a hand's lossy scale.</summary>
        public static float LengthErrorBound(in Float3 parentLossyScale)
        {
            var min = Math.Min(parentLossyScale.X, Math.Min(parentLossyScale.Y, parentLossyScale.Z));
            var max = Math.Max(parentLossyScale.X, Math.Max(parentLossyScale.Y, parentLossyScale.Z));
            if (!(min > 0f))
            {
                return 1f;
            }

            return (max / min) - 1f;
        }

        /// <summary>Rotation by the inverse (conjugate) of a unit quaternion.</summary>
        public static Float3 RotateInverse(in Float3 value, in Quat4 rotation)
        {
            var q = rotation.Normalized();
            return GripAttachMath.Rotate(value, new Quat4(-q.X, -q.Y, -q.Z, q.W));
        }

        // An authored scale of 0 cannot place any point; clamp the divisor instead of producing infinity.
        private static float DivideAuthored(float delta, float authoredScale)
        {
            if (Math.Abs(authoredScale) > 0.0001f)
            {
                return delta / authoredScale;
            }

            return delta / (authoredScale < 0f ? -0.0001f : 0.0001f);
        }

        private static float InverseScale(float lossy)
        {
            if (!(lossy > MinLossyScale))
            {
                return 1f / MinLossyScale;
            }

            return 1f / lossy;
        }
    }
}
