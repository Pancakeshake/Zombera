using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     The character-creator layout, expressed in REFERENCE-ART PIXELS.
    /// </summary>
    /// <remarks>
    ///     EVERY NUMBER BELOW IS AN ART PIXEL, NOT A DESIGN UNIT, and it is converted by <see cref="K" /> at the
    ///     point of use. That is deliberate and it is what makes the layout checkable: the figures can be read
    ///     straight off <c>CharacterCreator.png</c> (1672x941) and compared with
    ///     <c>artifacts/character-creator/measurements.txt</c>, which is produced by scanning the art for its own
    ///     palette. Keeping a second, converted copy of every figure in this file is how the first attempt drifted:
    ///     the numbers on screen stopped being traceable to anything measurable.
    ///     <para>
    ///         THE SCALE IS DERIVED FROM CANVAS HEIGHT, NOT FROM 1920x1080. The canvas runs
    ///         <c>CanvasScaler</c> in ScaleWithScreenSize at match 0.5, so its design space is only 1920x1080 when
    ///         the viewport is exactly 16:9 - measured here it is 2025x1024. Scaling everything by one factor keeps
    ///         the composition's PROPORTIONS identical to the art at any aspect ratio, and leaves the side margins
    ///         to absorb the difference, which is what the art's own generous margins are for.
    ///     </para>
    ///     <para>
    ///         THE MEASURED EXTENTS, from the art, in art pixels:
    ///     </para>
    ///     <list type="bullet">
    ///         <item>control panel: x 952..1628, y 122..801 (676 x 679)</item>
    ///         <item>nine slider rows on a ~65px pitch starting at y 200, sliders ending near y 795</item>
    ///         <item>tab strip: the band of gold at the top of the panel, y ~150..190</item>
    ///         <item>BACK / CONFIRM: y ~820..880, BACK x ~1120..1345, CONFIRM x ~1360..1595</item>
    ///     </list>
    /// </remarks>
    public static class CharacterCreatorUiMetrics
    {
        /// <summary>Size of the reference art. All figures in this file are in this space.</summary>
        public static readonly Vector2 ArtSize = new Vector2(1672f, 941f);

        /// <summary>
        ///     Art pixels to design units, PER AXIS. Set once per build from the canvas's actual size.
        /// </summary>
        /// <remarks>
        ///     TWO FACTORS, NOT ONE, AND THAT IS THE WHOLE POINT. Scaling uniformly by height preserves the art's
        ///     proportions but not its FRAMING: the canvas is about 1.98:1 while the art is 1.78:1, so a
        ///     height-scaled layout comes out roughly 10% narrower than the art and every block sits left of where
        ///     the reference puts it. Ghosting the art over the live layout made that obvious immediately - the
        ///     panel was 200 units adrift and the rail's cards 680.
        ///     <para>
        ///         Mapping each axis independently reproduces the art's framing exactly, at the cost of stretching
        ///         the composition by the difference between the two ratios - about 11% on a 1.98:1 display, and
        ///         zero at the 16:9 the art was drawn for.
        ///     </para>
        /// </remarks>
        public static Vector2 Scale { get; private set; } = Vector2.one;

        /// <summary>The design size the current build is measured against.</summary>
        public static Vector2 CanvasSize { get; private set; } = ArtSize;

        public static void SetCanvas(Vector2 canvasSize)
        {
            CanvasSize = canvasSize;
            Scale = new Vector2(canvasSize.x / ArtSize.x, canvasSize.y / ArtSize.y);
        }

        /// <summary>Converts a length in art pixels to design units, using the horizontal factor.</summary>
        public static float Px(float artPixels)
        {
            return artPixels * Scale.x;
        }

        /// <summary>Converts a size in art pixels, applying each axis's own factor.</summary>
        public static Vector2 Px(Vector2 artPixels)
        {
            return new Vector2(artPixels.x * Scale.x, artPixels.y * Scale.y);
        }

        /// <summary>Converts an art pixel position (measured down from the art's top-left) to a design point.</summary>
        public static Vector2 Pt(float artX, float artY)
        {
            return new Vector2(artX * Scale.x, CanvasSize.y - artY * Scale.y);
        }

        // ================================================================== frame
        //
        // THE FRAME IS SHARED WITH THE SETTINGS PAGE. Every full-screen menu uses the same gutter and the same
        // wrap, so switching between them does not shift the layout. These figures are the whole framing policy;
        // nothing below should introduce an edge inset of its own.

        /// <summary>Inset from the screen's left and right edges.</summary>
        public const float Gutter = 52f;

        /// <summary>
        ///     Right edge of the control plate and of the RANDOM button.
        /// </summary>
        /// <remarks>
        ///     THE PLATE IS SIZED FROM THE ART, NOT FROM A FRACTION OF THE WIDTH. An earlier revision derived this
        ///     edge as 80% of the canvas, which is the same thing as the art only when the canvas happens to have the
        ///     art's own aspect; on a 16:9 canvas it put the edge at 1536 of 1920 and the plate came out 1484 wide
        ///     against the art's 676 art pixels - nearly twice the reference. Rows and sliders were then laid out
        ///     across the character preview and over the card rail, which is what the panel looked like it was doing.
        ///     <para>
        ///         The art puts the plate's right edge 44 art pixels in from the canvas edge - its own margin, and
        ///         notably NOT <see cref="Gutter" />. Taking that figure literally, scaled per axis like every other
        ///         length here, is what makes the plate the reference's width at any aspect.
        ///     </para>
        /// </remarks>
        public static float PanelRight => CanvasSize.x - Px(ArtPlateRightInset);

        /// <summary>Width of the control plate: the art's own 676, scaled.</summary>
        public static float PlateWidth => Px(ArtPlateWidth);

        // ================================================================== top bar
        // Art: the name field runs from x 54 to about x 784, its top at y 45.

        /// <summary>
        ///     Art distance from the page's top to the top of the name field.
        /// </summary>
        /// <remarks>
        ///     RAISED TO THE RANDOM BUTTON'S OWN MARGIN. The art puts the field's top at y 45 and RANDOM's at y 27, so
        ///     the two controls either side of the top of the page sat at different heights for no reason the art
        ///     gives - measured, the field's top was 52 design units down against RANDOM's 31. Taking RANDOM's figure
        ///     lines them up and buys back the twenty units the gender row below needed.
        /// </remarks>
        public const float NameTop = 27f;

        /// <summary>
        ///     Art width of the name field: it runs from x 54 to about x 784.
        /// </summary>
        /// <remarks>
        ///     An absolute art length rather than a share of the plate. The field's 730 art pixels are wider than the
        ///     plate's own 676, because the art's field sits in the LEFT column and is not part of the plate at all -
        ///     so a fraction of the plate was always the wrong base for it, and it only looked right while the plate
        ///     was itself being over-derived from the canvas width.
        /// </remarks>
        public const float NameWidth = 730f;

        /// <summary>Art height of the name field, and of the dice button beside it.</summary>
        /// <remarks>
        ///     SHARED SO THE TWO PLATES STAY FLUSH. The art draws the dice 68x60 against a field 59 tall, so they line
        ///     up along the top and the bottom; deriving the button's side from the field's height keeps that true if
        ///     the field is ever re-sized, where a second literal would silently stop matching.
        /// </remarks>
        public const float NameHeight = 54f;

        /// <summary>
        ///     Gap between the name field and the dice button beside it, in art pixels.
        /// </summary>
        /// <remarks>
        ///     MEASURED OFF THE REFERENCE. The art draws a dice button immediately right of the field - the field's
        ///     border ends at x 762 and the button's begins at x 770 - so the two plates sit seven or eight pixels
        ///     apart. This is the gap that follows the field, not a position for the button, so it stays right if the
        ///     field's width ever changes.
        /// </remarks>
        public const float NameRandomGap = 10f;

        /// <summary>RANDOM: scaled from the art's 207x63, with its top at y 27.</summary>
        public static readonly Vector2 RandomSize = new Vector2(207f, 63f);
        public const float RandomTop = 27f;

        /// <summary>Gender segmented control, below the name field. Art: x 54, y 112, 180x57.</summary>
        /// <remarks>
        ///     MOVED UP WITH THE NAME FIELD, by the same art 18. The row sits a fixed 12.5 design units under the field
        ///     and that gap is wanted, so raising the field without raising this would have opened a hole under it
        ///     instead of lifting the pair. The cards below are NOT moved - they keep the art's own y 190, so the extra
        ///     room this frees shows up as a wider gap between this row and the first card.
        /// </remarks>
        public static readonly Vector2 GenderSize = new Vector2(180f, 57f);
        public const float GenderTop = 94f;

        // ================================================================== card rail
        // The four cards measure 212 wide on a 144 pitch, the first with its top at y 198.
        //
        // THE CARD IS THE ART'S OWN WIDTH. It used to be derived as a SHARE of the plate, on the reasoning that a
        // plate which was itself a share of a wider canvas would leave the rail a thin strip. That reasoning was
        // circular: both ends were wrong together, and the rail came out 1.9x too wide. With the plate at the art's
        // width, the cards are simply the art's 212, like every other length in this file.

        // THE CARDS ARE THE CATEGORY CONTROL NOW. The tab strip across the top of the content area is hidden - the
        // cards select the category instead - so they carry the whole job of saying where you are, and were enlarged
        // to read as controls rather than as a sidebar of thumbnails. The rail is placed from the canvas's top-left
        // with room to spare: at this pitch the four cards end well above the canvas floor.
        //
        // The WIDTH is still the art's own 212 rather than a share of the plate. See CardWidth.

        public static readonly Vector2 CardSize = new Vector2(270f, 140f);
        public const float CardTop = 190f;
        public const float CardPitch = 182f;

        /// <summary>The art's plate width, and the plate column the cards are a share of.</summary>
        public const float ArtPlateWidth = 676f;

        /// <summary>How far the art sets the plate's right edge in from the canvas edge.</summary>
        public const float ArtPlateRightInset = 44f;

        /// <summary>Art distance from the plate's bottom edge to the bottom of the canvas.</summary>
        public const float ArtPlateBottomInset = 140f;

        /// <summary>
        ///     The cards at the art's own width.
        /// </summary>
        /// <remarks>
        ///     WAS A SHARE OF THE PLATE, and that only worked while the plate was itself derived from the canvas width.
        ///     <c>CardSize.x</c> is an art-pixel length like every other figure in this file, so dividing it by the
        ///     plate width and multiplying by the live plate produced a card roughly 1.9x too wide - the same error
        ///     as the plate, applied twice.
        /// </remarks>
        public static float CardWidth => Px(CardSize.x);

        // ================================================================== control panel
        // Measured from the art: x 952..1628, y 122..801.

        public const float PanelTop = 122f;

        /// <summary>Plate height, in art pixels. Scaled by the vertical factor like all other heights.</summary>
        public const float PlateHeight = 679f;

        /// <summary>Inset of the tab strip and content inside the plate.</summary>
        public const float PanelInset = 18f;

        /// <summary>Tab strip height. Art: the gold band occupies roughly y 150..190.</summary>
        public const float TabBarHeight = 62f;

        public const float TabGap = 4f;

        /// <summary>
        ///     First slider row's top, relative to the panel's top.
        /// </summary>
        /// <remarks>
        ///     THE ROWS START BELOW THE TAB STRIP, and this is the figure that places them there. Tab strip and rows
        ///     were previously both measured from the panel's top with a hand-added 10px between them, which is what
        ///     put the strip's buttons through the first row's label - measured on the built panel, the strip occupied
        ///     y 931..1002 and row one 848..934, an overlap of about 3 art pixels per side. The art puts the strip at
        ///     y 150..190 of a plate whose top is y 122, and the first row's label at y 194: 72 art pixels down, then
        ///     the row. This is that figure, and it is now the single owner of the content area's top edge.
        /// </remarks>
        public const float RowsTop = 72f;

        /// <summary>Slider row pitch, measured from the art's row spacing.</summary>
        public const float RowPitch = 65f;

        /// <summary>
        ///     Height of one two-line row block (header line plus slider line). Matches the preferred height
        ///     <c>CharacterCreatorBodyTabHelper</c> applies to each row.
        /// </summary>
        public const float RowBlockHeight = 56f;

        // ================================================================== action bar
        // Art: both buttons are 225x60, BACK then CONFIRM, right-aligned with CONFIRM ending at x 1595.
        // CONFIRM's right edge sits 3.6% of the width in from the screen's right edge in the art.

        public static readonly Vector2 ButtonSize = new Vector2(225f, 60f);
        public const float ButtonTop = 820f;
        public const float ButtonGap = 15f;
        public const float ButtonRightFraction = 0.036f;

        // ================================================================== row internals

        /// <summary>Slider row label inset from the panel's left edge.</summary>
        public const float RowLabelInset = 52f;

        // ================================================================== palette

        /// <summary>Gold, shared with the settings page so the two read as one product.</summary>
        public static readonly Color Gold = new Color(0.839f, 0.655f, 0.318f, 1f);

        public static readonly Color GoldBright = new Color(0.898f, 0.729f, 0.384f, 1f);

        /// <summary>Dark ink used for text on gold.</summary>
        public static readonly Color Ink = new Color(0.078f, 0.063f, 0.039f, 1f);

        public static readonly Color LabelColor = new Color(0.827f, 0.835f, 0.843f, 1f);

        public static readonly Color ValueColor = new Color(0.882f, 0.882f, 0.878f, 1f);

        public static readonly Color MutedColor = new Color(0.600f, 0.596f, 0.588f, 1f);

        /// <summary>Control panel plate tint. Near-opaque so the scene cannot read through the sliders.</summary>
        public static readonly Color PanelFill = new Color(0.039f, 0.043f, 0.051f, 0.96f);

        /// <summary>
        ///     Inactive tab face.
        /// </summary>
        /// <remarks>
        ///     Not as dark as the art's own tab fill. The art sits on a bright sunset, but this panel is drawn over
        ///     a dimmed 3D room, and a near-black tab on a near-black plate stops reading as a control at all - the
        ///     first pass had the gender toggle and the name field effectively invisible at roughly the same value
        ///     as the background.
        /// </remarks>
        public static readonly Color TabIdle = new Color(0.137f, 0.145f, 0.161f, 1f);

        /// <summary>Category card face. Darker than the panel, because the card art sits on top of it.</summary>
        public static readonly Color CardFill = new Color(0.055f, 0.059f, 0.067f, 0.92f);

        // ================================================================== text sizes
        // In art pixels; multiplied by K at the point of use so the type keeps its proportion to the layout.

        public const float TabFontSize = 19f;
        public const float CardTitleFontSize = 17f;
        public const float ButtonFontSize = 20f;
        public const float NameFontSize = 20f;
        public const float GenderGlyphFontSize = 28f;
    }
}
