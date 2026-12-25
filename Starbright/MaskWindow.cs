using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Starbright;

record MaskOptions(int Feather=6,int Grow=0,bool Invert=false);

sealed class MaskWindow : Window
{
    public StrokeCollection Strokes {get;}
    public MaskOptions Options {get;private set;}
    public string Description => positive.Text;
    public string Avoid => negative.Text;
    public int Candidates => count.SelectedIndex+1;
    readonly TextBox positive=new(),negative=new();
    readonly ComboBox count=new();
    public double Strength {get;private set;}

    public MaskWindow(Window owner,BitmapSource picture,StrokeCollection prior,MaskOptions? options=null,double strength=85,string prompt="",string avoid="",int candidates=1,bool turbo=false,bool polish=false)
    {
        Style=(Style)Application.Current.FindResource(typeof(Window));
        Owner=owner;
        Title=polish?"Starbright   ·   Polish":"Starbright   ·   Retouch";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Width=Math.Min(1110,SystemParameters.WorkArea.Width);
        Height=Math.Min(870,SystemParameters.WorkArea.Height);
        MinHeight=480; MinWidth=700;
        Options=options??new();
        Strength=strength;
        Strokes=prior.Clone();
        int w=picture.PixelWidth,h=picture.PixelHeight;
        var root=new DockPanel {Margin=new(16)};
        var sidebar=new DockPanel {Width=264,Margin=new(18,0,0,0)};
        DockPanel.SetDock(sidebar,Dock.Right);root.Children.Add(sidebar);
        var actions=new WrapPanel();
        DockPanel.SetDock(actions,Dock.Bottom);sidebar.Children.Add(actions);
        var tools=new StackPanel();
        sidebar.Children.Add(new ScrollViewer {Content=tools,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        TextBlock Label(string text)
        {
            var t=new TextBlock {Text=text,TextWrapping=TextWrapping.Wrap,Margin=new(0,9,0,6)};
            tools.Children.Add(t);return t;
        }
        WrapPanel Row(){var bar=new WrapPanel();tools.Children.Add(bar);return bar;}
        Button Tool(Panel bar,string text,Action click)
        {
            var b=new Button {Content=text,Margin=new(0,4,5,2),Padding=new(10,7,10,7)};
            b.Click+=(_,_)=>click();bar.Children.Add(b);return b;
        }
        void SliderFor(string label,int min,int max,double initial,Action<int> update,string unit=" px")
        {
            var text=Label($"{label}    {initial:0}{unit}");
            var slider=new Slider {Minimum=min,Maximum=max,Value=initial,IsSnapToTickEnabled=true,TickFrequency=1};
            System.Windows.Automation.AutomationProperties.SetName(slider,label);
            slider.ValueChanged+=(_,_)=>{text.Text=$"{label}    {slider.Value:0}{unit}";update((int)slider.Value);};
            tools.Children.Add(slider);
        }
        var blue=(Brush)FindResource("Blue");
        var view=new Canvas {ClipToBounds=true,Background=new SolidColorBrush(Color.FromRgb(5,11,26))};
        root.Children.Add(view);
        var transform=new MatrixTransform();
        var layers=new Grid {Width=w,Height=h,RenderTransform=transform,ClipToBounds=true};
        view.Children.Add(layers);
        layers.Children.Add(new Image {Source=picture,Stretch=Stretch.Fill});
        var overlay=new Image {Stretch=Stretch.Fill,IsHitTestVisible=false};
        layers.Children.Add(overlay);
        var ink=new InkCanvas {Background=Brushes.Transparent,Strokes=Strokes,Opacity=0,
            DefaultDrawingAttributes=new DrawingAttributes {Color=Colors.DeepSkyBlue,Width=48,Height=48,IgnorePressure=true},
            EraserShape=new EllipseStylusShape(48,48)};
        layers.Children.Add(ink);
        var ring=new System.Windows.Shapes.Ellipse {Width=48,Height=48,Stroke=Brushes.White,IsHitTestVisible=false,
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Visibility=Visibility.Hidden};
        layers.Children.Add(ring);
        ink.MouseMove+=(_,e)=>{var p=e.GetPosition(layers);ring.RenderTransform=new TranslateTransform(p.X-ring.Width/2,p.Y-ring.Height/2);ring.Visibility=Visibility.Visible;};
        ink.MouseLeave+=(_,_)=>ring.Visibility=Visibility.Hidden;
        var debounce=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(60)};
        void Refresh()
        {
            debounce.Stop();
            ink.Opacity=0;
            if(Strokes.Count==0){overlay.Source=null;return;}
            var mask=Imaging.Coverage(Strokes,w,h,Options);
            var pixels=new byte[w*h*4];
            for(int i=0;i<mask.Length;i++)
            {
                pixels[i*4]=255;pixels[i*4+1]=194;pixels[i*4+2]=24;pixels[i*4+3]=(byte)(mask[i]*.62);
            }
            overlay.Source=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
        }
        void Update(){debounce.Stop();debounce.Start();}
        debounce.Tick+=(_,_)=>Refresh();
        Closed+=(_,_)=>debounce.Stop();
        ink.PreviewMouseLeftButtonDown+=(_,_)=>{if(ink.EditingMode==InkCanvasEditingMode.Ink){ink.Opacity=.52;overlay.Source=null;}};
        ink.PreviewMouseLeftButtonUp+=(_,_)=>Update();
        var history=new List<StrokeCollection>{Strokes.Clone()};
        int index=0;
        bool restoring=false;
        Strokes.StrokesChanged+=(_,_)=>{
            Update();
            if(restoring)return;
            history.RemoveRange(index+1,history.Count-index-1);
            history.Add(Strokes.Clone());
            if(history.Count>40)history.RemoveAt(0);
            index=history.Count-1;
        };
        void Jump(int delta)
        {
            if(index+delta<0||index+delta>=history.Count)return;
            restoring=true; index+=delta;
            Strokes.Clear(); Strokes.Add(history[index].Clone()); restoring=false;
        }
        var title=Label(polish?"Polish":"Retouch");title.FontFamily=new("Georgia");title.FontSize=24;title.Foreground=(Brush)FindResource("Gold");
        Label(polish?"Paint over the spot to repair. Blue shows the repair area.":"Paint over what should change. Blue shows the final mask.").Foreground=(Brush)FindResource("Muted");
        if(polish)
        {
            Label("What is under the brush?").Foreground=(Brush)FindResource("Muted");
            var presets=Row();
            foreach(var preset in PolishKit.Presets)
            {
                var words=preset.Prompt;
                Tool(presets,preset.Label,()=>positive.Text=words);
            }
        }
        var brushRow=Row();
        var paint=Tool(brushRow,"Paint",()=>ink.EditingMode=InkCanvasEditingMode.Ink);
        var erase=Tool(brushRow,"Erase",()=>ink.EditingMode=InkCanvasEditingMode.EraseByPoint);
        var normal=paint.Background;
        paint.Background=blue;
        ink.EditingModeChanged+=(_,_)=>{paint.Background=ink.EditingMode==InkCanvasEditingMode.Ink?blue:normal;erase.Background=paint.Background==blue?normal:blue;};
        SliderFor("Brush",1,240,48,n=>{ink.DefaultDrawingAttributes.Width=ink.DefaultDrawingAttributes.Height=ring.Width=ring.Height=n;ink.EraserShape=new EllipseStylusShape(n,n);});
        var edits=Row();
        Tool(edits,"Undo",()=>Jump(-1));Tool(edits,"Redo",()=>Jump(1));Tool(edits,"Clear",Strokes.Clear);
        Label(polish?"Describe the repair":"Positive prompt");
        void Field(TextBox box,string value,string name)
        {
            box.Text=value;box.AcceptsReturn=true;box.TextWrapping=TextWrapping.Wrap;
            box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;box.Height=76;box.MaxLength=6000;
            box.VerticalContentAlignment=VerticalAlignment.Top;
            System.Windows.Automation.AutomationProperties.SetName(box,name);
            tools.Children.Add(box);
        }
        Field(positive,prompt,"Positive prompt");
        Label(polish?"Avoid   ·   optional":"Negative prompt");
        Field(negative,avoid,"Negative prompt");
        if(turbo)Label(polish?"Polish runs Quick sketch at 12 steps. The negative is optional.":"Quick sketch ignores negatives. Use Balanced or High detail to apply them.").Foreground=(Brush)FindResource("Muted");
        SliderFor("Feather",0,48,Options.Feather,n=>{Options=Options with {Feather=n};Update();});
        SliderFor("Shrink  /  expand",-32,32,Options.Grow,n=>{Options=Options with {Grow=n};Update();});
        var inv=Tool(Row(),"Invert mask",()=>{Options=Options with {Invert=!Options.Invert};Update();});
        inv.Background=Options.Invert?blue:normal;
        inv.Click+=(_,_)=>inv.Background=Options.Invert?blue:normal;
        SliderFor(polish?"Repair strength":"Change strength",10,100,Strength,n=>Strength=n,"%");
        Label("Lower for subtle fixes, higher to redraw.").Foreground=(Brush)FindResource("Muted");
        if(polish)Label($"12 steps  ·  feathered edge by default (Feather 16 px, adjustable above); pixels outside the feathered mask stay byte-identical. 2K repairs crop locally; large masks use the full canvas.").Foreground=(Brush)FindResource("Muted");
        var zoomLabel=Label("Zoom");
        void Set(double z,double x,double y)
        {
            double Clamp(double a,double size,double frame)=>size<=frame?(frame-size)/2:Math.Clamp(a,frame-size,0);
            transform.Matrix=new(z,0,0,z,Clamp(x,w*z,view.ActualWidth),Clamp(y,h*z,view.ActualHeight));
            ring.StrokeThickness=1.4/z;
            zoomLabel.Text=$"Zoom    {z:P0}";
        }
        void Fit()=>Set(Math.Min(view.ActualWidth/w,view.ActualHeight/h),0,0);
        void Zoom(double by,Point p)
        {
            var m=transform.Matrix;
            double z=Math.Clamp(m.M11*by,.08,24);
            Set(z,p.X-(p.X-m.OffsetX)*z/m.M11,p.Y-(p.Y-m.OffsetY)*z/m.M11);
        }
        Point Center()=>new(view.ActualWidth/2,view.ActualHeight/2);
        var nav=Row();
        Tool(nav,"−",()=>Zoom(.8,Center()));Tool(nav,"+",()=>Zoom(1.25,Center()));Tool(nav,"Fit",Fit);
        Label("Wheel to zoom   ·   Space + drag to pan   ·   Hold H to hide mask").Foreground=(Brush)FindResource("Muted");
        Label(polish?"Candidates   ·   saved as repairs":"Candidates   ·   saves new images");
        count.ItemsSource=Enumerable.Range(1,Engine.MaxBatch);count.SelectedIndex=candidates-1;
        System.Windows.Automation.AutomationProperties.SetName(count,"Candidates");
        tools.Children.Add(count);
        view.SizeChanged+=(_,_)=>Fit();
        view.PreviewMouseWheel+=(_,e)=>{Zoom(e.Delta>0?1.2:1/1.2,e.GetPosition(view));e.Handled=true;};
        Point last=default;
        view.PreviewMouseDown+=(_,e)=>{
            if(!Keyboard.IsKeyDown(Key.Space)&&e.ChangedButton!=MouseButton.Middle)return;
            last=e.GetPosition(view);view.CaptureMouse();view.Cursor=Cursors.Hand;e.Handled=true;
        };
        view.PreviewMouseMove+=(_,e)=>{
            if(!view.IsMouseCaptured)return;
            var next=e.GetPosition(view);var m=transform.Matrix;
            Set(m.M11,m.OffsetX+next.X-last.X,m.OffsetY+next.Y-last.Y);last=next;e.Handled=true;
        };
        view.PreviewMouseUp+=(_,e)=>{if(view.IsMouseCaptured){view.ReleaseMouseCapture();view.Cursor=null;e.Handled=true;}};
        PreviewKeyDown+=(_,e)=>{
            if(Keyboard.FocusedElement is TextBox)return;
            if(e.Key==Key.H){overlay.Visibility=Visibility.Hidden;e.Handled=true;}
            if(e.Key==Key.Space && view.IsMouseOver)e.Handled=true;
            if(Keyboard.Modifiers==ModifierKeys.Control && e.Key is Key.Z or Key.Y){Jump(e.Key==Key.Z?-1:1);e.Handled=true;}
        };
        PreviewKeyUp+=(_,e)=>{if(e.Key==Key.H)overlay.Visibility=Visibility.Visible;};
        Tool(actions,"Cancel",()=>DialogResult=false).IsCancel=true;
        var accept=Tool(actions,polish?$"Polish {Candidates} candidates":"Use mask",()=>{
            if(polish)
            {
                if(Strokes.Count==0 || !Imaging.Coverage(Strokes,w,h,Options).Any(x=>x>0))
                {MessageBox.Show(this,"Paint over the area to repair first.","Polish");return;}
            }
            else if(Strokes.Count>0 && !Imaging.Coverage(Strokes,w,h,Options).Any(x=>x>0))
            {MessageBox.Show(this,"The mask is empty. Reduce contraction or paint a larger area.","Retouch");return;}
            DialogResult=true;
        });
        accept.Background=blue;
        if(polish)count.SelectionChanged+=(_,_)=>accept.Content=$"Polish {Candidates} candidates";
        Content=root;Refresh();
    }
}
