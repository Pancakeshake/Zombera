#if UNITY_EDITOR
// UmaOutfitStaging.cs
// The body-hide file is staged beside the textures, in BOTH the inbox and the item's Model folder.
// UmaOverlayTextures.ImportSourceTextures reads the inbox folder only when MeshSourcePath is set, and a
// rigged clothing build deliberately leaves it null, so it falls back to <ItemFolder>/Model. A file that
// exists in only one of those folders is a file one of the two readers cannot find.
//
// Kept separate from UmaOutfitSetRunner so the copy rule can be exercised without a Unity object.

using System.IO;

namespace Zombera.Editor
{
    internal static class UmaOutfitStaging
    {
        public const string BodyHideSuffix = "_bodyhide.json";

        /// <summary>
        ///     Copies <c>&lt;textureDirectory&gt;/&lt;item&gt;_bodyhide.json</c> into the inbox item folder and
        ///     the item's Model folder. Returns 1 when a file was copied and 0 when there was nothing to copy.
        /// </summary>
        public static int CopyBodyHide(
            string textureDirectory,
            string itemName,
            string inboxFolder,
            string modelFolder)
        {
            if (string.IsNullOrEmpty(textureDirectory) ||
                string.IsNullOrEmpty(itemName) ||
                string.IsNullOrEmpty(inboxFolder) ||
                string.IsNullOrEmpty(modelFolder))
                return 0;

            var source = Path.Combine(textureDirectory, itemName + BodyHideSuffix);
            if (!File.Exists(source))
                return 0;

            var fileName = Path.GetFileName(source);
            File.Copy(source, Path.Combine(inboxFolder, fileName), true);
            File.Copy(source, Path.Combine(modelFolder, fileName), true);
            return 1;
        }
    }
}
#endif
