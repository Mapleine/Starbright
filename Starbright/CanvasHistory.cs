using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Starbright;

// Dispatcher-owned. The original and active preview stay available without disk I/O.
// Inactive edits share a byte budget. Each spill owns exactly one delete-on-close handle.
internal sealed class CanvasHistory : IDisposable
{
    readonly List<Frame> frames;
    readonly long budget;
    readonly string scratch;
    public int Index { get; private set; }
    public BitmapSource Current => frames[Index].Image!;
    internal long CachedBytes => frames.Skip(1).Where(f => f.Image != null && f != frames[Index]).Sum(f => f.Bytes);

    public CanvasHistory(BitmapSource original, long budget = 32L << 20, string? scratch = null)
    {
        frames = [new Frame(original)];
        this.budget = budget;
        this.scratch = scratch ?? Path.GetTempPath();
    }

    public void Push(BitmapSource image)
    {
        if (!image.IsFrozen) image.Freeze();
        // WIC transforms can pin every previous source even after eviction.
        if (image is CroppedBitmap or TransformedBitmap or FormatConvertedBitmap)
        {
            image = new WriteableBitmap(image);
            image.Freeze();
        }
        var next = new Frame(image);
        Reserve(Index, -1);
        for (int i = frames.Count - 1; i > Index; --i)
        {
            frames[i].Dispose();
            frames.RemoveAt(i);
        }
        frames.Add(next);
        Index++;
    }

    public bool Move(int delta)
    {
        int target = Index + delta;
        if (target < 0 || target >= frames.Count) return false;
        var image = frames[target].Read();
        Reserve(frames.Count - 1, target);
        frames[target].Image = image;
        Index = target;
        return true;
    }

    // Keep the old cursor and redo branch usable until all required writes succeed.
    void Reserve(int last, int target)
    {
        long remaining = budget;
        foreach (int i in Enumerable.Range(1, last).Where(i => i != target && frames[i].Image != null)
                     .OrderBy(i => Math.Abs(i - Index)))
        {
            var frame = frames[i];
            if (frame.Bytes <= remaining) remaining -= frame.Bytes;
            else frame.Spill(scratch);
        }
    }

    public void Dispose()
    {
        foreach (var frame in frames) frame.Dispose();
        frames.Clear();
    }

    sealed class Frame : IDisposable
    {
        public BitmapSource? Image;
        readonly int width, height, stride;
        readonly double dpiX, dpiY;
        readonly PixelFormat format;
        readonly BitmapPalette? palette;
        FileStream? file;
        public long Bytes => (long)stride * height;

        public Frame(BitmapSource image)
        {
            Image = image;
            width = image.PixelWidth;
            height = image.PixelHeight;
            dpiX = image.DpiX;
            dpiY = image.DpiY;
            format = image.Format;
            palette = image.Palette;
            stride = checked((width * format.BitsPerPixel + 7) / 8);
        }

        // Bounded stripes avoid allocating a second full-size managed pixel array.
        void Transfer(Action<Int32Rect, byte[], int> transfer)
        {
            int rows = Math.Min(height, Math.Max(1, 65536 / stride));
            var buffer = new byte[rows * stride];
            for (int y = 0; y < height; y += rows)
            {
                int count = Math.Min(rows, height - y);
                transfer(new Int32Rect(0, y, width, count), buffer, count * stride);
            }
        }

        public void Spill(string directory)
        {
            if (file == null)
            {
                var stream = new FileStream(Path.Combine(directory, Path.GetRandomFileName()),
                    new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite,
                        Share = FileShare.None, Options = FileOptions.DeleteOnClose, PreallocationSize = Bytes });
                try
                {
                    Transfer((rect, buffer, length) => {
                        Image!.CopyPixels(rect, buffer, stride, 0);
                        stream.Write(buffer, 0, length);
                    });
                    stream.Flush();
                    file = stream;
                }
                catch { stream.Dispose(); throw; }
            }
            Image = null;
        }

        public BitmapSource Read()
        {
            if (Image != null) return Image;
            var restored = new WriteableBitmap(width, height, dpiX, dpiY, format, palette);
            file!.Position = 0;
            Transfer((rect, buffer, length) => {
                file.ReadExactly(buffer, 0, length);
                restored.WritePixels(rect, buffer, stride, 0);
            });
            restored.Freeze();
            return restored;
        }

        public void Dispose() => file?.Dispose();
    }
}
