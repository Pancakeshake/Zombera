// Pure path/name rules for in-place regeneration. No UnityEditor (or UnityEngine) dependency, so the
// offline house tests link this file without the editor assemblies.

using System;

namespace Zombera.Editor
{
    /// <summary>
    ///     Pure path/name rules for in-place regeneration. No UnityEditor (or UnityEngine) dependency, so the
    ///     offline house tests link this file without the editor assemblies.
    /// </summary>
    public static class HouseRegenerateNaming
    {
        /// <summary>Removes a numeric uniqueness suffix: <c>Name_4x4_2</c> → <c>Name_4x4</c>.</summary>
        public static string StripUniqueSuffix(string fileStem)
        {
            if (string.IsNullOrEmpty(fileStem))
                return fileStem ?? string.Empty;

            var underscore = fileStem.LastIndexOf('_');
            if (underscore <= 0 || underscore == fileStem.Length - 1)
                return fileStem;

            for (var i = underscore + 1; i < fileStem.Length; i++)
            {
                if (fileStem[i] < '0' || fileStem[i] > '9')
                    return fileStem;
            }

            return fileStem.Substring(0, underscore);
        }

        /// <summary>
        ///     Exact base-name match after the file's numeric suffix is removed. Deliberately not a prefix or
        ///     substring test: <c>Commercial_4x4</c> must not match <c>Commercial_Kitchen_4x4</c>.
        /// </summary>
        public static bool TemplateBaseNameMatches(string templateBaseName, string fileStem)
        {
            if (string.IsNullOrEmpty(templateBaseName))
                return false;

            return string.Equals(templateBaseName, StripUniqueSuffix(fileStem), StringComparison.Ordinal);
        }

        /// <summary>Parses a footprint folder such as <c>4x4</c> or <c>12X3</c>.</summary>
        public static bool TryParseSizeFolder(string folderName, out int width, out int depth)
        {
            width = 0;
            depth = 0;
            if (string.IsNullOrWhiteSpace(folderName))
                return false;

            var separator = folderName.IndexOf('x');
            if (separator < 0)
                separator = folderName.IndexOf('X');
            if (separator <= 0 || separator >= folderName.Length - 1)
                return false;

            if (!int.TryParse(folderName.Substring(0, separator), out width))
                return false;
            if (!int.TryParse(folderName.Substring(separator + 1), out depth))
                return false;

            return width > 0 && depth > 0;
        }
    }
}
