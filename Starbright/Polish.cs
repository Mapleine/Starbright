using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Starbright;

static class PolishKit
{
    public const int Steps = 12;
    public const double Strength = .55;
    public const int Candidates = 4;
    public const string Prompt = "a hand with five slender fingers gently curled inward, thumb and fingers clearly separated, matching the sleeve and lighting around it, detailed anime illustration, crisp lineart, cel shading";
    public static readonly (string Label, string Prompt)[] Presets = [
        ("Hand", Prompt),
        ("Face", "a clean, symmetrical anime face with natural eyes, soft shading and detailed lineart, matching the surrounding hair and lighting"),
        ("Hair", "natural flowing anime hair matching the surrounding colour, strand direction and lighting, detailed lineart, crisp cel shading"),
        ("Background", "the surrounding background continued naturally, matching the colours, lighting and detail level around it, detailed anime illustration"),
        ("Clothing", "the clothing continued naturally, matching the fabric, folds, trim and lighting around it, detailed anime illustration, crisp lineart, cel shading")
    ];
    public static string Avoid(string existing)
    {
        const string hand = "extra fingers, fused fingers, missing fingers, deformed hand, bad hands, mutated hand, extra hand, second hand, blurry, text, watermark";
        if (string.IsNullOrWhiteSpace(existing)) return hand;
        var text = existing.TrimEnd().TrimEnd(',') + ", ";
        int room = 6000 - hand.Length - 2;
        if (text.Length > room) text = text[..room].TrimEnd().TrimEnd(',') + ", ";
        return text + hand;
    }
}

public partial class MainWindow
{
    void Polish(Print? p)
    {
        if (Blocked) throw new BusyException();
        BitmapSource? pixels = null;
        int w = 0, h = 0;
        string? parent = null;
        if (p != null)
        {
            pixels = PixelsOf(p);
            w = p.Recipe.Width;
            h = p.Recipe.Height;
            parent = p.File.StartsWith('@') ? null : p.File;
        }
        else if (imported != null)
        {
            pixels = imported;
            (w, h) = SizeChoice;
            parent = parentFile;
        }
        if (pixels == null) throw new ArgumentException("Choose a picture to polish first.");
        if (p != null && !p.File.StartsWith('@')) ShowPrint(p);
        var fitted = Imaging.Fit(pixels, w, h);
        var editor = new MaskWindow(this, fitted, new StrokeCollection(), new MaskOptions(16, 6, false), PolishKit.Strength * 100,
            PolishKit.Prompt, PolishKit.Avoid(Negative.Text), PolishKit.Candidates, turbo: true, polish: true);
        if (editor.ShowDialog() != true) return;
        var mask = Imaging.Coverage(editor.Strokes, w, h, editor.Options);
        var crop = PolishCrop.Select(w, h, mask);
        var recipe = new Recipe(Edition.Turbo, editor.Description, editor.Avoid, w, h, Random.Shared.NextInt64(1, 10000000000),
            PolishKit.Steps, Mode.Inpaint, editor.Strength / 100, 1, null, false, null, crop);
        recipe.Validate();
        var job = new Job(recipe, editor.Candidates, true, studio.Snapshot(pixels), studio.Put(editor.Strokes),
            parent, Edges: editor.Options, Label: "Polish");
        job.Validate();
        if(Enqueue([job]) && core.Paused && core.Error==null && running==null)
            Status.Text = $"Queued {editor.Candidates} repairs   ·   Review queue";
    }

    CancellationTokenSource? repairSearch;

    internal static bool IsRepair(Print p) => p.Settings is {Label:"Polish", Source:not null, Ticket:string ticket}
        && Guid.TryParseExact(ticket,"N",out _) && p.Recipe.Mode==Mode.Inpaint;

    internal static List<Print> Repairs(string gallery,Print selected,CancellationToken token)
    {
        if(!IsRepair(selected))return [];
        var job=selected.Settings!;
        return PrintStore.Records(gallery,token)
            .Where(p=>IsRepair(p) && p.Settings!.Ticket==job.Ticket && p.Settings.Source==job.Source)
            .Take(Engine.MaxBatch).OrderBy(p=>p.Recipe.Seed).ToList();
    }

    async void ReopenPolish(Print selected)
    {
        OpenPanel("Polish");
        var message=Note("Finding repairs from this batch…");
        Add(message);
        using var search=repairSearch=new CancellationTokenSource();
        try
        {
            var candidates=await Task.Run(()=>Repairs(gallery,selected,search.Token));
            if(search.IsCancellationRequested)return;
            if(candidates.Count==0)message.Text="These pictures have moved out of the Gallery.";
            else ShowPolishPanel(selected.Settings?.Parent,candidates);
        }
        catch(OperationCanceledException) when(search.IsCancellationRequested) { }
        catch(Exception ex){if(!search.IsCancellationRequested)message.Text=ex.Message;}
        finally { if(repairSearch==search)repairSearch=null; }
    }

    internal void ShowPolishPanel(string? parent, IReadOnlyList<Print> candidates)
    {
        OpenPanel("Polish");
        var original=PrintStore.Find(gallery,parent);
        string? key=candidates.FirstOrDefault()?.Settings?.Source;
        bool snapshot=key!=null && studio.HasPicture(key);
        bool canCompare=snapshot || original!=null;
        Add(Note("Choose a repair, or right-click to inspect it at full size. Every candidate stays in History."+
            (canCompare?" Compare with original shows what changed inside the mask.":" The original input is missing.")));
        void ShowOriginal()
        {
            if(original!=null)ShowPrint(original);
            else if(snapshot)ShowImported(studio.Read(key!),"Original input");
        }
        void Pick(Print c)
        {
            ShowPrint(c);
            HideDrawer(this,new());
            Status.Text="Polish repair chosen";
        }
        var grid = new WrapPanel();
        foreach (var c in candidates)
        {
            var card = new StackPanel { Margin = new(0, 0, 10, 10) };
            var thumb=new Image {Height=180,Stretch=Stretch.Uniform};
            card.Children.Add(thumb);
            _=LoadThumb(thumb,c.File,PanelThumbnails,width:240);
            card.Children.Add(Note($"Seed {c.Recipe.Seed}  ·  {c.Seconds:F1} s  ·  {c.Recipe.Strength:P0} change"));
            var pick = new Button { Content = card, Padding = new(4), Margin = new(0, 0, 6, 6), Tag = c, ToolTip = "Click to keep this repair  ·  Right-click to view full size or compare" };
            pick.Click += (_, _) => Guard(()=>Pick(c));
            string label = $"Polish candidate  ·  Seed {c.Recipe.Seed}  ·  {c.Seconds:F1} s";
            var menu = new ContextMenu();
            void Item(string name, Action click)
            {
                var item = new MenuItem { Header = name };
                item.Click += (_, _) => Guard(click);
                menu.Items.Add(item);
            }
            Item("View full size", () => Viewer(PixelsOf(c), label));
            System.Windows.Automation.AutomationProperties.SetName(pick,label);
            if(canCompare)Item("Compare with original",()=>{
                var before=snapshot?studio.Read(key!):PixelsOf(original);
                Viewer(PixelsOf(c),label,Imaging.Fit(before,c.Recipe.Width,c.Recipe.Height),"Original",true);
            });
            Item("Keep this repair", () => Pick(c));
            Item("Copy image", () => Clipboard.SetImage(PixelsOf(c)));
            pick.ContextMenu = menu;
            grid.Children.Add(pick);
        }
        Add(grid);
        var keep = Act("Keep original", () =>
        {
            ShowOriginal();
            HideDrawer(this,new());
            Status.Text = "Original kept";
        });
        keep.IsEnabled = canCompare;
        Footer(keep, Act("Close", () => HideDrawer(this, new RoutedEventArgs())));
        ShowOriginal();
    }
}
