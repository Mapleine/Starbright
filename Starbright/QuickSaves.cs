using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Starbright;

public partial class MainWindow
{
    SavedPicture? openedSave;
    void SaveWorkspace(object sender,RoutedEventArgs e)=>Guard(()=>
        SavePicture((BitmapSource)Picture.Source,preview,true));

    void SavePicture(BitmapSource image,Print? print,bool workspace)
    {
        var existing=workspace?openedSave:SavedItem(print);
        var render=existing?.Render??print?.Recipe;
        var originalJob=existing?.Original??print?.Settings;
        var pair=workspace || render==null?new PromptPair(Prompt.Text,Negative.Text):new(render.Prompt,render.Negative);
        Job? form=existing?.Form;
        if(workspace)
        {
            try{form=Capture();}
            catch(ArgumentException){form=null;} // Incomplete edits still deserve a snapshot.
        }
        var saved=new SavedPicture(DateTime.Now,studio.Snapshot(image),pair,render,originalJob,form);
        var saves=studio.Book.QuickSaves;
        saves.Insert(0,saved);
        try{studio.Save();}
        catch{saves.RemoveAt(0);throw;}
        if(running==null)Status.Text="Saved to Library  ·  Saves";
        QuickButton.Content="Saved ✓";
        saveNotice.Stop();
        saveNotice.Start();
    }
    readonly System.Windows.Threading.DispatcherTimer saveNotice=new(){Interval=TimeSpan.FromSeconds(1.6)};
    void OpenSave(SavedPicture item,bool edited=false)
    {
        var picture=studio.Read(item.Asset);
        var r=item.Render;
        var prompts=edited || r==null?item.Editor:new PromptPair(r.Prompt,r.Negative);
        Job? job=edited || r==null?item.Form:item.Original is {} source
            ?source with {Recipe=r,Count=1,RandomSeed=false,BatchOffset=0}:null;
        bool missing=job!=null && studio.MissingInputs(job).Any();
        if(job!=null && !missing)Restore(job);
        else if(r!=null)Restore(new(r with {Mode=Mode.Text,Guide=null,Crop=null}));
        else {HideDrawer(this,new());Attach(null);}
        ShowImported(picture,"Library   ·   "+item.Created.ToString("MMM d, HH:mm"));
        openedSave=item;
        Prompt.Text=prompts.Positive;
        Negative.Text=prompts.Negative;
        if(running==null)Status.Text=missing?"Picture restored  ·  Missing reference or mask":"Save restored";
    }

    void QuickSaves(int limit)
    {
        var saves=studio.Book.QuickSaves;
        Add(Note(saves.Count==0?"Click Quick save or press Ctrl+S on the canvas to keep a picture and both prompts here.":
            "Restore the picture and its painting settings. With my edits recalls the form you saved alongside it."));
        foreach(var item in saves.Take(limit))
        {
            var r=item.Render;
            var pair=r==null?item.Editor:new PromptPair(r.Prompt,r.Negative);
            var card=new DockPanel {Margin=new(0,12,0,0)};
            var thumb=new Image {Height=86,Width=86,Margin=new(0,0,14,0)};
            try{thumb.Source=studio.Read(item.Asset,172);}
            catch(Exception ex) when(ex is System.IO.IOException or System.IO.FileFormatException or NotSupportedException)
            {thumb.ToolTip="Missing picture";}
            card.Children.Add(thumb);
            var words=new StackPanel();
            words.Children.Add(Heading(item.Created.ToString("MMM d, yyyy   ·   HH:mm:ss")));
            var excerpt=Note(pair.Positive);
            excerpt.MaxHeight=54;
            excerpt.ToolTip=pair.Positive;
            words.Children.Add(excerpt);
            card.Children.Add(words);
            if((r??item.Form?.Recipe) is {} recipe)
                words.Children.Add(Note($"{recipe.Model}   ·   {recipe.Width} × {recipe.Height}   ·   {recipe.Steps} steps   ·   Seed {recipe.Seed}"));
            Add(card);
            var edits=Act("With my edits",()=>OpenSave(item,true));
            edits.ToolTip=item.Editor.Positive+"\n"+item.Editor.Negative;
            if(r==null || pair==item.Editor && (item.Form==null || item.Form.Recipe==r && !item.Form.RandomSeed && item.Form.Count==1 && item.Form.Source==item.Original?.Source && item.Form.PoseSource==item.Original?.PoseSource && item.Form.Ink==item.Original?.Ink && item.Form.Edges==item.Original?.Edges))edits.Visibility=Visibility.Collapsed;
            Row(Act("Restore",()=>OpenSave(item),true),edits,Act("Remove",()=>{
                if(MessageBox.Show(this,"Remove this quick save? Gallery pictures stay intact.","Starbright",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                int index=saves.IndexOf(item);
                saves.RemoveAt(index);
                try{studio.Save();}
                catch{saves.Insert(index,item);throw;}
                Presets(false,limit);
            }));
        }
        if(saves.Count>limit)Row(Act("Show more",()=>Presets(false,limit+12)));
    }
}
