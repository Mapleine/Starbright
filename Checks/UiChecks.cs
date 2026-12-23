using Starbright;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class UiChecks
{
    public static void Run(bool generate)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
                var gallery = Path.GetFullPath(".work/window-" + Guid.NewGuid().ToString("N"));
                var ui = new MainWindow(gallery) { ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, ShowActivated = false };
                ui.Show();
                ui.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Test(ui, generate, gallery);
                        Console.WriteLine("PASS native UI");
                    }
                    catch (Exception e) { error = e; }
                    finally { ui.Close(); app.Shutdown(); Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
                }, DispatcherPriority.ApplicationIdle);
                Dispatcher.Run();
            }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }
    static async Task Test(MainWindow ui, bool generate, string gallery)
    {
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Assert(bool result, string label) { if (!result) throw new Exception(label); }
        static async Task Capture(Window win, string name)
        {
            await Task.Delay(250);
            win.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)win.ActualWidth, (int)win.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(win);
            File.WriteAllBytes(".work/" + name + ".png", Imaging.Encode(bmp));
        }
        await Capture(ui, "desktop");
        ui.Width = 880; ui.Height = 652;
        await Capture(ui, "compact");
        ui.Width = 1090; ui.Height = 820;
        ui.Models.SelectedIndex = 1;
        Assert(ui.Steps.Text == "30", "Default steps");
        Click(ui.Reuse);
        ui.Modes.SelectedIndex = 2;
        ui.Models.SelectedIndex = 2;
        Assert(ui.Modes.SelectedIndex == 0 && !ui.Role.IsEnabled, "Reference limit");
        ui.Modes.SelectedIndex = 1;
        await Capture(ui, "attached");
        var src = (BitmapSource)ui.Picture.Source;
        var paint = new MaskWindow(ui, src, new StrokeCollection()) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        paint.Show();
        paint.Strokes.Add(new Stroke(new StylusPointCollection(new[] { new Point(480, 350), new Point(520, 420) }), new DrawingAttributes { Width = 60, Height = 60, Color = Colors.Cyan }));
        await Capture(paint, "editor");
        var data = Imaging.Mask(paint.Strokes, src.PixelWidth, src.PixelHeight);
        var selected = Imaging.Load(new MemoryStream(data));
        var pixels = new byte[4];
        selected.CopyPixels(new Int32Rect(500, 380, 1, 1), pixels, 4, 0);
        Assert(pixels[0] == 255, "Paint missing");
        selected.CopyPixels(new Int32Rect(30, 35, 1, 1), pixels, 4, 0);
        Assert(pixels[0] == 0, "Paint outside stroke");
        var stored = new Studio(gallery);
        var sourceKey = stored.Put(Imaging.Encode(src));
        var inkKey = stored.Put(paint.Strokes);
        var job = new Job(new(Edition.Turbo,"{moon|stars}",Recipe.Avoid,896,1152,41,6,Mode.Inpaint),Source:sourceKey,Ink:inkKey);
        var prepared = stored.Prepare(job);
        Assert(prepared.Mask!=null && stored.Strokes(inkKey).Count==1 && sourceKey==stored.Put(Imaging.Encode(src)),"Mask persistence");
        Assert(Studio.Expand(job.Recipe.Prompt,41) is "moon" or "stars","Random prompt");
        paint.Close();
        Click(ui.HistoryButton);
        Click((Button)ui.Tiles.Children[0]);
        Assert(ui.Seed.Text == "48215" && ui.RefPanel.Visibility == Visibility.Collapsed && ui.Steps.Text == "6", "Example recall");
        Button Find(string name) => ui.Body.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>()).First(b=>Equals(b.Content,name));
        void Enter(string name) => Click(Find(name));
        Click(ui.Cog);
        await Capture(ui,"settings");
        ui.Body.Children.OfType<ComboBox>().Single().SelectedIndex=1;
        ui.Body.Children.OfType<TextBox>().Single().Text="1";
        Enter("Save settings");
        var studio=new Studio(gallery);
        studio.Load();
        Assert(studio.Book.Settings==new Preferences(Retention.Idle,1) && studio.Book.Tags.Count==32,"Settings persistence and tags");
        Click(ui.Tune); await Capture(ui,"tuning");
        Click(ui.LibraryButton);
        ui.Body.Children.OfType<TextBox>().Single().Text="Library";
        Enter("Save style");
        ui.Prompt.Text="Changed";
        Enter("Apply");
        Assert(ui.Prompt.Text==Recipe.Example,"Style restore");
        Click(ui.Reuse);
        Click(ui.LibraryButton);Enter("Characters");
        ui.Body.Children.OfType<TextBox>().Single().Text="Stella";
        Enter("Save character");
        Enter("Apply");
        Assert(ui.Modes.SelectedIndex==2,"Character");
        Click(ui.LibraryButton); Enter("Prompt tags"); await Capture(ui,"tags");
        ui.Body.Children.OfType<TextBox>().Single().Text="木漏れ日";
        Assert(ui.Body.Children.OfType<StackPanel>().Single().Children.Count==1,"Tag search");
        Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
        Click(ui.QueueButton);Enter("Pause");
        ui.GridJobs("4,6","0.8,1",false);
        Assert(ui.Waiting==4,"Grid");
        await Capture(ui,"queue");
        Enter("↓");Enter("Edit");Assert(ui.Steps.Text=="6","Grid reorder");
        ui.Steps.Text="7";Enter("Replace");Enter("Edit");Assert(ui.Steps.Text=="7","Edit");
        for(int i=0;i<4;i++) Enter("Remove");
        Enter("Resume");
        Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
        Click(ui.ToolsButton);Enter("Open canvas");await Capture(ui,"canvas");
        Enter("Flip");Enter("Undo");Enter("Redo");
        Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
        if (!generate) return;
        ui.Seed.Text = "48217";
        Click(ui.Go);
        Assert(ui.Stop.IsVisible && ui.Form.IsEnabled,"Form must allow the next job");
        ui.Seed.Text="48218";
        Click(ui.Go);
        Assert(ui.Waiting==1,"Second job not queued");
        for (int i = 0; i < 1200 && (ui.Stop.IsVisible || ui.Waiting>0); i++)
        {
            if (i == 20) await Capture(ui, "generating");
            await Task.Delay(200);
        }
        Assert(ui.Status.Text == "Saved to gallery", "Image not saved");
        Console.WriteLine($"{ui.Status.Text} {ui.Info.Text} ({ui.Clock.Text} total)");
        await Capture(ui, "finished");
        Assert(ui.EngineId!=null && ui.Info.Text.Contains("48218"),"Warm queue");
        Click(ui.Prev);
        Assert(ui.Info.Text.Contains("48217"),"Arrows");
        Click(ui.Next);Assert(ui.Info.Text.Contains("48218"),"Arrows next");
        Click(ui.ToolsButton);Enter("☆ Favorite");Enter("Save");
        ui.Prompt.Text = "A different picture";
        Click(ui.HistoryButton);
        await Capture(ui, "history");
        Click((Button)ui.Tiles.Children[0]);
        Assert(ui.Prompt.Text == Recipe.Example && ui.Seed.Text == "48218", "Recall failed");
        var fresh = new MainWindow(gallery);
        Assert(fresh.Seed.Text == "" && fresh.Info.Text.Contains("48218") && fresh.Prompt.Text == Recipe.Example, "Restart failed");
        fresh.Close();
        studio.Load();
        Assert(studio.Book.Marks.Values.Single().Favorite,"Favorite");
        Console.WriteLine($"Waiting for 1 minute idle release, pid {ui.EngineId}");
        for(int i=0;i<360 && (ui.EngineId!=null || ui.Releasing);i++) await Task.Delay(200);
        Assert(ui.EngineId==null && !ui.Releasing && !Directory.GetDirectories(gallery,".run-*").Any(),"Idle timeout failed");
        Console.WriteLine("PASS idle");
        Click(ui.Cog);
        ui.Body.Children.OfType<ComboBox>().Single().SelectedIndex=2;
        Enter("Save settings");
        Click(ui.Go);
        for(int i=0;i<900&&ui.Stop.IsVisible;i++) await Task.Delay(200);
        Assert(ui.EngineId==null && ui.Status.Text=="Saved to gallery","Immediate release");
        Console.WriteLine("PASS immediate");
        Click(ui.Cog); ui.Body.Children.OfType<ComboBox>().Single().SelectedIndex=0;Enter("Save settings");
        Click(ui.Go);
        for(int i=0;i<900&&ui.Stop.IsVisible;i++) await Task.Delay(200);
        Assert(ui.EngineId!=null,"Persistent");
        Click(ui.Cog); Enter("Release VRAM");
        for(int i=0;i<100&&(ui.EngineId!=null || ui.Releasing);i++) await Task.Delay(200);
        Assert(ui.EngineId==null && !ui.Releasing && !Directory.GetDirectories(gallery,".run-*").Any(),"Manual release");
        Console.WriteLine("PASS manual");
        Click(ui.Go);
        for(int i=0;i<900&&ui.Stop.IsVisible;i++) await Task.Delay(200);
        Assert(ui.EngineId!=null,"Before close");
        ui.Close();
        for(int i=0;i<100&&ui.IsVisible;i++) await Task.Delay(200);
        Assert(!ui.IsVisible && ui.EngineId==null && !Directory.GetDirectories(gallery,".run-*").Any(),"Warm close");
        Console.WriteLine("PASS warm close");
    }
}




