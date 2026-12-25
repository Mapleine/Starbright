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
    static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        int count=VisualTreeHelper.GetChildrenCount(root);
        for(int i=0;i<count;i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T found)yield return found;
            foreach(var nested in Descendants<T>(child))yield return nested;
        }
    }
    static async Task Test(MainWindow ui, bool generate, string gallery)
    {
        void PictureCommand(string title)=>ui.Picture.ContextMenu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,title)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        static void Click(Button b) { if(!b.IsEnabled)throw new Exception("Disabled control "+b.Content); b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        static void Assert(bool result, string label) { if (!result) throw new Exception(label); }
        static async Task Capture(Window win, string name)
        {
            await Task.Delay(250);
            win.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)win.ActualWidth, (int)win.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(win);
            File.WriteAllBytes(".work/" + name + ".png", Imaging.Encode(bmp));
        }
        IEnumerable<Button> CardButtons()
        {
            foreach(var card in ui.Body.Children.OfType<DockPanel>())
            {
                var rows=card.Children.OfType<WrapPanel>().Concat(card.Children.OfType<StackPanel>().SelectMany(s=>s.Children.OfType<WrapPanel>()));
                foreach(var row in rows)foreach(var b in row.Children.OfType<Button>())yield return b;
            }
        }
        if(Environment.GetCommandLineArgs().Contains("signature07"))
        {
            ui.Width=880; ui.Height=652;
            Click(ui.HelpButton);
            ui.UpdateLayout();
            ui.PanelScroll.ScrollToEnd();
            await Capture(ui,"signature");
            var button=(Button)ui.Body.Children[^1];
            var row=(StackPanel)button.Content;
            var portrait=row.Children.OfType<Image>().Single();
            var note=row.Children.OfType<TextBlock>().Single();
            Assert(portrait.Source.Width>0 && portrait.Opacity<1,"Signature loaded");
            Click(button);
            await Capture(ui,"signature-open");
            Assert(note.Text.Contains("lunch") && portrait.Opacity==1 && button.ActualWidth<=ui.Body.ActualWidth,"Reveal note");
            Click(button);
            Assert(!note.Text.Contains("lunch") && ui.Waiting==0 && ui.EngineId==null,"Close without starting engine");
            Console.WriteLine("PASS Guide signature, reveal and close");
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("canvas07"))
        {
            ui.Width=1090;ui.Height=820;
            var path=Path.Combine(gallery,"canvas-test.png");
            Directory.CreateDirectory(gallery);
            File.WriteAllBytes(path,Imaging.Encode(Imaging.Read("Starbright/Art/Library.png",256)));
            ui.Import(path);
            Assert(ui.PolishButton.IsEnabled,"Imported image supports Polish");
            ui.Stars.Illuminate(true);
            for(int i=0;i<3;i++){ui.Stars.Step();await Capture(ui,"spark"+i);}
            Click(ui.CanvasButton);
            Assert(!ui.Stars.IsVisible,"Drawer pauses stars");
            Button Tool(string title)=>ui.Body.Children.OfType<DockPanel>().SelectMany(x=>x.Children.OfType<Button>()).Single(b=>Equals(b.Content,title));
            void Edit(string title)=>Click(ui.Body.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>()).Single(b=>Equals(b.Content,title)));
            BitmapSource Preview()=>(BitmapSource)ui.Body.Children.OfType<Image>().Single().Source;
            Edit("Flip");
            await Capture(ui,"gpu-tools");
            foreach(string tool in new[]{"Enlarge 4×","Remove background"})
            {
                Click(Tool(tool));
                Assert(!ui.DismissPanel.IsEnabled && !ui.Body.IsEnabled,"Busy guard");
                await Capture(ui,"busy-"+tool.Split(' ')[0]);
                for(int i=0;i<1200 && !ui.Body.IsEnabled;i++)await Task.Delay(100);
                Console.WriteLine(ui.Status.Text);
                Assert(ui.Status.Text.Contains("Ready to export") && ui.DismissPanel.IsEnabled,"GPU finish");
                Assert(Preview().PixelWidth==1024,"4× preview");
                await Capture(ui,"ready-"+tool.Split(' ')[0]);
                var after=Preview();
                Edit("Undo");Assert(Preview()!=after,"Undo GPU edit");
                Edit("Redo");Assert(Preview()==after,"Redo GPU edit");
            }
            Assert(Preview().Format==PixelFormats.Bgra32,"Cutout alpha");
            File.WriteAllBytes(Path.Combine(gallery,"cutout.png"),Imaging.Encode(Preview()));
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("sky066"))
        {
            ui.Width=1090;ui.Height=820;
            await Capture(ui,"desktop");
            Assert(new FrameworkElement[]{ui.Veil,ui.Glints,ui.Dawn,ui.Dusk}.All(x=>x.IsVisible && !x.HasAnimatedProperties && !x.RenderTransform.HasAnimatedProperties),"Idle sky");
            void Press(string label)=>Click(ui.Body.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>())
                .Concat(CardButtons()).Concat(ui.PanelActions.Children.OfType<Button>()).First(b=>Equals(b.Content,label)));
            Click(ui.WardrobeButton);Press("Use preview");ui.Body.Children.OfType<TextBox>().Single().Text="Alice";Press("Save and dress");
            var rows=ui.Body.Children.OfType<WrapPanel>();
            var pick=rows.SelectMany(p=>p.Children.OfType<ComboBox>()).Single();
            var build=ui.Body.Children.OfType<TextBox>().ElementAt(1);
            pick.SelectedItem="Halfling";
            Assert(build.Text.Contains("stocky"),"Halfling");
            await Capture(ui,"wardrobe04");
            Press("Save preset…");build.Text="compact torso, broad shoulders";
            rows.SelectMany(p=>p.Children.OfType<TextBox>()).Single().Text="Custom";
            Press("Save");pick.SelectedItem="Chibi";pick.SelectedItem="Custom";Press("Save and apply");
            var book=new Studio(gallery);book.Load();
            Assert(book.Book.Builds["Custom"]=="compact torso, broad shoulders" && ui.Prompt.Text.Contains(book.Book.Builds["Custom"]),"Custom preset");
            Console.WriteLine("PASS static sky, Halfling, custom save, switch, apply and reload");return;
        }
        if(Environment.GetCommandLineArgs().Contains("history062"))
        {
            ui.Width=1090;ui.Height=820;
            void Press(string name)=>Click(ui.Body.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>())
                .Concat(CardButtons()).Concat(ui.PanelActions.Children.OfType<Button>()).First(b=>Equals(b.Content,name)));
            var bytes=Imaging.Encode(Imaging.Read("Starbright/Art/Library.png",128));
            Directory.CreateDirectory(gallery);
            for(int k=0;k<66;k++)
            {
                var recipe=new Recipe(Edition.Turbo,$"test {k}", "avoid",768,768,k,6);
                var path=Path.Combine(gallery,"test.png");
                File.WriteAllBytes(path,bytes);
                PrintStore.Save(path,gallery,new(recipe,$"Batch-{k/6:D2}\\{k:D2}.png",1,DateTime.Now,new(recipe)));
            }
            Click(ui.HistoryButton);await Task.Delay(200);
            Assert(ui.Tiles.Children.Count==60,"First page");
            ui.HistoryScroll.ScrollToEnd();await Task.Delay(350);
            Assert(ui.Tiles.Children.Count==67,"Scroll to 66 plus example");
            Click((Button)ui.Tiles.Children[59]);Click(ui.Next);
            Assert(ui.Prompt.Text=="test 5" && ui.PositionText.Text.Contains("61 / 66"),"Across batches");
            Click(ui.Prev);Assert(ui.Prompt.Text=="test 6","Back");
            ui.Prompt.Text="edited";ui.Negative.Text="alternate";
            Click(ui.QuickButton);
            var library=new Studio(gallery);library.Load();
            var save=library.Book.QuickSaves.Single();
            Assert(library.Read(save.Asset).PixelWidth==128 && save.Render?.Prompt=="test 6","Persist snapshot");
            Click(ui.LibraryButton);Press("Restore");
            Assert(ui.Prompt.Text=="test 6" && ui.Negative.Text=="avoid","Render prompts");
            Click(ui.LibraryButton);Press("With my edits");
            Assert(ui.Prompt.Text=="edited" && ui.Negative.Text=="alternate","Editor prompts");
            Click(ui.HistoryButton);
            ((DockPanel)ui.Filters.Children[1]).Children.OfType<TextBox>().Single().Text="test 4";
            await Task.Delay(450);Click((Button)ui.Tiles.Children[9]);Click(ui.Next);
            Assert(ui.Prompt.Text=="test 4" && ui.PositionText.Text.Contains("11 / 11"),"Filtered batches");
            Console.WriteLine("PASS continuous History, filter, quick save and both prompt pairs");
            Click(ui.QueueButton);Press("Build queue first");
            Click(ui.WardrobeButton);
            ui.Body.Children.OfType<TextBox>().Single().Text="Traveller";
            Press("Use preview");Press("Save and dress");
            var fields=ui.Body.Children.OfType<TextBox>().ToArray();
            fields[0].Text="Lalafell, red hair";ui.Body.Children.OfType<WrapPanel>().SelectMany(p=>p.Children.OfType<ComboBox>()).Single().SelectedItem="Halfling";
            fields[2].Text="green coat";fields[3].Text="grinning";
            ui.Models.SelectedIndex=1;
            Press("Save and apply");
            Assert(ui.Models.SelectedIndex==1 && ui.Steps.Text=="30","Balanced wardrobe");
            Click(ui.WardrobeButton);Press("Expression sheet");
            Click(ui.WardrobeButton);ui.Models.SelectedIndex=2;
            Press("Costume sheet");
            var jobs=new QueueJournal(gallery).Load();
            Assert(jobs.Count==8,"Queued sheets");
            foreach(var planned in jobs)
            {
                var r=planned.Recipe;
                Assert(planned.Source!=null && r.Mode==Mode.Reference && r.Prompt.StartsWith("Lalafell, red hair, very short stature, stocky build") && r.Negative.Contains("long legs"),"Identity");
                if(r.Model==Edition.Large)Assert(r.Draft().Model==Edition.Standard && r.Draft().Prompt==r.Prompt && r.Graph().ContainsKey("12") && !r.Graph().ContainsKey("draft12") && r.Guide?.Direct==true && r.Prompt.Contains("grinning") && !r.Prompt.Contains("green coat"),"Costume");
                else Assert(r.Model==Edition.Standard && r.Graph().ContainsKey("12") && !r.Prompt.Contains("grinning") && r.Prompt.Contains("green coat"),"Expression");
            }
            Console.WriteLine("PASS Balanced and High detail sheet graphs, proportions and wardrobe fields");return;
        }
        if(Environment.GetCommandLineArgs().Contains("original061"))
        {
            Click(ui.QueueButton);
            var plan=ui.Body.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>()).First(b=>Equals(b.Content,"Build queue first"));
            Click(plan);ui.Batch.SelectedIndex=1;Click(ui.Go);
            var saved=new QueueJournal(gallery).Load().Single();
            Assert(saved.BeforeBatch!=null && saved.Source==null,"Display-only snapshot");
            Click(ui.ClearWaiting);
            var file=Path.Combine(gallery,"source.png");
            for(int num=0;num<2;num++)
            {
                File.WriteAllBytes(file,Imaging.Encode((BitmapSource)ui.Picture.Source));
                PrintStore.Save(file,gallery,new(saved.Recipe with{Seed=saved.Recipe.Seed+num},$"picture{num}.png",1,DateTime.Now,saved));
            }
            Click(ui.HistoryButton);
            await Capture(ui,"history061");
            void AutoClick(params string[] actions)
            {
                _=ui.Dispatcher.InvokeAsync(()=>{
                    var modal=ui.OwnedWindows.OfType<Window>().FirstOrDefault();
                    if(modal==null)return;
                    try
                    {
                        var bar=((DockPanel)modal.Content).Children.OfType<WrapPanel>().First();
                        foreach(var a in actions)Click(bar.Children.OfType<Button>().First(b=>Equals(b.Content,a)));
                    }
                    finally{if(modal.IsVisible)modal.Close();}
                },DispatcherPriority.Loaded);
            }
            AutoClick("Next →","Open in studio");
            Click(ui.HistoryBrowse);
            Assert(ui.OriginalButton.IsVisible && ui.Info.Text.Contains("1  /  2"),"History navigation and original");
            ui.Width=880; ui.Height=652;
            await Capture(ui,"workspace07");
            Assert(ui.OriginalButton.TranslatePoint(new Point(ui.OriginalButton.ActualWidth,0),ui).X <
                ui.Counter.TranslatePoint(new Point(),ui).X,"Original clears the counter");
            Click(ui.Cog);
            Assert(ui.Body.Children.OfType<TextBlock>().Any(x=>x.Text=="Render details"),"Settings includes render details");
            ui.PanelScroll.ScrollToEnd();
            await Capture(ui,"settings07");
            Click(ui.DismissPanel);
            AutoClick("Use original");Click(ui.OriginalButton);
            Assert(ui.TitleLine.Text=="Original input" && ui.RefPanel.IsVisible,"Recover original");
            Console.WriteLine("PASS batch snapshot, front clear, History navigation and restore original");return;
        }
        if(Environment.GetCommandLineArgs().Contains("tour05"))
        {
            foreach(string path in Directory.GetFiles(".work/guide-fixture","*.png",SearchOption.AllDirectories))
            {
                string target=Path.Combine(gallery,Path.GetRelativePath(".work/guide-fixture",path));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(path,target);
            }
            var expected=new[]{"","Sketchbook","Characters & wardrobe","Refine a copy","Characters & wardrobe","Queue","Session log"};
            for(int i=0;i<expected.Length;i++)
            {
                Click(ui.HelpButton);
                var lessons=ui.Body.Children.OfType<DockPanel>().SelectMany(x=>x.Children.OfType<StackPanel>())
                    .SelectMany(x=>x.Children.OfType<Button>()).ToArray();
                Click(lessons[i]);
                Assert(i==0?!ui.Drawer.IsVisible:ui.PanelTitle.Text==expected[i],"Tour "+i);
            }
            Assert(ui.EngineId==null && ui.Waiting==0,"Tour started work");
            Click(ui.HistoryButton);
            var pair=PrintStore.Records(gallery).ToList();
            Click((Button)ui.Tiles.Children[pair.FindIndex(p=>p.DraftFile!=null)]);
            Click(ui.Cog);
            Assert(ui.Body.Children.OfType<TextBlock>().Any(x=>x.Text=="Render details"),"Visible details");
            await Capture(ui,"details05");
            bool compared=false;
            _=ui.Dispatcher.InvokeAsync(()=>{
                if(ui.OwnedWindows.OfType<Window>().FirstOrDefault() is not Window modal)return;
                if(modal.Content is DockPanel dock && dock.Children.OfType<WrapPanel>().Single().Children.OfType<Slider>().Single() is Slider split)
                {
                    split.Value=.65;
                    compared=split.Value==.65;
                }
                modal.Close();
            },DispatcherPriority.Loaded);
            Enter("Compare with draft");
            Assert(compared,"Draft comparison");
            Enter("View draft");
            Assert(ui.TitleLine.Text.StartsWith("Turbo"),"View stored draft");
            Click(ui.WardrobeButton);
            ui.Body.Children.OfType<TextBox>().Single().Text="Reader";
            Enter("Use preview");Enter("Save character");
            foreach(var name in new[]{"Expression sheet","Costume sheet"})
            {
                Click(ui.QueueButton);Enter("Build queue first");
                Click(ui.WardrobeButton);Enter(name);
                Assert(ui.Waiting==4 && ui.EngineId==null,name);
                Enter("Clear queue");
            }
            Console.WriteLine("PASS tour destinations, saved 0.4 draft, split comparison, render details and character sheets");
            return;
        }
        await Capture(ui, "desktop");
        ui.Width = 880; ui.Height = 652;
        await Capture(ui, "compact");
        ui.Width = 1090; ui.Height = 820;
        Click(ui.HelpButton);
        await Capture(ui,"tour");
        Assert(ui.Welcome.Visibility==Visibility.Collapsed && ui.EngineId==null,"Non-blocking tour");
        Click(ui.RefineButton);
        await Capture(ui,"refining");
        Click(ui.PanelActions.Children.OfType<Button>().First());
        Assert(ui.Models.SelectedIndex==2 && ui.Modes.SelectedIndex==0 && ui.Strength.Value==32 && ui.EngineId==null,"Prepare refinement");
        Click(ui.HistoryButton); Click((Button)ui.Tiles.Children[0]);
        ui.Models.SelectedIndex = 1;
        Assert(ui.Steps.Text == "30", "Default steps");
        Click(ui.Reuse);
        ui.Modes.SelectedIndex = 2;
        ui.Models.SelectedIndex = 2;
        Assert(ui.Modes.SelectedIndex == 2 && ui.Role.IsEnabled && ui.Extend.IsEnabled && ui.Pose.IsEnabled, "Guided reference");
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
        var soft=Imaging.Coverage(paint.Strokes,src.PixelWidth,src.PixelHeight,new(12,4));
        Assert(soft.Any(v=>v is >0 and <255),"Feather missing");
        var inverted=Imaging.Coverage(paint.Strokes,src.PixelWidth,src.PixelHeight,new(12,4,true));
        Assert(soft.Zip(inverted).All(pair=>pair.First+pair.Second==255),"Invert");
        var shrunk=Imaging.Coverage(paint.Strokes,src.PixelWidth,src.PixelHeight,new(0,-5));
        Assert(shrunk.Count(v=>v>0)<soft.Count(v=>v>0),"Shrink");
        var testFolder=Path.Combine(gallery,"fixture");
        Directory.CreateDirectory(testFolder);
        var info=new Print(job.Recipe,"legacy.png",1,DateTime.Now,job with {Edges=new(12,4,true)});
        File.WriteAllBytes(Path.Combine(testFolder,info.File),Imaging.Encode(src));
        File.WriteAllText(Path.Combine(testFolder,"legacy.json"),System.Text.Json.JsonSerializer.Serialize(info));
        var v3=info with {File=Path.Combine("Batch-20260101","01.png")};
        var tmp=Path.Combine(testFolder,"test.png");
        File.WriteAllBytes(tmp,Imaging.Encode(src));
        PrintStore.Save(tmp,testFolder,v3);
        Assert(PrintStore.Records(testFolder).SequenceEqual(new[]{v3,info}),"Mixed history");
        Assert(Directory.GetFiles(testFolder,"*.json",SearchOption.AllDirectories).Length==1,"New sidecar");
        string fixture=Path.Combine(testFolder,info.File);
        using(var held=Imaging.OpenShared(fixture))
        {
            var decoded=Imaging.Load(held);
            File.Move(fixture,fixture+".renamed");
            File.Delete(fixture+".renamed");
            Assert(decoded.PixelWidth==src.PixelWidth,"Shared file access");
        }
        paint.Close();
        Click(ui.HistoryButton);
        Click((Button)ui.Tiles.Children[0]);
        Assert(ui.Seed.Text == "48215" && ui.RefPanel.Visibility == Visibility.Collapsed && ui.Steps.Text == "6", "Example recall");
        var importedFile = Path.Combine(gallery, "blue-hour.png");
        File.WriteAllBytes(importedFile, Imaging.Encode(Imaging.Draw(640, 960, g => g.DrawRectangle(Brushes.MidnightBlue, null, new Rect(0, 0, 640, 960)))));
        ui.Import(importedFile);
        var workspace = (BitmapSource)ui.Picture.Source;
        Assert(workspace.PixelWidth == 640 && workspace.PixelHeight == 960 && ui.TitleLine.Text == "blue-hour" &&
            ui.Info.Text.Contains("640 × 960") && ui.Info.Text.Contains("Imported image") &&
            ui.RefPanel.Visibility == Visibility.Visible && ui.Mini.Source != null && ui.Modes.SelectedIndex == 0,
            "Imported image in workspace");
        await Capture(ui, "imported");
        var removeRef = ui.RefPanel.Children.OfType<DockPanel>().First().Children.OfType<Button>().Single(b => Equals(b.Content, "\uE8BB"));
        Click(removeRef);
        Assert(ui.TitleLine.Text == "The Starlit Library" && ui.Info.Text.Contains("Example") &&
            ui.RefPanel.Visibility == Visibility.Collapsed && !ReferenceEquals(ui.Picture.Source, workspace),
            "Imported reference cleared");
        Button Find(string name) => ui.Body.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>())
            .Concat(ui.Body.Children.OfType<StackPanel>().SelectMany(x=>x.Children.OfType<WrapPanel>()).SelectMany(x=>x.Children.OfType<Button>()))
            .Concat(CardButtons()).Concat(ui.PanelActions.Children.OfType<Button>()).FirstOrDefault(b=>Equals(b.Content,name))??throw new Exception("Missing control "+name);
        void Enter(string name) => Click(Find(name));
        if(Environment.GetCommandLineArgs().Contains("polish07"))
        {
            int wide=Array.IndexOf(Recipe.Sizes,(2560,1408)), tall=Array.IndexOf(Recipe.Sizes,(1792,2688));
            Assert(wide>=0 && tall>=0,"2K sizes present");
            ui.Models.SelectedIndex=0; ui.Sizes.SelectedIndex=wide; ui.Seed.Text="70707";
            Assert(ui.SizeHint.IsVisible && ui.SizeHint.Text.Contains("Native 2K"),"2K hint");
            Click(ui.QueueButton); Enter("Build queue first"); Click(ui.Go);
            var journal07=new QueueJournal(gallery);
            var twoK=journal07.Load().Single();
            Assert(twoK.Recipe.Width==2560 && twoK.Recipe.Height==1408 && twoK.Recipe.Native2K &&
                twoK.Recipe.Native2KAdapter==Recipe.Native2KFile && twoK.Recipe.Graph().ContainsKey("20"),"2K queue job");
            ui.Models.SelectedIndex=2;
            Assert(ui.Sizes.SelectedIndex==wide && ui.SizeHint.IsVisible && ui.SizeHint.Text.Contains("Native 2K") &&
                ui.SizeHint.Text.Contains("High detail"),"2K preset stays available across models");
            ui.Models.SelectedIndex=0;
            Enter("Clear queue");
            Click(ui.DismissPanel);
            ui.Sizes.SelectedIndex=Array.IndexOf(Recipe.Sizes,(896,1152));
            var art=Imaging.Draw(896,1152,g=>g.DrawRectangle(Brushes.CornflowerBlue,null,new Rect(0,0,896,1152)));
            var fixtureSource=Path.Combine(gallery,"fixture-src.png");
            File.WriteAllBytes(fixtureSource,Imaging.Encode(art));
            var baseRecipe=new Recipe(Edition.Turbo,"A test picture",Recipe.Avoid,896,1152,4242,6);
            var fixtureName="Batch-Fixture"+Path.DirectorySeparatorChar+"00.png";
            PrintStore.Save(fixtureSource,gallery,new(baseRecipe,fixtureName,1,DateTime.Now,new(baseRecipe)));
            if(ui.Shelf.IsVisible)Click(ui.HistoryButton);
            Click(ui.HistoryButton); await Task.Delay(250);
            Click(ui.Tiles.Children.OfType<Button>().First(b=>Equals(b.ToolTip,"A test picture")));
            Click(ui.QueueButton); Enter("Build queue first"); Click(ui.DismissPanel);
            Assert(ui.PolishButton.IsEnabled,"Polish entry point");
            bool opened=false;
            _=ui.Dispatcher.InvokeAsync(()=>{
                var modal=ui.OwnedWindows.OfType<MaskWindow>().FirstOrDefault();
                if(modal==null)return;
                try
                {
                    opened=modal.Title.Contains("Polish") && modal.Description.Contains("five slender fingers");
                    Click(Descendants<Button>(modal).First(b=>Equals(b.Content,"Face")));
                    Assert(modal.Description.Contains("symmetrical anime face"),"Polish preset prompt");
                    modal.Strokes.Add(new Stroke(new StylusPointCollection(new[]{new Point(420,480),new Point(470,540)}),
                        new DrawingAttributes{Width=80,Height=80,Color=Colors.Cyan}));
                    Click(Descendants<Button>(modal).First(b=>b.Content is string s && s.StartsWith("Polish 4 candidates")));
                }
                finally { if(modal!=null && modal.IsVisible)modal.Close(); }
            },DispatcherPriority.Loaded);
            Click(ui.PolishButton);
            Assert(opened && ui.EngineId==null,"Polish editor opened offline");
            var polish=journal07.Load().Single();
            Assert(polish.Label=="Polish" && polish.Count==4 && polish.Recipe.Mode==Mode.Inpaint && polish.Recipe.Model==Edition.Turbo &&
                polish.Recipe.Steps==12 && Math.Abs(polish.Recipe.Strength-.55)<1e-9 && polish.Recipe.Sampler=="euler" &&
                polish.Recipe.Width==896 && polish.Recipe.Height==1152 && polish.Source!=null && polish.Ink!=null &&
                polish.Parent==fixtureName && polish.Edges==new MaskOptions(16,6,false) &&
                polish.Recipe.Graph().ContainsKey("17"),"Polish job settings");
            var store=new Studio(gallery);
            var polishPrepared=store.Prepare(polish);
            Assert(polishPrepared.Image!=null && polishPrepared.Mask!=null && polishPrepared.Mask.Any(b=>b>0),"Polish inputs prepared");
            var picks=new List<Print>();
            for(int i=0;i<4;i++)
            {
                var pickSource=Path.Combine(gallery,$"pick{i}.png");
                File.WriteAllBytes(pickSource,Imaging.Encode(Imaging.Draw(896,1152,g=>g.DrawRectangle(
                    new SolidColorBrush(Color.FromRgb((byte)(40+i*30),(byte)(80+i*20),160)),null,new Rect(0,0,896,1152)))));
                var candidateRecipe=polish.Recipe with {Seed=polish.Recipe.Seed+i};
                var candidate=new Print(candidateRecipe,$"Batch-Fixture{Path.DirectorySeparatorChar}pick{i}.png",1,DateTime.Now,
                    polish with {Recipe=candidateRecipe,Ticket=Guid.NewGuid().ToString("N"),BeforeBatch=null});
                PrintStore.Save(pickSource,gallery,candidate);
                picks.Add(candidate);
            }
            ui.ShowPolishPanel(polish.Parent,picks);
            Assert(ui.PanelTitle.Text=="Polish","Polish picker panel");
            var cards=ui.Body.Children.OfType<WrapPanel>().First().Children.OfType<Button>().ToArray();
            Assert(cards.Length==4,"Four repair cards");
            Assert(cards.All(b=>b.ContextMenu is { } m && m.Items.OfType<MenuItem>().Select(i=>i.Header as string).SequenceEqual(
                new[]{"View full size","Compare with original","Keep this repair","Copy image"})),
                "Candidate cards expose the right-click inspect menu");
            async Task<bool> OpenFromMenu(int cardIndex,string header)
            {
                bool opened=false;
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(60)};
                timer.Tick+=(_,_)=>{
                    var win=ui.OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.Title.Contains("Inspect"));
                    if(win==null)return;
                    opened=true;timer.Stop();win.Close();
                };
                timer.Start();
                cards[cardIndex].ContextMenu!.Items.OfType<MenuItem>().First(i=>Equals(i.Header,header))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                timer.Stop();
                return opened;
            }
            Assert(await OpenFromMenu(0,"View full size"),"Candidate View full size opens the zoomable inspector");
            Assert(await OpenFromMenu(1,"Compare with original"),"Candidate Compare with original opens the wipe inspector");
            Click(cards[2]);
            Assert(ui.Info.Text.Contains($"Seed {polish.Recipe.Seed+2}") && !ui.Drawer.IsVisible,"Pick candidate into workspace");
            Assert(PrintStore.Records(gallery).Count()>=5,"Original and candidates retained");
            // 2K Polish uses the same simple flow; crop selection is automatic and invisible.
            var fixture2k=Path.Combine(gallery,"fixture-2k.png");
            File.WriteAllBytes(fixture2k,Imaging.Encode(Imaging.Draw(2560,1408,g=>g.DrawRectangle(Brushes.CornflowerBlue,null,new Rect(0,0,2560,1408)))));
            var recipe2k=new Recipe(Edition.Turbo,"A 2K polish fixture",Recipe.Avoid,2560,1408,4243,6);
            var name2k="Batch-Fixture2K"+Path.DirectorySeparatorChar+"00.png";
            PrintStore.Save(fixture2k,gallery,new(recipe2k,name2k,1,DateTime.Now,new(recipe2k)));
            if(ui.Shelf.IsVisible)Click(ui.HistoryButton);
            Click(ui.HistoryButton); await Task.Delay(250);
            Click(ui.Tiles.Children.OfType<Button>().First(b=>Equals(b.ToolTip,"A 2K polish fixture")));
            if(ui.Drawer.IsVisible)Click(ui.DismissPanel);
            bool opened2k=false;
            _=ui.Dispatcher.InvokeAsync(()=>{
                var modal=ui.OwnedWindows.OfType<MaskWindow>().FirstOrDefault();
                if(modal==null)return;
                try
                {
                    opened2k=modal.Title.Contains("Polish") && modal.Options==new MaskOptions(16,6,false) &&
                        modal.Description.Contains("five slender fingers");
                    modal.Strokes.Add(new Stroke(new StylusPointCollection(new[]{new Point(1280,700),new Point(1340,740)}),
                        new DrawingAttributes{Width=96,Height=96,Color=Colors.Cyan}));
                    Click(Descendants<Button>(modal).First(b=>b.Content is string s && s.StartsWith("Polish 4 candidates")));
                }
                finally { if(modal!=null && modal.IsVisible)modal.Close(); }
            },DispatcherPriority.Loaded);
            Click(ui.PolishButton);
            Assert(opened2k && ui.EngineId==null,"2K Polish editor opened offline with feather default");
            var polish2k=journal07.Load().FirstOrDefault(j=>j.Recipe.Width==2560 && j.Recipe.Height==1408)
                ?? throw new Exception("2K Polish job missing");
            var crop2k=polish2k.Recipe.Crop;
            var graph2k=polish2k.Recipe.Graph();
            Assert(polish2k.Label=="Polish" && crop2k!=null && crop2k.X%64==0 && crop2k.Y%64==0 &&
                crop2k.Width%64==0 && crop2k.Height%64==0 && crop2k.X+crop2k.Width<=2560 && crop2k.Y+crop2k.Height<=1408 &&
                graph2k.ContainsKey("21") && graph2k.ContainsKey("22") && !graph2k.ContainsKey("20") &&
                polish2k.Edges==new MaskOptions(16,6,false) && polish2k.Count==4 && polish2k.Recipe.Crop is not null,
                "2K Polish queued with automatic local crop and feathered mask");
            var prep2k=store.Prepare(polish2k);
            Assert(prep2k.Image!=null && prep2k.Mask!=null,"2K Polish inputs prepared");
            Console.WriteLine("PASS 2K queue hint, Polish editor, automatic 2K crop and candidate picker");
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("batch06"))
        {
            ui.Seed.Text="55551";ui.Batch.SelectedIndex=3;
            Click(ui.Go);
            Assert(!ui.Go.IsEnabled && ui.Stop.IsEnabled && ui.Activity.IsVisible,"Load gate");
            await Capture(ui,"loadingA");await Capture(ui,"loadingB");
            for(int i=0;i<1200 && !ui.Go.IsEnabled;i++)await Task.Delay(50);
            ui.Seed.Text="100";Click(ui.Go);
            ui.Seed.Text="200";Click(ui.Go);
            var jq=new QueueJournal(gallery);
            for(int i=0;i<1200 && !ui.Info.Text.Contains("55552");i++)await Task.Delay(100);
            Assert(ui.PositionText.Text.Contains("2  /  4") && !ui.Next.IsEnabled,"Batch number");
            await Capture(ui,"painting06");
            Click(ui.Stop);
            for(int i=0;i<600 && ui.Stop.IsVisible;i++)await Task.Delay(100);
            var rest=jq.Load();
            Assert(rest.Count==3 && rest[0].Recipe.Seed==55553 && rest[1].Recipe.Seed==200 && rest[2].Recipe.Seed==100,"Stop and order");
            Click(ui.Prev);Assert(ui.PositionText.Text.Contains("1  /  4"),"Counter browse");
            await Capture(ui,"browse06");
            Click(ui.ClearWaiting);
            Assert(ui.Waiting==0 && jq.Load().Count==0,"Main clear");
            Click(ui.RefineButton);Click(ui.PanelActions.Children.OfType<Button>().First());Click(ui.Go);
            Assert(!ui.Go.IsEnabled && ui.ActiveModel.Text.Contains("3.8B"),"Switch lock");
            await Capture(ui,"switch061");
            Click(ui.Stop);
            for(int i=0;i<600 && ui.Stop.IsVisible;i++)await Task.Delay(100);
            Assert(ui.Waiting==1 && ui.Go.IsEnabled && jq.Load().Single().Recipe.Model==Edition.Large,"Cancel switch");
            Console.WriteLine("PASS live queue stop, remaining seeds, priority order, batch browsing");
            return;
        }
        bool production=Environment.GetCommandLineArgs().Contains("session05");
        if(production || Environment.GetCommandLineArgs().Contains("session04"))
        {
            using var monitor=new CancellationTokenSource();
            int peak=0;
            async Task Sample()
            {
                while(!monitor.IsCancellationRequested)
                {
                    peak=Math.Max(peak,(await Engine.DeviceInfo(default)).Used);
                    await Task.Delay(700);
                }
            }
            var sampler=production?Task.Run(Sample):Task.CompletedTask;
            var book=new Studio(gallery);
            book.Load();
            var role=book.Put(File.ReadAllBytes("docs/Benchmarks/cleric.png"));
            var pose=book.Put(File.ReadAllBytes("Starbright/Art/Library.png"));
            const string words="Silver-haired adult cleric with green eyes holding an open book in both hands, looking down reading, full body, standing, rose garden, Japanese anime illustration";
            var r=new Recipe(Edition.Turbo,words,Recipe.Avoid,896,1152,90607,6,Mode.Reference);
            var sheet=Guid.NewGuid().ToString("N");
            Job Make(bool both)=>new(r,both?2:1,false,role,PoseSource:both?pose:null,Ticket:Guid.NewGuid().ToString("N"),Sheet:sheet);
            var journal=new QueueJournal(gallery);
            journal.Save(null,0,[Make(false),Make(true)]);
            MainWindow Reopen()
            {
                ui.Close();
                ui=new MainWindow(gallery) { ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-5000,Top=0,ShowActivated=false };
                ui.Show();
                return ui;
            }
            async Task WaitFor(Func<bool> done,string phase)
            {
                for(int t=0;t<2400 && !done();t++)await Task.Delay(100);
                Assert(done(),phase+" timed out: "+ui.Status.Text);
            }
            Console.WriteLine("Session "+gallery);
            Reopen();
            Assert(ui.Waiting==2 && ui.EngineId==null,"Restore before generation");
            Click(ui.QueueNotice);
            await WaitFor(()=>ui.Waiting==0 && ui.Info.Text.Contains("90607"),"First render");
            if(production)ui.RequestHandoff();
            else {Click(ui.QueueButton);Enter("Release GPU after this image");}
            await WaitFor(()=>ui.EngineId==null && !ui.Releasing && !ui.Stop.IsVisible,"GPU handoff");
            var tail=journal.Load().Single();
            Assert(tail.Count==1 && tail.Recipe.Seed==90608 && tail.PoseSource==pose && ui.Waiting==1,"Handoff remainder");
            Console.WriteLine("PASS image boundary release with paired tail");
            Reopen();
            Click(ui.QueueNotice);
            await WaitFor(()=>!ui.Stop.IsVisible && ui.Waiting==0,"Resume");
            Assert(journal.Load().Count==0 && PrintStore.Records(gallery).Count()==3,"Resume exact remaining seed");
            Click(ui.SketchButton);
            var tiles=ui.Body.Children.OfType<WrapPanel>().Last().Children.OfType<Button>().ToArray();
            Click(tiles[1]);
            await Capture(ui,"session04");
            if(production)
            {
                Click(ui.Cog);
                ui.Body.Children.OfType<ComboBox>().Single().SelectedIndex=(int)Retention.AfterQueue;
                Enter("Save settings");
                Click(ui.SketchButton);
                Click(ui.Body.Children.OfType<WrapPanel>().Last().Children.OfType<Button>().ToArray()[1]);
            }
            Enter("Refine picks");
            await WaitFor(()=>!ui.Stop.IsVisible && ui.Waiting==0,"Refine selected");
            var results=PrintStore.Records(gallery).ToArray();
            Assert(results.Length==4 && results[0].Recipe.Model==Edition.Large && results[0].Settings?.Parent==results[2].File,"Live finish lineage");
            if(!production){Click(ui.Cog);Enter("Unload model");}
            await WaitFor(()=>ui.EngineId==null && !ui.Releasing,"Unload");
            if(production)
            {
                monitor.Cancel();
                await sampler;
                Console.WriteLine($"PASS after-queue unload, sampled peak {peak} MiB");
                Click(ui.Cog);Enter("Related pictures");
                await Capture(ui,"family05");
                Assert(ui.Body.Children.OfType<WrapPanel>().Count()==2,"Family pair");
                Click(ui.QueueButton);Enter("Session log");
                await Capture(ui,"log05");
                var log=new JobLedger(gallery);
                Assert(log.Read("").Count()==4 && log.Read("Paused").Single().Saved==1,"Logged pause");
                Enter("Restore");
                Assert(ui.Models.SelectedIndex==2 && ui.EngineId==null && !ui.Stop.IsVisible,"Restore only");
                Console.WriteLine("PASS family, searchable session log, restore without painting");
            }
            ui.Close();
            Console.WriteLine("PASS restart, contact sheet, full 3.8B finish and release");
            return;
        }
        Click(ui.Cog);
        await Capture(ui,"settings");
        ui.Body.Children.OfType<ComboBox>().Single().SelectedIndex=1;
        ui.Body.Children.OfType<TextBox>().Single().Text="1";
        Enter("Save settings");
        var studio=new Studio(gallery);
        studio.Load();
        Assert(studio.Book.Settings==new Preferences(Retention.Idle,1) && studio.Book.Tags.Count>=250,"Settings persistence and tags");
        Click(ui.Tune); await Capture(ui,"tuning");
        Click(ui.LibraryButton);
        ui.Body.Children.OfType<TextBox>().Single().Text="Library";
        Enter("Save settings");
        ui.Prompt.Text="Changed";
        Enter("Apply");
        Assert(ui.Prompt.Text==Recipe.Example,"Style restore");
        Click(ui.Reuse);
        Click(ui.LibraryButton);Enter("Characters");
        ui.Body.Children.OfType<TextBox>().Single().Text="Stella";
        Enter("Use preview");Enter("Save character");
        Assert(ui.Body.Children.OfType<DockPanel>().First().Children.OfType<Image>().Single().Source==null,"New character cleared");
        Enter("Prompt tags");Enter("Characters");Enter("Apply");
        Assert(ui.Modes.SelectedIndex==2,"Character");
        Click(ui.LibraryButton); Enter("Prompt tags"); await Capture(ui,"tags");
        ui.Body.Children.OfType<TextBox>().Single().Text="木漏れ日";
        Assert(ui.Body.Children.OfType<StackPanel>().Single().Children.Count==1,"Tag search");
        if(File.Exists(Path.Combine(AppContext.BaseDirectory,"General.tsv")))
        {
            ui.Body.Children.OfType<TextBox>().Single().Text="looking_at_viewer";
            Assert(ui.Body.Children.OfType<StackPanel>().Single().Children.Count>0,"General search");
        }
        Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
        Click(ui.QueueButton);Enter("Build queue first");
        Click(ui.DismissPanel); PictureCommand("Generate 4 subtle variations");
        Assert(ui.Waiting==1,"Variation job");
        Enter("Edit"); Assert(ui.Batch.SelectedIndex==3 && ui.Modes.SelectedIndex==0 && Math.Abs(ui.Strength.Value-28)<.01,"Variation settings");
        Enter("Cancel edit");Enter("Remove");
        Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
        Click(ui.QueueButton);
        ui.GridJobs("4,6","0.8,1",false);
        Assert(ui.Waiting==4,"Grid");
        await Capture(ui,"queue");
        Enter("↓");Enter("Edit");Assert(ui.Steps.Text=="6","Grid reorder");
        ui.Steps.Text="7";Enter("Save job changes");Enter("Edit");Assert(ui.Steps.Text=="7","Edit");Enter("Cancel edit");
        Enter("Duplicate");Assert(ui.Waiting==5,"Duplicate");Enter("Remove");
        Enter("Clear queue"); Assert(ui.Waiting==0 && !ui.QueueNotice.IsVisible,"Clear waiting jobs");
        Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
        Click(ui.CanvasButton);await Capture(ui,"canvas");
        Enter("Flip");Enter("Undo");Enter("Redo");
        Enter("Frame for avatar or wallpaper");
        ui.Body.Children.OfType<ComboBox>().Single().SelectedIndex=1;
        ui.Body.Children.OfType<Slider>().Last().Value=31;
        await Capture(ui,"frame06");
        Enter("Apply crop");
        var framed=(BitmapSource)ui.Body.Children.OfType<Image>().First().Source;
        Assert(Math.Abs(framed.PixelWidth/(double)framed.PixelHeight-16d/9)<.01,"Frame");
        Enter("Monochrome");
        ui.Body.Children.OfType<ComboBox>().Single().SelectedIndex=1;
        await Capture(ui,"ink06");
        Enter("Apply monochrome");
        var ink=(BitmapSource)ui.Body.Children.OfType<Image>().First().Source;
        var data06=new byte[4*ink.PixelWidth*ink.PixelHeight];
        ink.CopyPixels(data06,4*ink.PixelWidth,0);
        Assert(data06.All(x=>x==0||x==255)&&data06.Contains((byte)0),"Screentone");
        Enter("Undo");Enter("Undo");
        Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
        if (!generate)
        {
            ui.Prompt.Text="rose, moonli, sky";ui.Prompt.CaretIndex=12;
            ui.ShowHints();
            await Capture(ui,"ideas06");
            Click(ui.Hints.Children.OfType<Button>().First());
            Assert(ui.Prompt.Text=="rose, moonlight, sky","Insert hint "+ui.Prompt.Text);
            Assert(MainWindow.Suggest("rose, ","",[],[new("rose, lantern",""),new("sea, wave","")]).First()=="lantern","Related terms");
            Assert(PromptRange.Get("(moon:1.2)",4,0).Query=="","Weight safety");
            ui.Negative.Text="blur";
            Click(ui.PromptsButton);ui.Body.Children.OfType<TextBox>().First().Text="Moon";Enter("Save both prompts");
            await Capture(ui,"prompts06");
            ui.Prompt.Text="temp";ui.Negative.Text="change";Enter("Use both");
            Assert(ui.Prompt.Text=="rose, moonlight, sky" && ui.Negative.Text=="blur","Pair restore");
            Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
            Click(ui.WardrobeButton);
            ui.Body.Children.OfType<TextBox>().Single().Text="Alice";
            Enter("Use preview");
            await Capture(ui,"characters");
            Enter("Save and dress");
            var parts=ui.Body.Children.OfType<TextBox>().ToList();
            parts[0].Text="Blonde reader, black ribbon, blue eyes";
            parts[2].Text="Travel cloak";
            parts[3].Text="Smiling";
            parts[4].Text="In a rose garden";
            await Capture(ui,"wardrobe04");
            var toggles=ui.Body.Children.OfType<WrapPanel>().SelectMany(p=>p.Children.OfType<CheckBox>()).ToArray();
            toggles[0].IsChecked=false;
            Enter("Surprise me");
            Assert(parts[0].Text.StartsWith("Blonde reader") && parts[2].Text=="Travel cloak" && parts[5].Text.Length>0,"Locked shuffle");
            parts[3].Text="Smiling";parts[4].Text="In a rose garden";parts[5].Text="";
            Enter("Save and apply");
            Assert(ui.Prompt.Text.EndsWith("Travel cloak, Smiling, In a rose garden"),"Wardrobe prompt");
            studio.Load();
            Assert(studio.Book.Wardrobes["Alice"].Outfit=="Travel cloak" &&
                studio.Book.Characters["Alice"].Recipe.Prompt==Recipe.Example,"Original character");
            ui.Models.SelectedIndex=2;
            Click(ui.GuideButton);
            var poseActions=ui.Body.Children.OfType<Grid>().Single().Children.OfType<StackPanel>().Last()
                .Children.OfType<WrapPanel>().Single();
            Click(poseActions.Children.OfType<Button>().First());
            ui.Body.Children.OfType<Slider>().Last().Value=24;
            await Capture(ui,"guide04");
            Enter("Apply guides");
            Click(ui.QueueButton); Enter("Build queue first"); Click(ui.Go);
            var journal=new QueueJournal(gallery);
            var paired=journal.Load().Single();
            Assert(paired.PoseSource!=null && paired.Recipe.Guide?.Finish==.24 && studio.PreparePose(paired)!=null,"Paired job");
            var restart=new MainWindow(gallery);
            Assert(restart.Welcome.Visibility==Visibility.Collapsed,"Tour dismissed on restart");
            Assert(restart.Waiting==1 && restart.QueueNotice.Visibility==Visibility.Visible && restart.EngineId==null,"Restored paused");
            restart.Close();
            Enter("Edit"); Assert(ui.GuideButton.Content.ToString()!.Contains("Character + pose"),"Pair recall");
            Enter("Cancel edit"); Enter("Clear queue");
            Click(ui.QueueButton); Enter("Build queue first");
            Click(ui.SketchButton); ui.Body.Children.OfType<WrapPanel>().First().Children.OfType<ComboBox>().Single().SelectedIndex=2; Enter("Make drafts");
            var sketch=journal.Load().Single();
            Assert(sketch.Sheet!=null && sketch.Count==12 && sketch.Recipe.Model==Edition.Turbo && sketch.PoseSource!=null,"Draft sheet");
            Click(ui.QueueButton); Enter("Clear queue"); Click(ui.QueueButton); Enter("Build queue first");
            for(int i=0;i<8;i++)
            {
                var fixturePath=$".work/v04/portraits/{i}.png";
                var file=Path.Combine(gallery,"tmp.png");
                File.WriteAllBytes(file,File.Exists(fixturePath)?File.ReadAllBytes(fixturePath):Imaging.Encode(src));
                var draft=sketch.Recipe with {Seed=60100+i,Width=1024,Height=1024};
                PrintStore.Save(file,gallery,new(draft,$"sketch{i}.png",3,DateTime.Now,sketch));
            }
            Click(ui.SketchButton);
            var buttons=ui.Body.Children.OfType<WrapPanel>().Last().Children.OfType<Button>().ToList();
            Assert(buttons.Count==8 && !Find("Refine picks").IsEnabled,"Sheet tiles");
            Click(buttons[0]);Click(buttons[3]);Click(buttons[1]);Click(buttons[1]);
            await Capture(ui,"sketch04");
            ui.Width=880;ui.Height=652;
            await Capture(ui,"sketch04-small");
            Enter("Refine picks");
            var finishes=journal.Load();
            Assert(finishes.Count==2 && finishes.All(j=>j.Recipe.Mode==Mode.Remix && j.Recipe.Model==Edition.Large &&
                j.Source!=null && j.PoseSource==null && j.Recipe.Strength==.32) &&
                finishes.Select(j=>j.Parent).SequenceEqual(new[]{"sketch7.png","sketch4.png"}),"Selected parents");
            Enter("Clear queue");
            Assert(journal.Load().Count==0 && PrintStore.Records(gallery).Count()==8,"Draft preservation");
            Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
            Click(ui.QueueButton);Enter("Build queue first");Click(ui.Go);
            ui.Models.SelectedIndex=2;Click(ui.Go);
            ui.Models.SelectedIndex=0;Click(ui.Go);
            await Capture(ui,"group05");
            Enter("Group by model");
            Assert(journal.Load().Select(j=>j.Recipe.Model).SequenceEqual(new[]{Edition.Turbo,Edition.Turbo,Edition.Large}),"Grouped jobs");
            Enter("Clear queue");
            Click(ui.Reuse);Click(ui.QueueButton);Enter("Build queue first");Click(ui.Go);
            var snap=Path.Combine(gallery,"Studio",journal.Load().Single().Source!);
            File.Move(snap,snap+".missing");
            Click(ui.QueueNotice);
            Assert(ui.Waiting==1 && ui.EngineId==null && ui.Status.Text.Contains("Missing files"),"Blocked dependency");
            File.Move(snap+".missing",snap);
            Enter("Clear queue");
            Click(ui.HistoryButton);
            Click((Button)ui.Tiles.Children[0]);
            Assert(ui.OriginalButton.IsVisible,"Original button");
            void Send(int index)
            {
                var menu=(MenuItem)ui.Picture.ContextMenu.Items[0];
                ((MenuItem)menu.Items[index]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            var saveItem=ui.Picture.ContextMenu.Items.OfType<MenuItem>().Single(x=>Equals(x.Header,"Save to Library"));
            saveItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            studio.Load();
            Assert(studio.Book.QuickSaves.Single().Original?.Source!=null,"Saved reference");
            Click(ui.LibraryButton);await Capture(ui,"saves065");Enter("Restore");
            Assert(ui.RefPanel.IsVisible,"Reference restored");
            Click(ui.SketchButton);
            Assert(ui.Body.Children.OfType<Expander>().Single().IsExpanded,"Finish settings open");
            ui.Body.Children.OfType<ComboBox>().Single().SelectedIndex=1;
            Assert(ui.Body.Children.OfType<WrapPanel>().Last().Children.Count==1,"Saved tile");
            Click(ui.HistoryButton);Click((Button)ui.Tiles.Children[0]);
            Console.WriteLine("PASS Library save and reference restore, Sketchbook sources, character reset and navigation");
            Send(0);
            studio.Load();Assert(studio.Book.SketchPins.Count==1,"Pinned");
            Send(1);Assert(ui.PanelTitle.Text=="Characters & wardrobe" && ui.Modes.SelectedIndex==2,"Create character");
            Click(ui.SketchButton);
            bool browsed=false;
            _=ui.Dispatcher.InvokeAsync(()=>{
                var modal=ui.OwnedWindows.OfType<Window>().FirstOrDefault();
                if(modal==null)return;
                try
                {
                    var bar=((DockPanel)modal.Content).Children.OfType<WrapPanel>().First();
                    var next=bar.Children.OfType<Button>().First(b=>Equals(b.Content,"Next →"));
                    Click(next);
                    Click(bar.Children.OfType<Button>().First(b=>Equals(b.Content,"Pick")));
                    browsed=bar.Children.OfType<TextBlock>().Any(t=>t.Text.Contains("2 / 8"));
                }
                finally{modal.Close();}
            },DispatcherPriority.Loaded);
            Enter("Browse");
            Assert(browsed && Find("Refine picks").IsEnabled,"Browse and pick");
            Click(ui.Cog);
            ui.Body.Children.OfType<CheckBox>().Last().IsChecked=true;Enter("Save settings");
            studio.Load();Assert(studio.Book.Settings.Simple,"Simple visuals");
            Console.WriteLine("PASS pin, send, original, browse and pick, simple visuals");
            Console.WriteLine("PASS optional grouping, missing dependency preserved");
            Console.WriteLine("PASS wardrobe, paired capture, paused restart, selective refinement");
            return;
        }
        var genImport = Path.Combine(gallery, "before-generate.png");
        File.WriteAllBytes(genImport, Imaging.Encode(Imaging.Draw(512, 512, g => g.DrawRectangle(Brushes.MidnightBlue, null, new Rect(0, 0, 512, 512)))));
        ui.Import(genImport);
        Assert(ui.TitleLine.Text == "before-generate", "Import before generate");
        ui.Seed.Text = "48217";
        Click(ui.Go);
        Assert(ui.Stop.IsVisible && ui.Form.IsEnabled,"Form must allow the next job");
        Assert(!ui.Prev.IsEnabled && !ui.Next.IsEnabled,"Arrows follow latest while painting");
        ui.Prev.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ui.Next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(ui.TitleLine.Text == "before-generate","Session arrows moved the workspace during painting");
        for(int i=0;i<1200 && !ui.Go.IsEnabled;i++)await Task.Delay(50);
        ui.Seed.Text="48218";
        Click(ui.Go);
        Assert(ui.Waiting==1,"Second job not queued");
        for (int i = 0; i < 1200 && (ui.Stop.IsVisible || ui.Waiting>0); i++)
        {
            if (i == 20) await Capture(ui, "generating");
            await Task.Delay(200);
        }
        Assert(ui.Status.Text == "Saved to gallery", "Image not saved");
        Assert(ui.Prev.IsEnabled && ui.Next.IsEnabled,"Arrows unlock after painting");
        Console.WriteLine($"{ui.Status.Text} {ui.Info.Text} ({ui.Clock.Text} total)");
        await Capture(ui, "finished");
        Assert(ui.EngineId!=null && ui.Info.Text.Contains("48218"),"Warm queue");
        Click(ui.Prev);
        Assert(ui.Info.Text.Contains("48217"),"Arrows");
        Click(ui.Next);Assert(ui.Info.Text.Contains("48218"),"Arrows next");
        PictureCommand("Organize picture");Enter("☆ Favorite");Enter("Save");
        ui.Prompt.Text = "A different picture";
        Click(ui.HistoryButton);
        await Capture(ui, "history");
        Click((Button)ui.Tiles.Children[0]);
        Assert(ui.Prompt.Text == Recipe.Example && ui.Seed.Text == "48218", "Recall failed");
        var fresh = new MainWindow(gallery);
        Assert(fresh.Seed.Text == "" && fresh.TitleLine.Text=="The Starlit Library" && fresh.Prompt.Text == Recipe.Example, "Restart failed");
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
        Click(ui.Cog); Enter("Unload model");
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
