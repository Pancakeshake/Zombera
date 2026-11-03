// Unit ids identify a runtime instance, not an authored prefab. Keeping the decision logic here,
// with no UnityEngine dependency, lets Unit delegate consistently and lets offline tests prove that
// serialized prefab/scene ids are never accepted as runtime ids.
using System;

namespace Zombera.Characters
{
    public static class UnitIdRules
    {
        public static string NewId()
        {
            return Guid.NewGuid().ToString("N");
        }

        /// <summary>
        ///     Returns the current id only when it was already issued at runtime. A serialized
        ///     prefab/scene id is replaced, even when it is non-blank.
        /// </summary>
        public static string IssueRuntimeId(string current, bool alreadyIssued, Func<string> newId)
        {
            if (alreadyIssued && !string.IsNullOrWhiteSpace(current)) return current;

            return newId();
        }

        /// <summary>
        ///     Restores a saved id when present; a blank save id leaves the current runtime id alone.
        /// </summary>
        public static string ApplyRestore(string current, string restored)
        {
            return string.IsNullOrWhiteSpace(restored) ? current : restored;
        }
    }
}
