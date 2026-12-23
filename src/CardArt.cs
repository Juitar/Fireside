using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mulligan {
// Called on the WPF dispatcher. Only decoding and network I/O for missing artwork run in the background.
internal static class CardArt {
    const string Base="https://art.hearthstonejson.com/v1/";
    static readonly string hdt=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"HearthstoneDeckTracker","Images");
    static readonly Dictionary<string,BitmapSource> images=new Dictionary<string,BitmapSource>();
    static readonly Dictionary<string,Task<BitmapSource>> pending=new Dictionary<string,Task<BitmapSource>>();
    static readonly Dictionary<string,DateTime> failed=new Dictionary<string,DateTime>();
    static readonly SemaphoreSlim slots=new SemaphoreSlim(4);
    static string root;
    internal static bool AllowDownloads=true;
    public static void Enable(string home) { root=Path.Combine(home,"art"); }
    static string Key(string id,bool full) { return id+(full?".png":".jpg"); }
    static bool Valid(string id) { return id!=null && Regex.IsMatch(id,@"^[a-zA-Z0-9_]{1,80}$"); }
    public static string Cached(string id,bool full) {
        if(!Valid(id)) return null;
        string key=Key(id,full);
        if(root!=null && File.Exists(Path.Combine(root,key))) return Path.Combine(root,key);
        string path=Path.Combine(hdt,full?"CardImages":"CardTiles",key);
        return File.Exists(path)?path:null;
    }
    static BitmapSource Decode(Stream stream,bool full) {
        var image=new BitmapImage();
        image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad; image.StreamSource=stream;
        image.DecodePixelWidth=256;
        image.EndInit(); image.Freeze();
        if(image.PixelHeight<(full?250:20) || image.PixelHeight>(full?800:160)) throw new InvalidDataException();
        return image;
    }
    static BitmapSource Download(bool full,string key) {
        string url=Base+(full?"render/latest/zhCN/256x/":"tiles/")+key;
        var request=(HttpWebRequest)WebRequest.Create(url);
        request.Timeout=5500; request.ReadWriteTimeout=5500; request.UserAgent="Fireside/1.0";
        using(var response=request.GetResponse())
        using(var input=response.GetResponseStream())
        using(var stream=new MemoryStream()) {
            byte[] buffer=new byte[16384]; int n;
            while((n=input.Read(buffer,0,buffer.Length))>0) {
                if(stream.Length+n>2000000) throw new InvalidDataException();
                stream.Write(buffer,0,n);
            }
            stream.Position=0;
            var image=Decode(stream,full);
            try {
                Directory.CreateDirectory(root);
                File.WriteAllBytes(Path.Combine(root,key),stream.ToArray());
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
            return image;
        }
    }
    static async Task<BitmapSource> Fetch(bool full,string key) {
        await slots.WaitAsync();
        try { return AllowDownloads?await Task.Run(()=>Download(full,key)):null; }
        catch(Exception) { return null; }
        finally { slots.Release(); }
    }
    static void Remember(string key,BitmapSource source) {
        if(images.Count>=320) images.Clear();
        images[key]=source;
    }
    internal static async Task<BitmapSource> Read(string id,bool full) {
        if(!Valid(id)) return null;
        string key=Key(id,full);
        BitmapSource image;
        if(images.TryGetValue(key,out image)) return image;
        DateTime until;
        if(failed.TryGetValue(key,out until) && until>DateTime.UtcNow) return null;
        string path=Cached(id,full);
        if(path!=null) {
            try {
                using(var file=Tracker.Shared(path)) image=Decode(file,full);
                Remember(key,image); return image;
            } catch(Exception) { /* A partially written cache entry must not break the HUD. */ }
        }
        if(root==null || !AllowDownloads) return null;
        Task<BitmapSource> task;
        if(!pending.TryGetValue(key,out task)) pending[key]=task=Fetch(full,key);
        image=await task;
        pending.Remove(key);
        if(image==null) failed[key]=DateTime.UtcNow.AddMinutes(5);
        else Remember(key,image);
        return image;
    }
    internal static async void Fill(Image target,string id,bool full=false,FrameworkElement fallback=null) {
        var image=await Read(id,full);
        if(image==null) return;
        target.Source=image;
        if(fallback!=null) fallback.Visibility=Visibility.Collapsed;
    }
    public static Image Tile(string id) {
        var image=new Image {Stretch=Stretch.UniformToFill,ClipToBounds=true};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        Fill(image,id); return image;
    }
    public static FrameworkElement Detail(Tracker tracker,string id) {
        var grid=new Grid {Width=264};
        var fallback=new StackPanel();
        var tile=Tile(id); tile.Height=60; fallback.Children.Add(tile);
        string effect;
        tracker.Effects.TryGetValue(id,out effect);
        int cost=tracker.Cost(id);
        fallback.Children.Add(new TextBlock {Text=(cost<0?"":cost+" 费   ")+tracker.Name(id),Foreground=Brushes.Wheat,FontSize=17,
            FontWeight=FontWeights.Bold,Margin=new Thickness(14,12,14,7),TextWrapping=TextWrapping.Wrap});
        if(!string.IsNullOrEmpty(effect)) fallback.Children.Add(new TextBlock {Text=effect,Foreground=Brushes.White,
            Margin=new Thickness(14,0,14,14),FontSize=15,TextWrapping=TextWrapping.Wrap});
        var box=new Border {Child=fallback,Background=new SolidColorBrush(Color.FromRgb(18,26,39)),CornerRadius=new CornerRadius(9),
            BorderThickness=new Thickness(1),BorderBrush=Brushes.Tan,VerticalAlignment=VerticalAlignment.Center};
        grid.Children.Add(box);
        var card=new Image {Stretch=Stretch.Uniform,Width=264,MaxHeight=405};
        grid.Children.Add(card);
        grid.Loaded+=delegate { if(card.Source==null) Fill(card,id,true,box); };
        return grid;
    }
}
}
