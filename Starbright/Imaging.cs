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
    internal static BitmapSource Read(string file, int thumb = 0)
    {
        using var stream = File.OpenRead(file);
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
    internal static byte[] Mask(StrokeCollection strokes, int w, int h)
    {
        if (strokes.Count == 0) throw new ArgumentException("Paint the part you want to change first.");
        return Encode(Draw(w, h, g =>
        {
            g.DrawRectangle(Brushes.Black, null, new(0, 0, w, h));
            foreach (var stroke in strokes)
            {
                var attr = stroke.DrawingAttributes.Clone();
                attr.Color = Colors.White;
                stroke.Draw(g, attr);
            }
        }));
    }
}

class MaskWindow : Window
{
    readonly InkCanvas ink;
    public StrokeCollection Strokes => ink.Strokes;
    public MaskWindow(Window owner, BitmapSource picture, StrokeCollection prior)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Owner = owner;
        Title = "Starbright   ·   Paint mask";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(875, SystemParameters.WorkArea.Width);
        Height = Math.Min(824, SystemParameters.WorkArea.Height);
        MinHeight = 410;
        MinWidth = 635;
        var panel = new DockPanel { Margin = new Thickness(18) };
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        var brush = new Slider { Minimum = 8, Maximum = 190, Value = 65, Width = 130, VerticalAlignment = VerticalAlignment.Center };
        ink = new InkCanvas
        {
            Width = picture.PixelWidth,
            Height = picture.PixelHeight,
            Background = Brushes.Transparent,
            Opacity = .62,
            Strokes = prior.Clone(),
            ClipToBounds = true,
            DefaultDrawingAttributes = new DrawingAttributes { Color = Color.FromRgb(20, 214, 255), Width = 65, Height = 65, IgnorePressure = true }
        };
        brush.ValueChanged += (_, _) => ink.DefaultDrawingAttributes.Width = ink.DefaultDrawingAttributes.Height = brush.Value;
        bar.Children.Add(new TextBlock { Text = "Brush size    ", VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(brush);
        Button Tool(string name, Action action)
        {
            var button = new Button { Content = name, Margin = new Thickness(10, 0, 0, 0) };
            button.Click += (_, _) => action();
            bar.Children.Add(button);
            return button;
        }
        var history = new List<StrokeCollection> { Strokes.Clone() };
        int index = 0;
        bool restoring = false;
        Strokes.StrokesChanged += (_, _) =>
        {
            if (restoring) return;
            history.RemoveRange(index + 1, history.Count - index - 1);
            history.Add(Strokes.Clone());
            if (history.Count > 40) history.RemoveAt(0);
            index = history.Count - 1;
        };
        void Jump(int step)
        {
            if (index + step < 0 || index + step >= history.Count) return;
            restoring = true;
            index += step;
            Strokes.Clear();
            Strokes.Add(history[index].Clone());
            restoring = false;
        }
        Tool("Paint", () => ink.EditingMode = InkCanvasEditingMode.Ink);
        Tool("Erase", () => ink.EditingMode = InkCanvasEditingMode.EraseByPoint);
        ink.EraserShape = new EllipseStylusShape(brush.Value,brush.Value);
        brush.ValueChanged += (_,_) => ink.EraserShape = new EllipseStylusShape(brush.Value,brush.Value);
        Tool("Undo", () => Jump(-1));
        Tool("Redo", () => Jump(1));
        Tool("Clear", () => Strokes.Clear());
        Tool("Cancel", () => DialogResult = false).IsCancel = true;
        Tool("Use mask", () => DialogResult = true).Background = (Brush)Application.Current.FindResource("Blue");
        DockPanel.SetDock(bar, Dock.Top);
        panel.Children.Add(bar);
        var note = new TextBlock { Text = "Paint in blue to change an area. Everything outside the mask stays in place.", Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(note, Dock.Top);
        panel.Children.Add(note);
        var layers = new Grid { Width = ink.Width, Height = ink.Height };
        layers.Children.Add(new Image { Source = picture, Stretch = Stretch.Fill });
        layers.Children.Add(ink);
        panel.Children.Add(new Viewbox { Child = layers });
        Content = panel;
    }
}


