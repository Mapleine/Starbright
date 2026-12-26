using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Starbright;

public partial class MainWindow
{
    void FrameCopy(BitmapSource source,Action<BitmapSource> push,Action back)
    {
        OpenPanel("Frame a copy",keepCanvas:true);
        var picture=new Image {Height=264,Stretch=Stretch.Uniform,Cursor=System.Windows.Input.Cursors.SizeAll,HorizontalAlignment=HorizontalAlignment.Center};
        var format=new ComboBox{ItemsSource=new[]{"Avatar   ·   Square","Desktop   ·   16 × 9","Phone   ·   9 × 16"},SelectedIndex=0};
        var caption=Note("");
        Add(format,Note("Drag the picture to place your subject or adjust the sliders. The crop keeps the original pixels."),picture,caption);
        var zoom=Scale("Zoom",100,100,300,1,"%");
        var x=Scale("Horizontal position",50,0,100,1,"%");
        var y=Scale("Vertical position",50,0,100,1,"%");
        int w=source.PixelWidth,h=source.PixelHeight;
        Int32Rect crop=default;
        void Refresh()
        {
            double ratio=format.SelectedIndex switch {1=>16d/9,2=>9d/16,_=>1};
            int a=Math.Clamp((int)Math.Round(Math.Min(w,h*ratio)*100/zoom.Value),1,w);
            int b=Math.Clamp((int)Math.Round(Math.Min(h,w/ratio)*100/zoom.Value),1,h);
            crop=new((int)Math.Round((w-a)*x.Value/100),(int)Math.Round((h-b)*y.Value/100),a,b);
            picture.Source=new CroppedBitmap(source,crop);
            x.IsEnabled=a<w;y.IsEnabled=b<h;
            caption.Text=$"{a} × {b} px   ·   Apply, then choose Export PNG in Canvas.";
        }
        foreach(var slider in new[]{zoom,x,y})slider.ValueChanged+=(_,_)=>Refresh();
        format.SelectionChanged+=(_,_)=>Refresh();
        Point start=default;
        double left=0,top=0;
        picture.MouseLeftButtonDown+=(_,e)=>{start=e.GetPosition(picture);left=x.Value;top=y.Value;picture.CaptureMouse();};
        picture.MouseMove+=(_,e)=>{
            if(!picture.IsMouseCaptured)return;
            var p=e.GetPosition(picture);
            double scale=Math.Min(picture.ActualWidth/crop.Width,picture.ActualHeight/crop.Height);
            if(scale<=0)return;
            if(w>crop.Width)x.Value=Math.Clamp(left-(p.X-start.X)*100/scale/(w-crop.Width),0,100);
            if(h>crop.Height)y.Value=Math.Clamp(top-(p.Y-start.Y)*100/scale/(h-crop.Height),0,100);
        };
        picture.MouseLeftButtonUp+=(_,_)=>picture.ReleaseMouseCapture();
        Refresh();
        Footer(Act("Apply crop",()=>push(new CroppedBitmap(source,crop)),true),Act("Cancel",back));
    }

    internal static BitmapSource Ink(BitmapSource source,double contrast,int pitch)
    {
        int w=source.PixelWidth,h=source.PixelHeight;
        var data=new byte[checked(4*w*h)];
        new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0).CopyPixels(data,w*4,0);
        var dots=new double[pitch*pitch];
        if(pitch>0)
        {
            var radii=Enumerable.Range(0,dots.Length).OrderBy(i=>Math.Pow(i%pitch-(pitch-1)*.5,2)+Math.Pow(i/pitch-(pitch-1)*.5,2)).ToArray();
            for(int i=0;i<dots.Length;i++)dots[radii[i]]=(i+.5)*255/dots.Length;
        }
        for(int i=0;i<data.Length;i+=4)
        {
            double v=Math.Clamp((data[i]*.0722+data[i+1]*.7152+data[i+2]*.2126-128)*contrast+128,0,255);
            int px=i/4;
            if(pitch>0)v=v>dots[(px/w%pitch)*pitch+px%w%pitch]?255:0;
            data[i]=data[i+1]=data[i+2]=(byte)Math.Round(v);
        }
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,data,4*w);
        result.Freeze();
        return result;
    }

    void InkCopy(BitmapSource source,Action<BitmapSource> push,Action back)
    {
        if((long)source.PixelWidth*source.PixelHeight>25000000)throw new ArgumentException("Resize to 25 megapixels or less first.");
        OpenPanel("Monochrome",keepCanvas:true);
        var picture=new Image {Height=310,Stretch=Stretch.Uniform};
        var style=new ComboBox {ItemsSource=new[]{"Smooth grayscale","Fine screentone","Bold screentone"},SelectedIndex=0};
        Add(picture,style);
        var contrast=Scale("Contrast",120,50,250,5,"%");
        Add(Note("The preview shows the center at up to 600 × 480 pixels. Apply to the whole copy, then inspect or undo in Canvas."));
        int w=Math.Min(source.PixelWidth,600),h=Math.Min(source.PixelHeight,480);
        var sample=new CroppedBitmap(source,new((source.PixelWidth-w)/2,(source.PixelHeight-h)/2,w,h));
        int Pitch()=>style.SelectedIndex switch {1=>5,2=>9,_=>0};
        void Refresh()=>picture.Source=Ink(sample,contrast.Value/100,Pitch());
        style.SelectionChanged+=(_,_)=>Refresh();
        contrast.ValueChanged+=(_,_)=>Refresh();
        Refresh();
        Footer(Act("Apply monochrome",()=>push(Ink(source,contrast.Value/100,Pitch())),true),Act("Cancel",back));
    }
}
