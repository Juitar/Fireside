using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mulligan {
// Reuse the printed cost, including its original numerals, from the standard
// minion frame. Only the viewport is retained here, never a redrawn gem.
internal static class ManaCrystal {
    static readonly Dictionary<int,string> frames=new Dictionary<int,string> {
        {0,"CORE_GIL_531"},{1,"BE_193"},{2,"CORE_EX1_506"},{3,"BE_008"},
        {4,"CORE_CS2_179"},{5,"CORE_EX1_028"},{6,"RLK_720"},{7,"WW_356"},
        {8,"CORE_UNG_848"},{9,"CORE_LOOT_137"},{10,"CORE_YOP_034"},
        {11,"TTN_459"},{12,"KAR_711"},{13,"AV_265"},{20,"EX1_620"},{25,"TOY_530"},{100,"GDB_142"}
    };
    static readonly Dictionary<int,ImageSource> cache=new Dictionary<int,ImageSource>();
    internal static string Frame(Tracker tracker,int cost) {
        string id;
        return frames.TryGetValue(cost,out id) && tracker.Cost(id)==cost?id:null;
    }
    static ImageSource Viewport(BitmapSource card,int cost) {
        if(card==null || card.PixelWidth!=256 || card.PixelHeight<370 || card.PixelHeight>400) return null;
        // The edge on the right touches the portrait. Clip the frame away while
        // retaining the extra width of the printed 10, 11 and 12.
        var clip=Geometry.Parse(cost==100?"M0,47 L23,47 28,39 54,39 59,47 80,47 90,61 91,78 83,90 56,90 52,94 28,94 22,88 0,88Z":cost<10 ?
            "M13,70 L26,40 54,39 68,69 54,92 28,94Z" :
            "M13,70 L14,54 24,48 27,40 54,39 58,48 68,52 72,69 70,84 60,87 54,92 28,94 23,89 13,89Z");
        var drawing=new DrawingGroup();
        using(var p=drawing.Open()) {
            p.DrawRectangle(Brushes.Transparent,null,cost==100?new Rect(0,36,91,62):new Rect(10,36,63,62));
            p.PushClip(clip);
            p.DrawImage(card,new Rect(0,0,card.PixelWidth,card.PixelHeight));
            p.Pop();
        }
        var source=new DrawingImage(drawing);
        source.Freeze(); return source;
    }
    static async void Bind(Grid holder,string id,int cost) {
        ImageSource source;
        if(!cache.TryGetValue(cost,out source)) {
            source=Viewport(await CardArt.Read(id,true),cost);
            if(source==null) return;
            cache[cost]=source;
        }
        var image=new Image {Source=source,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        holder.Children.Clear(); holder.Children.Add(image);
    }
    // Classic frame and gem share a 34 px canvas. The visible gem occupies
    // x=6..31, y=5..30. Do not center it in a stretched card-bar image.
    internal static Grid Socket(Tracker tracker,int cost,ImageSource gem) {
        if(gem==null) return Icon(tracker,cost);
        var socket=new Grid {Width=34,Height=34,HorizontalAlignment=HorizontalAlignment.Left,
            VerticalAlignment=VerticalAlignment.Top,SnapsToDevicePixels=true};
        socket.Children.Add(new Image {Source=gem,Width=34,Height=34,Stretch=Stretch.Fill});
        var label=new TextBlock {Text=cost<0?"?":cost.ToString(),Foreground=Brushes.White,
            FontWeight=FontWeights.Bold,FontFamily=new FontFamily("Cambria"),TextAlignment=TextAlignment.Center,
            FontSize=cost>=100?12.5:cost>=10?17.5:21,VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(3,1,0,0)};
        label.Effect=new System.Windows.Media.Effects.DropShadowEffect {ShadowDepth=1,BlurRadius=2,Opacity=1,Color=Colors.Black};
        socket.Children.Add(label);
        return socket;
    }
    internal static Grid Icon(Tracker tracker,int cost,double size=34) {
        var holder=new Grid {Width=size,Height=size,HorizontalAlignment=HorizontalAlignment.Left};
        holder.Children.Add(new TextBlock {Text=cost<0?"?":cost.ToString(),Foreground=Brushes.White,FontWeight=FontWeights.Bold,
            FontSize=size*(cost>=10?.48:.60),TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
        string id=Frame(tracker,cost);
        if(id!=null) Bind(holder,id,cost);
        return holder;
    }
}
}
