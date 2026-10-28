namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     The layout spec, in the exact shape <c>JsonUtility</c> can read.
    /// </summary>
    /// <remarks>
    ///     FIELD NAMES ARE THE JSON KEYS AND ARE DELIBERATELY LOWERCASE. JsonUtility matches fields by name, so
    ///     renaming one of these to the repo's PascalCase convention breaks deserialization silently - every value
    ///     comes back as zero and the canvas still builds, empty, without an error. The naming rule yields to the
    ///     serialization contract here.
    /// </remarks>
    [System.Serializable]
    public sealed class HudLayout
    {
        public HudDesign design;
        public HudElement[] elements;
    }

    /// <summary>See <see cref="HudLayout" /> for why these fields are lowercase.</summary>
    [System.Serializable]
    public sealed class HudDesign
    {
        public int width;
        public int height;
    }

    /// <summary>One element of the layout spec. x/y are the top-left of the unrotated box.</summary>
    [System.Serializable]
    public sealed class HudElement
    {
        public string name;
        public string sprite;
        public int x;
        public int y;
        public int w;
        public int h;
        public int rot;
        public int order;
        public string group;
        public bool button;
        public string color;
        public string text;
        public int fontSize;
        public string align;
        public bool bold;

        /// <summary>TL, TR, BL, BR, T, B, TS, BS or FILL; missing or empty means TL.</summary>
        public string anchor;

        /// <summary>A non-empty gap turns the element into a magenta placeholder with this label.</summary>
        public string gap;
    }
}
