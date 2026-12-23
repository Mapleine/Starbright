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

    void CanvasEditor(BitmapSource originalImage,string? parent)
    {
        var versions=new List<BitmapSource>{originalImage};
        int index=0;
        void Push(BitmapSource next)
        {
            versions.RemoveRange(index+1,versions.Count-index-1);
            versions.Add(next);
            index++;
            DrawCanvas();
        }
        void DrawCanvas()
        {
            OpenPanel("Canvas");
            var src=versions[index];
            int w=src.PixelWidth,h=src.PixelHeight;
            Add(new Image {Source=src,Height=208,Stretch=Stretch.Uniform},Note($"{w} × {h}    ·    Edit {index}"));
            Row(Act("Undo",()=>{if(index>0){index--;DrawCanvas();}}),
                Act("Redo",()=>{if(index+1<versions.Count){index++;DrawCanvas();}}),
                Act("Inspect",()=>Viewer(src,"Edited",originalImage,"Original")),
                Act("Flip",()=>Push(new TransformedBitmap(src,new ScaleTransform(-1,1)))));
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
            Row(Act("Export PNG",()=>
            {
                var file=new SaveFileDialog {Filter="PNG|*.png",FileName="Artwork.png"};
                if(file.ShowDialog(this)==true) File.WriteAllBytes(file.FileName,Imaging.Encode(src));
            },true),Act("Use as reference",()=>{Attach(src,parent);HideDrawer(this,new());}));
            Add(Heading("GPU tools"), Note("These switch models and release VRAM afterward. Use on an opaque image before exporting transparency."));
            if(running!=null || pending.Count!=0 || releasing)
            { Add(Note("Finish the queue and reopen the canvas to use GPU tools."));return; }
            async void Process(bool upscale)
            {
                if(running!=null || pending.Count!=0 || releasing) return;
                idle.Stop();
                using var token=running=new CancellationTokenSource();
                Go.IsEnabled=Body.IsEnabled=LibraryButton.IsEnabled=QueueButton.IsEnabled=Cog.IsEnabled=HistoryButton.IsEnabled=false;
                QueueState();
                BitmapSource? next=null;
                try
                {
                    var bytes=Imaging.Encode(src);
                    var data=await Task.Run(()=>engine.Asset(bytes,upscale,u=>Dispatcher.Invoke(()=>Status.Text=u.Stage),token.Token));
                    next=Imaging.Load(new MemoryStream(data));
                    if(!upscale) next=Alpha(src,next);
                    Status.Text="Canvas ready";
                }
                catch(OperationCanceledException){Status.Text="Canvas operation stopped";}
                catch(Exception e){if(!closing)Alert(e.Message);Status.Text="Canvas operation failed";}
                finally
                {
                    running=null;
                    Go.IsEnabled=Body.IsEnabled=LibraryButton.IsEnabled=QueueButton.IsEnabled=Cog.IsEnabled=HistoryButton.IsEnabled=true;
                    QueueState();
                    if(!closing && next!=null) Push(next);
                }
            }
            if(File.Exists(InventoryPaths().Last()) && w<=2048 && h<=2048 && (long)w*h<=1562500)
                Row(Act("Anime 4×   ·   Real-ESRGAN",()=>Process(true)));
            if(File.Exists(InventoryPaths().ElementAt(7))) Row(Act("Remove background   ·   BiRefNet",()=>Process(false)));
        }
        DrawCanvas();
    }
}

