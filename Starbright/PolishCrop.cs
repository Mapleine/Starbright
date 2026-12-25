namespace Starbright;

/// <summary>Chooses a padded, 64-aligned local repair window around the painted mask.</summary>
static class PolishCrop
{
    public const int Alignment = CropOptions.Alignment;
    public const int MinContext = 192;
    public const int MaxContext = 256;
    public const long MinPixels = 768L * 768L;
    public const long MaxPixels = 1_200_000;

    /// <summary>
    /// Returns the local crop for canvases larger than the polish budget (the 2K sizes),
    /// or null when the whole canvas is already within budget or the mask is too large
    /// for a local crop (caller keeps the full-canvas path).
    /// </summary>
    public static CropOptions? Select(int width, int height, byte[] mask)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (mask.Length != (long)width * height)
            throw new ArgumentException("Mask size does not match the canvas.", nameof(mask));
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if ((long)width * height <= MaxPixels) return null;

        int x0 = width, y0 = height, x1 = -1, y1 = -1;
        for (int rowY = 0; rowY < height; rowY++)
        {
            int row = rowY * width;
            for (int colX = 0; colX < width; colX++)
            {
                if (mask[row + colX] == 0) continue;
                if (colX < x0) x0 = colX;
                if (colX > x1) x1 = colX;
                if (rowY < y0) y0 = rowY;
                if (rowY > y1) y1 = rowY;
            }
        }
        if (x1 < 0) return null;

        int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
        int pad = Math.Clamp(MinContext + (int)Math.Ceiling(Math.Max(bw, bh) / 4.0), MinContext, MaxContext);
        double needW = bw + 2L * pad, needH = bh + 2L * pad;
        double scale = Math.Max(1, Math.Sqrt(MinPixels / (needW * needH)));
        int cw = RoundUp((int)Math.Ceiling(needW * scale));
        int ch = RoundUp((int)Math.Ceiling(needH * scale));
        if (cw > width || ch > height || (long)cw * ch > MaxPixels) return null;

        double centerX = (x0 + x1) / 2.0, centerY = (y0 + y1) / 2.0;
        int x = Snap(centerX - cw / 2.0, width - cw);
        int y = Snap(centerY - ch / 2.0, height - ch);
        if (x > x0 || y > y0 || x + cw <= x1 || y + ch <= y1) return null;
        if (x == 0 && y == 0 && cw == width && ch == height) return null;
        return new CropOptions(x, y, cw, ch);
    }

    static int RoundUp(int value) => ((value + Alignment - 1) / Alignment) * Alignment;

    static int Snap(double desired, int max)
    {
        int value = (int)Math.Round(desired / Alignment, MidpointRounding.AwayFromZero) * Alignment;
        return Math.Clamp(value, 0, max);
    }
}
