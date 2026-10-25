#region

using System;

#endregion

namespace Zombera.Editor.Animation
{
    /// <summary>
    ///     RETIRED. The katana draw is owned by <see cref="KatanaStanceClipBuilder" />; this entry point only delegates.
    /// </summary>
    /// <remarks>
    ///     WHY THIS CLASS NO LONGER BUILDS ANYTHING. It used to write the same asset as
    ///     <see cref="KatanaStanceClipBuilder.DrawPath" />, but from a different source pair: Idle plus the
    ///     sword slash's opening frame, interpolated with a single overshoot hump. Both tools deleted and recreated
    ///     the asset, so whichever ran last silently replaced the other's clip - and only the stance builder's
    ///     version ends where a state can hold it, because the guard it finishes on is the one weapon-ready pose
    ///     this project has as a looping clip.
    ///
    ///     The draw also cannot be built alone: it samples the stance asset from disk. Delegating to
    ///     <see cref="KatanaStanceClipBuilder.BuildAll" /> rebuilds both, so a caller that only knows this entry
    ///     point cannot leave a draw pointing at a stale guard.
    ///
    ///     The single-hump rule that lived here is not lost - it is a special case of DrawPhaseValue's two-beat
    ///     grip-then-pull in KatanaStanceClipBuilder, which is the rule the shipped asset was built with.
    /// </remarks>
    public static class KatanaDrawClipBuilder
    {
        /// <summary>
        ///     Builds the katana draw through its owner. Kept so existing one-liners keep working instead of
        ///     re-introducing a second writer of the same path.
        /// </summary>
        public static string Build()
        {
            return "KatanaDrawClipBuilder is retired - delegating to KatanaStanceClipBuilder.BuildAll()."
                   + System.Environment.NewLine
                   + KatanaStanceClipBuilder.BuildAll();
        }
    }
}
