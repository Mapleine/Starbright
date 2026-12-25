using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Starbright;

public partial class MainWindow : Window
{
    readonly string gallery;
    readonly BitmapSource example = Imaging.Sample();
    readonly Recipe original = new(Edition.Turbo, Recipe.Example, Recipe.Avoid, 896, 1152, 48215, 6);
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly Stopwatch watch = new();
    BitmapSource? reference;
    BitmapSource? imported;
    string? importedName;
    MaskOptions edges = new();
    StrokeCollection strokes = new();
    CancellationTokenSource? running;
    bool closing;
    string? activeFile;
    Edition Selected => (Edition)Models.SelectedIndex;
    Mode Method => reference == null ? Mode.Text : Modes.SelectedIndex switch { 1 => Mode.Inpaint, 2 => Mode.Reference, 3 => Mode.Pose, 4 => Mode.Extend, _ => Mode.Remix };
    (int W, int H) SizeChoice => Recipe.Sizes[Math.Max(0, Sizes.SelectedIndex)];

    public MainWindow() : this(Path.Combine(AppContext.BaseDirectory, "Gallery")) { }
    internal MainWindow(string directory)
    {
        gallery = directory;
        studio = new(directory);
        engine = new(directory);
        journal = new(directory);
        ledger = new(directory);
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        StateChanged += (_, _) => MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        SizeChanged += (_, _) =>
        {
            FitForm();
            Atelier.Visibility=ActualWidth<1040?Visibility.Collapsed:Visibility.Visible;
        };
        Welcome.Visibility=File.Exists(IntroFile)?Visibility.Collapsed:Visibility.Visible;
        Models.ItemsSource = new[]{"Quick sketch   ·   Turbo","Balanced   ·   Standard","High detail   ·   3.8B"};
        Sizes.ItemsSource = Recipe.Sizes.Select(s => $"{s.W} × {s.H}   {(Recipe.Is2K(s.W, s.H) ? "2K" : s.W == 1344 ? "Wide" : s.W == s.H ? "1:1" : s.W == 832 ? "13:19" : s.W == 1216 ? "19:13" : s.W == 896 ? "7:9" : "9:7")}").ToArray();
        Batch.ItemsSource = Enumerable.Range(1, Engine.MaxBatch);
        Batch.SelectedIndex = 0;
        Models.SelectedIndex = 0;
        Modes.SelectedIndex = 0;
        timer.Tick += (_, _) => Clock.Text = watch.Elapsed.ToString(@"mm\:ss");
        Recall(original, null);
        Seed.Clear();
        Status.Text="Ready to create";
        try
        {
            studio.Load();
            RefreshPins();
            var latest = Records().FirstOrDefault();
            if (latest != null) { session.Add(latest); Status.Text="Ready   ·   Last image in History"; }
        }
        catch (Exception e) { Status.Text = "Check saved library or latest image"; Status.ToolTip = e.Message; }
        RecoverQueue();
        elodieWatch.Tick+=(_,_)=>CheckElodie();
        WatchElodie();
        SetupHints();
        saveNotice.Tick+=(_,_)=>{saveNotice.Stop();QuickButton.Content="Quick save";};
        Closed+=(_,_)=>saveNotice.Stop();
        SetupMotion();
        HistoryScroll.ScrollChanged+=(_,e)=>{
            if(Shelf.IsVisible && e.VerticalOffset+e.ViewportHeight>=e.ExtentHeight-360)
                Guard(()=>moreHistory?.Invoke());
        };
        HistoryBrowse.Click+=(_,_)=>Guard(()=>browseHistory?.Invoke());
    }

    IEnumerable<Print> Records() => PrintStore.Records(gallery);
    void ShowImported(BitmapSource bitmap, string name)
    {
        SetTrail(null);
        OriginalButton.Visibility=Visibility.Collapsed;
        Counter.Visibility=Visibility.Collapsed;
        imported = bitmap;
        importedName = name;
        Picture.Source = bitmap;
        activeFile = null;
        preview = null;
        PolishButton.IsEnabled=true;
        Picture.ContextMenu = ArtworkMenu(null);
        Mat.Ratio = bitmap.PixelWidth / (double)bitmap.PixelHeight;
        Mat.InvalidateVisual();
        TitleLine.Text = name.Length == 0 ? "Imported image" : name;
        Info.Text = $"{bitmap.PixelWidth} × {bitmap.PixelHeight}   ·   Imported image";
        Info.ToolTip = Info.Text;
    }
    internal void Import(string file)
    {
        var bitmap = Imaging.Read(file);
        ShowImported(bitmap, Path.GetFileNameWithoutExtension(file));
        Attach(bitmap);
    }
    void ShowPrint(Print? print)
    {
        imported = null;
        importedName = null;
        var r = print?.Recipe ?? original;
        string? file = print == null ? null : Path.Combine(gallery, print.File);
        Picture.Source = file == null ? example : Imaging.Read(file);
        activeFile = file;
        preview = print;
        PolishButton.IsEnabled=print!=null;
        SetTrail(null);
        var group=print?.Settings;
        OriginalButton.Visibility=(group?.Source??group?.BeforeBatch)==null?Visibility.Collapsed:Visibility.Visible;
        OriginalButton.ToolTip=group?.Source!=null?"View the original input":"View the picture on your canvas when you queued this batch";
        Counter.Visibility=group==null?Visibility.Collapsed:Visibility.Visible;
        if(group!=null)
        {
            long index=print!.Recipe.Seed-group.Recipe.Seed+1;
            PositionText.Text=batchPosition=$"✦   {group.BatchOffset+Math.Clamp(index,1,group.Count)}  /  {group.BatchOffset+group.Count}";
        }
        Picture.ContextMenu=ArtworkMenu(print);
        Mat.Ratio = r.Width / (double)r.Height;
        Mat.InvalidateVisual();
        TitleLine.Text = print == null ? "The Starlit Library" : $"{r.Model switch { Edition.Large => "Anima-Gem 3.8B", Edition.Standard => "Standard", _ => "Turbo" }}   ·   {print.Created:MMM d, HH:mm}";
        Info.Text = $"{r.Width} × {r.Height}   ·   Seed {r.Seed}   ·   " + (print == null ? "Example" : $"{print.Seconds:F1} s");
        Info.ToolTip = Info.Text;
    }

    void Recall(Recipe r, Print? print)
    {
        ShowPrint(print);
        Restore(print?.Settings is Job j ? j with { Recipe = r, Count = 1, RandomSeed = false } : new(r));
    }

    void Restore(Job job)
    {
        var r = job.Recipe;
        r.Validate();
        var bitmap = job.Source == null ? null : studio.Read(job.Source);
        var pose = job.PoseSource == null ? null : studio.Read(job.PoseSource);
        var ink = job.Ink == null ? new StrokeCollection() : studio.Strokes(job.Ink);
        HideDrawer(this,new());
        Attach(null);
        Models.SelectedIndex = (int)r.Model;
        Prompt.Text = r.Prompt;
        Negative.Text = r.Negative;
        Prompt.ScrollToHome();
        Negative.ScrollToHome();
        Sizes.SelectedIndex = Array.IndexOf(Recipe.Sizes, (r.Width, r.Height));
        UpdateSizeHint();
        Steps.Text = r.Steps.ToString();
        Seed.Text = job.RandomSeed ? "" : r.Seed.ToString();
        Batch.SelectedIndex = job.Count - 1;
        lora = r.Lora; guidance = r.Guidance; alternate = r.Alternate;
        UpdateTune();
        Attach(bitmap, job.Parent);
        Modes.SelectedIndex = r.Mode switch { Mode.Inpaint => 1, Mode.Reference => 2, Mode.Pose => 3, Mode.Extend => 4, _ => 0 };
        guide=r.Guide??new();
        secondPose=pose;
        strokes = ink;
        edges = job.Edges ?? (ink.Count>0 ? new(0) : new());
        UpdateReferenceHint();
        if (strokes.Count > 0) PaintButton.Content = "Edit mask…";
        Strength.Value = r.Strength * 100;
        Scroll.ScrollToHome();
        if (running != null) return;
        Status.Text = r.Mode != Mode.Text && bitmap == null ? "Legacy edit · reattach source" : "Settings restored";
        Clock.Text = "";
        Amount.ScaleX = 0;
    }

    List<Print>? historyTrail;
    Action? browseHistory,moreHistory;
    IEnumerator<Print>? historyReader;
    void EndHistory()
    {
        moreHistory=browseHistory=null;
        historyReader?.Dispose();
        historyReader=null;
    }
    void SetTrail(List<Print>? hits)
    {
        openedSave=null;
        historyTrail=hits;
        Prev.Visibility=Next.Visibility=(hits??session).Count>1?Visibility.Visible:Visibility.Collapsed;
        if(hits!=null)
        {
            Counter.Visibility=Visibility.Visible;
            Picture.ContextMenu=ArtworkMenu(preview);
            PositionText.Text=$"History   {hits.FindIndex(p=>p.File==preview?.File)+1} / {hits.Count}";
            if(preview?.Settings!=null)Info.Text+="   ·   Batch "+batchPosition;
            Info.ToolTip=Info.Text;
        }
    }
    string batchPosition="";
    void RecallHistory(Print p,List<Print> hits)
    {
        Recall(p.Recipe,p);
        SetTrail(hits);
    }
    void HistoryWheel(object sender, MouseWheelEventArgs e)
    {
        if(historyTrail==null || e.Delta==0)return;
        Cycle(e.Delta<0?1:-1);
        e.Handled=true;
    }
    void ToggleHistory(object sender, RoutedEventArgs e)
    {
        if (Shelf.IsVisible) { HideDrawer(sender,e); return; }
        HideDrawer(sender,e);
        Filters.Children.Clear();
        var search = Field("", "Search prompts, models and collections");
        search.ToolTip = "Search prompts, models and collections";
        var stars = new ComboBox { ItemsSource = new[] { "All images", "★ Favorites", "Rated 4+", "Rated 5" }, SelectedIndex = 0, Width = 135, Margin = new(8,0,0,0) };
        var filter = new DockPanel { Margin = new(0,0,0,12) };
        DockPanel.SetDock(stars,Dock.Right);
        filter.Children.Add(stars);
        filter.Children.Add(search);
        Filters.Children.Add(Note("Search prompts, models, seeds and collections"));
        Filters.Children.Add(filter);
        List<Print> hits=[];
        List<Print> All()
        {
            if(historyReader!=null)
            {
                while(historyReader.MoveNext())hits.Add(historyReader.Current);
                historyReader.Dispose();
                historyReader=null;
            }
            return hits;
        }
        bool Matches(Print entry)
        {
            var mark=GetMark(entry);
            if(stars.SelectedIndex==1 && !mark.Favorite || stars.SelectedIndex>=2 && mark.Rating<stars.SelectedIndex+2)return false;
            return $"{mark.Collection} {entry.Recipe.Prompt} {entry.Recipe.Model} {entry.Recipe.Seed} {entry.File} {entry.Settings?.Parent}".Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase);
        }
        void BrowseAll(Print? entry)
        {
            All();
            if(hits.Count>0)BrowsePrints(hits,entry??hits[0]);
            else if(search.Text=="" && stars.SelectedIndex==0)Viewer(example,"Example");
            else Status.Text="No matching pictures";
        }
        browseHistory=()=>BrowseAll(null);
        void Refresh()
        {
            historyReader?.Dispose();
            hits=[];
            historyReader=Records().Where(Matches).GetEnumerator();
            HistoryScroll.ScrollToHome();
            Tiles.Children.Clear();
            void Tile(Print? entry, BitmapSource thumb)
            {
                var card = new StackPanel();
                var picture = new Image { Source = entry == null ? thumb : null, Width = 124, Height = 134, Stretch = Stretch.Uniform };
                card.Children.Add(picture);
                if (entry != null) _ = LoadThumb(picture,entry.File);
                RenderOptions.SetBitmapScalingMode(card, BitmapScalingMode.HighQuality);
                card.Children.Add(new TextBlock
                {
                    Text = entry == null ? "Example" : (GetMark(entry).Favorite ? "★ " : "") + entry.Created.ToString("MMM d  ·  HH:mm"),
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new(0, 5, 0, 1)
                });
                var button = new Button { Content = card, Margin = new(0, 0, 9, 10), Padding = new(4), ToolTip = entry?.Recipe.Prompt ?? original.Prompt };
                button.ContextMenu=ArtworkMenu(entry,entry==null?null:()=>BrowseAll(entry),entry==null);
                button.Click += (_, _) => Guard(() => {if(entry==null)Recall(original,null);else RecallHistory(entry,All());});
                Tiles.Children.Add(button);
            }
            int shown=0;
            moreHistory=()=>{
                for(int i=0;i<60;i++)
                {
                    if(shown==hits.Count)
                    {
                        if(historyReader==null || !historyReader.MoveNext())
                        {
                            historyReader?.Dispose();
                            historyReader=null;
                            moreHistory=null;
                            if(stars.SelectedIndex==0 && search.Text=="")Tile(null,example);
                            break;
                        }
                        hits.Add(historyReader.Current);
                    }
                    Tile(hits[shown++],example);
                }
            };
            Shelf.Visibility=Visibility.Visible;
            Guard(moreHistory);
        }
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        delay.Tick += (_,_) => { delay.Stop(); if (Shelf.IsVisible) Refresh(); };
        search.TextChanged += (_,_) => { delay.Stop(); delay.Start(); };
        stars.SelectionChanged += (_,_) => Refresh();
        Refresh();
    }

    readonly SemaphoreSlim decoders = new(2);
    async Task LoadThumb(Image target,string file)
    {
        await decoders.WaitAsync();
        try
        {
            if (closing) return;
            target.Source = await Task.Run(()=>Imaging.Read(Path.Combine(gallery,file),180));
        }
        catch (Exception ex) { target.ToolTip = ex.Message; }
        finally { decoders.Release(); }
    }

    void ModelChanged(object sender, SelectionChangedEventArgs e)
    {
        lora = 1; alternate = false; guidance = null; UpdateTune();
        Steps.Text = Recipe.DefaultSteps(Selected).ToString();
        UpdateReferenceHint();
        UpdateSizeHint();
        CfgNote.Visibility = Selected == Edition.Turbo ? Visibility.Visible : Visibility.Collapsed;
        Negative.Opacity = Selected == Edition.Turbo ? .73 : 1;
        Models.ToolTip = Selected switch
        {
            Edition.Turbo => "Quick sketch paints ideas quickly. Balanced adds detail. High detail takes the longest.",
            Edition.Standard => "A balance of detail and speed. You can describe what to avoid in Negative prompt.",
            _ => "For finished illustrations. Let Starbright have the graphics card to itself."
        };
    }
    void PromptChanged(object sender, TextChangedEventArgs e) { if (Hint != null) Hint.Visibility = Prompt.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; }
    void SeedChanged(object sender, TextChangedEventArgs e) { if (SeedHint != null) SeedHint.Visibility = Seed.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; }
    void ClearPrompt(object sender, RoutedEventArgs e) { Prompt.Clear(); Prompt.Focus(); }
    void Randomize(object sender, RoutedEventArgs e) => Seed.Clear();
    void FitForm() => Prompt.Height = Math.Clamp(ActualHeight - 664 - (paused ? 30 : 0) -
        (Method switch { Mode.Inpaint or Mode.Reference or Mode.Pose => 66, Mode.Remix => 22, _ => 0 }), 82, 166);
    void UpdateSizeHint()
    {
        var (w, h) = SizeChoice;
        bool twoK = Recipe.Is2K(w, h);
        SizeHint.Visibility = twoK ? Visibility.Visible : Visibility.Collapsed;
        if (!twoK) { SizeHint.Text = ""; return; }
        string time = Selected switch
        {
            Edition.Turbo => "about 15–20 s Quick sketch",
            Edition.Standard => "about 2 min Balanced",
            _ => "about 4 min High detail"
        };
        double mp = w * (double)h / 1_000_000;
        SizeHint.Text = $"Native 2K LoRA added automatically  ·  {time}  ·  {mp:0.0} MP  ·  uses roughly 8–11 GB VRAM; keep other GPU apps closed";
    }
    void UpdateReferenceHint()
    {
        RefHint.Text = Method switch
        {
            Mode.Inpaint => "The prompt and batch apply to your masked area. The original stays intact.",
            Mode.Reference when Selected == Edition.Large && (guide.Direct ?? true) => "Direct 3.8B character reference   ·   no draft pass   ·   about 40 s",
            Mode.Reference or Mode.Pose when Selected == Edition.Large => $"{guide.DraftModel} draft   ·   {guide.DraftSteps} steps   ·   3.8B finish at {guide.Finish*100:0}%",
            Mode.Reference when secondPose!=null => "Pose and framing may also influence clothing.",
            Mode.Pose => "Guides pose and framing. Appearance may transfer too.",
            Mode.Extend => "Adds 128 px on all sides inside the target size. Match the scene to reduce seams.",
            _ => ""
        };
        RefHint.Visibility = RefHint.Text=="" ? Visibility.Collapsed : Visibility.Visible;
        GuideButton.Visibility=Method is Mode.Reference or Mode.Pose ? Visibility.Visible : Visibility.Collapsed;
        GuideButton.Content=Method==Mode.Pose?"Pose settings…":secondPose==null?"Add a pose or adjust character…":"Character + pose   ·   Adjust…";
    }
    void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateReferenceHint();
        StrengthPanel.Visibility = Method is Mode.Reference or Mode.Pose ? Visibility.Collapsed : Visibility.Visible;
        PaintButton.Visibility = Method == Mode.Inpaint ? Visibility.Visible : Visibility.Collapsed;
        Strength.Value = Method == Mode.Inpaint ? 85 : Method == Mode.Extend ? 100 : 55;
        FitForm(); UpdateMini(); if (reference != null) PaintButton.Dispatcher.BeginInvoke(() => RefPanel.BringIntoView(), DispatcherPriority.Loaded);
    }
    void SizeChangedByUser(object sender, SelectionChangedEventArgs e)
    {
        strokes.Clear();
        PaintButton.Content = "Paint mask…";
        UpdateMini();
        UpdateSizeHint();
    }
    BitmapSource Fitted()
    {
        int inset=Method==Mode.Extend?256:0;
        return Imaging.Fit(reference!, SizeChoice.W-inset, SizeChoice.H-inset);
    }
    void UpdateMini() => Mini.Source = reference == null ? null : Method == Mode.Reference ? reference : Fitted();
    void Attach(BitmapSource? bitmap, string? parent = null)
    {
        edges = new();
        secondPose=null;
        guide=new();
        reference = bitmap;
        Picture.ContextMenu=ArtworkMenu(preview);
        parentFile = parent;
        Modes.SelectedIndex = 0;
        UpdateReferenceHint();
        Strength.Value = 55;
        AddRef.Visibility = bitmap == null ? Visibility.Visible : Visibility.Collapsed;
        RefPanel.Visibility = bitmap == null ? Visibility.Collapsed : Visibility.Visible;
        strokes.Clear();
        PaintButton.Content = "Paint mask…";
        UpdateMini();
        FitForm();
        if (bitmap != null)
        {
            Shelf.Visibility = Visibility.Collapsed;
            Status.Text = "Image edits use a centered crop";
            RefPanel.BringIntoView();
        }
        else Status.Text = "Ready to create";
    }
    void RemoveRef(object sender, RoutedEventArgs e)
    {
        Attach(null);
        if (imported != null) ShowPrint(null);
    }
    void UseReference(object sender, RoutedEventArgs e) => Attach((BitmapSource)Picture.Source, preview?.File);
    void Browse(object sender, RoutedEventArgs e)
    {
        var file = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff", Title = "Choose a reference image" };
        if (file.ShowDialog(this) == true) Guard(() => Import(file.FileName));
    }
    void DragFile(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }
    void DropFile(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            e.Handled = true;
            if (Drawer.IsVisible && PanelTitle.Text=="Reference studio" && poseDrop!=null &&
                new Rect(poseDrop.RenderSize).Contains(e.GetPosition(poseDrop)))
                Guard(()=>setPose?.Invoke(Imaging.Read(files[0])));
            else if(Drawer.IsVisible && PanelTitle.Text=="Reference studio")
                Status.Text="Drop a pose on the pose slot";
            else Guard(() => { HideDrawer(sender,e); Import(files[0]); });
        }
    }
    void EditMask(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var editor = new MaskWindow(this, Fitted(), strokes, edges, Strength.Value, Prompt.Text, Negative.Text, Batch.SelectedIndex+1, Selected==Edition.Turbo);
        if (editor.ShowDialog() == true)
        {
            strokes = editor.Strokes.Clone();
            edges = editor.Options;
            Strength.Value = editor.Strength;
            Prompt.Text=editor.Description;
            Negative.Text=editor.Avoid;
            Batch.SelectedIndex=editor.Candidates-1;
            PaintButton.Content = strokes.Count == 0 ? "Paint mask…" : "Edit mask…";
        }
    });

    void Enlarge(object sender, MouseButtonEventArgs e) {
        if(historyTrail!=null && preview!=null)BrowsePrints(historyTrail,preview);
        else Viewer((BitmapSource)Picture.Source,Info.Text);
    }
    void SaveCopy(object sender, RoutedEventArgs e)
    {
        var file = new SaveFileDialog { Filter = "PNG image|*.png", FileName = Path.GetFileName(activeFile) ?? (importedName is { Length: > 0 } name ? name + ".png" : "The Starlit Library.png") };
        if (file.ShowDialog(this) == true) Guard(() =>
        {
            if (activeFile != null) File.Copy(activeFile, file.FileName, true);
            else File.WriteAllBytes(file.FileName, Imaging.Encode((BitmapSource)Picture.Source));
        });
    }
    void OpenFolder(object sender, RoutedEventArgs e) => Guard(() =>
    {
        Directory.CreateDirectory(gallery);
        Process.Start(new ProcessStartInfo(activeFile == null ? gallery : Path.GetDirectoryName(activeFile)!) { UseShellExecute = true });
    });
    void Guard(Action action) { try { action(); } catch(BusyException){Status.Text="Please wait for painting to begin";} catch (Exception e) { Alert(e.Message); } }
    void Alert(string text) => MessageBox.Show(this, text, "Starbright", MessageBoxButton.OK, MessageBoxImage.Information);
    void Keys(object sender, KeyEventArgs e)
    {
        if(canvasBusy && e.Key==Key.F1){e.Handled=true;return;}
        if(Prompt.IsKeyboardFocused && Hints.IsVisible && Keyboard.Modifiers==ModifierKeys.None && e.Key is Key.Tab or Key.Escape)
        {
            e.Handled=true;
            if(e.Key==Key.Tab)Hints.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            HideHints();return;
        }
        if(e.Key==Key.S && Keyboard.Modifiers==ModifierKeys.Control && !Shelf.IsVisible && !Drawer.IsVisible)
        {e.Handled=true;SaveWorkspace(sender,e);return;}
        if(e.Key==Key.F1){ShowGuide(sender,e);e.Handled=true;return;}
        if (e.Key == Key.Escape)
        {
            if (running != null && !Go.IsEnabled) { Cancel(sender,e); e.Handled=true; return; }
            if (Drawer.IsVisible || Shelf.IsVisible) HideDrawer(sender,e);
            else Cancel(sender,e);
            e.Handled = true;
        }
        if (e.Key is Key.Left or Key.Right && Keyboard.FocusedElement is not (TextBox or ComboBox or Slider)
            && !Drawer.IsVisible && !Shelf.IsVisible && (historyTrail??session).Count > 0)
        { Cycle(e.Key == Key.Left ? -1 : 1); e.Handled = true; }
        if (e.Key==Key.Space && Keyboard.Modifiers==ModifierKeys.Control && Prompt.IsKeyboardFocused)
        {
            e.Handled=true;
            var (start,length,part)=PromptRange.Get(Prompt.Text,Prompt.SelectionStart,Prompt.SelectionLength);
            if(length>0)Prompt.Select(start,length);
            TagsPanel();
            Body.Children.OfType<TextBox>().First().Text=part;
        }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && Go.IsEnabled) { e.Handled = true; Generate(sender, e); }
    }
    void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Exit(object sender, RoutedEventArgs e) => Close();
    async void Leaving(object? sender, CancelEventArgs e)
    {
        if (released) return;
        e.Cancel = true;
        if (closing) return;
        closing = true;
        elodieWatch.Stop();
        IsEnabled = false;
        idle.Stop();
        running?.Cancel();
        await Task.Yield();
        try { await Task.Run(async () => await engine.DisposeAsync()); }
        catch (Exception ex) { Alert(ex.Message); }
        released = true;
        Close();
    }
}
