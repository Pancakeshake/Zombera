namespace Zombera.UI.SquadManagement
{
    /// <summary>
    ///     Script-host partial for <see cref="PortraitStudioManager" />. Deliberately has no members.
    /// </summary>
    /// <remarks>
    ///     DO NOT DELETE THIS FILE FOR BEING EMPTY - it is the only reason the component binds at all.
    ///     <para>
    ///     Unity associates a MonoBehaviour with the MonoScript of the file whose NAME MATCHES THE CLASS. The
    ///     implementation lives in the partials <c>PortraitStudioManager.Core.cs</c> and
    ///     <c>PortraitStudioManager.Render.cs</c>, and neither of those names matches the class - measured through
    ///     MonoScript.GetClass(): Unity reports Core.cs as <c>PortraitStudioRenderResult</c> and Render.cs as no
    ///     class at all. With no matching file there is no MonoScript for the type, so every reference to it
    ///     becomes "missing script".
    ///     </para>
    ///     <para>
    ///     That is not theoretical. Splitting the original single-file <c>PortraitStudioManager.cs</c> into those
    ///     two partials deleted <c>PortraitStudioManager.cs.meta</c>, and the component went missing in
    ///     Boot.unity, PortraitStudio.prefab and [GameManager].prefab. The last of those could not be saved at
    ///     all - Unity refuses with "You are trying to save a Prefab with a missing script", which blocks every
    ///     other edit to that prefab.
    ///     </para>
    ///     <para>
    ///     The .meta beside this file deliberately carries the ORIGINAL guid the split threw away
    ///     (4602c52d051860b489f4c92c795d7a8b), so every existing reference resolves again without editing a single
    ///     asset or re-saving a single scene.
    ///     </para>
    /// </remarks>
    public sealed partial class PortraitStudioManager
    {
    }
}
