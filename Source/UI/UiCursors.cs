using UnityEngine;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Mouse cursors for the floating document windows: a four-way "move" arrow
    /// (drag a window) and a diagonal "resize" arrow (the corner grip). Both are
    /// generated as textures at runtime, so nothing has to be added to the asset
    /// bundle. The game never touches <see cref="Cursor"/>, so the cursor set
    /// here is not overwritten.
    /// </summary>
    internal static class UiCursors
    {
        private const int Size = 32;

        private static Texture2D move;
        private static Texture2D resize;

        public static void SetMove()
        {
            if (move == null)
                move = Build(DrawMove);
            Apply(move);
        }

        public static void SetResize()
        {
            if (resize == null)
                resize = Build(DrawResize);
            Apply(resize);
        }

        public static void Reset()
        {
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        }

        private static void Apply(Texture2D texture)
        {
            if (texture != null)
                Cursor.SetCursor(texture, new Vector2(texture.width * 0.5f, texture.height * 0.5f), CursorMode.Auto);
        }

        /// <summary>Renders a filled shape to a texture with a 1px black outline.</summary>
        private static Texture2D Build(System.Action<bool[,]> draw)
        {
            var filled = new bool[Size, Size];
            draw(filled);

            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            tex.name = "EnigmaCursor";
            tex.filterMode = FilterMode.Point;

            var pixels = new Color32[Size * Size];
            var white = new Color32(255, 255, 255, 255);
            var black = new Color32(0, 0, 0, 255);
            var clear = new Color32(0, 0, 0, 0);

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    Color32 c;
                    if (filled[x, y])
                        c = white;
                    else if (HasFilledNeighbour(filled, x, y))
                        c = black;
                    else
                        c = clear;
                    pixels[y * Size + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        private static bool HasFilledNeighbour(bool[,] filled, int x, int y)
        {
            if (x > 0 && filled[x - 1, y]) return true;
            if (x < Size - 1 && filled[x + 1, y]) return true;
            if (y > 0 && filled[x, y - 1]) return true;
            if (y < Size - 1 && filled[x, y + 1]) return true;
            return false;
        }

        /// <summary>Four-way move arrow (plus shape with arrowheads).</summary>
        private static void DrawMove(bool[,] p)
        {
            // Shafts.
            for (int x = 3; x <= 28; x++)
            {
                p[x, 15] = true;
                p[x, 16] = true;
            }
            for (int y = 3; y <= 28; y++)
            {
                p[15, y] = true;
                p[16, y] = true;
            }

            // Arrowheads: tip at the edge, widening back towards the centre.
            for (int i = 0; i <= 6; i++)
            {
                int xr = 29 - i;
                int yr = 29 - i;
                for (int d = 0; d <= i; d++)
                {
                    p[xr, 16 - d] = true;
                    p[xr, 16 + d] = true;
                    p[2 + i, 16 - d] = true;
                    p[2 + i, 16 + d] = true;
                    p[16 - d, yr] = true;
                    p[16 + d, yr] = true;
                    p[16 - d, 2 + i] = true;
                    p[16 + d, 2 + i] = true;
                }
            }
        }

        /// <summary>Diagonal double arrow for the corner resize grip.</summary>
        private static void DrawResize(bool[,] p)
        {
            // Shaft (thick diagonal from top-left to bottom-right).
            for (int t = 0; t <= 20; t++)
            {
                p[6 + t, 6 + t] = true;
                p[7 + t, 6 + t] = true;
                p[6 + t, 7 + t] = true;
            }

            // Arrowhead at the bottom-right corner.
            for (int i = 0; i <= 8; i++)
            {
                p[27 - i, 27] = true;
                p[27, 27 - i] = true;
            }

            // Arrowhead at the top-left corner.
            for (int i = 0; i <= 8; i++)
            {
                p[4 + i, 4] = true;
                p[4, 4 + i] = true;
            }
        }
    }
}
