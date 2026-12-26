using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Starbright;

public partial class MainWindow
{
    internal static BitmapSource Alpha(BitmapSource src,BitmapSource matte)
    {
        int w=src.PixelWidth,h=src.PixelHeight;
        if(matte.PixelWidth!=w || matte.PixelHeight!=h) throw new InvalidDataException("Wrong matte size.");
        var rgba=new byte[w*h*4];
        var alpha=new byte[w*h];
        new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0).CopyPixels(rgba,w*4,0);
        new FormatConvertedBitmap(matte,PixelFormats.Gray8,null,0).CopyPixels(alpha,w,0);
        for(int i=0;i<alpha.Length;i++) rgba[i*4+3]=alpha[i];
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,rgba,4*w);
        result.Freeze();
        return result;
    }

    bool canvasBusy;
    CanvasHistory? canvasHistory;
    void EndCanvas()
    {
        canvasHistory?.Dispose();
        canvasHistory=null;
    }
    void CanvasEditor(BitmapSource originalImage,string? parent)
    {
        EndCanvas();
        var versions=canvasHistory=new CanvasHistory(originalImage);
        string? result=null;
        void Push(BitmapSource next)
        {
            try { versions.Push(next); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                Status.Text=result="Couldn’t store undo data. Edit skipped. Check temporary disk space and permissions.";
            }
            DrawCanvas();
        }
        void DrawCanvas()
        {
            OpenPanel("Canvas",keepCanvas:true);
            int index=versions.Index;
            var src=versions.Current;
            int w=src.PixelWidth,h=src.PixelHeight;
            Add(new Image {Source=src,Height=208,Stretch=Stretch.Uniform},Note($"{w} × {h}    ·    Edit {index}"));
            Row(Act("Undo",()=>{if(versions.Move(-1))DrawCanvas();}),
                Act("Redo",()=>{if(versions.Move(1))DrawCanvas();}),
                Act("Inspect",()=>Viewer(src,"Edited",originalImage,"Original")),
                Act("Flip",()=>Push(new TransformedBitmap(src,new ScaleTransform(-1,1)))));
            Row(Act("Frame for avatar or wallpaper",()=>FrameCopy(src,Push,DrawCanvas),true),
                Act("Monochrome",()=>InkCopy(src,Push,DrawCanvas)));
            var width=Field(w.ToString(),"Width in pixels");width.Width=96;
            var height=Field(h.ToString(),"Height in pixels");height.Width=96;
            Add(Heading("Width and height in pixels"));
            (int,int) Size()
            {
                if(!int.TryParse(width.Text,out int x)||!int.TryParse(height.Text,out int y)||x is <1 or >8192 || y is <1 or >8192 || x*y>25000000)
                    throw new ArgumentException("Use 1–8192 pixels per side and at most 25 megapixels.");
                return (x,y);
            }
            Row(width,Note("   ×   "),height);
            Row(Act("Center crop",()=>
            {
                var (x,y)=Size();
                if(x>w||y>h) throw new ArgumentException("Crop inside the current image.");
                Push(new CroppedBitmap(src,new((w-x)/2,(h-y)/2,x,y)));
            }),Act("Resize",()=>
            {
                var (x,y)=Size();
                Push(Imaging.Draw(x,y,g=>g.DrawImage(src,new Rect(0,0,x,y))));
            }));
            var feedback=Note(result??(index==0?"Edits stay on a copy. Export PNG saves the preview.":"Ready to export as PNG. Inspect to compare with the original."));
            result=null;
            feedback.Foreground=(Brush)FindResource("Gold");
            System.Windows.Automation.AutomationProperties.SetLiveSetting(feedback,System.Windows.Automation.AutomationLiveSetting.Polite);
            var message=new Grid();
            message.SetBinding(FrameworkElement.WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=PanelScroll});
            message.Children.Add(feedback);
            var export=Act("Export PNG",()=>
            {
                var file=new SaveFileDialog {Filter="PNG|*.png",FileName="Artwork.png"};
                if(file.ShowDialog(this)!=true)return;
                File.WriteAllBytes(file.FileName,Imaging.Encode(src));
                feedback.Text="Saved  ·  "+Path.GetFileName(file.FileName);
            },true);
            var use=Act("Use as reference",()=>{Attach(src,parent);HideDrawer(this,new());});
            Footer(message,export,use);
            Add(Heading("GPU tools"), Note("Start with an opaque picture. Enlarge first, then remove the background to keep transparency."));
            if(running!=null || core.WaitingCount!=0 || releasing)
            { Add(Note("Finish the queue and reopen the canvas to use GPU tools."));return; }
            async void Process(bool upscale)
            {
                if(running!=null || core.WaitingCount!=0 || releasing) return;
                string action=upscale?"Enlarging 4×":"Removing background";
                void Progress(string stage)=>Status.Text=feedback.Text=action+"  ·  "+stage;
                Progress("Preparing image…  ·  Esc to stop");
                void Busy(bool busy)
                {
                    canvasBusy=busy;
                    DismissPanel.IsEnabled=export.IsEnabled=use.IsEnabled=Scroll.IsEnabled=
                        HelpButton.IsEnabled=SketchButton.IsEnabled=AllowDrop=!busy;
                }
                Busy(true);
                idle.Stop();
                using var token=running=new CancellationTokenSource();
                Go.IsEnabled=Body.IsEnabled=LibraryButton.IsEnabled=QueueButton.IsEnabled=Cog.IsEnabled=HistoryButton.IsEnabled=false;
                QueueState();
                BitmapSource? next=null;
                try
                {
                    var bytes=await Task.Run(()=>Imaging.Encode(src));
                    void Report(Update u)
                    {
                        string stage=u.Stage switch
                        {
                            "Upscaling 4×" or "Removing background"=>"Processing image…",
                            "Painting"=>$"Pass {u.Step}",
                            _=>u.Stage
                        };
                        Dispatcher.Invoke(()=>Progress(stage+"  ·  Esc to stop"));
                    }
                    var data=await Task.Run(()=>engine.Asset(bytes,upscale,Report,token.Token));
                    Progress("Preparing preview…");
                    var processed=await Task.Run(()=>{
                        var decoded=Imaging.Load(new MemoryStream(data));
                        return upscale?decoded:Alpha(src,decoded);
                    });
                    token.Token.ThrowIfCancellationRequested();
                    next=processed;
                    Status.Text=result=(upscale?$"Enlarged to {next.PixelWidth} × {next.PixelHeight}":"Background removed")+"  ·  Ready to export as PNG";
                }
                catch(OperationCanceledException){Status.Text=feedback.Text=action+" stopped. Preview unchanged.";}
                catch(Exception e){Status.Text=feedback.Text=action+" failed. Preview unchanged. "+e.Message;}
                finally
                {
                    Busy(false);
                    running=null;
                    Go.IsEnabled=Body.IsEnabled=LibraryButton.IsEnabled=QueueButton.IsEnabled=Cog.IsEnabled=HistoryButton.IsEnabled=true;
                    QueueState();
                    if(!closing && next!=null && canvasHistory==versions) Guard(()=>Push(next));
                    if(core.TakeReleaseAtBoundary()) ReleaseVram();
                    else ArmIdle();
                }
            }
            bool fits=w<=2048 && h<=2048 && (long)w*h<=1562500;
            var enlarge=Act("Enlarge 4×",()=>Process(true));
            var cutout=Act("Remove background",()=>Process(false));
            bool installed=File.Exists(engine.Paths.Resolve("upscale_models/"+Engine.Upscaler));
            enlarge.IsEnabled=installed && fits;
            cutout.IsEnabled=File.Exists(engine.Paths.Resolve("background_removal/birefnet.safetensors"));
            void Tool(Button button,string description)
            {
                var row=new DockPanel();
                button.Width=162;
                row.Children.Add(button);
                var hint=Note(description);
                hint.VerticalAlignment=VerticalAlignment.Center;
                row.Children.Add(hint);
                Add(row);
            }
            Tool(enlarge,!installed?"Real-ESRGAN is missing. Check Settings → Shared models.":
                !fits?"Resize to at most 2,048 pixels per side and 1,562,500 pixels total to enlarge.":
                $"Real-ESRGAN sharpens illustrated lines and enlarges this copy to {w*4} × {h*4}.");
            Tool(cutout,cutout.IsEnabled?"BiRefNet isolates the subject and makes the background transparent. Inspect the edges before exporting.":
                "BiRefNet is missing. Check Settings → Shared models.");

        }
        DrawCanvas();
    }
}
