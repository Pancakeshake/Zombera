// Scope: owner-keyed camera profile overrides (e.g. driving) layered over the serialized follow tuning.

#region

using Zombera.Characters.DirectControl;

#endregion

namespace Zombera.Characters
{
    public sealed partial class PlayerFollowCamera
    {
        private readonly OwnerKeyedStack<FollowCameraProfile> _profiles = new();

        /// <summary>True while at least one owner has pushed a profile override.</summary>
        public bool HasProfile => _profiles.Count > 0;

        /// <summary>
        ///     Pushes or replaces <paramref name="owner" />'s profile. A new owner becomes the newest profile;
        ///     an existing owner keeps its order and only replaces its values.
        /// </summary>
        public void PushProfile(object owner, float distance, float smoothSpeed, float focusSmoothTime)
        {
            _profiles.Set(owner, new FollowCameraProfile(distance, smoothSpeed, focusSmoothTime));
        }

        /// <summary>Removes <paramref name="owner" />'s profile; an unknown or null owner is a no-op.</summary>
        public void PopProfile(object owner)
        {
            _profiles.Remove(owner);
        }

        private float EffectiveSmoothSpeed =>
            _profiles.TryPeekTop(out var profile) ? profile.SmoothSpeed : smoothSpeed;

        private float EffectiveFocusSmoothTime =>
            _profiles.TryPeekTop(out var profile) ? profile.FocusSmoothTime : focusSmoothTime;

        private float EffectiveBaseDistance =>
            _profiles.TryPeekTop(out var profile) ? profile.Distance : _baseOffsetDistance;
    }
}
