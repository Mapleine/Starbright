using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Starbright;

static class Imaging
{
    internal static BitmapSource Load(Stream stream, int thumb = 0)
    {
        var frame = new BitmapImage();
        frame.BeginInit();
        frame.CacheOption = BitmapCacheOption.OnLoad;
        frame.StreamSource = stream;
        if (thumb > 0) frame.DecodePixelWidth = thumb;
        frame.EndInit();
        frame.Freeze();
        return frame;
    }
    internal static FileStream OpenShared(string path) => new(path,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete);
    internal static BitmapSource Read(string file, int thumb = 0)
    {
        using var stream = OpenShared(file);
        return Load(stream, thumb);
    }
    internal static BitmapSource Sample()
    {
        using var stream = Application.GetResourceStream(new Uri("/Starbright;component/Art/Library.png", UriKind.Relative)).Stream;
        return Load(stream);
    }
    internal static byte[] Encode(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
    internal static BitmapSource Draw(int w, int h, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen()) draw(g);
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }
    internal static BitmapSource Fit(BitmapSource source, int w, int h)
    {
        double scale = Math.Max(w / (double)source.PixelWidth, h / (double)source.PixelHeight);
        double width = source.PixelWidth * scale, height = source.PixelHeight * scale;
        return Draw(w, h, g =>
        {
            g.DrawRectangle(Brushes.White, null, new(0, 0, w, h));
            g.DrawImage(source, new((w - width) / 2, (h - height) / 2, width, height));
        });
    }
    internal static byte[] Coverage(StrokeCollection strokes, int w, int h, MaskOptions options)
    {
        if (strokes.Count == 0) throw new ArgumentException("Paint the part you want to change first.");
        var image = Draw(w, h, g =>
        {
            g.DrawRectangle(Brushes.Black, null, new(0, 0, w, h));
            foreach (var stroke in strokes)
            {
                var attr = stroke.DrawingAttributes.Clone();
                attr.Color = Colors.White;
                stroke.Draw(g, attr);
            }
        });
        var pixels = new byte[w*h*4];
        image.CopyPixels(pixels,w*4,0);
        var gray = new byte[w*h];
        for(int i=0;i<gray.Length;i++) gray[i]=pixels[i*4];
        return MaskFilter.Apply(gray,w,h,options.Feather,options.Grow,options.Invert);
    }
    internal static byte[] Mask(StrokeCollection strokes,int w,int h,MaskOptions? options=null)
    {
        var gray=Coverage(strokes,w,h,options??new(0));
        if(!gray.Any(v=>v>0)) throw new ArgumentException("The mask is empty. Reduce contraction or paint a larger area.");
        return Encode(BitmapSource.Create(w,h,96,96,PixelFormats.Gray8,null,gray,w));
    }
}
