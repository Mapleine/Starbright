using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Starbright;

public partial class MainWindow
{
    sealed record LibraryTile(SavedPicture Item,Recipe Words,int Index)
        :Print(Words,"@save"+Index,0,Item.Created,Item.Original);
    static SavedPicture? SavedItem(Print? p)=>(p as LibraryTile)?.Item;
    static string AssetOf(Print p)=>SavedItem(p)?.Asset??p.File[1..];

    Action<Print>? appendSketch;
    Action? refreshSketch;

    void ShowSketchbook(object sender,RoutedEventArgs e)=>Guard(()=>Sketchbook());
    void Sketchbook(string? sheet=null)
    {
        OpenPanel("Sketchbook");
        Add(Note("1    Describe your idea on the left. Choose how many quick versions to paint."));
        var count=new ComboBox {ItemsSource=new[]{"4 drafts","8 drafts","12 drafts","16 drafts"},SelectedIndex=0,
            Width=115,Margin=new(0,2,9,3)};
        AutomationProperties.SetName(count,"Number of drafts");
        var make=Act("Make drafts",()=>{
            var job=Capture();
            var recipe=job.Recipe with {Model=Edition.Turbo,Steps=6,Guidance=null,Alternate=false,Lora=1};
            string group=Guid.NewGuid().ToString("N");
            if(Enqueue([job with {Recipe=recipe,Count=(count.SelectedIndex+1)*4,Sheet=group,Label="Sketchbook"}]))
                Sketchbook(group);
        },true);
        Row(count,make,Act("Wardrobe",()=>Presets(true)));

        bool library=sheet==PinnedSheet;
        bool groupView=sheet!=null && !library;
        var choose=new ComboBox {ItemsSource=new[]{"Recent images","Saves"},SelectedIndex=library?1:0,Width=169};
        AutomationProperties.SetName(choose,"Image source");
        Add(Heading("2    Click your favorites   ·   Click again to unselect"));
        if(groupView)Row(Note("Current contact sheet"),Act("All recent images",()=>Sketchbook()),Act("Saves",()=>Sketchbook(PinnedSheet)));
        else Add(choose);
        var styles=studio.Book.Styles.Keys.Order().ToList();
        var styleBox=new ComboBox {ItemsSource=styles,SelectedIndex=0,Width=180,Margin=new(0,1,6,1)};
        AutomationProperties.SetName(styleBox,"Saved settings");
        var styleRow=new WrapPanel();
        styleRow.Children.Add(styleBox);
        styleRow.Children.Add(Act("Apply settings",()=>{
            Restore(studio.Book.Styles[(string)styleBox.SelectedItem]);
            Sketchbook(PinnedSheet);
        }));
        Add(styleRow);

        var selected=new HashSet<string>();
        var shown=new List<Print>();
        var options=new StackPanel();
        var change=new Slider {Minimum=10,Maximum=90,Value=32,TickFrequency=1,IsSnapToTickEnabled=true,Width=130,Margin=new(7,8,7,0)};
        AutomationProperties.SetName(change,"Refinement change percentage");
        var percent=Note("32%");
        change.ValueChanged+=(_,_)=>percent.Text=$"{change.Value:0}%";
        var steps=Field("30","Refinement steps");
        steps.Width=56;
        AutomationProperties.SetName(steps,"Refinement steps");
        var controls=new WrapPanel();
        foreach(var item in new UIElement[]{Note("Change"),change,percent,Note("      Steps   "),steps})controls.Children.Add(item);
        options.Children.Add(Note("Lower change keeps more of the draft. Higher change allows a looser repaint. Start with 32% and 30 steps."));
        options.Children.Add(controls);
        var words=Field("","Optional final prompt");
        words.TextWrapping=TextWrapping.Wrap;
        words.MaxLength=6000;
        words.MaxHeight=96;
        words.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        AutomationProperties.SetName(words,"Optional replacement prompt for all selected images");
        options.Children.Add(Note("Optional final prompt   ·   Leave blank to keep each draft’s prompt."));
        options.Children.Add(words);
        var expander=new Expander {Header="Finish settings",IsExpanded=true,Foreground=(Brush)FindResource("Muted"),Content=options,Margin=new(0,4,0,8)};
        void Finish(Edition model)
        {
            if(!int.TryParse(steps.Text,out var n)||n is <1 or >80)throw new ArgumentException("Choose 1 to 80 steps.");
            var jobs=shown.Where(p=>selected.Contains(p.File)).Select(p=>{
                var recipe=p.Recipe.ForRemix() with { Model=model,Steps=n,Strength=change.Value/100,Lora=1,
                    Guidance=null,Alternate=false,Guide=null,Prompt=string.IsNullOrWhiteSpace(words.Text)?p.Recipe.Prompt:words.Text.Trim() };
                return new Job(recipe,Source:p.File.StartsWith('@')?AssetOf(p):studio.Snapshot(PixelsOf(p)),Parent:p.File.StartsWith('@')?p.Settings?.Parent:p.File,Label:"Sketchbook finish");
            }).ToList();
            if(jobs.Count==0)return;
            Enqueue(jobs);
        }
        var large=Act("Refine picks",()=>Finish(Edition.Large),true);
        var standard=Act("Faster finish",()=>Finish(Edition.Standard));
        var tally=Note("");
        tally.Margin=new(5,11,0,0);
        large.ToolTip="Paint high-detail copies now using 3.8B. Your drafts stay in History.";
        standard.ToolTip="Paint balanced copies now using Standard 2.9B. Your drafts stay in History.";
        var clicks=new Dictionary<string,Button>();
        void BrowseFrom(Print start)=>BrowsePrints(shown,start,p=>clicks[p.File].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),p=>selected.Contains(p.File));
        var browse=Act("Browse",()=>BrowseFrom(shown[0]));
        browse.IsEnabled=false;
        Footer(large,standard,browse,tally);
        Add(expander,Note("3    Browse at full size to pick favorites. Refine picks paints detailed copies. Faster finish saves time."));
        var empty=Note("");
        Add(empty);
        var tiles=new WrapPanel();
        Add(tiles);
        void Refresh()
        {
            make.IsEnabled=!Blocked;
            large.IsEnabled=standard.IsEnabled=!Blocked && selected.Count>0;
            tally.Text=selected.Count==0?"Choose a draft":$"{selected.Count} selected";
            empty.Visibility=shown.Count==0?Visibility.Visible:Visibility.Collapsed;
        }
        void Tile(Print p)
        {
            bool pin=p.File.StartsWith('@');
            if(shown.Any(x=>x.File==p.File))return;
            if(library!=pin || groupView && p.Settings?.Sheet!=sheet)return;
            browse.IsEnabled=true;
            shown.Add(p);
            var stack=new StackPanel();
            var thumb=new Image {Width=122,Height=136,Stretch=Stretch.Uniform};
            RenderOptions.SetBitmapScalingMode(thumb,BitmapScalingMode.HighQuality);
            if(pin)
            {
                try{thumb.Source=studio.Read(AssetOf(p),160);}
                catch(System.IO.IOException){thumb.ToolTip="Missing picture.";}
            }
            else _=LoadThumb(thumb,p.File,PanelThumbnails);
            var label=new TextBlock {HorizontalAlignment=HorizontalAlignment.Center,FontSize=12,Margin=new(0,5,0,1)};
            stack.Children.Add(thumb);
            stack.Children.Add(label);
            var tile=new Button {Content=stack,Padding=new(4),Margin=new(0,0,8,9),BorderThickness=new(2),ToolTip=p.Recipe.Prompt,
                ContextMenu=ArtworkMenu(p,()=>BrowseFrom(p))};
            clicks[p.File]=tile;
            void MarkTile()
            {
                bool on=selected.Contains(p.File);
                tile.BorderBrush=(Brush)FindResource(on?"Gold":"Edge");
                label.Text=(on?"✓  ":"")+(pin?"Saved ":groupView?"Draft ":"Image ")+(shown.IndexOf(p)+1);
                label.Foreground=(Brush)FindResource(on?"Gold":"Light");
                AutomationProperties.SetName(tile,$"{(on?"Deselect":"Select")} draft {p.Recipe.Seed}, {p.Recipe.Prompt}");
            }
            tile.Click+=(_,_)=>{if(!selected.Add(p.File))selected.Remove(p.File);MarkTile();Refresh();};
            tiles.Children.Add(tile);
            MarkTile();
            Refresh();
        }
        void Populate()
        {
            selected.Clear();clicks.Clear();shown.Clear();tiles.Children.Clear();
            browse.IsEnabled=false;
            styleRow.Visibility=library && styles.Count>0?Visibility.Visible:Visibility.Collapsed;
            empty.Text=library?"Quick save a picture or send one from the studio.":groupView?"Waiting for this sheet’s first draft…":"Make drafts or generate an image to start.";
            if(library)
            {
                int index=0;
                foreach(var item in studio.Book.QuickSaves)
                {
                    var recipe=item.Render??item.Form?.Recipe??original with {Prompt=item.Editor.Positive,Negative=item.Editor.Negative};
                    if(string.IsNullOrWhiteSpace(recipe.Prompt))recipe=recipe with {Prompt="Illustration"};
                    Tile(new LibraryTile(item,recipe,index++));
                }
                foreach(var (key,pin) in studio.Book.SketchPins.OrderByDescending(k=>k.Value.Created))
                    if(pin.File=="@"+key && !studio.Book.QuickSaves.Any(s=>s.Asset==key))Tile(pin);
            }
            else foreach(var p in groupView?Records().Where(p=>p.Settings?.Sheet==sheet).OrderBy(p=>p.Created).AsEnumerable():Records().Take(36))Tile(p);
            Refresh();
        }
        choose.SelectionChanged+=(_,_)=>Guard(()=>{library=choose.SelectedIndex==1;Populate();});
        Populate();
        refreshSketch=Refresh;
        Refresh();
        appendSketch=Tile;
        Refresh();
    }
}
