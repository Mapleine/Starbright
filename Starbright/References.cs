using Microsoft.Win32;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Starbright;

public partial class MainWindow
{
    GuideOptions guide=new();
    BitmapSource? secondPose;
    Button? poseDrop;
    Action<BitmapSource?>? setPose;

    TextBox Writing(string value,string label,int height=58)
    {
        var box=Field(value,label);
        box.AcceptsReturn=true;
        box.TextWrapping=TextWrapping.Wrap;
        box.Height=height;
        box.MaxLength=6000;
        box.VerticalContentAlignment=VerticalAlignment.Top;
        box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        AutomationProperties.SetName(box,label);
        Add(Heading(label),box);
        return box;
    }

    Slider Scale(string title,double value,double min,double max,double tick,string suffix)
    {
        var line=new DockPanel();
        var readout=Heading("");
        readout.Foreground=(Brush)FindResource("Gold");
        DockPanel.SetDock(readout,Dock.Right);
        line.Children.Add(readout);
        line.Children.Add(Heading(title));
        var slider=new Slider {Minimum=min,Maximum=max,Value=value,TickFrequency=tick,IsSnapToTickEnabled=true};
        AutomationProperties.SetName(slider,title);
        void ShowValue()=>readout.Text=$"{slider.Value:0.##}"+suffix;
        ShowValue();
        slider.ValueChanged+=(_,_)=>ShowValue();
        Add(line,slider);
        return slider;
    }

    void GuidePanel(object sender,RoutedEventArgs e)
    {
        OpenPanel("Reference studio");
        var source=reference!;
        bool character=Method==Mode.Reference, large=Selected==Edition.Large;
        BitmapSource? pose=character?secondPose:null;
        var images=new Grid();
        images.ColumnDefinitions.Add(new());
        images.ColumnDefinitions.Add(new());
        StackPanel Column(int at,string caption)
        {
            var column=new StackPanel {Margin=new(0,0,10,0)};
            Grid.SetColumn(column,at);
            column.Children.Add(Heading(caption));
            images.Children.Add(column);
            return column;
        }
        var identity=Column(0,character?"Character":"Pose");
        identity.Children.Add(new Image { Source=character?source:Fitted(),Height=146,Stretch=Stretch.Uniform });
        if(character)
        {
            var column=Column(1,"Pose   ·   Optional beta");
            var drop=poseDrop=Act("",()=> {
                var file=new OpenFileDialog {Filter="Artwork|*.png;*.jpg;*.jpeg;*.tiff;*.tif;*.bmp",Title="Choose a pose guide"};
                if(file.ShowDialog(this)==true)setPose?.Invoke(Imaging.Read(file.FileName));
            });
            drop.AllowDrop=true;
            drop.Height=146;
            AutomationProperties.SetName(drop,"Choose or replace pose guide");
            var clear=Act("Remove pose",()=>setPose?.Invoke(null));
            setPose=image=>{
                pose=image;
                drop.Content=image==null ? "Drop or browse…" :
                    new Image {Source=Imaging.Fit(image,SizeChoice.W,SizeChoice.H),Height=125,Stretch=Stretch.Uniform};
                clear.IsEnabled=pose!=null;
            };
            setPose(pose);
            column.Children.Add(drop);
            var actions=new WrapPanel();
            actions.Children.Add(Act("Use preview",()=>setPose?.Invoke((BitmapSource)Picture.Source)));
            actions.Children.Add(clear);
            column.Children.Add(actions);
        }
        Add(images,Note(character?"Match the pose picture to your canvas and describe the action in your prompt. Clothing may carry over from either image.":"The guide is cropped to the canvas. Some appearance may transfer."));
        var influence=Scale("Reference influence",guide.Influence*100,50,150,5,"%");
        var resolution=new ComboBox {ItemsSource=new[]{"Light   ·   0.25 MP","Balanced   ·   0.56 MP","Detailed   ·   1 MP"},
            SelectedIndex=guide.Megapixels switch {.25=>0,1=>2,_=>1}};
        AutomationProperties.SetName(resolution,"Reference resolution");
        influence.ToolTip="Higher influence follows the guide more closely, including details you may want to change.";
        resolution.ToolTip="How much detail to read from the guide. Balanced is a good starting point. Detailed uses more graphics memory.";
        Add(Note("Start at 100%. Lower this if the old outfit keeps coming back."),Heading("Detail to read from the reference"),resolution);
        Slider? finish=null;
        ComboBox? model=null,directMethod=null;
        TextBox? steps=null, words=null;
        if(character && large)
        {
            directMethod=new ComboBox {ItemsSource=new[]{"Direct on 3.8B   ·   no draft","Draft, then 3.8B finish   ·   legacy"},SelectedIndex=guide.Direct==false?1:0,Width=260};
            AutomationProperties.SetName(directMethod,"3.8B character method");
            Add(Heading("3.8B character reference"),directMethod,
                Note("Direct applies the role reference to High detail itself. Draft then finish paints a smaller draft first, like earlier versions."));
        }
        int draftStart=Body.Children.Count;
        if(large)
        {
            finish=Scale("Change during 3.8B refinement",guide.Finish*100,10,90,1,"%");
            finish.ToolTip="Low values keep more of the draft. High values let the finish redraw more of it.";
            model=new ComboBox {ItemsSource=new[]{"Quick sketch","Balanced"},SelectedIndex=(int)guide.DraftModel,Width=175,Margin=new(0,0,10,0)};
            steps=Field(guide.DraftSteps.ToString(),"How long to spend on the first pass. Try 6 for Quick sketch or 30 for Balanced.");
            steps.Width=70;
            AutomationProperties.SetName(model,"Draft model");
            AutomationProperties.SetName(steps,"Draft steps");
            model.SelectionChanged+=(_,_)=>steps.Text=Recipe.DefaultSteps((Edition)model.SelectedIndex).ToString();
            Add(Heading("Draft model and steps"));
            Row(model,steps);
            words=Writing(guide.DraftPrompt??"","Draft prompt   ·   Leave blank to use the main prompt");
            Add(Note("The main prompt and steps control the final painting. Both images stay in History."));
        }
        var draftControls=Body.Children.Cast<UIElement>().Skip(draftStart).ToArray();
        void ShowDraft(){foreach(var element in draftControls)element.Visibility=directMethod is { SelectedIndex: 0 } ? Visibility.Collapsed : Visibility.Visible;}
        if(directMethod!=null){directMethod.SelectionChanged+=(_,_)=>ShowDraft();ShowDraft();}
        Footer(Act("Apply guides",()=>{
            if(reference!=source || character!=(Method==Mode.Reference) || Method is not (Mode.Reference or Mode.Pose) || large!=(Selected==Edition.Large))
                throw new ArgumentException("The form changed. Reopen the reference settings.");
            int n=guide.DraftSteps;
            if(steps!=null && !int.TryParse(steps.Text,out n))throw new ArgumentException("Choose 1 to 80 draft steps.");
            var next=guide with { Influence=influence.Value/100, Megapixels=resolution.SelectedIndex switch {0=>.25,2=>1,_=>.5625},
                DraftModel=model==null?guide.DraftModel:(Edition)model.SelectedIndex, DraftSteps=n,
                DraftPrompt=words==null?guide.DraftPrompt:string.IsNullOrWhiteSpace(words.Text)?null:words.Text.Trim(),
                Finish=finish==null?guide.Finish:finish.Value/100,
                Direct=directMethod==null?guide.Direct:directMethod.SelectedIndex==0 };
            next.Validate();
            guide=next;
            secondPose=pose;
            UpdateReferenceHint();
            HideDrawer(sender,e);
            if(running==null)Status.Text=pose==null?"Reference ready":"Character and pose ready";
        },true),Act("Cancel",()=>HideDrawer(sender,e)));
    }

    const string CompactBuild="very short stature, stocky build, broad compact torso, short limbs, large head relative to body";
    static readonly Dictionary<string,string> DefaultBuilds=new()
    {
        ["Halfling"]=CompactBuild,
        ["Chibi"]="super deformed chibi, two and a half heads tall, oversized head, tiny torso, short rounded limbs",
        ["Classic anime"]="six heads tall, balanced torso and legs, softly tapered limbs, slightly oversized head",
        ["JRPG swordsman"]="athletic build, seven heads tall, broad shoulders, strong forearms, sturdy legs",
        ["Shōjo elegance"]="tall graceful figure, eight heads tall, slender shoulders, long limbs, delicate hands",
        ["Heavy knight"]="broad muscular frame, thick neck, barrel chest, wide waist, powerful arms and legs"
    };

    void BuildPresets(TextBox build)
    {
        var custom=studio.Book.Builds;
        var picker=new ComboBox {Width=177,Margin=new(0,2,7,3)};
        AutomationProperties.SetName(picker,"Body preset");
        var name=Field("","Name your custom build");
        name.Width=165;
        name.MaxLength=48;
        AutomationProperties.SetName(name,"New preset name");
        var editor=new WrapPanel {Visibility=Visibility.Collapsed};
        string? SelectedName()=>picker.SelectedIndex>0?picker.SelectedItem as string:null;
        void Refresh(string? selected)
        {
            picker.ItemsSource=new[]{"Choose a build…"}.Concat(DefaultBuilds.Keys).Concat(custom.Keys.Order()).ToArray();
            if(selected==null)picker.SelectedIndex=0;
            else picker.SelectedItem=selected;
        }
        Refresh(DefaultBuilds.Concat(custom).FirstOrDefault(pair=>pair.Value==build.Text).Key);
        var remove=Act("Remove preset",()=>{
            if(SelectedName() is not string key || !custom.TryGetValue(key,out var old))return;
            if(MessageBox.Show(this,$"Remove {key} from your presets? Saved characters keep their proportions.",
                "Wardrobe",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            custom.Remove(key);
            try{studio.Save();}catch{custom[key]=old;throw;}
            Refresh(null);
        });
        void ShowRemove()=>remove.Visibility=SelectedName() is string key && custom.ContainsKey(key)?Visibility.Visible:Visibility.Collapsed;
        picker.SelectionChanged+=(_,_)=>{
            if(SelectedName() is string key)build.Text=DefaultBuilds.GetValueOrDefault(key)??custom[key];
            ShowRemove();
        };
        ShowRemove();
        Row(picker,Act("Clear build",()=>{picker.SelectedIndex=0;build.Clear();}),
            Act("Save preset…",()=>{editor.Visibility=Visibility.Visible;name.Focus();}),remove);
        editor.Children.Add(name);
        editor.Children.Add(Act("Save",()=>{
            var key=name.Text.Trim();
            if(key=="" || DefaultBuilds.Keys.Concat(custom.Keys).Contains(key,StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("Choose a new preset name.");
            if(string.IsNullOrWhiteSpace(build.Text))throw new ArgumentException("Describe the build above first.");
            custom.Add(key,build.Text.Trim());
            try{studio.Save();}catch{custom.Remove(key);throw;}
            Refresh(key);
            name.Clear();
            editor.Visibility=Visibility.Collapsed;
        },true));
        editor.Children.Add(Act("Cancel",()=>editor.Visibility=Visibility.Collapsed));
        Add(editor);
    }

    Wardrobe Look(string key,Job character)=>studio.Book.Wardrobes.GetValueOrDefault(key)??new(character.Recipe.Prompt==Recipe.Example
        ?(character.Source==studio.Snapshot(example)?"Blonde hair, blue eyes, black ribbon":key):character.Recipe.Prompt);

    Job CharacterJob(Job character,Wardrobe value,bool sheet=false)
    {
        var model=Selected;
        var r=character.Recipe;
        string build=value.Proportions??"";
        var text=string.Join(", ",new[]{value.Identity,build,sheet?"full body, entire figure in frame":"",
            value.Outfit,value.Expression,value.Scene,value.Lighting}.Where(x=>!string.IsNullOrWhiteSpace(x)));
        if(string.IsNullOrWhiteSpace(value.Identity)||text.Length>6000)
            throw new ArgumentException("Enter an identity and keep the combined prompt within 6,000 characters.");
        var guide=(r.Guide??new()) with {DraftPrompt=null};
        if(model==Edition.Large)guide=guide with {DraftModel=Edition.Standard,DraftSteps=Recipe.DefaultSteps(Edition.Standard),Direct=true};
        if(build.Length>0)guide=guide with {Megapixels=1,Finish=Math.Min(.22,guide.Finish)};
        string avoid=r.Negative;
        if(build.Contains(CompactBuild) && model!=Edition.Turbo)
            avoid=(avoid+", tall stature, long legs, elongated torso, slender build").TrimStart(',', ' ');
        var result=character with {
            PoseSource=build.Length>0?null:character.PoseSource,
            Recipe=r with {Mode=Mode.Reference,Prompt=text,Negative=avoid,Guide=guide,Model=model,
                Steps=model==r.Model?r.Steps:Recipe.DefaultSteps(model),
                Guidance=model==r.Model?r.Guidance:null,Lora=model==r.Model?r.Lora:1,Alternate=model==r.Model && r.Alternate}
        };
        result.Validate();
        return result;
    }

    void Dress(string key,Job character)
    {
        OpenPanel("Wardrobe");
        var saved=Look(key,character);
        var header=new DockPanel();
        header.Children.Add(new Image {Source=studio.Read(character.Source!,170),Height=112,Width=96,Margin=new(0,0,16,0)});
        var notes=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
        notes.Children.Add(Heading(key));
        notes.Children.Add(Note("Name the species and defining features. Move clothes and expression out of Identity so sheets can change them."));
        header.Children.Add(notes);
        Add(header);
        var who=Writing(saved.Identity,"Identity   ·   Always kept",58);
        var build=Writing(saved.Proportions??"","Build and proportions   ·   Optional",46);
        BuildPresets(build);
        Add(Note("Choose a build to replace the text above, or write your own and save it. Try Halfling for a Lalafell. A build skips the pose guide."));
        Add(Note("Uses Painting mode on the left. High detail applies your character reference directly on 3.8B."));
        var outfit=Writing(saved.Outfit,"Outfit");
        outfit.ToolTip="For example, a red travelling cloak over a cream dress.";
        var emotion=Writing(saved.Expression,"Expression");
        var scene=Writing(saved.Scene,"Scene and action");
        var light=Writing(saved.Lighting,"Lighting");
        foreach(var field in new[]{outfit,emotion,scene,light})field.Height=43;
        Add(Note("Tick what Surprise me can shuffle. Identity and reference stay fixed. Faces may still vary."));
        var choices=new List<(CheckBox Toggle,TextBox Target,string[] Values)>();
        var toggles=new WrapPanel();
        void Option(string label,TextBox target,params string[] values)
        {
            var toggle=new CheckBox {Content=label,IsChecked=true,Foreground=(Brush)FindResource("Light"),Margin=new(0,5,17,5)};
            toggles.Children.Add(toggle);
            choices.Add((toggle,target,values));
        }
        Option("Outfit",outfit,"a cherry-red duffle coat","a cream lace blouse and teal skirt","a midnight gown with silver embroidery","a moss-green travelling cloak","a white sailor jacket","a marigold summer dress","a brocade vest and velvet trousers","a lavender kimono with a plum sash");
        Option("Expression",emotion,"quietly amused","laughing with delight","a mischievous wink","lost in thought","a soft smile","wide-eyed wonder","a determined gaze");
        Option("Lighting",light,"warm candlelight","blue twilight","speckled sunlight","soft morning haze","silver rim light","golden hour","pink neon reflections");
        Option("Scenery",scene,"on an observatory balcony above the clouds","beside a lotus pond","in a tiny bakery","on a ferry through a canal town","at a hilltop windmill","in a midnight flower market","in a snow-dusted arcade","at the edge of a cedar forest");
        Add(toggles);
        void Roll()
        {
            foreach(var (toggle,target,values) in choices)
                if(toggle.IsChecked==true)target.Text=Random.Shared.GetItems(values.Where(x=>x!=target.Text).ToArray(),1)[0];
        }
        Add(Note("Save and apply fills in the prompt. Review it, then choose Generate artwork. The original profile stays intact."));
        if(studio.Book.Wardrobes.ContainsKey(key))Row(Act("Delete wardrobe only",()=>RemoveProfile(key,true,true)));
        Footer(Act("Save and apply",()=>{
            var value=new Wardrobe(who.Text.Trim(),outfit.Text.Trim(),emotion.Text.Trim(),scene.Text.Trim(),light.Text.Trim(),build.Text.Trim());
            var job=CharacterJob(character,value);
            studio.Book.Wardrobes[key]=value;
            studio.Save();
            Restore(job);
        },true),Act("Surprise me",Roll),Act("Back to characters",()=>Presets(true)));
    }
}
