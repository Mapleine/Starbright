using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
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
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        StateChanged += (_, _) => MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        SizeChanged += (_, _) =>
        {
            FitForm();
            Atelier.Visibility=ActualWidth<935 && (pending.Count>0||paused)?Visibility.Collapsed:Visibility.Visible;
        };
        Models.ItemsSource = Recipe.Models;
        Sizes.ItemsSource = Recipe.Sizes.Select(s => $"{s.W} × {s.H}   {(s.W == s.H ? "1:1" : s.W == 832 ? "13:19" : s.W == 1216 ? "19:13" : s.W == 896 ? "7:9" : "9:7")}").ToArray();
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
            var latest = Records().FirstOrDefault();
            if (latest != null) { Recall(latest.Recipe, latest); Seed.Clear(); }
        }
        catch (Exception e) { Status.Text = "Check saved library or latest image"; Status.ToolTip = e.Message; }
    }

    IEnumerable<Print> Records()
    {
        if (!Directory.Exists(gallery)) yield break;
        foreach (var path in Directory.EnumerateFiles(gallery, "*.json").OrderDescending())
        {
            Print? record;
            try
            {
                record = JsonSerializer.Deserialize<Print>(File.ReadAllText(path));
                if (record?.Recipe == null || record.File != Path.GetFileNameWithoutExtension(path) + ".png" ||
                   !File.Exists(Path.ChangeExtension(path, "png"))) continue;
                record.Recipe.Validate();
            }
            catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or UnauthorizedAccessException) { continue; }
            yield return record;
        }
    }

    void ShowPrint(Print? print)
    {
        var r = print?.Recipe ?? original;
        string? file = print == null ? null : Path.Combine(gallery, print.File);
        Picture.Source = file == null ? example : Imaging.Read(file);
        activeFile = file;
        preview = print;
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
        var ink = job.Ink == null ? new StrokeCollection() : studio.Strokes(job.Ink);
        Shelf.Visibility = Drawer.Visibility = Visibility.Collapsed;
        Attach(null);
        Models.SelectedIndex = (int)r.Model;
        Prompt.Text = r.Prompt;
        Negative.Text = r.Negative;
        Prompt.ScrollToHome();
        Negative.ScrollToHome();
        Sizes.SelectedIndex = Array.IndexOf(Recipe.Sizes, (r.Width, r.Height));
        Steps.Text = r.Steps.ToString();
        Seed.Text = job.RandomSeed ? "" : r.Seed.ToString();
        Batch.SelectedIndex = job.Count - 1;
        lora = r.Lora; guidance = r.Guidance; alternate = r.Alternate;
        UpdateTune();
        Attach(bitmap, job.Parent);
        Modes.SelectedIndex = r.Mode switch { Mode.Inpaint => 1, Mode.Reference => 2, Mode.Pose => 3, Mode.Extend => 4, _ => 0 };
        strokes = ink;
        if (strokes.Count > 0) PaintButton.Content = "Edit mask…";
        Strength.Value = r.Strength * 100;
        Scroll.ScrollToHome();
        if (running != null) return;
        Status.Text = r.Mode != Mode.Text && bitmap == null ? "Legacy edit · reattach source" : "Settings restored";
        Clock.Text = "";
        Amount.ScaleX = 0;
    }

    void ToggleHistory(object sender, RoutedEventArgs e)
    {
        if (Shelf.IsVisible) { HideDrawer(sender,e); return; }
        Drawer.Visibility = Visibility.Collapsed;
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
        // Stop scanning after one page unless the user requests more.
        var records = Records();
        int limit = 60;
        void Refresh()
        {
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
                button.Click += (_, _) => Guard(() => Recall(entry?.Recipe ?? original, entry));
                Tiles.Children.Add(button);
            }
            Guard(() =>
            {
                int shown = 0;
                foreach (var entry in records)
                {
                    var mark = GetMark(entry);
                    if (stars.SelectedIndex == 1 && !mark.Favorite || stars.SelectedIndex >= 2 && mark.Rating < stars.SelectedIndex + 2) continue;
                    if (!$"{mark.Collection} {entry.Recipe.Prompt} {entry.Recipe.Model} {entry.Recipe.Seed} {entry.File} {entry.Settings?.Parent}".Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                    if (++shown > limit)
                    {
                        Tiles.Children.Add(Act("More…", () => { limit += 60; Refresh(); }));
                        break;
                    }
                    Tile(entry, example);
                }
                if (stars.SelectedIndex == 0 && search.Text == "") Tile(null, example);
                Shelf.Visibility = Visibility.Visible;
            });
        }
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        delay.Tick += (_,_) => { delay.Stop(); if (Shelf.IsVisible) Refresh(); };
        search.TextChanged += (_,_) => { limit = 60; delay.Stop(); delay.Start(); };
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
        Role.IsEnabled = Selected != Edition.Large;
        Pose.IsEnabled = Extend.IsEnabled = Selected == Edition.Turbo;
        if (!Role.IsEnabled && Modes.SelectedIndex == 2 || !Pose.IsEnabled && Modes.SelectedIndex is 3 or 4)
        {
            Modes.SelectedIndex = 0;
            Status.Text = "Mode unavailable · now image to image";
        }
        CfgNote.Visibility = Selected == Edition.Turbo ? Visibility.Visible : Visibility.Collapsed;
        Negative.Opacity = Selected == Edition.Turbo ? .73 : 1;
        Models.ToolTip = Selected switch
        {
            Edition.Turbo => "Fast drafts · 6 steps. Negative prompts are ignored.",
            Edition.Standard => "Fine detail · 30 steps. Uses your negative prompt.",
            _ => "High detail · 30 steps. Requires the full 4070 SUPER and may take several minutes."
        };
    }
    void PromptChanged(object sender, TextChangedEventArgs e) { if (Hint != null) Hint.Visibility = Prompt.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; }
    void SeedChanged(object sender, TextChangedEventArgs e) { if (SeedHint != null) SeedHint.Visibility = Seed.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; }
    void ClearPrompt(object sender, RoutedEventArgs e) { Prompt.Clear(); Prompt.Focus(); }
    void Randomize(object sender, RoutedEventArgs e) => Seed.Clear();
    void FitForm() => Prompt.Height = Math.Clamp(ActualHeight - 664 - (Method == Mode.Inpaint ? 66 : Method == Mode.Remix ? 22 : 0), 82, 166);
    void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        RefHint.Text = Method switch
        {
            Mode.Pose => "Guides pose and framing. Appearance may transfer too.",
            Mode.Extend => "Adds 128 px on all sides inside the target size. Match the scene to reduce seams.",
            _ => ""
        };
        RefHint.Visibility = RefHint.Text=="" ? Visibility.Collapsed : Visibility.Visible;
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
    }
    BitmapSource Fitted()
    {
        int inset=Method==Mode.Extend?256:0;
        return Imaging.Fit(reference!, SizeChoice.W-inset, SizeChoice.H-inset);
    }
    void UpdateMini() => Mini.Source = reference == null ? null : Method == Mode.Reference ? reference : Fitted();
    void Attach(BitmapSource? bitmap, string? parent = null)
    {
        reference = bitmap;
        parentFile = parent;
        Modes.SelectedIndex = 0;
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
    void RemoveRef(object sender, RoutedEventArgs e) => Attach(null);
    void UseReference(object sender, RoutedEventArgs e) => Attach((BitmapSource)Picture.Source, preview?.File);
    void Browse(object sender, RoutedEventArgs e)
    {
        var file = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff", Title = "Choose a reference image" };
        if (file.ShowDialog(this) == true) Guard(() => Attach(Imaging.Read(file.FileName)));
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
            Guard(() => Attach(Imaging.Read(files[0])));
        }
    }
    void EditMask(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var editor = new MaskWindow(this, Fitted(), strokes);
        if (editor.ShowDialog() == true)
        {
            strokes = editor.Strokes.Clone();
            PaintButton.Content = strokes.Count == 0 ? "Paint mask…" : "Edit mask…";
        }
    });

    void Enlarge(object sender, MouseButtonEventArgs e) => Viewer((BitmapSource)Picture.Source,Info.Text);
    void SaveCopy(object sender, RoutedEventArgs e)
    {
        var file = new SaveFileDialog { Filter = "PNG image|*.png", FileName = Path.GetFileName(activeFile) ?? "The Starlit Library.png" };
        if (file.ShowDialog(this) == true) Guard(() =>
        {
            if (activeFile != null) File.Copy(activeFile, file.FileName, true);
            else File.WriteAllBytes(file.FileName, Imaging.Encode(example));
        });
    }
    void OpenFolder(object sender, RoutedEventArgs e) => Guard(() =>
    {
        Directory.CreateDirectory(gallery);
        Process.Start(new ProcessStartInfo(gallery) { UseShellExecute = true });
    });
    void Guard(Action action) { try { action(); } catch (Exception e) { Alert(e.Message); } }
    void Alert(string text) => MessageBox.Show(this, text, "Starbright", MessageBoxButton.OK, MessageBoxImage.Information);
    void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (running != null && !Go.IsEnabled) { Cancel(sender,e); e.Handled=true; return; }
            if (Drawer.IsVisible || Shelf.IsVisible) HideDrawer(sender,e);
            else Cancel(sender,e);
            e.Handled = true;
        }
        if (e.Key is Key.Left or Key.Right && Keyboard.FocusedElement is not (TextBox or ComboBox or Slider)
            && !Drawer.IsVisible && !Shelf.IsVisible && session.Count > 0)
        { Cycle(e.Key == Key.Left ? -1 : 1); e.Handled = true; }
        if (e.Key==Key.Space && Keyboard.Modifiers==ModifierKeys.Control && Prompt.IsKeyboardFocused)
        {
            e.Handled=true;
            int end=Prompt.CaretIndex;
            var part=Prompt.Text[..end].Split(',', '\n').Last().TrimStart();
            if (part.Length>0) Prompt.Select(end-part.Length,part.Length);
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
