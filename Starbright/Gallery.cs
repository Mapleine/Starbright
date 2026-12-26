using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Starbright;

public partial class MainWindow
{
    BitmapSource? pinned;
    string? pinnedName;
    Mark GetMark(Print entry) => studio.Book.Marks.GetValueOrDefault(entry.File) ?? new();
    void OpenPolish(object sender,RoutedEventArgs e)=>Guard(()=>Polish(preview));
    void OpenCanvas(object sender,RoutedEventArgs e)=>Guard(()=>CanvasEditor((BitmapSource)Picture.Source,preview?.File));

    void Organize(Print p)
    {
        OpenPanel("Organize picture");
        var mark=GetMark(p);
        var collection=Field(mark.Collection,"Collection name");
        var rating=new ComboBox {ItemsSource=new[]{"Unrated","★","★★","★★★","★★★★","★★★★★"},SelectedIndex=mark.Rating,Width=136,Margin=new(0,0,7,0)};
        var favorite=mark.Favorite;
        var star=Act(favorite?"★ Favorite":"☆ Favorite",()=>{});
        star.Click+=(_,_)=>{ favorite=!favorite;star.Content=favorite?"★ Favorite":"☆ Favorite"; };
        Add(Heading("Collection and rating"),collection);
        Row(star,rating,Act("Save",()=>{studio.Book.Marks[p.File]=new(favorite,rating.SelectedIndex,collection.Text.Trim());studio.Save();HideDrawer(this,new());},true));
    }
    void RenderDetails()
    {
        Add(Heading("Render details"));
        if(preview is not {} p)
        {
            Add(Note("Select a rendered picture in History to see its settings and timing."));
            return;
        }
        var image=(BitmapSource)Picture.Source;
        Add(Note(TitleLine.Text+"   ·   "+Info.Text));
        var details=new StackPanel();
        details.Children.Add(Note($"{p.Recipe.Model}   ·   {p.Recipe.Mode}   ·   {p.Recipe.Steps} steps   ·   CFG {p.Recipe.Cfg}   ·   {p.Recipe.Sampler} / {p.Recipe.Schedule}"));
        Row(Act("Restore settings",()=>Recall(p.Recipe,p)),Act("Related pictures",()=>Family(p)));
        if(p.Settings?.Sheet is string sheet) Row(Act("Open contact sheet",()=>Sketchbook(sheet),true));
        if(p.DraftFile is string draft)
        {
            Print Draft()=>PrintStore.Find(gallery,draft)??throw new IOException("The draft is missing from History.");
            Row(Act("View draft",()=>{ShowPrint(Draft());HideDrawer(this,new());},true),
                Act("Compare with draft",()=>Viewer(image,"Finish",PixelsOf(Draft()),"Draft",true)));
        }
        if(p.Metrics is {} m)
        {
            string Time(double? s)=>s.HasValue?$"{s:F2} s":"—";
            details.Children.Add(Note($"{(m.Cold?"Cold start":"Warm worker")}   ·   Setup {Time(m.SetupSeconds)}   ·   First step {Time(m.FirstStepSeconds)}\nDraft {Time(m.DraftSeconds)}   ·   Painting {Time(m.PaintSeconds)}   ·   Finish {Time(m.FinishSeconds)}\nGPU before render {m.UsedMiB:N0} MiB   ·   Cached nodes {(m.Cached==""?"none":m.Cached)}"));
        }
        Add(details);
        if(p.Settings?.Parent is string parent)
        {
            Add(Note("This picture was made from an earlier image."));
            Row(Act("View parent",()=>{var src=PrintStore.Find(gallery,parent)??throw new IOException("The parent picture is missing from History.");ShowPrint(src);HideDrawer(this,new());}));
        }
        if(p.Settings?.Grid is string grid) Row(Act("See XY grid",()=>DisplayGrid(grid),true));
    }
    void DisplayGrid(string grid)
    {
        OpenPanel("XY comparison");
        var panel=new Grid();
        var cells=Records().Where(p=>p.Settings?.Grid==grid).OrderBy(p=>p.Created);
        foreach(var p in cells)
        {
            var pos=p.Settings!.Cell!.Split('.');
            int x=int.Parse(pos[1])-1, y=int.Parse(pos[0])-1;
            if(x is <0 or >3 || y is <0 or >3) continue;
            while(panel.ColumnDefinitions.Count<=x) panel.ColumnDefinitions.Add(new());
            while(panel.RowDefinitions.Count<=y) panel.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var r=p.Recipe;
            var card=new StackPanel();
            card.Children.Add(new Image {Source=Imaging.Read(Path.Combine(gallery,p.File),240),Height=140});
            card.Children.Add(Note(p.Settings.Label ?? $"{r.Steps} st\n"+(r.Model==Edition.Turbo?$"× {r.Lora}":$"{r.Sampler}\nCFG {r.Cfg}")));
            var b=Act("",()=>{ShowPrint(p);HideDrawer(this,new());});
            b.Content=card;b.Padding=new(3);
            Grid.SetColumn(b,x);Grid.SetRow(b,y);
            panel.Children.Add(b);
        }
        Add(Note("Select any cell to preview it."),panel);
    }

    void Viewer(BitmapSource image,string label,BitmapSource? left=null,string? leftLabel=null,bool wipe=false,List<Print>? pages=null,int index=0,
        Action<Print>? choose=null,Action<Print>? toggle=null,Func<Print,bool>? picked=null,Action? use=null)
    {
        var win=new Window {Owner=this,Title=pages==null?"Starbright   ·   Inspect":"Starbright   ·   Browse",WindowState=WindowState.Maximized,
            Style=(Style)FindResource(typeof(Window))};
        var panel=new DockPanel {Margin=new(16)};
        var bar=new WrapPanel();
        DockPanel.SetDock(bar,Dock.Top);
        panel.Children.Add(bar);
        var grid=new System.Windows.Controls.Primitives.UniformGrid {Rows=1};
        panel.Children.Add(grid);
        double zoom=1;
        var scale=new ScaleTransform(1,1);
        var offset=new TranslateTransform();
        var transform=new TransformGroup();
        transform.Children.Add(scale);transform.Children.Add(offset);
        void Side(BitmapSource pixels,string text)
        {
            var side=new DockPanel {Margin=new(6)};
            var note=Note(text);DockPanel.SetDock(note,Dock.Bottom);side.Children.Add(note);
            var container=new Grid {ClipToBounds=true,Background=Brushes.Black};
            container.Children.Add(new Image {Source=pixels,RenderTransform=transform,RenderTransformOrigin=new(.5,.5)});
            if(wipe && left!=null)
            {
                var before=new Image {Source=left,RenderTransform=transform,RenderTransformOrigin=new(.5,.5)};
                var clip=new RectangleGeometry();
                var pane=new Grid {Clip=clip,IsHitTestVisible=false};
                pane.Children.Add(before);container.Children.Add(pane);
                var split=new Slider {Minimum=0,Maximum=1,Value=.5,Width=200,VerticalAlignment=VerticalAlignment.Center};
                System.Windows.Automation.AutomationProperties.SetName(split,"Before and after");
                var line=new Border {Background=Brushes.White,Width=1,HorizontalAlignment=HorizontalAlignment.Left,IsHitTestVisible=false};
                container.Children.Add(line);
                void Clip()
                {
                    double x=split.Value*container.ActualWidth;
                    clip.Rect=new(0,0,x,container.ActualHeight);line.RenderTransform=new TranslateTransform(x,0);
                }
                container.SizeChanged+=(_,_)=>Clip();split.ValueChanged+=(_,_)=>Clip();
                bar.Children.Add(Note("After   "));bar.Children.Add(split);bar.Children.Add(Note("   Before      "));
                note.Text="Before on the left   ·   After on the right";
            }
            side.Children.Add(container);grid.Children.Add(side);
        }
        if(left!=null && !wipe) Side(left,leftLabel!);
        Side(image,label);
        void Zoom(double factor)
        {
            zoom=Math.Clamp(factor,1,12);
            scale.ScaleX=scale.ScaleY=zoom;
            if(zoom==1) offset.X=offset.Y=0;
        }
        bar.Children.Add(Act("−",()=>Zoom(zoom/1.25)));bar.Children.Add(Act("+",()=>Zoom(zoom*1.25)));
        bar.Children.Add(Act("Fit",()=>Zoom(1)));bar.Children.Add(Act("Close",win.Close));
        if(use!=null)bar.Children.Add(Act("Use original",()=>{win.Close();use();},true));
        if(pages!=null)
        {
            var counter=Note("");
            var pick=Act("",()=>{},true);
            pick.Click+=(_,_)=>{toggle?.Invoke(pages[index]);Caption();};
            void Caption()
            {
                counter.Text=$"  {index+1} / {pages.Count}   ";
                pick.Content=picked?.Invoke(pages[index])==true?"✓  Picked":"Pick";
            }
            void Turn(int by)
            {
                int next=(index+by+pages.Count)%pages.Count;
                var p=pages[next];
                var nextImage=by==0?image:PixelsOf(p);
                index=next;Zoom(1);grid.Children.Clear();
                Side(nextImage,$"{ModelCatalog.Get(p.Recipe.Model).Name}   ·   {p.Recipe.Seed}   ·   {p.Recipe.Prompt[..Math.Min(160,p.Recipe.Prompt.Length)]}");
                Caption();
            }
            bar.Children.Add(Act("← Previous",()=>Turn(-1)));bar.Children.Add(counter);
            bar.Children.Add(Act("Next →",()=>Turn(1)));
            if(toggle!=null)bar.Children.Add(pick);
            bar.Children.Add(Act("Open in studio",()=>{win.Close();choose?.Invoke(pages[index]);}));
            bar.Children.Add(Note("Wheel to browse   ·   Ctrl + wheel to zoom"));
            win.PreviewKeyDown+=(_,e)=>{
                if(e.Key is Key.Left or Key.Right){e.Handled=true;Guard(()=>Turn(e.Key==Key.Right?1:-1));}
            };
            grid.MouseWheel+=(_,e)=>{
                if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control))Zoom(zoom*(e.Delta>0?1.2:1/1.2));
                else Guard(()=>Turn(e.Delta>0?-1:1));
                e.Handled=true;
            };
            Turn(0);
        }
        else
        {
            bar.Children.Add(Note("Scroll to zoom   ·   Drag to pan   ·   Esc to close"));
            grid.MouseWheel+=(_,e)=>Zoom(zoom*(e.Delta>0?1.2:1/1.2));
        }
        Point start=default;
        grid.MouseLeftButtonDown+=(_,e)=>{start=e.GetPosition(grid);grid.CaptureMouse();};
        grid.MouseMove+=(_,e)=>{ if(!grid.IsMouseCaptured)return;var next=e.GetPosition(grid);offset.X+=next.X-start.X;offset.Y+=next.Y-start.Y;start=next; };
        grid.MouseLeftButtonUp+=(_,_)=>grid.ReleaseMouseCapture();
        win.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)win.Close();};
        win.Content=panel;
        win.ShowDialog();
    }
}
