using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Starbright;

public partial class MainWindow
{
    void RemoveProfile(string key,bool character,bool wardrobeOnly)
    {
        string target=wardrobeOnly?"saved wardrobe":character?"character and wardrobe":"settings";
        if(MessageBox.Show(this,$"Delete the {target} for {key}? Saved pictures and queued work stay intact.",
            "Starbright",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        var profiles=character?studio.Book.Characters:studio.Book.Styles;
        var old=profiles.GetValueOrDefault(key);
        var clothes=studio.Book.Wardrobes.GetValueOrDefault(key);
        if(!wardrobeOnly)profiles.Remove(key);
        if(character)studio.Book.Wardrobes.Remove(key);
        try{studio.Save();}
        catch
        {
            if(old!=null)profiles[key]=old;
            if(character && clothes!=null)studio.Book.Wardrobes[key]=clothes;
            throw;
        }
        Presets(character);
    }

    void ViewOriginal(object sender,RoutedEventArgs e)=>Guard(()=>{
        var job=preview?.Settings;
        if((job?.Source??job?.BeforeBatch) is not string source)return;
        var picture=studio.Read(source);
        Viewer(picture,job?.Source!=null?"Original input":"On the canvas before this batch",use:()=>{
            ShowImported(picture,"Original input");
            Attach(picture);
            HideDrawer(this,new());
        });
    });

    const string PinnedSheet="pinned";
    void SendPicture(BitmapSource picture,Print? p,bool character)
    {
        var (w,h)=SizeChoice;
        var recipe=p?.Recipe??new Recipe(Selected,Prompt.Text,Negative.Text,w,h,original.Seed,Recipe.DefaultSteps(Selected));
        if(character)
        {
            if(p!=null && !p.File.StartsWith('@'))ShowPrint(p);
            else ShowImported(picture,"Character reference");
            Attach(picture,p?.File.StartsWith('@')==true?p.Settings?.Parent:p?.File);
            Modes.SelectedIndex=2;
            Prompt.Text=recipe.Prompt;
            wardrobeName="";
            characterChoice=picture;
            choiceParent=parentFile;
            Presets(true);
            Body.Children.OfType<TextBox>().First().Focus();
            return;
        }
        var key=studio.Snapshot(picture);
        if(string.IsNullOrWhiteSpace(recipe.Prompt))recipe=recipe with{Prompt="Illustration"};
        var pins=studio.Book.SketchPins;
        var prior=pins.GetValueOrDefault(key);
        var job=new Job(recipe with {Mode=Mode.Remix,Guide=null},Source:key,Parent:p?.File.StartsWith('@')==true?p.Settings?.Parent:p?.File,Label:"Pinned");
        pins[key]=new(job.Recipe,"@"+key,0,DateTime.Now,job);
        try{studio.Save();}
        catch{if(prior==null)pins.Remove(key);else pins[key]=prior;throw;}
        Sketchbook(PinnedSheet);
    }

    void Unpin(Print p)
    {
        var key=p.File[1..];
        if(!studio.Book.SketchPins.Remove(key,out var old))return;
        try{studio.Save();}catch{studio.Book.SketchPins[key]=old;throw;}
        Sketchbook(PinnedSheet);
    }

    void BrowsePrints(IReadOnlyList<Print> items,Print first,Action<Print>? toggle=null,Func<Print,bool>? picked=null)
    {
        var pages=items.ToList();
        int index=pages.FindIndex(p=>p.File==first.File);
        if(index<0)return;
        void Use(Print p)
        {
            if(SavedItem(p) is {} item)OpenSave(item);
            else if(p.File.StartsWith('@'))
            {
                ShowImported(PixelsOf(p),"Sketchbook picture");
                Restore(p.Settings!);
            }
            else if(toggle==null)RecallHistory(p,pages);
            else Recall(p.Recipe,p);
            HideDrawer(this,new());
        }
        Viewer(PixelsOf(first),"",pages:pages,index:index,choose:Use,toggle:toggle,picked:picked);
    }
}
