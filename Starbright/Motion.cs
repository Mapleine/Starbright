using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Starbright;

sealed class Twinkles:FrameworkElement
{
    readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(100)};
    double phase;
    bool active;
    public Twinkles()
    {
        clock.Tick+=(_,_)=>{phase+=.1;InvalidateVisual();};
        IsVisibleChanged+=(_,_)=>Refresh();
        Unloaded+=(_,_)=>clock.Stop();
    }
    public bool Active {set{active=value;Refresh();}}
    void Refresh()
    {
        clock.IsEnabled=active && IsVisible && SystemParameters.ClientAreaAnimation;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext g)
    {
        if(!clock.IsEnabled)return;
        g.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        for(int i=0;i<12;i++)
        {
            double t=(phase*.28+i*.38196)%1,glow=Math.Sin(t*Math.PI);
            g.PushOpacity(glow*.86);
            Sky.Spark(g,ActualWidth-8-(i*19%61)+4*Math.Sin(phase+i),ActualHeight*(1-t),1+glow*(i%4+1),i%3==0?Brushes.Wheat:Brushes.LightSkyBlue);
            g.Pop();
        }
        g.Pop();
    }
}

// Tiny retained sprites. Change only their opacity, never redraw the sky.
sealed class Sparkles : Canvas
{
    readonly DispatcherTimer timer=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(180)};
    static readonly double[] light=[.1,.26,.56,1,.78,.47,.22,.1,0,0,0,0,0,0,0,0];
    int frame;
    public Sparkles()
    {
        for(int i=0;i<10;i++)
        {
            var drawing=new DrawingGroup();
            using(var g=drawing.Open())
            {
                Sky.Spark(g,16,16,7,i%3==0?Brushes.Wheat:Brushes.Azure);
                Sky.Spark(g,23,22,2.6,Brushes.White);
            }
            drawing.Freeze();
            Children.Add(new Image{Source=new DrawingImage(drawing),Width=32,Height=32});
        }
        SizeChanged+=(_,_)=>{
            for(int i=0;i<Children.Count;i++)
            {
                double inset=8+(i*31)%48;
                SetLeft(Children[i],i%2==0?inset:ActualWidth-inset-32);
                SetTop(Children[i],40+Math.Max(0,ActualHeight-90)*((i*7)%10)/10);
            }
        };
        timer.Tick+=(_,_)=>Step();
        Unloaded+=(_,_)=>timer.Stop();
    }
    internal void Step()
    {
        frame=(frame+1)%light.Length;
        for(int i=0;i<Children.Count;i++)Children[i].Opacity=light[(frame+i*5)%light.Length];
    }
    public void Illuminate(bool enabled)
    {
        timer.IsEnabled=enabled && SystemParameters.ClientAreaAnimation;
        Visibility=timer.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        if(timer.IsEnabled)Step();
    }
}

public partial class MainWindow
{
    void UpdateSky()
    {
        bool on=!studio.Book.Settings.Simple && WindowState!=WindowState.Minimized && !Shelf.IsVisible && !Drawer.IsVisible;
        Stars.Illuminate(on && IsActive && IsVisible);
        Veil.Illuminate(on);
        Glints.Illuminate(on);
        Dawn.Illuminate(on);
        Dusk.Illuminate(on);
    }
    void SetupMotion()
    {
        Activated+=(_,_)=>UpdateSky();
        Deactivated+=(_,_)=>UpdateSky();
        IsVisibleChanged+=(_,_)=>UpdateSky();
        StateChanged+=(_,_)=>UpdateSky();
        Shelf.IsVisibleChanged+=(_,_)=>UpdateSky();
        Drawer.IsVisibleChanged+=(_,_)=>UpdateSky();
        UpdateSky();
        Button? previous=null;
        AddHandler(Mouse.MouseMoveEvent,new MouseEventHandler((_,e)=>{
            if(studio.Book.Settings.Simple || !SystemParameters.ClientAreaAnimation)return;
            var node=e.OriginalSource as DependencyObject;
            while(node is Visual && node is not Button)node=VisualTreeHelper.GetParent(node);
            if(previous==node)return;
            previous=node as Button;
            if(previous is not Button b || !b.IsEnabled)return;
            var move=new TranslateTransform();
            b.RenderTransform=move;
            move.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(0,-1.6,TimeSpan.FromMilliseconds(150))
                {AutoReverse=true,FillBehavior=FillBehavior.Stop,EasingFunction=new SineEase()});
            if(b.Template.FindName("Tint",b) is Border tint)
            {
                var halo=new System.Windows.Media.Effects.DropShadowEffect{Color=Color.FromRgb(192,143,255),BlurRadius=17,ShadowDepth=0,Opacity=0};
                tint.Effect=halo;
                halo.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,
                    new DoubleAnimation(0,.75,TimeSpan.FromMilliseconds(210)){AutoReverse=true,FillBehavior=FillBehavior.Stop});
            }
        }),true);
    }
}
