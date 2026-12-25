using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Starbright;

public partial class MainWindow
{
    void OpenPanel(string title)
    {
        PanelActions.Children.Clear();
        DismissPanel.Content="Done  ×";
        EndHistory();
        appendSketch=null;
        refreshSketch=null;
        setPose=null;
        poseDrop=null;
        Shelf.Visibility = Visibility.Collapsed;
        PanelTitle.Text = title;
        Drawer.Visibility = Visibility.Visible;
        Body.Children.Clear();
        PanelScroll.ScrollToTop();
    }
    void HideDrawer(object sender, RoutedEventArgs e)
    {
        PanelActions.Children.Clear();
        EndHistory();
        appendSketch=null;
        refreshSketch=null;
        setPose=null;
        poseDrop=null;
        Drawer.Visibility = Shelf.Visibility = Visibility.Collapsed;
        Body.Children.Clear();
        Tiles.Children.Clear();
        Filters.Children.Clear();
    }
    void Add(params UIElement[] elements)
    {
        foreach (var element in elements) Body.Children.Add(element);
    }
    TextBlock Heading(string label) => new() { Text = label, Style = (Style)FindResource("Heading") };
    TextBlock Note(string text) => new() { Text = text, FontSize = 13, Foreground = (Brush)FindResource("Muted"),
        TextWrapping = TextWrapping.Wrap, Margin = new(0,4,0,7) };
    static TextBox Field(string text, string help) => new() { Text=text, ToolTip=help, MinHeight=36, Margin=new(0,2,0,6) };
    Button Act(string name, Action click, bool primary=false)
    {
        var b = new Button { Content=name, Margin=new(0,3,7,4) };
        if (primary) b.Background=(Brush)FindResource("Blue");
        b.Click += (_,_)=>Guard(click);
        return b;
    }
    void Row(params UIElement[] controls)
    {
        var row = new WrapPanel();
        foreach (var c in controls) row.Children.Add(c);
        Add(row);
    }
    void Footer(params UIElement[] controls)
    {
        DismissPanel.Content="Close  ×";
        foreach(var item in controls) PanelActions.Children.Add(item);
    }
    void ShowSettings(object sender, RoutedEventArgs e) => SettingsPanel();
    TextBlock? engineStatus;
    string EngineStatus()=>engine.Pid is int id ? $"Local engine active   ·   PID {id}" : "Local engine off";
    void SettingsPanel()
    {
        OpenPanel("Settings");
        var cfg=studio.Book.Settings;
        var keep=new ComboBox { ItemsSource=new[]{"While Starbright is open","Until idle","Release after each job","Release when the queue finishes"},SelectedIndex=(int)cfg.Keep };
        var timeout=Field(cfg.Minutes.ToString(),"1–1440 minutes");
        var label=Heading("Idle timeout in minutes  ·  1–1440");
        void VisibilityChanged() => timeout.Visibility=label.Visibility=keep.SelectedIndex==1 ? Visibility.Visible : Visibility.Collapsed;
        keep.SelectionChanged+=(_,_)=>VisibilityChanged();
        VisibilityChanged();
        Add(Heading("How long should Starbright stay ready?"), keep,label,timeout,
            Note("Keeping the studio ready speeds up your next picture. Choose release when the queue finishes to free your graphics card for another app."));
        var handoff=new CheckBox {Content="Free the graphics card when Elodie opens",IsChecked=cfg.YieldToElodie,
            Foreground=(Brush)FindResource("Light"),Margin=new(0,10,0,5)};
        Add(handoff,Note("Finishes the current picture, pauses the queue and unloads Starbright. Wait for Model unloaded before loading a chat model. Resume manually."));
        var simple=new CheckBox{Content="Simple visuals   ·   No twinkles or button motion",IsChecked=cfg.Simple,Foreground=(Brush)FindResource("Light"),Margin=new(0,8,0,9)};
        Add(simple);
        unloadButton=Act("Unload model",ReleaseVram);
        unloadButton.IsEnabled=running==null && engine.Pid!=null && !releasing;
        Row(Act("Save settings",()=>
        {
            int n=cfg.Minutes;
            if (keep.SelectedIndex==1 && (!int.TryParse(timeout.Text,out n) || n is <1 or >1440))
                throw new ArgumentException("Choose 1–1440 minutes.");
            studio.Book.Settings=new((Retention)keep.SelectedIndex,n,handoff.IsChecked==true,simple.IsChecked==true);
            studio.Save(); UpdateSky(); Twinkle.Active=current!=null && !studio.Book.Settings.Simple; WatchElodie(); ArmIdle(); SettingsPanel();
        },true),unloadButton);
        Add(Heading("NVIDIA   ·   RTX 4070 SUPER"), engineStatus=Note(EngineStatus()),
            Note("Unload model frees GPU memory while idle. Stop generation first if you’re painting. Waiting jobs stay in the queue."),
            Heading("Generation"));
        Row(Act("Model settings & XY grid",Tuning),Act("Shared models",Inventory));
        RenderDetails();
    }
    void Inventory()
    {
        OpenPanel("Shared models");
        Add(Heading($"Compatibility catalog   ·   v{ModelCatalog.Version}"));
        foreach(var entry in ModelCatalog.All)
            Add(Note($"{entry.Name}   ·   {entry.Steps} steps   ·   {entry.Sampler} / {entry.Schedule}   ·   CFG {entry.Guidance}"));
        Add(Note("Supported   ·   Gem 2.9B character guidance, native 2K LoRAs and direct 3.8B character references. High-detail draft-and-finish remains available.\nExperimental   ·   Pose and combined references.\nUnsupported   ·   Fast 2B reference adapters."),Heading("Installed files"),Note(Engine.ModelRoot));
        foreach (var path in InventoryPaths())
            Add(Note((File.Exists(path) ? "✓  " : "Missing   ·   ")+Path.GetFileName(path)));
        Row(Act("Back to settings",SettingsPanel));
    }
    internal static IEnumerable<string> InventoryPaths() =>
        ModelCatalog.Files.Select(ModelCatalog.Resolve);

    void ShowTuning(object sender,RoutedEventArgs e)=>Tuning();
    void UpdateTune()
    {
        Tune.Content="Model settings and comparisons…";
        Tune.ToolTip="Advanced settings for comparing versions of a picture with the same starting number.";
        if (Drawer.IsVisible && PanelTitle.Text=="Generation") Tuning();
    }
    void Tuning()
    {
        OpenPanel("Generation");
        Add(Heading(Recipe.Models[(int)Selected]));
        if (Selected==Edition.Large)
        {
            Add(Note("30 steps recommended   ·   CFG 5   ·   res_multistep / beta\nAttach a character or pose to adjust the draft and 3.8B refinement passes."));
            return;
        }
        bool turbo=Selected==Edition.Turbo;
        var adapter=new ComboBox { ItemsSource=new[]{"None   ·   Standard","Gem 2.9B Turbo"}, SelectedIndex=turbo?1:0 };
        adapter.SelectionChanged+=(_,_)=>Models.SelectedIndex=adapter.SelectedIndex==1?0:1;
        Add(Heading("Model-only LoRA"),adapter);
        if(turbo)
        {
            Add(Heading("Turbo strength   ·   1.0 recommended"),Note("Turbo uses a speed adapter (LoRA). Leave it at 1.0 unless you want to compare results. Six steps, CFG 1, Euler / simple."));
            Row(new[]{.8,1,1.2}.Select(v=>Act($"{v:F1}",()=>{lora=v;UpdateTune();},v==lora)).ToArray());
        }
        else
        {
            Add(Heading("Guidance"),Note("Guidance (CFG) sets how closely the painting follows your words. Start at 4.5. Sampler and scheduler choose the painting method."));
            Row(new[]{3.5,4,4.5,5}.Select(v=>Act($"{v:F1}",()=>{guidance=v;UpdateTune();},v==(guidance??4.5))).ToArray());
            Row(Act("Euler / SGM uniform",()=>{ alternate=false;UpdateTune();},!alternate),
                Act("ER SDE / simple",()=>{alternate=true;UpdateTune();},alternate));
        }
        var xs=Field(turbo?"4, 6, 8":"24, 30","Comma-separated step counts");
        var ys=Field(turbo?"0.8, 1.0, 1.2":"4, 4.5","Decimal point, comma-separated values");
        Add(Heading("XY comparison   ·   same seed across the grid"),Note("Compare a single idea with different settings. Columns   /   steps"),xs,Note(turbo?"Rows   /   LoRA strength":"Rows   /   CFG"),ys);
        Row(Act("Queue grid",()=>GridJobs(xs.Text,ys.Text,false),true));
        if(!turbo) Row(Act("Use both samplers as rows instead",()=>GridJobs(xs.Text,"0,1",true)));
        Add(Note("One image per cell, up to four columns and four rows. Open Settings on a result to see the grid."));
    }
    internal void GridJobs(string x, string y, bool samplers)
    {
        var job=Capture();
        var grid=Guid.NewGuid().ToString("N");
        var cols=x.Split(',').Select(int.Parse).ToArray();
        var rows=y.Split(',').Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).ToArray();
        if(cols.Length>4 || rows.Length>4) throw new ArgumentException("Use at most four rows and four columns.");
        var jobs=new List<Job>();
        for(int i=0;i<rows.Length;i++)
        for(int j=0;j<cols.Length;j++)
        {
            var r=job.Recipe with {Steps=cols[j]};
            r=samplers?r with {Alternate=i==1}:r.Model==Edition.Turbo?r with {Lora=rows[i]}:r with {Guidance=rows[i]};
            r.Validate();
            jobs.Add(job with {Recipe=r,Count=1,RandomSeed=false,Grid=grid,Cell=$"{i+1}.{j+1}"});
        }
        Enqueue(jobs);
    }

    void ShowLibrary(object sender,RoutedEventArgs e)=>Presets(false);
    void LibraryTabs(int page)=>Row(Act("Saves",()=>Presets(false),page==0),
        Act("Characters",()=>Presets(true),page==1),Act("Prompt tags",TagsPanel,page==2));
    void Presets(bool characters,int limit=12)
    {
        OpenPanel(characters?"Characters & wardrobe":"Library");
        LibraryTabs(characters?1:0);
        var list=characters?studio.Book.Characters:studio.Book.Styles;
        var name=Field(characters?wardrobeName:"",characters?"Name your character, for example Alice":"Enter a unique name");
        if(characters)
        {
            Add(Heading("1    Choose a character picture"));
            name.TextChanged+=(_,_)=>wardrobeName=name.Text;
            CharacterSource(name);
        }
        else Add(Note("Quick save keeps the picture too. Save settings keeps just the form, including references and masks."));
        Add(Heading(characters?"2    Name this character":"Settings name"),name);
        void SaveProfile(bool dress)
        {
            var title=name.Text.Trim();
            if(title.Length==0 || list.ContainsKey(title)) throw new ArgumentException("Choose a new name.");
            if(characters)
            {
                if(characterChoice==null)throw new ArgumentException("Choose Use preview, Use attached or Browse first.");
                if(reference!=characterChoice)Attach(characterChoice,choiceParent);
                Modes.SelectedIndex=2;
                if(string.IsNullOrWhiteSpace(Prompt.Text)) Prompt.Text=title;
            }
            var j=Capture();
            list.Add(title,j);
            try {studio.Save();} catch {list.Remove(title);throw;}
            if(characters){wardrobeName="";characterChoice=null;choiceParent=null;}
            if(dress) Dress(title,j);
            else Presets(characters);
        }
        if(characters)
        {
            Row(Act("Save and dress",()=>SaveProfile(true),true),Act("Save character",()=>SaveProfile(false)));
            Add(Heading("Your characters"),Note(list.Count==0?"Saved characters will appear here. You can return to change their clothes at any time.":"Wardrobe changes an outfit or expression. Apply recalls the original character."));
        }
        else
        {
            Row(Act("Save settings",()=>SaveProfile(false),true));
            QuickSaves(limit);
            if(list.Count>0)Add(Heading("Saved settings"));
        }
        foreach(var (key,j) in list.OrderBy(k=>k.Key))
        {
            if(characters)
            {
                var card=new DockPanel {Margin=new(0,5,0,2),ToolTip=Summary(j)};
                var photo=new Image {Width=62,Height=68,Margin=new(0,0,10,0)};
                if(j.Source!=null)
                    try{photo.Source=studio.Read(j.Source,124);}
                    catch(IOException){photo.ToolTip="Missing picture";}
                card.Children.Add(photo);
                var actions=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
                var title=Heading(key);
                title.Margin=new(0,5,10,2);
                title.MaxWidth=150;
                title.TextTrimming=TextTrimming.CharacterEllipsis;
                title.ToolTip=key;
                actions.Children.Add(title);
                void Sheet(bool costume,string[] phrases)
                {
                    var grid=Guid.NewGuid().ToString("N");
                    long seed=j.RandomSeed?Random.Shared.NextInt64(1,10000000000):j.Recipe.Seed;
                    var look=Look(key,j);
                    Enqueue(phrases.Select((phrase,i)=>CharacterJob(j with {
                        Count=1,RandomSeed=false,Grid=grid,Cell=$"{i/2+1}.{i%2+1}",Label=phrase,
                        Recipe=j.Recipe with {Seed=seed}
                    },costume?look with {Outfit=phrase}:look with {Expression=phrase},true)).ToList());
                }
                void Small(string caption,Action run,bool main=false)
                {
                    var button=Act(caption,run,main);
                    button.Padding=new(7,3,7,3);
                    button.Margin=new(0,1,5,2);
                    actions.Children.Add(button);
                }
                Small("Wardrobe",()=>Dress(key,j),true);
                Small("Apply",()=>Restore(j));
                Small("Expression sheet",()=>Sheet(false,["smiling","surprised","pouting","winking"]));
                Small("Costume sheet",()=>Sheet(true,["blue kimono","travel cloak","white suit","ball gown"]));
                Small("Negative only",()=>Negative.Text=j.Recipe.Negative);
                if(studio.Book.Wardrobes.ContainsKey(key))Small("Delete wardrobe only",()=>RemoveProfile(key,true,true));
                Small("Delete character",()=>RemoveProfile(key,true,false));
                card.Children.Add(actions);
                Add(card);
                continue;
            }
            Add(Heading(key),Note(Summary(j)));
            Row(Act("Apply",()=>Restore(j)),Act("Negative only",()=>Negative.Text=j.Recipe.Negative),
                Act("Delete settings",()=>RemoveProfile(key,false,false)));
        }
    }
    void ShowTags(object sender,RoutedEventArgs e)=>TagsPanel();
    void TagsPanel()
    {
        OpenPanel("Prompt library");
        LibraryTabs(2);
        var tags=studio.Book.Tags;
        var query=Field("","Search or start typing a tag");
        var suggestions=new StackPanel();
        Add(Note("Search Japanese, English or a category. Click to insert, right-click to exclude. Ctrl + Space completes the current tag."),query);
        var favorites=false;
        void Insert(string text)
        {
            bool replacing=Prompt.SelectionLength>0;
            int i=replacing?Prompt.SelectionStart:Prompt.Text.Length;
            Prompt.Select(i,Prompt.SelectionLength);
            var value=(!replacing && i>0 && Prompt.Text[i-1]!=','?", ":"")+text;
            Prompt.SelectedText=value;
            Prompt.Select(i+value.Length,0);
            query.Clear();
            Prompt.Focus();
        }
        var more=Act("Show more",()=>{});
        int limit=32;
        var matches=Note("");
        more.Click+=(_,_)=>{limit+=32;Refresh();};
        void Refresh()
        {
            suggestions.Children.Clear();
            string key=query.Text.Trim().Replace('_',' ');
            var counts=0;
            var curated=tags.Where(t=>(!favorites||t.Favorite) && $"{t.Group} {t}".Contains(key,StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t=>t.Favorite).ThenBy(t=>t.Group);
            var found=curated.AsEnumerable();
            if(!favorites && key.Length>=2)
                found=found.Concat(GeneralTags.Value.Where(t=>t.English.Contains(key,StringComparison.OrdinalIgnoreCase)||t.Japanese.Contains(key,StringComparison.OrdinalIgnoreCase)));
            foreach(var tag in found.DistinctBy(t=>t.English,StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(t=>t.English.Equals(key,StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(t=>t.Favorite).ThenByDescending(t=>t.English.StartsWith(key,StringComparison.OrdinalIgnoreCase)).Take(limit+1))
            {
                if(++counts>limit)break;
                bool external=tag.Group=="Danbooru" && !tags.Contains(tag);
                var row=new DockPanel();
                void Right(Button b){ DockPanel.SetDock(b,Dock.Right);row.Children.Add(b); }
                Right(Act("Edit",()=>EditTag(tag,external)));
                Right(Act(tag.Favorite?"★":"☆",()=>{ if(external)tags.Add(tag with {Favorite=true});else tags[tags.IndexOf(tag)]=tag with {Favorite=!tag.Favorite};studio.Save();RefreshPins();Refresh(); }));
                var b=Act("",()=>Insert(tag.English));
                b.Content=new TextBlock { Text=tag.Group=="Danbooru"?tag.English:tag.Japanese+"    "+tag.English,TextWrapping=TextWrapping.Wrap };
                b.HorizontalContentAlignment=HorizontalAlignment.Left;
                b.ToolTip=tag.Group+(external?"  ·  "+tag.Japanese:"")+"  ·  Right-click to exclude";
                b.PreviewMouseRightButtonUp+=(_,e)=>{
                    Negative.AppendText((Negative.Text.Trim().Length==0?"":", ")+tag.English);
                    Negative.ScrollToEnd(); e.Handled=true;
                    matches.Text="Excluded   ·   "+tag.English+(Selected==Edition.Turbo?"   (Turbo ignores negatives)":"");
                };
                row.Children.Add(b);
                suggestions.Children.Add(row);
            }
            more.Visibility=counts>limit?Visibility.Visible:Visibility.Collapsed;
            matches.Text=counts==0?"No matches":key.Length<2 && !favorites?$"{tags.Count} library tags   ·   Type 2+ letters to search {GeneralTags.Value.Count:N0} general tags":$"Showing {Math.Min(limit,counts)} matches";
        }
        query.TextChanged+=(_,_)=>{limit=32;Refresh();};
        query.KeyDown+=(_,e)=>{ if(e.Key==System.Windows.Input.Key.Enter && suggestions.Children.Count>0)
            { ((Button)((DockPanel)suggestions.Children[0]).Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));e.Handled=true;} };
        Row(Act("All",()=>{favorites=false;query.Clear();Refresh();}),Act("★ Favorites",()=>{favorites=true;Refresh();}),Act("+ Tag or fragment",()=>EditTag(null)));
        Row(tags.Select(t=>t.Group).Distinct().Take(18).Select(g=>Act(g,()=>{favorites=false;query.Text=g;Refresh();})).ToArray());
        Add(Note("Use {dawn|twilight} for a seeded choice. On 2.9B, select words and use Ctrl + wheel to adjust weight."));
        if(Selected!=Edition.Large) Row(Act("Emphasize selection ×1.2",()=>{if(Prompt.SelectionLength>0) Prompt.SelectedText="("+Prompt.SelectedText+":1.2)";}));
        Add(matches,suggestions,more); Refresh(); query.Focus();
    }
    static readonly Lazy<List<Tag>> GeneralTags=new(()=>{
        var path=Path.Combine(AppContext.BaseDirectory,"General.tsv");
        if(!File.Exists(path))return [];
        return File.ReadLines(path).Select(line=>line.Split('\t')).Where(a=>a.Length==2)
            .Select(a=>new Tag("Danbooru",a[1],a[0])).ToList();
    });
    void RefreshPins()
    {
        Pins.Children.Clear();
        foreach(var tag in studio.Book.Tags.Where(t=>t.Favorite).Take(6))
        {
            var pin=Act("★ "+tag.English,()=>Prompt.AppendText((Prompt.Text.Length==0?"":", ")+tag.English));
            pin.Padding=new(6,2,6,2);pin.FontSize=12;pin.MaxWidth=150;pin.ToolTip=tag.English;
            Pins.Children.Add(pin);
        }
    }
    void EditTag(Tag? prior,bool external=false)
    {
        OpenPanel("Prompt fragment");
        var group=Field(prior?.Group??"custom","Category");
        var jp=Field(prior?.Japanese??"","Japanese label");
        var en=Field(prior?.English??Prompt.SelectedText,"Prompt text");
        en.TextWrapping=TextWrapping.Wrap;
        Add(Heading("Category"),group,Heading("Japanese or short label"),jp,Heading("Text to insert"),en);
        var tags=studio.Book.Tags;
        Row(Act("Save",()=>{
            if(string.IsNullOrWhiteSpace(en.Text)||string.IsNullOrWhiteSpace(group.Text)) throw new ArgumentException("Enter a category and prompt text.");
            var tag=new Tag(group.Text.Trim(),jp.Text.Trim(),en.Text.Trim(),prior?.Favorite??false);
            if(prior==null||external) tags.Add(tag); else tags[tags.IndexOf(prior)]=tag;
            studio.Save();RefreshPins();TagsPanel();
        },true),Act("Back",TagsPanel));
        if(prior!=null&&!external) Row(Act("Insert label",()=>{Prompt.AppendText((Prompt.Text.Length==0?"":", ")+jp.Text);TagsPanel();}),
            Act("Use as negative",()=>Negative.Text=en.Text),Act("Delete",()=>{tags.Remove(prior);studio.Save();RefreshPins();TagsPanel();}));
    }
}
