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
        Shelf.Visibility = Visibility.Collapsed;
        PanelTitle.Text = title;
        Drawer.Visibility = Visibility.Visible;
        Body.Children.Clear();
        PanelScroll.ScrollToTop();
    }
    void HideDrawer(object sender, RoutedEventArgs e)
    {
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
    void ShowSettings(object sender, RoutedEventArgs e) => SettingsPanel();
    void SettingsPanel()
    {
        OpenPanel("Settings");
        var cfg=studio.Book.Settings;
        var keep=new ComboBox { ItemsSource=new[]{"While Starbright is open","Until idle","Release after each job"},SelectedIndex=(int)cfg.Keep };
        var timeout=Field(cfg.Minutes.ToString(),"1–1440 minutes");
        var label=Heading("Idle timeout in minutes  ·  1–1440");
        void VisibilityChanged() => timeout.Visibility=label.Visibility=keep.SelectedIndex==1 ? Visibility.Visible : Visibility.Collapsed;
        keep.SelectionChanged+=(_,_)=>VisibilityChanged();
        VisibilityChanged();
        Add(Heading("Engine   /   Keep Model Loaded"), keep,label,timeout,
            Note("One private engine serves the queue. Switching to or from 3.8B releases the previous model. Closing Starbright always frees its GPU memory."));
        Row(Act("Save settings",()=>
        {
            int n=cfg.Minutes;
            if (keep.SelectedIndex==1 && (!int.TryParse(timeout.Text,out n) || n is <1 or >1440))
                throw new ArgumentException("Choose 1–1440 minutes.");
            studio.Book.Settings=new((Retention)keep.SelectedIndex,n);
            studio.Save(); ArmIdle(); SettingsPanel();
        },true),Act("Release VRAM",ReleaseVram));
        Add(Heading("NVIDIA   ·   RTX 4070 SUPER"), Note(engine.Pid is int id ? $"Local engine active   ·   PID {id}" : "Local engine off"),
            Note("Release VRAM stops the active job and pauses waiting jobs. Use it before opening another GPU tool."),
            Heading("Generation"));
        Row(Act("Model settings & XY grid",Tuning),Act("Shared models",Inventory));
    }
    void Inventory()
    {
        OpenPanel("Shared models");
        Add(Note(Engine.Root));
        foreach (var path in InventoryPaths())
            Add(Note((File.Exists(path) ? "✓  " : "Missing   ·   ")+Path.GetFileName(path)));
        Row(Act("Back to settings",SettingsPanel));
    }
    internal static IEnumerable<string> InventoryPaths() =>
        new[]{"diffusion_models/Anima-Gem-2.9B-v3.safetensors","diffusion_models/Anima-Gem-3.8B-v1.safetensors",
        "loras/"+Recipe.TurboAdapter,"loras/anima-role-ref-kv-v3.1.safetensors","text_encoders/qwen_3_06b_base.safetensors",
        "text_encoders/qwen35_4b.safetensors","vae/qwen_image_vae.safetensors","background_removal/birefnet.safetensors","upscale_models/"+Engine.Upscaler}
        .Select(p=>Path.Combine(Engine.Root,"ComfyUI","models",p));

    void ShowTuning(object sender,RoutedEventArgs e)=>Tuning();
    void UpdateTune()
    {
        Tune.Content=Selected switch
        {
            Edition.Turbo=>$"Turbo LoRA  ·  {lora:F1}  ›",
            Edition.Standard=>$"CFG  ·  {guidance ?? 4.5:F1}  ›",
            _=>"Workflow  ›"
        };
        if (Drawer.IsVisible && PanelTitle.Text=="Generation") Tuning();
    }
    void Tuning()
    {
        OpenPanel("Generation");
        Add(Heading(Recipe.Models[(int)Selected]));
        if (Selected==Edition.Large)
        {
            Add(Note("30 steps recommended   ·   CFG 5   ·   res_multistep / beta\nNo compatible LoRA or character adapter installed for 3.8B."));
            return;
        }
        bool turbo=Selected==Edition.Turbo;
        var adapter=new ComboBox { ItemsSource=new[]{"None   ·   Standard","Gem 2.9B Turbo"}, SelectedIndex=turbo?1:0 };
        adapter.SelectionChanged+=(_,_)=>Models.SelectedIndex=adapter.SelectedIndex==1?0:1;
        Add(Heading("Model-only LoRA"),adapter);
        if(turbo)
        {
            Add(Heading("Turbo strength   ·   1.0 recommended"),Note("6 steps   ·   CFG 1   ·   Euler / simple. Other strengths are experimental."));
            Row(new[]{.8,1,1.2}.Select(v=>Act($"{v:F1}",()=>{lora=v;UpdateTune();},v==lora)).ToArray());
        }
        else
        {
            Add(Heading("Guidance"),Note("30 steps recommended. The sampler and scheduler change as a pair."));
            Row(new[]{3.5,4,4.5,5}.Select(v=>Act($"{v:F1}",()=>{guidance=v;UpdateTune();},v==(guidance??4.5))).ToArray());
            Row(Act("Euler / SGM uniform",()=>{ alternate=false;UpdateTune();},!alternate),
                Act("ER SDE / simple",()=>{alternate=true;UpdateTune();},alternate));
        }
        var xs=Field(turbo?"4, 6, 8":"24, 30","Comma-separated step counts");
        var ys=Field(turbo?"0.8, 1.0, 1.2":"4, 4.5","Decimal point, comma-separated values");
        Add(Heading("XY comparison   ·   same seed across the grid"),Note("Columns   /   steps"),xs,Note(turbo?"Rows   /   LoRA strength":"Rows   /   CFG"),ys);
        Row(Act("Queue grid",()=>GridJobs(xs.Text,ys.Text,false),true));
        if(!turbo) Row(Act("Use both samplers as rows instead",()=>GridJobs(xs.Text,"0,1",true)));
        Add(Note("One image per cell, up to four columns and four rows. Open Tools on a result to see the grid."));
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
    void Presets(bool characters)
    {
        OpenPanel("Library");
        Row(Act("Styles",()=>Presets(false),!characters),Act("Characters",()=>Presets(true),characters),Act("Prompt tags",TagsPanel));
        var list=characters?studio.Book.Characters:studio.Book.Styles;
        Add(Heading(characters?"Character name":"Style name"),
            Note(characters?"Attach a reference and write a character prompt. Profiles use Role Ref on 2.9B.":"Save all generation controls, including the seed mode, batch, reference and painted mask."));
        var name=Field("","Enter a unique name");
        Add(name);
        Row(Act(characters?"Save character":"Save style",()=>
        {
            var title=name.Text.Trim();
            if(title.Length==0 || list.ContainsKey(title)) throw new ArgumentException("Choose a new name.");
            if(characters && (reference==null || Selected==Edition.Large)) throw new ArgumentException("Attach a reference and choose 2.9B.");
            var j=Capture();
            if(characters) j=j with {Recipe=j.Recipe with {Mode=Mode.Reference},Ink=null};
            list.Add(title,j); studio.Save(); Presets(characters);
        },true));
        if (characters) Add(Note("A sheet queues four same-seed portraits. Remove conflicting clothing or expression cues from your profile prompt first."));
        foreach(var (key,j) in list.OrderBy(k=>k.Key))
        {
            Add(Heading(key));
            if(j.Source!=null) Add(new Image {Source=studio.Read(j.Source,128),Height=80,HorizontalAlignment=HorizontalAlignment.Left});
            Add(Note(Summary(j)));
            if (characters)
            {
                void Sheet(string[] phrases)
                {
                    var grid=Guid.NewGuid().ToString("N");
                    long seed=j.RandomSeed?Random.Shared.NextInt64(1,10000000000):j.Recipe.Seed;
                    Enqueue(phrases.Select((phrase,i)=>j with {
                        Count=1,RandomSeed=false,Grid=grid,Cell=$"{i/2+1}.{i%2+1}",Label=phrase,
                        Recipe=j.Recipe with {Seed=seed,Prompt=j.Recipe.Prompt+", portrait, "+phrase}
                    }).ToList());
                }
                Row(Act("Expression sheet",()=>Sheet(["smiling","surprised","pouting","winking"])),
                    Act("Costume sheet",()=>Sheet(["blue kimono","travel cloak","white suit","ball gown"])));
            }
            Row(Act("Apply",()=>Restore(j)),Act("Negative only",()=>Negative.Text=j.Recipe.Negative),
                Act("Delete",()=>{ if(MessageBox.Show(this,$"Delete {key}?","Library",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                    {list.Remove(key);studio.Save();Presets(characters);} }));
        }
    }
    void ShowTags(object sender,RoutedEventArgs e)=>TagsPanel();
    void TagsPanel()
    {
        OpenPanel("Prompt library");
        var tags=studio.Book.Tags;
        var query=Field("","Search or start typing a tag");
        var suggestions=new StackPanel();
        Add(Note("Search by category, Japanese or English. Select a match to insert English."),query);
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
        void Refresh()
        {
            suggestions.Children.Clear();
            foreach(var tag in tags.Where(t=>(!favorites||t.Favorite) && $"{t.Group} {t}".Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t=>t.Favorite).ThenBy(t=>t.Group))
            {
                var row=new DockPanel();
                void Right(Button b){ DockPanel.SetDock(b,Dock.Right);row.Children.Add(b); }
                Right(Act("Edit",()=>EditTag(tag)));
                Right(Act(tag.Favorite?"★":"☆",()=>{ tags[tags.IndexOf(tag)]=tag with {Favorite=!tag.Favorite};studio.Save();Refresh(); }));
                var b=Act("",()=>Insert(tag.English));
                b.Content=new TextBlock { Text=tag.Japanese+"    "+tag.English,TextWrapping=TextWrapping.Wrap };
                b.HorizontalContentAlignment=HorizontalAlignment.Left;
                b.ToolTip=tag.Group;
                row.Children.Add(b);
                suggestions.Children.Add(row);
            }
        }
        query.TextChanged+=(_,_)=>Refresh();
        query.KeyDown+=(_,e)=>{ if(e.Key==System.Windows.Input.Key.Enter && suggestions.Children.Count>0)
            { ((Button)((DockPanel)suggestions.Children[0]).Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));e.Handled=true;} };
        Row(Act("All",()=>{favorites=false;query.Clear();Refresh();}),Act("★ Favorites",()=>{favorites=true;Refresh();}),Act("+ Tag or fragment",()=>EditTag(null)));
        Row(tags.Select(t=>t.Group).Distinct().Take(8).Select(g=>Act(g,()=>query.Text=g)).ToArray());
        Add(Note("Use {dawn|twilight} for a seeded choice. Select prompt words before applying emphasis."));
        if(Selected!=Edition.Large) Row(Act("Emphasize selection ×1.2",()=>{if(Prompt.SelectionLength>0) Prompt.SelectedText="("+Prompt.SelectedText+":1.2)";}));
        Add(suggestions); Refresh(); query.Focus();
    }
    void EditTag(Tag? prior)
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
            if(prior==null) tags.Add(tag); else tags[tags.IndexOf(prior)]=tag;
            studio.Save();TagsPanel();
        },true),Act("Back",TagsPanel));
        if(prior!=null) Row(Act("Insert label",()=>{Prompt.AppendText(", "+jp.Text);TagsPanel();}),
            Act("Use as negative",()=>Negative.Text=en.Text),Act("Delete",()=>{tags.Remove(prior);studio.Save();TagsPanel();}));
    }
}

