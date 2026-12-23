using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Linq;

namespace Mulligan {
internal static class Screen {
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X,Y; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref POINT point);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    static IntPtr last;
    static bool game;
    public static Rect GameRect(Window main) {
        var h=GetForegroundWindow();
        if(h==IntPtr.Zero || IsIconic(h)) return Rect.Empty;
        if(last!=h) {
            last=h; game=false;
            uint pid; GetWindowThreadProcessId(h,out pid);
            try { using(var proc=Process.GetProcessById((int)pid)) game=string.Equals(proc.ProcessName,"Hearthstone",StringComparison.OrdinalIgnoreCase); }
            catch(Exception) { return Rect.Empty; }
        }
        if(!game) return Rect.Empty;
        RECT rect; var p=new POINT();
        if(!GetClientRect(h,out rect) || !ClientToScreen(h,ref p) || rect.Right<300 || rect.Bottom<240) return Rect.Empty;
        var m=PresentationSource.FromVisual(main).CompositionTarget.TransformFromDevice;
        return new Rect(m.Transform(new Point(p.X,p.Y)),m.Transform(new Point(p.X+rect.Right,p.Y+rect.Bottom)));
    }
}
internal class DisplayRow {
    public string Card {get;set;}
    internal Tracker Tracker;
    public int DeckCopies;
    public FrameworkElement CardBar {
        get {
            return Tracker==null?null:MatchHud.CardBar(Tracker,Id,Card,DeckCopies>0?DeckCopies.ToString():"",
                "#FFDA89",0,null,Copy?"复制":null);
        }
    }
    public FrameworkElement CardDetail { get { return Tracker==null?null:CardArt.Detail(Tracker,Id); } }
    public string Order {get;set;}
    public double Rate {get {return Kept.GetValueOrDefault();}}
    public string Id;
    public bool Local,Supplement,Copy;
    public string Source { get;set; }
    public string AdviceLabel { get { return Local?"本地 · "+Tip:Supplement?Tip+" · 参考":Tip; } }
    public int Rank,Total;
    public double? Impact,Kept;
    public string Keep {get;set;}
    public string Win {get;set;}
    public string Tip {get;set;}
    public string Accent {get;set;}
    public string LedgerInk { get { return Tip=="建议留"?"#135C42":Tip=="建议换"?"#953624":Tip=="看搭配"?"#825015":"#73543A"; } }
    public DisplayRow(string name,Row row,Stats stats,Deck deck=null) {
        Card=name;
        if(row!=null && stats!=null) {
            Id=row.card_id; Kept=row.keep_percentage;
            Impact=row.opening_hand_winrate-stats.base_winrate;
            if(row.opening_hand_winrate.HasValue && stats.rows!=null) {
                var pool=stats.rows.Where(x=>x.opening_hand_winrate.HasValue && (deck==null || deck.Ids.Contains(x.card_id)));
                Total=pool.Count();
                Rank=1+pool.Count(x=>x.opening_hand_winrate>row.opening_hand_winrate);
            }
        }
        Keep=row==null?"—":Row.Pct(row.keep_percentage);
        Win=row==null?"—":Row.Pct(row.opening_hand_winrate);
        Tip=row==null?"暂无数据":row.Advice(stats);
        Accent=Tip=="建议留"?"#65E1BF":Tip=="建议换"?"#FF978A":Tip=="看搭配"?"#F6CC7E":"#B8C9DD";
    }
}

internal class PassThroughWindow : Window {
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetStyle(IntPtr h,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")] static extern int SetStyle(IntPtr h,int index,int value);
    public PassThroughWindow() {
        WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
        Topmost=true; AllowsTransparency=true; Background=Brushes.Transparent;
        ShowActivated=false; ShowInTaskbar=false; Focusable=false; IsHitTestVisible=false;
        FontFamily=new FontFamily("Microsoft YaHei UI");
        SourceInitialized+=delegate {
            var h=new WindowInteropHelper(this).Handle;
            SetStyle(h,-20,GetStyle(h,-20) | 0x20 | 0x80000 | 0x08000000 | 0x80);
        };
    }
    public void Position(double x,double y,double w,double h) {
        Width=w; Height=h; Left=x; Top=y;
        if(!IsVisible) {
            Show();
            if(SystemParameters.ClientAreaAnimation)
                BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(180)));
        }
    }
}
internal enum HudStyle { Combined, Classic, Gauge }
internal class Overlay : PassThroughWindow {
    Canvas panel;
    HudStyle style;
    readonly PassThroughWindow context=new PassThroughWindow();
    FrameworkElement badge;
    public Overlay() {
        IsVisibleChanged+=delegate { if(!IsVisible && context.IsVisible) context.Hide(); };
        Closed+=delegate { context.Close(); };
    }
    public static double Pitch(int count,double gap) {
        return Math.Max(224,1020.0/count*gap/100.0);
    }
    public static DisplayRow[] Samples(DisplayRow[] all,int count) {
        var available=all.Where(x=>Hud.CachedFile(x.Id)!=null).ToArray();
        if(available.Length<count) available=all;
        var choices=new[]{"看搭配","建议换","建议留"}.Select(t=>available.FirstOrDefault(x=>x.Tip==t)).Where(x=>x!=null);
        return choices.Concat(available).Distinct().Take(count).ToArray();
    }
    public static Canvas Layout(DisplayRow[] rows,HudStyle style,double gap,bool preview=false) {
        double step=Pitch(rows.Length,gap);
        double height=style==HudStyle.Combined?92:style==HudStyle.Classic?63:36;
        double width=Math.Ceiling(step*(rows.Length-1)+260);
        var panel=new Canvas { Width=width, Height=height+(preview?355:0) };
        for(int i=0;i<rows.Length;i++) {
            double x=width/2+step*(i-(rows.Length-1)/2.0);
            if(preview) {
                var art=Hud.PreviewCard(rows[i]);
                Canvas.SetLeft(art,x-art.Width/2); Canvas.SetTop(art,height-23); panel.Children.Add(art);
            }
            var tile=Hud.Card(rows[i],style);
            Canvas.SetLeft(tile,x-106); Canvas.SetTop(tile,style==HudStyle.Gauge?8:4);
            panel.Children.Add(tile);
        }
        return panel;
    }
    public void Populate(DisplayRow[] rows,string subtitle,double gap,HudStyle mode=HudStyle.Combined,bool preview=false) {
        style=mode;
        panel=Layout(rows,mode,gap,preview);
        Content=new Viewbox { Child=panel, Stretch=Stretch.Uniform };
        badge=Hud.Caption(subtitle);
        badge.Measure(new Size(500,44));
        context.Content=new Viewbox { Child=badge, Stretch=Stretch.Uniform };
    }
    public void Place(Rect r,double offset) {
        if(panel==null || r.IsEmpty) { if(IsVisible) Hide(); return; }
        double scale=Math.Min(r.Height/1080,r.Width*.96/panel.Width);
        // Absolute anchor in the game's 1080-high reference frame. Preserve it across aspect ratios.
        double top=(style==HudStyle.Classic?281:style==HudStyle.Gauge?287:229)+offset;
        double w=panel.Width*scale, h=panel.Height*scale;
        double y=Math.Min(r.Bottom-h,Math.Max(r.Top,r.Top+r.Height*top/1080));
        Position(r.Left+(r.Width-w)/2+3*scale,y,w,h);
        double bw=badge.DesiredSize.Width*scale,bh=badge.DesiredSize.Height*scale;
        double bx=Math.Min(r.Right-bw-12*scale,r.Left+r.Width/2+369*scale-bw/2);
        context.Position(bx,r.Bottom-bh-13*scale,bw,bh);
    }
}
}
