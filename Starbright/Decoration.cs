using System.Windows;
using System.Windows.Media;

namespace Starbright;

class Sky : FrameworkElement
{
    internal static Point[] Nodes(double h)=>[new(18,h*.28),new(52,h*.19),new(41,h*.115),new(89,h*.082),new(100,h*.143),new(52,h*.19)];
    static readonly Geometry Star = Geometry.Parse("M0,-1 Q.09,-.1 .8,0 Q.09,.1 0,1 Q-.09,.1 -.8,0 Q-.09,-.1 0,-1Z");
    static readonly Brush Halo = new RadialGradientBrush(Color.FromArgb(104, 104, 192, 255), Color.FromArgb(0, 80, 143, 250));
    internal static void Spark(DrawingContext g, double x, double y, double r, Brush brush)
    {
        g.DrawEllipse(Halo, null, new(x, y), r * 2.3, r * 2.3);
        g.PushTransform(new MatrixTransform(r, 0, 0, r, x, y));
        g.DrawGeometry(brush, null, Star);
        g.Pop();
    }
    protected override void OnRender(DrawingContext g)
    {
        var rnd = new Random(624);
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        g.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        for (int i = 0; i < w * h / 1250; i++)
        {
            var p = new Point(w * rnd.NextDouble(), h * rnd.NextDouble());
            double r = .3 + rnd.NextDouble() * .94;
            g.PushOpacity(.2 + rnd.NextDouble() * .68);
            var ink = i % 5 == 0 ? Brushes.Wheat : Brushes.LightSkyBlue;
            if (i % 15 == 0) Spark(g, p.X, p.Y, r * 5 + 1, ink);
            else g.DrawEllipse(ink, null, p, r, r);
            g.Pop();
        }
        if (h > 220)
        {
            foreach (bool flip in new[] { true, false })
            {
                if (flip) g.PushTransform(new MatrixTransform(-1, 0, 0, -1, w, h));
                var stars=Nodes(h);
                var line = new Pen(new SolidColorBrush(Color.FromArgb(80, 147, 188, 241)), .8);
                for (int i = 1; i < stars.Length; i++) g.DrawLine(line, stars[i - 1], stars[i]);
                for (int i = 0; i < stars.Length - 1; i++) Spark(g, stars[i].X, stars[i].Y, i == 1 ? 8 : 3.7, i == 1 ? Brushes.Wheat : Brushes.LightBlue);
                if (flip) g.Pop();
            }
        }
        g.Pop();
    }
}
// Static glow keeps the compositor idle between workspace changes.
sealed class Stardust : FrameworkElement
{
    public bool Far {get;set;}
    public void Illuminate(bool enabled)
    {
        Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
        Opacity=Far?.65:.8;
    }
    protected override void OnRender(DrawingContext g)
    {
        double w=ActualWidth,h=ActualHeight;
        var random=new Random(Far?91:812);
        var violet=new RadialGradientBrush(Color.FromArgb(205,218,167,255),Color.FromArgb(0,125,62,255));
        var ice=new RadialGradientBrush(Color.FromArgb(210,149,246,255),Color.FromArgb(0,64,146,255));
        foreach(bool right in new[]{false,true})
        {
            for(int i=0;i<62;i++)
            {
                double t=random.NextDouble();
                double radius=1+random.NextDouble()*2;
                double x=14+Math.Pow(Math.Sin(t*6.28+(Far?.7:0)),2)*46+random.NextDouble()*55;
                var p=new Point(right?w-x:x,(right?1-t:t)*h);
                var halo=i%3==0?ice:violet;
                if(i%11==0 && !Far)
                {
                    g.DrawEllipse(halo,null,p,21,21);
                    Sky.Spark(g,p.X,p.Y,5+radius,Brushes.LavenderBlush);
                    Sky.Spark(g,p.X+6,p.Y+5,2.7,Brushes.White);
                }
                else
                {
                    g.DrawEllipse(halo,null,p,radius*3,radius*3);
                    g.DrawEllipse(i%3==0?Brushes.LightCyan:Brushes.Lavender,null,p,radius*.45,radius*.45);
                }
            }
        }
    }
}
sealed class Starlight : FrameworkElement
{
    public bool Mirrored {get;set;}
    public void Illuminate(bool enabled)
    {
        Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
        Opacity=.84;
    }
    protected override void OnRender(DrawingContext g)
    {
        if(ActualHeight<=220)return;
        g.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        if(Mirrored)g.PushTransform(new MatrixTransform(-1,0,0,-1,ActualWidth,ActualHeight));
        var nodes=Sky.Nodes(ActualHeight);
        var nebula=new RadialGradientBrush(Color.FromArgb(144,159,99,246),Color.FromArgb(0,93,53,238));
        g.DrawEllipse(nebula,null,nodes[1],166,180);
        g.DrawEllipse(nebula,null,new Point(ActualWidth-24,ActualHeight*.47),106,205);
        var gold=new RadialGradientBrush(Color.FromArgb(180,255,203,123),Color.FromArgb(0,255,153,85));
        var blue=new RadialGradientBrush(Color.FromArgb(170,133,216,255),Color.FromArgb(0,74,127,255));
        for(int i=1;i<nodes.Length;i++)
        {
            var a=nodes[i-1];var b=nodes[i];
            foreach(int width in new[]{7,4,1})
                g.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb((byte)(128/width/width),158,207,255)),width),a,b);
            bool sun=i==2;
            double size=sun?42:22;
            g.DrawEllipse(sun?gold:blue,null,a,size,size);
            Sky.Spark(g,a.X,a.Y,sun?13:6,sun?Brushes.LemonChiffon:Brushes.Azure);
            if(sun)
            {
                Sky.Spark(g,a.X+11,a.Y-8,4,Brushes.White);
                Sky.Spark(g,a.X-9,a.Y+5,2.5,Brushes.Wheat);
            }
        }
        if(Mirrored)g.Pop();
        g.Pop();
    }
}
class FrameArt : FrameworkElement
{
    public double Ratio { get; set; } = 1;
    protected override void OnRender(DrawingContext g)
    {
        double w = Math.Min(ActualWidth - 30, (ActualHeight - 30) * Ratio), h = w / Ratio;
        if (w <= 0 || h <= 0) return;
        var gold = new SolidColorBrush(Color.FromRgb(245, 207, 143));
        var fine = new Pen(gold, 1);
        var thin = new Pen(new SolidColorBrush(Color.FromArgb(145, 180, 209, 255)), .8);
        double x = (ActualWidth - w) / 2, y = (ActualHeight - h) / 2;
        g.DrawRectangle(null, thin, new Rect(x - 6, y - 6, w + 12, h + 12));
        g.DrawRectangle(null, fine, new Rect(x - 1, y - 1, w + 2, h + 2));
        foreach (int a in new[] { 1, -1 }) foreach (int b in new[] { 1, -1 })
        {
            g.PushTransform(new MatrixTransform(a, 0, 0, b, a == 1 ? x : x + w, b == 1 ? y : y + h));
            g.DrawGeometry(null, fine, Geometry.Parse("M -10,46 V 10 L 10,-10 H 46 M -6,25 Q -6,-6 25,-6"));
            g.DrawGeometry(gold, null, Geometry.Parse("M 46,-10 L 50,-12 56,-10 50,-8 Z M-10,46 L-12,50 -10,56 -8,50 Z"));
            Sky.Spark(g, -6, -6, 10, gold);
            g.Pop();
        }
    }
}
