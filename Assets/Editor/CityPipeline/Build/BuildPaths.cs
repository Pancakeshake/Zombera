#if UNITY_EDITOR
// BuildPaths.cs
// One owner for the paths the build tooling reads and writes.
//
// WHY THIS EXISTS. DevelopmentBuild, the scene shaper and the census each need "the project root, and the
// artifacts/build directory under it". Deriving that in three places is how two tools end up disagreeing
// about where a report lives - and the whole loop here reads those reports with local file tools rather
// than through Unity, so a report written to a path nobody looks at is a report that does not exist.

using System.IO;
using UnityEngine;

namespace Zombera.Editor.Build
{
    /// <summary>Absolute paths shared by the build tooling.</summary>
    internal static class BuildPaths
    {
        /// <summary>Repository root - the folder that contains <c>Assets</c>.</summary>
        public static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        /// <summary>Absolute <c>artifacts/build</c> directory.</summary>
        public static string BuildDirectory => Path.Combine(ProjectRoot, "artifacts", "build");

        /// <summary>Absolute path of a file inside <c>artifacts/build</c>.</summary>
        public static string InBuildDirectory(string fileName) => Path.Combine(BuildDirectory, fileName);
    }
}
#endif
