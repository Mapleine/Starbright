using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Starbright;

public partial class MainWindow
{
    void WeightSelection(object sender,MouseWheelEventArgs e)
    {
        if(Keyboard.Modifiers!=ModifierKeys.Control || Prompt.SelectionLength==0 || Selected==Edition.Large)return;
        e.Handled=true;
        int start=Prompt.SelectionStart;
        string text=Prompt.SelectedText;
        var match=Regex.Match(text,@"^\((.+):([0-9]+(?:\.[0-9]+)?)\)$");
        double weight=1;
        if(match.Success && double.TryParse(match.Groups[2].Value,CultureInfo.InvariantCulture,out var value))
        {
            text=match.Groups[1].Value; weight=value;
        }
        weight=Math.Clamp(Math.Round(weight+Math.Sign(e.Delta)*.1,1),.1,2);
        string next=weight==1?text:FormattableString.Invariant($"({text}:{weight:F1})");
        if(Prompt.Text.Length-Prompt.SelectionLength+next.Length>Prompt.MaxLength)return;
        Prompt.SelectedText=next;Prompt.Select(start,next.Length);
    }

    BitmapSource PixelsOf(Print? p)=>p==null?(imported??example):p.File.StartsWith('@')?studio.Read(AssetOf(p)):Imaging.Read(Path.Combine(gallery,p.File));
    void Vary(Print? p)
    {
        var r=(p?.Recipe??original).ForRemix() with {Strength=.28,Seed=Random.Shared.NextInt64(1,10000000000)};
        Enqueue([new Job(r,4,true,studio.Snapshot(PixelsOf(p)),Parent:p?.File)]);
    }
    void Retry(Print? p)
    {
        var r=(p?.Recipe??original) with {Seed=Random.Shared.NextInt64(1,10000000000)};
        var job=(p?.Settings??new Job(r)) with {Recipe=r,RandomSeed=true,Count=1,BatchOffset=0,Grid=null,Cell=null,Label=null,Sheet=null};
        job.Validate();
        Enqueue([job]);
    }
    void Retouch(Print? p)
    {
        if(p==null && imported!=null)
        {
            Attach(imported);
            Modes.SelectedIndex=1;
            Strength.Value=65;
            HideDrawer(this,new());
            EditMask(this,new());
            return;
        }
        var r=p?.Recipe??original;
        var pixels=PixelsOf(p);
        ShowPrint(p);
        Restore(new Job(r.ForRemix() with {Strength=.65},RandomSeed:true,Source:studio.Snapshot(pixels),Parent:p?.File));
        Modes.SelectedIndex=1;
        Strength.Value=65;
        EditMask(this,new());
    }
    void CompareInput(Print p)
    {
        var r=p.Recipe;
        var src=studio.Read(p.Settings!.Source!);
        bool aligned=r.Mode is Mode.Remix or Mode.Inpaint;
        Viewer(PixelsOf(p),"After",aligned?Imaging.Fit(src,r.Width,r.Height):src,"Before",aligned);
    }
    ContextMenu ArtworkMenu(Print? p,Action? browse=null,bool sample=false)
    {
        var menu=new ContextMenu();
        void Item(string name,Action click)
        {
            var item=new MenuItem {Header=name};
            item.Click+=(_,_)=>Guard(click);
            menu.Items.Add(item);
        }
        var snapshot=sample?example:PixelsOfMenu();
        BitmapSource? PixelsOfMenu()=>p==null?imported??example:null;
        BitmapSource Image()=>snapshot??PixelsOf(p);
        var send=new MenuItem{Header="Send to"};
        void Route(string name,bool character)
        {
            var route=new MenuItem{Header=name};
            route.Click+=(_,_)=>Guard(()=>SendPicture(Image(),p,character));
            send.Items.Add(route);
        }
        Route("Sketchbook",false);Route("Create character",true);
        menu.Items.Add(send);
        bool workspace=!sample && browse==null && p==preview;
        Item("Save to Library",()=>SavePicture(Image(),p,workspace));
        if(browse==null && historyTrail is {} trail && p!=null && p==preview)browse=()=>BrowsePrints(trail,p);
        Item("View full size",browse??(()=>Viewer(Image(),p==null?(imported!=null?"Imported image":"Example"):$"{p.Recipe.Model}   ·   Seed {p.Recipe.Seed}")));
        if(p?.File.StartsWith('@')==true)
        {
            if(SavedItem(p)==null)Item("Remove from Sketchbook",()=>Unpin(p));
            Item("Copy image",()=>Clipboard.SetImage(Image()));
            return menu;
        }
        if(p!=null)Item("Organize picture",()=>Organize(p));
        if(workspace)
        {
            if(reference!=null)Item("Edit attached reference",()=>CanvasEditor(reference,parentFile));
            Item("Pin for comparison",()=>{
                pinned=Image();
                pinnedName=TitleLine.Text;
                Picture.ContextMenu=ArtworkMenu(preview);
                Status.Text="Pinned  ·  choose another image";
            });
            if(pinned!=null)
            {
                Item("Compare with pinned",()=>Viewer(Image(),TitleLine.Text,pinned,pinnedName));
                Item("Unpin",()=>{pinned=null; Picture.ContextMenu=ArtworkMenu(preview);});
            }
        }
        Item("Generate 4 subtle variations",()=>Vary(p));
        Item("Retry with a new seed",()=>Retry(p));
        Item("Retouch…",()=>Retouch(p));
        if (p != null || imported != null) Item("Polish",()=>Polish(p));
        if(p!=null && IsRepair(p))Item("Compare repairs",()=>ReopenPolish(p));
        if(p?.Settings?.Source!=null)Item("Compare with input",()=>CompareInput(p));
        Item("Restore settings",()=>Recall(p?.Recipe??original,p));
        Item("Copy image",()=>Clipboard.SetImage(PixelsOf(p)));
        return menu;
    }
}
