using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Starbright;

static class CanvasChecks
{
    public static void Run(string root)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"undo")).FullName;
        const int w=321,h=129;
        byte[] Pixels(int i)
        {
            var pixels=new byte[w*h*4];
            new Random(i).NextBytes(pixels);
            return pixels;
        }
        BitmapSource Picture(int i)
        {
            var source=BitmapSource.Create(w,h,144,120,PixelFormats.Bgra32,null,Pixels(i),w*4);
            source.Freeze();
            return source;
        }
        void Verify(CanvasHistory history,int i)
        {
            var image=history.Current;
            var data=new byte[w*h*4];
            image.CopyPixels(data,w*4,0);
            if(!data.SequenceEqual(Pixels(i)) || image.Format!=PixelFormats.Bgra32 ||
               image.DpiX!=144 || image.DpiY!=120 || !image.IsFrozen || history.CachedBytes>200000)
                throw new Exception("Canvas mismatch "+i);
        }
        using(var history=new CanvasHistory(Picture(0),200000,dir))
        {
            for(int i=1;i<=20;i++)history.Push(Picture(i));
            for(int i=19;i>=0;i--){history.Move(-1);Verify(history,i);}
            for(int i=1;i<=20;i++){history.Move(1);Verify(history,i);}
            history.Move(-1);
            history.Move(-1);
            history.Push(Picture(55));
            if(history.Move(1))throw new Exception("Stale redo");
            Verify(history,55);
            history.Move(-1);
            Verify(history,18);
        }
        if(Directory.EnumerateFiles(dir).Any())throw new Exception("Undo scratch leak");
        string absent=Path.Combine(dir,"missing");
        using var blocked=new CanvasHistory(Picture(0),0,absent);
        blocked.Push(Picture(1));
        try { blocked.Push(Picture(2)); throw new Exception("Expected storage failure"); }
        catch(IOException) { Verify(blocked,1); }
        Directory.CreateDirectory(absent);
        blocked.Move(-1);
        blocked.Move(1);
        Verify(blocked,1);
        Console.WriteLine("PASS Canvas pixel, alpha, DPI, 20 undo/redo, branch, cleanup and storage retry");
    }
}
