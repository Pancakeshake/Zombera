// BitmapFont.cs — a 5x7 bitmap font and text drawing for the lab's PNG frames (no sandbox font is linked).
using System;
using Zombera.Sandbox.Render;

namespace Zombera.BuildingLab.Render
{
    public static class BitmapFont
    {
        public const int GlyphWidth = 5;
        public const int GlyphHeight = 7;

        private const string A = "0E11111F111111";
        private const string B = "1E11111E11111E";
        private const string C = "0E11101010110E";
        private const string D = "1E11111111111E";
        private const string E = "1F10101E10101F";
        private const string F = "1F10101E101010";
        private const string G = "0E11101711110F";
        private const string H = "1111111F111111";
        private const string I = "0E04040404040E";
        private const string J = "0702020202120C";
        private const string K = "11121418141211";
        private const string L = "1010101010101F";
        private const string M = "111B1515111111";
        private const string N = "11191513111111";
        private const string O = "0E11111111110E";
        private const string P = "1E11111E101010";
        private const string Q = "0E11111115120D";
        private const string R = "1E11111E141211";
        private const string S = "0F10100E01011E";
        private const string T = "1F040404040404";
        private const string U = "1111111111110E";
        private const string V = "11111111110A04";
        private const string W = "1111111515150A";
        private const string X = "11110A040A1111";
        private const string Y = "11110A04040404";
        private const string Z = "1F01020408101F";
        private const string D0 = "0E11131519110E";
        private const string D1 = "040C040404040E";
        private const string D2 = "0E11010204081F";
        private const string D3 = "1F02040201110E";
        private const string D4 = "02060A121F0202";
        private const string D5 = "1F101E0101110E";
        private const string D6 = "0608101E11110E";
        private const string D7 = "1F010204080808";
        private const string D8 = "0E11110E11110E";
        private const string D9 = "0E11110F01020C";
        private const string Dot = "00000000000C0C";
        private const string Colon = "000C0C000C0C00";
        private const string Dash = "0000001F000000";
        private const string Slash = "01020204081010";
        private const string EqualsRow = "00001F001F0000";
        private const string LParen = "02040808080402";
        private const string RParen = "08040202020408";
        private const string Percent = "191A0204080B13";
        private const string Comma = "00000000000C0408";
        private const string Plus = "0004041F040400";
        private const string Star = "000A041F040A00";
        private const string Question = "0E110102040004";
        private const string Bang = "04040404040004";
        private const string Space = "00000000000000";

        public static void DrawText(Raster raster, int x, int y, string text, Rgb color, int scale = 1)
        {
            if (string.IsNullOrEmpty(text)) return;
            int cursor = x;
            for (int i = 0; i < text.Length; i++)
            {
                DrawGlyph(raster, cursor, y, text[i], color, scale);
                cursor += (GlyphWidth + 1) * scale;
            }
        }

        public static int Width(string text, int scale = 1)
        {
            return string.IsNullOrEmpty(text) ? 0 : (text.Length * (GlyphWidth + 1) - 1) * scale;
        }

        private static void DrawGlyph(Raster raster, int x, int y, char c, Rgb color, int scale)
        {
            string glyph = Glyph(c);
            for (int row = 0; row < GlyphHeight; row++)
            {
                int bits = Convert.ToInt32(glyph.Substring(row * 2, 2), 16);
                for (int col = 0; col < GlyphWidth; col++)
                {
                    if ((bits & (1 << (GlyphWidth - 1 - col))) == 0) continue;
                    for (int sy = 0; sy < scale; sy++)
                    {
                        for (int sx = 0; sx < scale; sx++)
                            raster.SetPixel(x + col * scale + sx, y + row * scale + sy, color);
                    }
                }
            }
        }

        private static string Glyph(char c)
        {
            switch (char.ToUpperInvariant(c))
            {
                case 'A': return A;
                case 'B': return B;
                case 'C': return C;
                case 'D': return D;
                case 'E': return E;
                case 'F': return F;
                case 'G': return G;
                case 'H': return H;
                case 'I': return I;
                case 'J': return J;
                case 'K': return K;
                case 'L': return L;
                case 'M': return M;
                case 'N': return N;
                case 'O': return O;
                case 'P': return P;
                case 'Q': return Q;
                case 'R': return R;
                case 'S': return S;
                case 'T': return T;
                case 'U': return U;
                case 'V': return V;
                case 'W': return W;
                case 'X': return X;
                case 'Y': return Y;
                case 'Z': return Z;
                case '0': return D0;
                case '1': return D1;
                case '2': return D2;
                case '3': return D3;
                case '4': return D4;
                case '5': return D5;
                case '6': return D6;
                case '7': return D7;
                case '8': return D8;
                case '9': return D9;
                case '.': return Dot;
                case ':': return Colon;
                case '-': return Dash;
                case '/': return Slash;
                case '=': return EqualsRow;
                case '(': return LParen;
                case ')': return RParen;
                case '%': return Percent;
                case ',': return Comma;
                case '+': return Plus;
                case '*': return Star;
                case '?': return Question;
                case '!': return Bang;
                default: return Space;
            }
        }
    }
}
