using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Web.Script.Serialization;

namespace Mulligan {
internal sealed class Preferences {
    public int Skin {get;set;}
    public int Dim {get;set;}
    public bool Fit {get;set;}
    public bool StartSmall {get;set;}
    public bool OfflineArt {get;set;}
    public bool Custom {get;set;}
    public static Preferences Read(string path) {
        try {
            var p=new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));
            if(p!=null) {
                p.Skin=Math.Max(0,Math.Min(2,p.Skin));p.Dim=Math.Max(0,Math.Min(80,p.Dim));return p;
            }
        } catch(Exception) { }
        return new Preferences();
    }
    public static void Write(string path,byte[] bytes) {
        string tmp=path+".tmp";
        File.WriteAllBytes(tmp,bytes);
        if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
    }
    public static BitmapSource Decode(byte[] data) {
        using(var stream=new MemoryStream(data)) {
            var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            if(!(decoder is PngBitmapDecoder || decoder is JpegBitmapDecoder || decoder is BmpBitmapDecoder)) throw new InvalidDataException();
            var frame=decoder.Frames[0];
            int w=frame.PixelWidth,h=frame.PixelHeight;
            if(w<=0 || h<=0 || (long)w*h>64000000 || w>20000 || h>20000) throw new InvalidDataException();
            stream.Position=0;
            var image=new BitmapImage();
            image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad; image.StreamSource=stream;
            if(w>=h && w>2560) image.DecodePixelWidth=2560;
            else if(h>w && h>2560) image.DecodePixelHeight=2560;
            image.EndInit(); image.Freeze();return image;
        }
    }
    public static byte[] Load(string path) {
        if(new FileInfo(path).Length>25*1024*1024) throw new InvalidDataException();
        return File.ReadAllBytes(path);
    }
}
internal partial class Controller {
    readonly DispatcherTimer saveTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(300)};
    string prefFile,backgroundFile;
    readonly string[] skinNames={"炉边酒馆","冰冠之夜","翡翠梦境"};
    readonly string[] resources={"PanelInk","Inset","Active","Gold","Muted","Line","Leather","Brass","Sun","Paper"};
    readonly string[][] palettes={null,
        new[]{"#F4111C2D","#203247","#305C76","#ACEAFF","#BCCFDF","#516E87","#375777","#182639","#C3F6FF","#50748B","#C4F5FF","#72BFEA","#C6D9E2","#E6F2F4"},
        new[]{"#F411251F","#213C32","#37644B","#C7ECA3","#CFDCC2","#527760","#395F4E","#142C25","#DCEDAD","#638359","#D9EFA6","#88C69D","#C7DAB7","#E9F2CE"}};
    Brush[] defaultPalette;
    Brush originalTable,originalBanner,originalShade;
    BitmapSource wallpaper;
    int skin;
    bool configuring;
    internal bool StartSmall {get {return Get<CheckBox>("StartSmall").IsChecked==true;} }
    bool InSettings {get {return Get<Grid>("SettingsPage").Visibility==Visibility.Visible;} }
    static SolidColorBrush ColorBrush(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
    static Brush Gradient(string a,string b) {return new LinearGradientBrush(ColorBrush(a).Color,ColorBrush(b).Color,90);}
    void ApplyLook() {
        var palette=palettes[skin];
        for(int i=0;i<resources.Length;i++)
            Window.Resources[resources[i]]=palette==null?defaultPalette[i]:i<6?(Brush)ColorBrush(palette[i]):Gradient(palette[6+(i-6)*2],palette[7+(i-6)*2]);
        ApplyWallpaper();
    }
    void ApplyWallpaper() {
        bool custom=wallpaper!=null;
        var fit=Get<RadioButton>("FitImage").IsChecked==true?Stretch.Uniform:Stretch.UniformToFill;
        Brush image=custom?new ImageBrush(wallpaper){Stretch=fit}:originalBanner;
        Get<Grid>("Desk").Background=custom?image:originalTable;
        Get<Border>("Artwork").Background=image;
        Get<Border>("LookPreview").Background=image;
        double dim=Get<Slider>("Dimming").Value/100;
        var tint=skin==1?"#081C37":skin==2?"#08271C":"#120C08";
        var shade=Get<Border>("Shade");
        shade.Background=ColorBrush(tint);shade.Opacity=custom?.32+dim*.63:skin==0?dim:.62+dim*.4;
        var art=Get<Border>("ArtShade");
        art.Background=skin==0 && !custom?originalShade:GradientShade(tint,custom);
        Get<Border>("Artwork").Opacity=1-dim;
        Get<Border>("PreviewShade").Background=ColorBrush(tint);
        Get<Border>("PreviewShade").Opacity=dim+(1-dim)*(skin==0?0:.32);
        Text("DimLabel",((int)(dim*100+.5))+"%");
        Text("LookTitle",skinNames[skin]+(custom?"  ·  自定义背景":"  ·  默认背景"));
        Text("ImageInfo",custom?"已使用本地图片  ·  "+wallpaper.PixelWidth+" × "+wallpaper.PixelHeight+"  ·  原图移走后仍可使用":"支持 PNG、JPG、BMP，最大 25 MB。图片只保存在本机。");
        Get<Button>("ClearImage").IsEnabled=custom;
        Get<RadioButton>("FitImage").IsEnabled=Get<RadioButton>("CoverImage").IsEnabled=custom;
    }
    static Brush GradientShade(string color,bool custom) {
        var c=ColorBrush(color).Color;
        var b=new LinearGradientBrush {StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
        b.GradientStops.Add(new GradientStop(Color.FromArgb(235,c.R,c.G,c.B),0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(182,c.R,c.G,c.B),.4));
        b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(custom?32:78),c.R,c.G,c.B),.85));
        return b;
    }
    internal bool UseWallpaper(string path) {
        try {
            var bytes=Preferences.Load(path);
            var next=Preferences.Decode(bytes);
            Preferences.Write(backgroundFile,bytes);
            wallpaper=next; ApplyWallpaper(); SaveOptions();return true;
        } catch(Exception) {
            Text("SaveState","无法使用该图片。请选择有效的 PNG、JPG 或 BMP，大小不超过 25 MB。");return false;
        }
    }
    void RemoveWallpaper(bool reset) {
        try { if(File.Exists(backgroundFile)) File.Delete(backgroundFile); }
        catch(Exception) {Text("SaveState","无法移除本地背景副本，请检查目录权限。");return;}
        wallpaper=null;
        configuring=true;
        Get<RadioButton>("CoverImage").IsChecked=true;
        if(reset) {skin=0;Get<RadioButton>("Skin0").IsChecked=true;Get<Slider>("Dimming").Value=0;}
        configuring=false;
        ApplyLook();SaveOptions();
    }
    void SetHomeVisible(bool visible) {
        foreach(UIElement child in ((Grid)Window.Content).Children) {
            if(Grid.GetRow(child)==0 || child==Get<Grid>("HistoryPage") || child==Get<Grid>("SettingsPage")) continue;
            child.IsEnabled=visible;
            child.Opacity=visible?1:0;
        }
    }
    void ShowOptions(bool open) {
        if(open && InHistory) ShowHistory(false);
        var page=Get<Grid>("SettingsPage");
        page.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        SetHomeVisible(!open);
        if(open) {page.IsEnabled=true;UpdateFolder();Get<Button>("QuickPreview").IsEnabled=ready && seen==null;}
        else {SaveOptions();Get<Button>("OpenSettings").Focus();}
    }
    void UpdateFolder() {
        Text("GameFolder",native==null?"正在使用 HDT 模式":native.LogDir==null?"等待定位炉石安装目录":Path.GetDirectoryName(native.LogDir));
    }
    void SetupPreferences(string home) {
        Text("AppVersion","Fireside   ·   v"+typeof(Controller).Assembly.GetName().Version.ToString(3));
        configuring=true;
        prefFile=Path.Combine(home,"preferences.json");backgroundFile=Path.Combine(home,"wallpaper.img");
        defaultPalette=resources.Select(k=>(Brush)Window.Resources[k]).ToArray();
        originalTable=Get<Grid>("Desk").Background;originalBanner=Get<Border>("Artwork").Background;
        originalShade=Get<Border>("ArtShade").Background;
        var p=Preferences.Read(prefFile);
        if(p.Custom) {
            try {wallpaper=Preferences.Decode(Preferences.Load(backgroundFile));}
            catch(Exception) {Text("SaveState","自定义图片无法读取，已恢复内置背景。");}
        }
        skin=p.Skin;Get<RadioButton>("Skin"+skin).IsChecked=true;
        Get<CheckBox>("StartSmall").IsChecked=p.StartSmall;
        Get<CheckBox>("OnlineArt").IsChecked=!p.OfflineArt;CardArt.AllowDownloads=!p.OfflineArt;
        Get<RadioButton>(p.Fit && wallpaper!=null?"FitImage":"CoverImage").IsChecked=true;
        Get<Slider>("Dimming").Value=p.Dim;ApplyLook();
        Get<Button>("OpenSettings").Click+=delegate {ShowOptions(!InSettings);};
        Get<Button>("CloseSettings").Click+=delegate {ShowOptions(false);};
        Window.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e) {
            if(InSettings && e.Key==System.Windows.Input.Key.Escape) {ShowOptions(false);e.Handled=true;}
        };
        string[] tabs={"Appearance","Overlay","General"};
        foreach(string tab in tabs) Get<RadioButton>(tab+"Tab").Checked+=delegate {
            foreach(string t in tabs) Get<StackPanel>(t+"Pane").Visibility=t==tab?Visibility.Visible:Visibility.Collapsed;
            Get<ScrollViewer>("PreferencesScroll").ScrollToTop();UpdateFolder();
        };
        for(int i=0;i<3;i++) {
            int index=i;
            Get<RadioButton>("Skin"+i).Checked+=delegate {if(!configuring) {skin=index;ApplyLook();QueueSave();}};
        }
        Get<Button>("ChooseImage").Click+=delegate {
            var dialog=new Microsoft.Win32.OpenFileDialog {Title="选择背景图片",Filter="背景图片|*.png;*.jpg;*.jpeg;*.bmp"};
            if(dialog.ShowDialog(Window)==true) UseWallpaper(dialog.FileName);
        };
        Get<Button>("ClearImage").Click+=delegate {RemoveWallpaper(false);};
        Get<Button>("DefaultLook").Click+=delegate {RemoveWallpaper(true);};
        Get<Button>("RevealData").Click+=delegate {
            try {Process.Start(new ProcessStartInfo(home){UseShellExecute=true});}
            catch(Exception) {Text("SaveState","无法打开数据目录。");}
        };
        foreach(string key in new[]{"FitImage","CoverImage"}) Get<RadioButton>(key).Checked+=delegate {if(!configuring){ApplyWallpaper();QueueSave();}};
        Get<Slider>("Dimming").ValueChanged+=delegate {if(!configuring){ApplyWallpaper();QueueSave();}};
        foreach(string name in new[]{"ShowPlays","ShowAges","ShowLibrary","Enabled","OnlineArt","StartSmall"}) {
            var box=Get<CheckBox>(name);
            RoutedEventHandler change=delegate {CardArt.AllowDownloads=Get<CheckBox>("OnlineArt").IsChecked==true;QueueSave();};
            box.Checked+=change;box.Unchecked+=change;
        }
        foreach(var button in styles.Concat(new[]{Get<RadioButton>("First"),Get<RadioButton>("Second")})) button.Checked+=delegate {QueueSave();};
        height.ValueChanged+=delegate {QueueSave();};gap.ValueChanged+=delegate {QueueSave();};
        saveTimer.Tick+=delegate {SaveOptions();};configuring=false;
    }
    void QueueSave() {
        if(configuring) return;
        saveTimer.Stop();saveTimer.Start();
    }
    void SaveOptions() {
        saveTimer.Stop();
        try {
            var p=new Preferences {Skin=skin,Dim=(int)Get<Slider>("Dimming").Value,Fit=Get<RadioButton>("FitImage").IsChecked==true,
                StartSmall=StartSmall,OfflineArt=Get<CheckBox>("OnlineArt").IsChecked!=true,Custom=wallpaper!=null};
            Preferences.Write(prefFile,System.Text.Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(p)));
            File.WriteAllLines(settings,new[]{((int)height.Value).ToString(),((int)gap.Value).ToString(),enabled.IsChecked==true?"1":"0",StyleIndex.ToString(),HandIndex.ToString(),
                showLibrary.IsChecked==true?"1":"0",showPlays.IsChecked==true?"1":"0",showAges.IsChecked==true?"1":"0"});
            Text("SaveState","已保存到本机");
        } catch(Exception) {Text("SaveState","保存失败，请检查数据目录是否可写。");}
    }
}
}
