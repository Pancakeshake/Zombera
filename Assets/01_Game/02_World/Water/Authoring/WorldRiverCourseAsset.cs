using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// The authored water courses, stored as a PROJECT ASSET so they survive a domain reload.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. <see cref="WorldRiverCourseSource" /> holds its courses as serialized SCENE data, and the
    ///     only scene this project builds in is <c>World_Gen.unity</c> - a ~1.7 GB file that is fully regenerated and
    ///     must never be saved. So every authored lake and river lived only in memory: a script recompile, a domain
    ///     reload or an editor restart destroyed it, the solver fell back to inventing a river from a high inland cell,
    ///     and each carve experiment had to be re-authored from scratch before it could be tested. That is the reason
    ///     the same lake had to be injected by hand a dozen times in one session.
    ///     </para>
    ///     <para>
    ///     An ASSET saves normally, needs no scene write, and is diffable - so the authored set becomes reviewable
    ///     content instead of ephemeral state.
    ///     </para>
    ///     <para>
    ///     THE SOURCE STILL WINS. A source with its own courses keeps using them, and only reads this asset when its
    ///     own list is empty. That ordering matters: it means a course edited in the scene is never silently
    ///     overwritten by a stale asset at build time, and it lets a test build a source in memory with no asset at
    ///     all. Persisting is an explicit act - <c>Tools ▸ World ▸ Water ▸ Save Authored Courses To Asset</c> - never a
    ///     side effect of reading.
    ///     </para>
    /// </remarks>
    [CreateAssetMenu(
        menuName = "Zombera/World/Water/Authored Water Courses",
        fileName = "AuthoredWaterCourses")]
    public sealed class WorldRiverCourseAsset : ScriptableObject
    {
        /// <summary>
        ///     Where the authored set is expected to live. A CONVENTION, not a lookup by GUID, because the wiring has
        ///     to work on a world that was just regenerated: the stack that owns the source is recreated by the
        ///     pipeline, so its serialized asset reference dies with it and something has to re-find the asset from
        ///     nothing but a path. Shared here so the provisioner and the save menu can never disagree about it.
        /// </summary>
        public const string DefaultAssetPath =
            "Assets/02_Shared/ScriptableObjects/World/Water/AuthoredWaterCourses.asset";

        [SerializeField]
        [Tooltip("Authored courses. An open course is a river reach; a closed one becomes a lake.")]
        private List<AuthoredWaterCourseData> _courses = new();

        /// <summary>The authored courses, never null.</summary>
        public IReadOnlyList<AuthoredWaterCourseData> Courses =>
            _courses ??= new List<AuthoredWaterCourseData>();

        /// <summary>True when this asset carries at least one course.</summary>
        public bool HasCourses => _courses != null && _courses.Count > 0;

        /// <summary>
        ///     Replaces every stored course with DEEP COPIES of the supplied ones.
        /// </summary>
        /// <remarks>
        ///     Deep, not by reference. The asset and the live source are separate owners of the same content, and
        ///     sharing the lists would let a later edit in the scene mutate the saved asset without a save - so a
        ///     domain reload would "restore" content the author had already changed.
        /// </remarks>
        public int ReplaceAll(IReadOnlyList<AuthoredWaterCourseData> courses)
        {
            _courses = new List<AuthoredWaterCourseData>();
            if (courses == null)
                return 0;

            for (var i = 0; i < courses.Count; i++)
            {
                var copy = CopyOf(courses[i]);
                if (copy != null)
                    _courses.Add(copy);
            }

            return _courses.Count;
        }

        /// <summary>Deep copy of one course, or null when the source entry is null.</summary>
        public static AuthoredWaterCourseData CopyOf(AuthoredWaterCourseData course)
        {
            if (course == null)
                return null;

            var copy = new AuthoredWaterCourseData
            {
                Name = course.Name,
                Closed = course.Closed,
                PointsAreMouthFirst = course.PointsAreMouthFirst
            };

            var from = course.Points;
            var to = copy.MutablePoints;
            to.Clear();
            for (var p = 0; p < from.Count; p++)
                to.Add(from[p]);

            return copy;
        }
    }
}
