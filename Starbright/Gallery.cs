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
    void ShowTools(object sender,RoutedEventArgs e)
    {
        OpenPanel("Artwork");
        var p=preview;
        var image=(BitmapSource)Picture.Source;
        var caption=Info.Text;
        Add(Note(caption));
        Row(Act("View full size",()=>Viewer(image,caption)),Act("Pin for comparison",()=>
        { pinned=image; pinnedName=caption; HideDrawer(sender,e); Status.Text="Pinned  ·  choose another image"; }));
        if(pinned!=null)
            Row(Act("Compare with pinned",()=>Viewer(image,caption,pinned,pinnedName),true),Act("Unpin",()=>{pinned=null;ShowTools(sender,e);}));
        if(p!=null)
        {
            var mark=GetMark(p);
            var collection=Field(mark.Collection,"Collection name");
            var rating=new ComboBox {ItemsSource=new[]{"Unrated","★","★★","★★★","★★★★","★★★★★"},SelectedIndex=mark.Rating,Width=136,Margin=new(0,0,7,0)};
            var favorite=mark.Favorite;
            var star=Act(favorite?"★ Favorite":"☆ Favorite",()=>{});
            star.Click+=(_,_)=>{ favorite=!favorite;star.Content=favorite?"★ Favorite":"☆ Favorite"; };
            Add(Heading("Collection and rating"),collection);
            Row(star,rating,Act("Save",()=>{studio.Book.Marks[p.File]=new(favorite,rating.SelectedIndex,collection.Text.Trim());studio.Save();HideDrawer(sender,e);},true));
            Add(Heading("Recipe"),Note($"{p.Recipe.Model}   ·   {p.Recipe.Mode}   ·   {p.Recipe.Steps} steps   ·   CFG {p.Recipe.Cfg}   ·   {p.Recipe.Sampler} / {p.Recipe.Schedule}"));
            Row(Act("Restore settings",()=>Recall(p.Recipe,p)));
            if(p.Settings?.Parent is string parent)
            {
                Add(Note("Variation of "+parent));
                Row(Act("View parent",()=>{var src=Records().First(x=>x.File==parent);ShowPrint(src);HideDrawer(sender,e);}));
            }
            if(p.Settings?.Source is string id)
                Row(Act("Compare with input",()=>Viewer(image,caption,studio.Read(id),"Reference")));
            if(p.Settings?.Grid is string grid) Row(Act("See XY grid",()=>DisplayGrid(grid),true));
        }
        Add(Heading("Canvas"),Note("Edit a copy, then export it or send it back as a reference."));
        Row(Act("Open canvas",()=>CanvasEditor(image,p?.File)));
        if(reference!=null) Row(Act("Edit attached reference",()=>CanvasEditor(reference,parentFile)));
        Add(Heading("Refine this image"),Note("Image to image   ·   30 steps   ·   32% change. Adjust the prompt before generating."));
        void Refine(Edition target)
        {
            Recall(p?.Recipe??original,p);
            Models.SelectedIndex=(int)target;
            Steps.Text="30";
            Attach(image,p?.File);
            Strength.Value=32;
        }
        Row(Act("Standard 2.9B",()=>Refine(Edition.Standard)),Act("Gem 3.8B",()=>Refine(Edition.Large)));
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

    void Viewer(BitmapSource image,string label,BitmapSource? left=null,string? leftLabel=null)
    {
        var win=new Window {Owner=this,Title="Starbright   ·   Compare",WindowState=WindowState.Maximized,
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
            side.Children.Add(container);grid.Children.Add(side);
        }
        if(left!=null) Side(left,leftLabel!);
        Side(image,label);
        void Zoom(double factor)
        {
            zoom=Math.Clamp(factor,1,12);
            scale.ScaleX=scale.ScaleY=zoom;
            if(zoom==1) offset.X=offset.Y=0;
        }
        bar.Children.Add(Act("−",()=>Zoom(zoom/1.25)));bar.Children.Add(Act("+",()=>Zoom(zoom*1.25)));
        bar.Children.Add(Act("Fit",()=>Zoom(1)));bar.Children.Add(Act("Close",win.Close));
        bar.Children.Add(Note("Scroll to zoom   ·   Drag to pan   ·   Esc to close"));
        grid.MouseWheel+=(_,e)=>Zoom(zoom*(e.Delta>0?1.2:1/1.2));
        Point start=default;
        grid.MouseLeftButtonDown+=(_,e)=>{start=e.GetPosition(grid);grid.CaptureMouse();};
        grid.MouseMove+=(_,e)=>{ if(!grid.IsMouseCaptured)return;var next=e.GetPosition(grid);offset.X+=next.X-start.X;offset.Y+=next.Y-start.Y;start=next; };
        grid.MouseLeftButtonUp+=(_,_)=>grid.ReleaseMouseCapture();
        win.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)win.Close();};
        win.Content=panel;
        win.ShowDialog();
    }
}

