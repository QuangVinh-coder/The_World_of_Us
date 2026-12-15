using System.Collections.Generic;
using UnityEngine;

namespace GameProject3D.Presentation.Editor
{
    /// <summary>
    /// Minimal deterministic 5x7 bitmap text rasterizer for stamping frame indices, timestamps,
    /// and combat phases directly onto Unity URP filmstrip PNGs without external font dependencies.
    /// </summary>
    internal static class FilmstripLabelDrawer
    {
        private static readonly Dictionary<char, string[]> GlyphRows = new Dictionary<char, string[]>
        {
            ['A'] = new[] { "01110", "10001", "10001", "11111", "10001", "10001", "10001" },
            ['B'] = new[] { "11110", "10001", "10001", "11110", "10001", "10001", "11110" },
            ['C'] = new[] { "01110", "10001", "10000", "10000", "10000", "10001", "01110" },
            ['D'] = new[] { "11110", "10001", "10001", "10001", "10001", "10001", "11110" },
            ['E'] = new[] { "11111", "10000", "10000", "11110", "10000", "10000", "11111" },
            ['F'] = new[] { "11111", "10000", "10000", "11110", "10000", "10000", "10000" },
            ['G'] = new[] { "01110", "10001", "10000", "10111", "10001", "10001", "01110" },
            ['H'] = new[] { "10001", "10001", "10001", "11111", "10001", "10001", "10001" },
            ['I'] = new[] { "01110", "00100", "00100", "00100", "00100", "00100", "01110" },
            ['K'] = new[] { "10001", "10010", "10100", "11000", "10100", "10010", "10001" },
            ['L'] = new[] { "10000", "10000", "10000", "10000", "10000", "10000", "11111" },
            ['M'] = new[] { "10001", "11011", "10101", "10101", "10001", "10001", "10001" },
            ['N'] = new[] { "10001", "11001", "10101", "10011", "10001", "10001", "10001" },
            ['O'] = new[] { "01110", "10001", "10001", "10001", "10001", "10001", "01110" },
            ['P'] = new[] { "11110", "10001", "10001", "11110", "10000", "10000", "10000" },
            ['R'] = new[] { "11110", "10001", "10001", "11110", "10100", "10010", "10001" },
            ['S'] = new[] { "01111", "10000", "10000", "01110", "00001", "00001", "11110" },
            ['T'] = new[] { "11111", "00100", "00100", "00100", "00100", "00100", "00100" },
            ['U'] = new[] { "10001", "10001", "10001", "10001", "10001", "10001", "01110" },
            ['V'] = new[] { "10001", "10001", "10001", "10001", "10001", "01010", "00100" },
            ['W'] = new[] { "10001", "10001", "10001", "10101", "10101", "11011", "10001" },
            ['X'] = new[] { "10001", "10001", "01010", "00100", "01010", "10001", "10001" },
            ['Y'] = new[] { "10001", "10001", "01010", "00100", "00100", "00100", "00100" },
            ['0'] = new[] { "01110", "10011", "10101", "10101", "11001", "10001", "01110" },
            ['1'] = new[] { "00100", "01100", "00100", "00100", "00100", "00100", "01110" },
            ['2'] = new[] { "01110", "10001", "00001", "00110", "01000", "10000", "11111" },
            ['3'] = new[] { "11110", "00001", "00001", "01110", "00001", "00001", "11110" },
            ['4'] = new[] { "00010", "00110", "01010", "10010", "11111", "00010", "00010" },
            ['5'] = new[] { "11111", "10000", "11110", "00001", "00001", "10001", "01110" },
            ['6'] = new[] { "01110", "10000", "11110", "10001", "10001", "10001", "01110" },
            ['7'] = new[] { "11111", "00001", "00010", "00100", "01000", "01000", "01000" },
            ['8'] = new[] { "01110", "10001", "10001", "01110", "10001", "10001", "01110" },
            ['9'] = new[] { "01110", "10001", "10001", "01111", "00001", "00010", "01100" },
            ['.'] = new[] { "00000", "00000", "00000", "00000", "00000", "01100", "01100" },
            [':'] = new[] { "00000", "00100", "00100", "00000", "00100", "00100", "00000" },
            ['/'] = new[] { "00001", "00010", "00010", "00100", "01000", "01000", "10000" },
            ['-'] = new[] { "00000", "00000", "00000", "11111", "00000", "00000", "00000" },
            ['='] = new[] { "00000", "00000", "11111", "00000", "11111", "00000", "00000" },
            [' '] = new[] { "00000", "00000", "00000", "00000", "00000", "00000", "00000" }
        };

        /// <summary>
        /// Draws a solid dark header banner and crisp uppercase bitmap text onto a Texture2D.
        /// Coordinates use Unity texture space (y = 0 at bottom).
        /// </summary>
        public static void DrawBannerLabel(
            Texture2D targetTexture,
            int originX,
            int originY,
            int bannerWidth,
            int bannerHeight,
            Color bannerColor,
            Color textColor,
            string labelText,
            int pixelScale = 2)
        {
            FillRectangle(targetTexture, originX, originY, bannerWidth, bannerHeight, bannerColor);
            if (string.IsNullOrEmpty(labelText))
            {
                return;
            }

            string upperText = labelText.ToUpperInvariant();
            int cursorX = originX + 10;
            int glyphHeight = 7 * pixelScale;
            int textTopY = originY + (bannerHeight + glyphHeight) / 2;

            for (int characterIndex = 0; characterIndex < upperText.Length; ++characterIndex)
            {
                char character = upperText[characterIndex];
                if (!GlyphRows.TryGetValue(character, out string[] rows))
                {
                    rows = GlyphRows[' '];
                }

                for (int row = 0; row < rows.Length; ++row)
                {
                    string rowBits = rows[row];
                    for (int column = 0; column < rowBits.Length; ++column)
                    {
                        if (rowBits[column] != '1')
                        {
                            continue;
                        }

                        int drawX = cursorX + column * pixelScale;
                        int drawY = textTopY - (row + 1) * pixelScale;
                        FillRectangle(targetTexture, drawX, drawY, pixelScale, pixelScale, textColor);
                    }
                }

                cursorX += 6 * pixelScale;
            }
        }

        public static void FillRectangle(Texture2D targetTexture, int startX, int startY, int width, int height, Color color)
        {
            int clampedStartX = Mathf.Clamp(startX, 0, targetTexture.width);
            int clampedStartY = Mathf.Clamp(startY, 0, targetTexture.height);
            int clampedEndX = Mathf.Clamp(startX + width, 0, targetTexture.width);
            int clampedEndY = Mathf.Clamp(startY + height, 0, targetTexture.height);

            for (int y = clampedStartY; y < clampedEndY; ++y)
            {
                for (int x = clampedStartX; x < clampedEndX; ++x)
                {
                    targetTexture.SetPixel(x, y, color);
                }
            }
        }
    }
}
