#if UNITY_EDITOR
// UmaScopedSave.cs
// The UMA content pipeline's save primitive. A project-wide save flushes every dirty asset in the
// editor, including another artist's unsaved textures; this helper flushes exactly the objects the
// calling stage created or modified.

using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    internal static class UmaScopedSave
    {
        /// <summary>Context-free form for editor tools that have no pipeline report to write into.</summary>
        public static void Save(params Object[] objs) => Save(null, objs);

        /// <summary>
        ///     Saves every non-null object in <paramref name="objs" /> with
        ///     <see cref="AssetDatabase.SaveAssetIfDirty(Object)" /> and reports the count.
        ///     Null entries are skipped so a call can pass an optional asset without branching.
        /// </summary>
        public static void Save(UmaContentContext ctx, params Object[] objs)
        {
            var saved = 0;
            if (objs != null)
            {
                for (var i = 0; i < objs.Length; i++)
                {
                    if (objs[i] == null)
                        continue;

                    AssetDatabase.SaveAssetIfDirty(objs[i]);
                    saved++;
                }
            }

            var line = "scoped save: " + saved + " asset(s)";
            if (ctx != null)
                ctx.Line(line);
            else
                Debug.Log(line);
        }
    }
}
#endif
