using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Text.RegularExpressions;
using Path=System.IO.Path;

namespace Mulligan {
// All dimensions are in a 1080-high client area. The plate is fixed to the card, not the screen edges.
internal static class Hud {
    const string Blue="#0077BB", Black="#141617";
    static readonly FontFamily NumberFace=new FontFamily("Rockwell, Georgia, Cambria");
    static readonly FontFamily Chinese=new FontFamily("Microsoft YaHei UI");
    static Color C(string value) { return (Color)ColorConverter.ConvertFromString(value); }
    static Brush B(string value) { return new SolidColorBrush(C(value)); }
    static DropShadowEffect Shadow() { return new DropShadowEffect { Color=Colors.Black, Opacity=.93, BlurRadius=6, ShadowDepth=2, Direction=270 }; }
    static void Put(Canvas parent,FrameworkElement child,double x,double y) {
        Canvas.SetLeft(child,x); Canvas.SetTop(child,y); parent.Children.Add(child);
    }
    static Border Box(double w,double h,Brush fill,double radius) {
        return new Border { Width=w, Height=h, Background=fill, CornerRadius=new CornerRadius(radius) };
    }
    static FrameworkElement Text(string value,double w,double h,double size,Brush ink,bool number=false) {
        var text=new TextBlock { Text=value, Foreground=ink, FontFamily=number?NumberFace:Chinese,
            FontWeight=number?FontWeights.Bold:FontWeights.SemiBold, FontSize=size, TextAlignment=TextAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center };
        TextOptions.SetTextFormattingMode(text,TextFormattingMode.Ideal);
        return new Border { Width=w, Height=h, Child=new Viewbox { StretchDirection=StretchDirection.DownOnly, Child=text } };
    }
    static Brush RankBrush(DisplayRow row) {
        if(row.Total==0 || row.Rank==0) return B(Black);
        int band=Math.Min(3,(row.Rank*4-1)/row.Total);
        string[] left={"#6A9D36","#92A036","#A07C36","#A03636"};
        string[] right={"#587937","#687937","#795F37","#793737"};
        return new LinearGradientBrush(C(left[band]),C(right[band]),0);
    }
    static Brush Impact(double? delta) {
        if(!delta.HasValue) return Brushes.White;
        double amount=Math.Pow(Math.Min(1,Math.Abs(delta.Value)/10),.25);
        var colors=delta.Value<0 ? new[]{"#91C63E","#D8BB42","#F89542","#FF6960"} : new[]{"#91C63E","#7BC830","#53C72E","#32BE36"};
        return B(colors[Math.Min(3,(int)(amount*4))]);
    }
    static void Metric(Canvas plate,int left,string title,string value,Brush ink) {
        var box=Box(65,53,B(Black),4);
        box.BorderBrush=B(Blue); box.BorderThickness=new Thickness(1);
        Put(plate,box,left,0);
        var tab=Box(65,19,B(Blue),0);
        tab.CornerRadius=new CornerRadius(4,4,0,0);
        tab.Child=Text(title,63,18,11,Brushes.White);
        Put(plate,tab,left,0);
        Put(plate,Text(value,61,33,17.5,ink,true),left+2,19);
    }
    static void StatsPlate(Canvas plate,DisplayRow row) {
        if(row.Local) {
            var local=Box(212,53,B("#F0101929"),6);
            local.BorderBrush=B(row.Accent); local.BorderThickness=new Thickness(1);
            Put(plate,local,0,0);
            Put(plate,Text(row.Copy?"复制牌  ·  本地规则":"本地规则  ·  无可靠统计",204,20,12,B("#CCD5E4")),4,3);
            Put(plate,Text(row.Tip,204,27,18,B(row.Accent)),4,22);
            return;
        }
        Metric(plate,0,"起手胜率",row.Win,Impact(row.Impact));
        Metric(plate,147,"留牌率",row.Keep,Brushes.White);
        var rank=Box(66,53,RankBrush(row),4);
        rank.BorderBrush=B("#50000000"); rank.BorderThickness=new Thickness(1);
        Put(plate,rank,73,0);
        Put(plate,Text(row.Supplement?"同职业参考":"起手排名",64,18,10,Brushes.White),74,2);
        Put(plate,Text(row.Rank>0?"#"+row.Rank:"?",62,32,25,Brushes.White,true),75,18);
    }
    static void Gauge(Canvas plate,DisplayRow row,double y) {
        if(row.Local) {
            var hint=Box(212,20,B("#F0101929"),4);
            hint.Child=Text((row.Copy?"复制牌 · ":"")+"本地规则  ·  "+row.Tip,208,19,12,B(row.Accent));
            Put(plate,hint,0,y); return;
        }
        bool valid=row.Tip=="建议留" || row.Tip=="建议换" || row.Tip=="看搭配";
        var spectrum=new LinearGradientBrush { StartPoint=new Point(0,.5),EndPoint=new Point(1,.5) };
        spectrum.GradientStops.Add(new GradientStop(C("#B71414"),0));
        spectrum.GradientStops.Add(new GradientStop(C("#CFB017"),.5));
        spectrum.GradientStops.Add(new GradientStop(C("#237723"),1));
        var bar=Box(212,20,valid?(Brush)spectrum:B("#ADADAD"),4);
        bar.BorderBrush=Brushes.Black; bar.BorderThickness=new Thickness(1);
        Put(plate,bar,0,y);
        if(!valid) { Put(plate,Text(row.Tip,210,19,12,Brushes.Black),1,y); return; }
        Put(plate,Text("替换",34,19,12,Brushes.Black),3,y);
        Put(plate,Text("保留",34,19,12,Brushes.Black),175,y);
        // The public data has no hand-conditioned confidence. Show the local decision with a neutral centre.
        double keep=row.Kept.GetValueOrDefault(50)/100;
        double x=row.Tip=="看搭配"?106:Math.Round(40+132*keep);
        Put(plate,new Rectangle { Width=4,Height=19,Fill=B("#60000000") },x-2,y+1);
        Put(plate,new Rectangle { Width=2,Height=21,Fill=Brushes.White },x-1,y-1);
        var marker=new Polygon { Points=new PointCollection {new Point(0,0),new Point(11,0),new Point(5.5,8)},
            Fill=Brushes.White, Stroke=Brushes.Black, StrokeThickness=1, StrokeLineJoin=PenLineJoin.Round };
        Put(plate,marker,x-5.5,y-5);
    }
    public static Canvas Card(DisplayRow row,HudStyle style) {
        var plate=new Canvas { Width=212, Height=style==HudStyle.Combined?82:style==HudStyle.Classic?53:22, Effect=Shadow() };
        if(style!=HudStyle.Gauge) StatsPlate(plate,row);
        if(style!=HudStyle.Classic && !(row.Local && style==HudStyle.Combined)) Gauge(plate,row,style==HudStyle.Gauge?0:62);
        if(row.Local && style==HudStyle.Combined) {
            var name=Box(212,22,B("#ED172438"),4);
            name.Child=Text(row.Card,204,21,13,Brushes.White);
            Put(plate,name,0,60);
        }
        return plate;
    }
    public static Border Caption(string text) {
        var grid=new DockPanel();
        var mark=Box(26,26,B(Blue),0);
        mark.CornerRadius=new CornerRadius(4,0,0,4);
        var bars=new Canvas { Width=16, Height=16 };
        for(int i=0;i<3;i++) Put(bars,new Rectangle { Width=3, Height=5+4*i, Fill=Brushes.White, RadiusX=.5, RadiusY=.5 },1+i*5,10-i*4);
        mark.Child=bars; grid.Children.Add(mark);
        grid.Children.Add(new TextBlock { Text=text, Foreground=Brushes.White, FontFamily=Chinese, FontSize=13,
            VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(8,0,9,1), TextTrimming=TextTrimming.CharacterEllipsis });
        return new Border { Background=B(Black), BorderBrush=B(Blue), BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(5), Child=grid, MaxWidth=490 };
    }
    public static string CachedFile(string id) { return CardArt.Cached(id,true); }
    public static FrameworkElement PreviewCard(DisplayRow row) {
        string path=CachedFile(row.Id);
        if(path!=null) {
            try {
                var bitmap=new BitmapImage();
                using(var f=Tracker.Shared(path)) {
                    bitmap.BeginInit(); bitmap.CacheOption=BitmapCacheOption.OnLoad; bitmap.StreamSource=f; bitmap.EndInit();
                }
                bitmap.Freeze();
                var image=new Image { Source=bitmap, Width=248,Height=373,Stretch=Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                return image;
            } catch(Exception) { /* The tracker may still be writing a thumbnail. */ }
        }
        var label=Box(212,44,B("#EE141617"),5);
        label.Child=Text(row.Card,202,42,16,Brushes.White);
        var preview=new Grid {Width=248,Height=373};
        label.VerticalAlignment=VerticalAlignment.Center; preview.Children.Add(label);
        var imageFallback=new Image {Stretch=Stretch.Uniform};
        preview.Children.Add(imageFallback); CardArt.Fill(imageFallback,row.Id,true,label);
        return preview;
    }
}
}
