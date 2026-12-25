namespace Starbright;


internal static class MaskFilter
{
    public static byte[] Apply(byte[] pixels, int w, int h, int feather, int grow, bool invert)
    {
        if (pixels == null) throw new ArgumentNullException(nameof(pixels));
        if (w <= 0) throw new ArgumentOutOfRangeException(nameof(w), "w must be > 0");
        if (h <= 0) throw new ArgumentOutOfRangeException(nameof(h), "h must be > 0");
        if (pixels.Length != (long)w * h)
            throw new ArgumentException("pixels.Length must equal w * h", nameof(pixels));
        if (feather < 0 || feather > 48)
            throw new ArgumentOutOfRangeException(nameof(feather), "feather must be in 0..48");
        if (grow < -32 || grow > 32)
            throw new ArgumentOutOfRangeException(nameof(grow), "grow must be in -32..32");

        byte[] a = (byte[])pixels.Clone();   // working buffer, never the caller's array
        byte[] b = new byte[a.Length];       // second buffer

        if (grow != 0)
        {
            int r = Math.Abs(grow);
            bool takeMax = grow > 0;
            int[] dq = new int[Math.Max(w, h) + 2 * r + 1];
            for (int y = 0; y < h; y++)      // horizontal max/min
                LineExtreme(a, y * w, 1, w, r, takeMax, b, y * w, 1, dq);
            for (int x = 0; x < w; x++)      // vertical max/min
                LineExtreme(b, x, w, h, r, takeMax, a, x, w, dq);
        }

        if (feather > 0)
        {
            int r = Math.Max(1, feather / 3);
            for (int pass = 0; pass < 3; pass++)
            {
                BoxH(a, b, w, h, r);
                BoxV(b, a, w, h, r);
            }
        }

        if (invert)
            for (int i = 0; i < a.Length; i++)
                a[i] = (byte)(255 - a[i]);

        return a;
    }

    static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

    // Sliding-window max (takeMax) or min along one strided line, edge-clamped, O(n + r).
    static void LineExtreme(byte[] src, int sStart, int sStride, int n, int r, bool takeMax,
                            byte[] dst, int dStart, int dStride, int[] dq)
    {
        int head = 0, tail = 0;
        int total = n + 2 * r;
        for (int i = 0; i < total; i++)
        {
            byte v = src[sStart + Clamp(i - r, 0, n - 1) * sStride];
            while (tail > head)
            {
                byte bv = src[sStart + Clamp(dq[tail - 1] - r, 0, n - 1) * sStride];
                if (takeMax ? bv <= v : bv >= v) tail--; else break;
            }
            dq[tail++] = i;
            int minI = i - 2 * r;
            while (dq[head] < minI) head++;
            if (i >= 2 * r)
                dst[dStart + (i - 2 * r) * dStride] =
                    src[sStart + Clamp(dq[head] - r, 0, n - 1) * sStride];
        }
    }

    static void BoxH(byte[] src, byte[] dst, int w, int h, int r)
    {
        int win = 2 * r + 1, half = win / 2;
        for (int y = 0; y < h; y++)
        {
            int row = y * w, sum = 0;
            for (int k = -r; k <= r; k++) sum += src[row + Clamp(k, 0, w - 1)];
            for (int x = 0; x < w; x++)
            {
                dst[row + x] = (byte)((sum + half) / win);
                sum -= src[row + Clamp(x - r, 0, w - 1)];
                sum += src[row + Clamp(x + r + 1, 0, w - 1)];
            }
        }
    }

    static void BoxV(byte[] src, byte[] dst, int w, int h, int r)
    {
        int win = 2 * r + 1, half = win / 2;
        int[] sum = new int[w];
        for (int k = -r; k <= r; k++)
        {
            int row = Clamp(k, 0, h - 1) * w;
            for (int x = 0; x < w; x++) sum[x] += src[row + x];
        }
        for (int y = 0; y < h; y++)
        {
            int outRow = y * w;
            for (int x = 0; x < w; x++) dst[outRow + x] = (byte)((sum[x] + half) / win);
            int remRow = Clamp(y - r, 0, h - 1) * w;
            int addRow = Clamp(y + r + 1, 0, h - 1) * w;
            for (int x = 0; x < w; x++) sum[x] += src[addRow + x] - src[remRow + x];
        }
    }
}
