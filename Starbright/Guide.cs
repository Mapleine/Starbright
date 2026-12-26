using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Starbright;

public partial class MainWindow
{
    string IntroFile=>Path.Combine(gallery,"Studio","tour-04.seen");
    void DismissIntro(object sender,RoutedEventArgs e)
    {
        Welcome.Visibility=Visibility.Collapsed;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(IntroFile)!);
            File.WriteAllText(IntroFile,"seen");
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        { Status.Text="Tour hidden for this session"; }
    }

    void ShowGuide(object sender,RoutedEventArgs e)
    {
        DismissIntro(sender,e);
        OpenPanel("Your first pictures");
        Add(Note("Try the library scene or write your own prompt. These shortcuts open the tools without starting a painting."));
        if(engine.Paths.Problem!=null || ModelCatalog.Missing(original,engine.Paths).Length>0)
            Row(Act("Set up Quick sketch",Inventory,true));
        var manual=Path.Combine(AppContext.BaseDirectory,"QuickStart.html");
        if(File.Exists(manual))Row(Act("Illustrated quick start",()=>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(manual){UseShellExecute=true}),true));
        void Lesson(string step,string title,string detail,string action,Action next)
        {
            var line=new DockPanel {Margin=new(0,7,0,0)};
            line.Children.Add(new TextBlock {Text=step,FontSize=20,FontFamily=new FontFamily("Georgia"),
                Foreground=(Brush)FindResource("Gold"),Width=35,Margin=new(0,8,0,0)});
            var copy=new StackPanel();
            copy.Children.Add(Heading(title));
            copy.Children.Add(Note(detail));
            var button=Act(action,next);
            button.HorizontalAlignment=HorizontalAlignment.Left;
            copy.Children.Add(button);
            line.Children.Add(copy);
            Add(line);
        }
        Lesson("1","Paint a first picture","Change one detail in the prompt, then click Generate artwork. Find every saved picture in History.",
            "Edit my prompt",()=>{HideDrawer(sender,e);Prompt.Focus();Prompt.SelectAll();});
        Lesson("2","Sketchbook   ·   Explore a few ideas","Make four drafts. Click the ones you like, then choose Refine picks. Each original stays in History.",
            "Open Sketchbook",()=>Sketchbook());
        Lesson("3","Wardrobe   ·   Dress a character","Start with the preview or a file. Name the character, then describe a new outfit and scene.",
            "Open Wardrobe",()=>ShowWardrobe(sender,e));
        Lesson("4","Refine   ·   Finish the preview","Start near 32% change for a gentle repaint. A higher setting can change faces and details.",
            "Refine this picture",()=>OpenRefine(sender,e));
        Lesson("5","Guide a pose","Choose a character, then Add a pose. Describe the action in your prompt. Pose matching is experimental.",
            "Set up references",()=>ShowWardrobe(sender,e));
        Lesson("6","Pause and come back","Queue keeps unfinished pictures. Release GPU after this image frees your graphics card for another app. Resume picks up at the next unfinished picture.",
            "Review queue",QueuePanel);
        Lesson("7","Find a past session","Search for a phrase or a seed. Restore loads a batch for review. On a saved picture, Settings → Related pictures shows its drafts and finishes.",
            "Open session log",()=>SessionLog(""));
        Add(Heading("Prompt ideas"),Note("Type a tag or add a comma for related ideas. Click a suggestion or use Tab for the first one. Saved & recent lets you recall either prompt. In Wardrobe, tick what can change before choosing Surprise me."));
        Add(GuideSignature());
    }

    Button GuideSignature()
    {
        var art=new BitmapImage();
        art.BeginInit();
        art.UriSource=new Uri("pack://application:,,,/Starbright;component/Art/Astra.png");
        art.DecodePixelWidth=256;
        art.CacheOption=BitmapCacheOption.OnLoad;
        art.EndInit();
        art.Freeze();
        var portrait=new Image {
            Source=art,
            Width=104,Height=104,Opacity=.48
        };
        RenderOptions.SetBitmapScalingMode(portrait,BitmapScalingMode.HighQuality);
        var note=new TextBlock {
            Text="✦  Astra",FontFamily=new FontFamily("Georgia"),FontStyle=FontStyles.Italic,
            TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center,
            Foreground=(Brush)FindResource("Gold"),Margin=new(0,0,10,0),LineHeight=21
        };
        var row=new StackPanel {Orientation=Orientation.Horizontal};
        row.Children.Add(note);
        row.Children.Add(portrait);
        var signature=new Button {
            Style=(Style)FindResource("Quiet"),Content=row,HorizontalAlignment=HorizontalAlignment.Right,
            Margin=new(0,12,0,0),Padding=new(9,4,4,4),ToolTip="A little note from Astra"
        };
        System.Windows.Automation.AutomationProperties.SetName(signature,"A little note from Astra");
        bool open=false;
        void Light()=>portrait.Opacity=open || signature.IsMouseOver || signature.IsKeyboardFocused ? 1 : .48;
        signature.MouseEnter+=(_,_)=>Light();
        signature.MouseLeave+=(_,_)=>Light();
        signature.IsKeyboardFocusedChanged+=(_,_)=>Light();
        signature.Click+=(_,_)=>{
            open=!open;
            note.Text=open?"I tried to draw a circle.\nI made us lunch instead.\n✦  Astra":"✦  Astra";
            System.Windows.Automation.AutomationProperties.SetName(signature,open?note.Text:"A little note from Astra");
            Light();
        };
        return signature;
    }

    void ShowWardrobe(object sender,RoutedEventArgs e)=>Guard(()=>Presets(true));
    void OpenRefine(object sender,RoutedEventArgs e)
    {
        var p=preview;
        var image=(BitmapSource)Picture.Source;
        OpenPanel("Refine a copy");
        Add(new Image {Source=image,Height=148,Stretch=Stretch.Uniform},Heading("How much should change?"),
            Note("Refine paints a new version using this picture as the starting point. The original stays intact. Change controls how freely it redraws."));
        var strength=Scale("Change",32,10,100,1,"%");
        var advice=Note("");
        void Explain()=>advice.Text=strength.Value switch {
            <25=>"10–24%   ·   Keep the shapes. Try cleaning up fabric texture or softening shadows.",
            <41=>"25–40%   ·   Keep the composition and repaint small details. Try adding embroidery to a sleeve.",
            <66=>"41–65%   ·   Try a different outfit or lighting. Faces and expressions can shift.",
            _=>"66–100%   ·   A fresh interpretation. Even the pose, face and background may change."
        };
        strength.ValueChanged+=(_,_)=>Explain();Explain();Add(advice);
        Row(Act("Gentle 18%",()=>strength.Value=18),Act("Polish 32%",()=>strength.Value=32),Act("Restyle 52%",()=>strength.Value=52),Act("Reimagine 80%",()=>strength.Value=80));
        var size=p==null ? SizeChoice : (p.Recipe.Width,p.Recipe.Height);
        var words=Writing(p?.Recipe.Prompt??(imported!=null && Prompt.Text==Recipe.Example?"":Prompt.Text),"Describe the whole finished picture, including what to keep",86);
        Add(Note($"This copy uses a centered crop at {size.Item1} × {size.Item2}. For a change in just one area, use Polish or right-click for Retouch."));
        Add(Note("Balanced is quicker. High detail spends longer on the finish. Prepare fills the form. Click Generate artwork when ready, then right-click → Compare with input."));
        void Prepare(Edition model)
        {
            if(string.IsNullOrWhiteSpace(words.Text))throw new ArgumentException("Describe your finished picture first.");
            var r=new Recipe(model,words.Text.Trim(),p?.Recipe.Negative??Negative.Text,
                size.Item1,size.Item2,p?.Recipe.Seed??original.Seed,
                30,Mode.Remix,strength.Value/100);
            Restore(new Job(r,Source:studio.Snapshot(image),Parent:p?.File));
            Status.Text=core.Paused||running!=null?"Ready   ·   Add this copy to the queue":"Ready   ·   Click Generate artwork";
        }
        Footer(Act("Prepare high detail",()=>Prepare(Edition.Large),true),Act("Prepare balanced",()=>Prepare(Edition.Standard)));
    }

    BitmapSource? characterChoice;
    string? choiceParent;
    string wardrobeName="";
    void CharacterSource(TextBox name)
    {
        var target=new Image {Source=characterChoice,Width=76,Height=78,Stretch=Stretch.Uniform,Margin=new(0,0,15,0)};
        var line=new DockPanel {Margin=new(0,4,0,4)};
        line.Children.Add(target);
        var right=new StackPanel();
        line.Children.Add(right);
        var source=Note(characterChoice==null?"Choose a picture for a new character.":"Picture selected for this character.");
        var bar=new WrapPanel();
        void Choose(BitmapSource image,string? parent)
        {
            Attach(image,parent);
            Modes.SelectedIndex=2;
            characterChoice=image;
            choiceParent=parent;
            target.Source=image;
            source.Text="Character attached. Give them a name below.";
            name.Focus();
        }
        bar.Children.Add(Act("Use preview",()=>Choose((BitmapSource)Picture.Source,preview?.File)));
        if(reference!=null && reference!=Picture.Source)bar.Children.Add(Act("Use attached",()=>Choose(reference!,parentFile)));
        bar.Children.Add(Act("Browse…",()=>{
            var dialog=new Microsoft.Win32.OpenFileDialog {Filter="Artwork|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff"};
            if(dialog.ShowDialog(this)==true)
            {
                var image=Imaging.Read(dialog.FileName);
                ShowImported(image,Path.GetFileNameWithoutExtension(dialog.FileName));
                Choose(image,null);
            }
        }));
        right.Children.Add(source);
        right.Children.Add(bar);
        right.Children.Add(Act("Add a pose…",()=>{
            if(characterChoice==null)Choose((BitmapSource)Picture.Source,preview?.File);
            else if(reference!=characterChoice)Choose(characterChoice,choiceParent);
            Modes.SelectedIndex=2;
            GuidePanel(this,new());
        }));
        Add(line);
    }
}
