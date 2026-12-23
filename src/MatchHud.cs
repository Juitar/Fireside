using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Mulligan {
internal sealed class MatchHud {
    readonly PassThroughWindow left=new PassThroughWindow(),right=new PassThroughWindow(),top=new PassThroughWindow(),detail=new PassThroughWindow();
    readonly Tracker tracker;
    readonly DispatcherTimer hover=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(65)};
    MatchState last;
    int revision=-1;
    Deck lastDeck;
    bool demo;
    Rect bounds;
    string hovered;
    public MatchHud(Tracker tracker) {
        this.tracker=tracker;
        hover.Tick+=delegate { CheckPointer(); };
    }
    public void Close() { hover.Stop(); left.Close(); right.Close(); top.Close(); detail.Close(); }
    public void Hide() { hover.Stop(); left.Hide(); right.Hide(); top.Hide(); ClearDetail(); }
    void ClearDetail() { hovered=null; if(detail.IsVisible) detail.Hide(); }
    const string Gold="#FFDA89",Teal="#83ECD9",Muted="#A7B8CF",White="#FFF9ED";
    static Color ColorOf(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
    static Brush Ink(string hex) { return new SolidColorBrush(ColorOf(hex)); }
    static Brush Blend(string a,string b,double angle=90) { return new LinearGradientBrush(ColorOf(a),ColorOf(b),angle); }
    static TextBlock Label(string text,double size,string color,bool bold=false) {
        return new TextBlock {Text=text,FontSize=size,Foreground=Ink(color),FontWeight=bold?FontWeights.Bold:FontWeights.Normal,
            FontFamily=new FontFamily("Microsoft YaHei UI"),VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static TextBlock Number(string text,double size,string color) {
        var t=Label(text,size,color,true); t.TextAlignment=TextAlignment.Center;
        t.FontFamily=new FontFamily("Cambria, Microsoft YaHei UI");
        t.Effect=new DropShadowEffect {ShadowDepth=1,BlurRadius=2,Opacity=1,Color=Colors.Black};
        return t;
    }
    // Optional artwork already installed with HDT. All layout, numbers and
    // tracking remain available when the tracker runs on a clean machine.
    static readonly System.Collections.Generic.Dictionary<string,ImageSource> textures=new System.Collections.Generic.Dictionary<string,ImageSource>();
    static ImageSource Texture(string name,bool overlay=false) {
        ImageSource cached;
        if(textures.TryGetValue(name,out cached)) return cached;
        string root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string path=System.IO.Path.Combine(root,"HearthstoneDeckTracker","current","Images","Themes",overlay?"Overlay":"Bars","classic",name+".png");
        try {
            if(System.IO.File.Exists(path)) using(var file=Tracker.Shared(path)) {
                var img=BitmapFrame.Create(file,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                img.Freeze(); cached=img;
            }
        } catch(Exception) { cached=null; }
        textures[name]=cached; return cached;
    }
    static Image Picture(ImageSource source,double w,double h) {
        var image=new Image {Source=source,Width=w,Height=h,Stretch=Stretch.Fill};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality); return image;
    }
    static LinearGradientBrush Metal(params string[] colors) {
        var brush=new LinearGradientBrush { StartPoint=new Point(0,0),EndPoint=new Point(0,1) };
        for(int i=0;i<colors.Length;i++) brush.GradientStops.Add(new GradientStop(ColorOf(colors[i]),(double)i/(colors.Length-1)));
        brush.Freeze();return brush;
    }
    static readonly Brush brass=Metal("#FFE7A0","#BE843E","#6E4220","#B78042","#EAC279","#644127");
    static readonly Brush leather=Metal("#7A482A","#4F2D1B","#301B13","#1D110E");
    static Border Shell(StackPanel list) {
        return new Border {Background=Ink("#F51D110B"),CornerRadius=new CornerRadius(7),
            BorderBrush=brass,BorderThickness=new Thickness(2),Child=list,Padding=new Thickness(2)};
    }
    static StackPanel Header(string heading,int count,string artId) {
        var list=new StackPanel {Width=262};
        var row=new Grid {Height=45,Background=leather,ClipToBounds=true};
        if(!string.IsNullOrEmpty(artId)) {
            var tile=CardArt.Tile(artId); tile.Width=175; tile.Height=45;
            tile.HorizontalAlignment=HorizontalAlignment.Left;tile.Margin=new Thickness(-64,0,0,0);
            var mask=new LinearGradientBrush {StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            mask.GradientStops.Add(new GradientStop(Colors.White,.65));
            mask.GradientStops.Add(new GradientStop(Colors.Transparent,.96));
            tile.OpacityMask=mask;
            row.Children.Add(tile);
        }
        var title=Label(heading,17.5,"#FFF0C0",true);
        title.Effect=new DropShadowEffect {ShadowDepth=2,BlurRadius=3,Opacity=1,Color=Colors.Black};
        row.Children.Add(new Viewbox {Child=title,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(artId==null?12:72,2,52,2),MaxWidth=artId==null?194:138});
        var number=Number(count.ToString(),23,"#FFDF87");
        row.Children.Add(new Border {Child=number,Background=Metal("#170F0B","#473023"),BorderBrush=brass,BorderThickness=new Thickness(1.5),
            Width=41,Height=33,CornerRadius=new CornerRadius(8),HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,0,5,0)});
        list.Children.Add(new Border {Child=row,BorderBrush=brass,BorderThickness=new Thickness(0,1,0,2),Margin=new Thickness(0,0,0,1)});
        return list;
    }
    static void Item(StackPanel list,Tracker index,string id,string name,int count,string accent,int enemy=0,string hint=null,string badge=null) {
        list.Children.Add(CardBar(index,id,name,count>0?count.ToString():"",accent,enemy,hint,badge));
    }
    // The Classic atlas is 217 x 34. Keep both ends at native scale so the
    // socket and count plate cannot drift when a table column is resized.
    static FrameworkElement FrameStrip(ImageSource frame) {
        var strip=new Grid {Height=34,SnapsToDevicePixels=true,IsHitTestVisible=false};
        int width=(int)frame.Width;
        var bitmap=frame as BitmapSource;
        if(bitmap!=null) width=bitmap.PixelWidth;
        if(width!=217 || bitmap==null || bitmap.PixelHeight!=34) return Picture(frame,217,34);
        int[] left={0,49,183}, widths={49,134,34};
        for(int i=0;i<3;i++) {
            strip.ColumnDefinitions.Add(new ColumnDefinition {Width=i==1?new GridLength(1,GridUnitType.Star):new GridLength(widths[i])});
            var slice=new ImageBrush(frame) {ViewboxUnits=BrushMappingMode.RelativeToBoundingBox,
                Viewbox=new Rect(left[i]/217.0,0,widths[i]/217.0,1),Stretch=Stretch.Fill};
            slice.Freeze();
            var piece=new Border {Background=slice};
            Grid.SetColumn(piece,i);strip.Children.Add(piece);
        }
        return strip;
    }
    internal static Grid CardBar(Tracker index,string id,string name,string count,string accent=Gold,int enemy=0,string hint=null,string badge=null) {
        bool known=!string.IsNullOrEmpty(id);
        string rarity=null;
        if(known) index.Rarities.TryGetValue(id,out rarity);
        string variant=rarity=="LEGENDARY"?"_legendary":rarity=="EPIC"?"_epic":rarity=="RARE"?"_rare":"_common";
        string tint=rarity=="LEGENDARY"?"#FFCF69":rarity=="EPIC"?"#E8B7FF":rarity=="RARE"?"#A5DBFF":White;
        var row=new Grid {Height=34,MinWidth=185,SnapsToDevicePixels=true,Background=known?Metal("#61452D","#392719","#261910","#412A18"):Metal("#35291C","#201810"),Tag=id,ClipToBounds=true};
        row.ToolTip=enemy>0?"剩余 "+count+" 张中，"+enemy+" 张复制自对手":hint;
        if(row.ToolTip!=null) ToolTipService.SetIsEnabled(row,false);
        var frame=Texture("frame"+variant);
        if(known) {
            var art=CardArt.Tile(id);
            art.HorizontalAlignment=HorizontalAlignment.Right;art.Width=164;art.Height=30;art.Margin=new Thickness(0,0,16,0);
            var fade=new LinearGradientBrush {StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            fade.GradientStops.Add(new GradientStop(Colors.Transparent,.22));
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(78,0,0,0),.40));
            fade.GradientStops.Add(new GradientStop(Colors.Black,.62));
            art.OpacityMask=fade; row.Children.Add(art);
            if(frame!=null) row.Children.Add(FrameStrip(frame));
            else row.Children.Add(new Border {BorderBrush=Ink(tint),Opacity=.4,BorderThickness=new Thickness(1,1,1,0)});
            row.Children.Add(ManaCrystal.Socket(index,index.Cost(id),frame==null?null:Texture("gem")));
        }
        var title=Label(name,15.5,known?White:"#D0BA98",true);
        title.Effect=new DropShadowEffect {Color=Colors.Black,Opacity=1,ShadowDepth=1.5,BlurRadius=3};
        row.Children.Add(new Viewbox {Child=title,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(known?40:12,1,badge!=null || enemy>0?69:48,1),MaxWidth=known?147:180});
        if(enemy>0 || badge!=null) {
            var source=Label(badge??(enemy.ToString()==count?"敌":"敌"+enemy),11.5,badge=="霍格"?"#FFE3AD":"#CAFFF5",true); source.TextAlignment=TextAlignment.Center;
            row.Children.Add(new Border {Child=source,Background=Ink(badge=="霍格"?"#F5573218":"#F51C4643"),BorderBrush=Ink("#C7A36D"),BorderThickness=new Thickness(1),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Height=21,MinWidth=21,Padding=new Thickness(3,0,3,0),
                CornerRadius=new CornerRadius(4),Margin=new Thickness(0,0,31,0)});
        }
        if(!string.IsNullOrEmpty(count)) {
            var box=Texture("countbox"+variant);
            var amount=Number(count,count.Length>2?11:count.Length==2?15:18,known?tint:accent);
            if(box!=null && known) {
                var bg=Picture(box,34,34);bg.HorizontalAlignment=HorizontalAlignment.Right;
                row.Children.Add(bg);
            } else row.Children.Add(new Border {HorizontalAlignment=HorizontalAlignment.Right,Width=28,Background=Ink("#EE261910"),
                BorderThickness=new Thickness(1,0,0,0),BorderBrush=Ink("#865A32")});
            amount.Width=23;amount.Margin=new Thickness(0,0,2,0);amount.HorizontalAlignment=HorizontalAlignment.Right;row.Children.Add(amount);
        }
        row.Children.Add(new Border {BorderThickness=new Thickness(0,0,0,1),BorderBrush=Ink("#A0080403")});
        return row;
    }
    static void Footer(StackPanel list,string text,string accent) {
        var t=Label(text,13,accent,true); t.TextAlignment=TextAlignment.Center;
        list.Children.Add(new Border {Child=t,Height=32,Background=leather,BorderBrush=brass,BorderThickness=new Thickness(0,1,0,0)});
    }
    internal static Border Library(MatchView view,Tracker index) {
        var list=Header(view.Name,view.Remaining,view.PlayerArt);
        foreach(var pair in view.Cards.OrderBy(x=>index.Cost(x.Key)).ThenBy(x=>index.Name(x.Key))) {
            int enemy;view.EnemyCopies.TryGetValue(pair.Key,out enemy);
            Item(list,index,pair.Key,index.Name(pair.Key),pair.Value,Gold,enemy);
        }
        if(view.Unknown>0) Item(list,index,null,"未揭示的牌",view.Unknown,Muted);
        if(view.Remaining==0) Item(list,index,null,"牌库已空",0,Muted);
        else {
            var frame=Texture("player-chance-frame",true);
            if(frame==null) Footer(list,"下抽   1 张  "+view.Chance(1)+"     /     2 张  "+view.Chance(2),Gold);
            else {
                var panel=new Grid {Height=43};
                panel.Children.Add(Picture(frame,262,43));
                for(int i=0;i<2;i++) {
                    var value=Number(view.Chance(i+1),16,Gold);
                    value.HorizontalAlignment=HorizontalAlignment.Left;value.Width=67;
                    value.Margin=new Thickness(83+i*88,2,0,0);panel.Children.Add(value);
                }
                list.Children.Add(panel);
            }
        }
        return Shell(list);
    }
    internal static Border History(MatchView view,Tracker index) {
        var list=Header(Classes.Label(view.Opponent)+" · 已打出",view.Plays.Length,view.OpponentArt);
        // Core and legacy printings of the same played card share a row.
        // Keep the original IDs in the event history and deck matching.
        var groups=view.Plays.GroupBy(id=>id.StartsWith("CORE_",StringComparison.Ordinal) &&
            index.Name(id.Substring(5))==index.Name(id)?id.Substring(5):id).ToArray();
        var clues=view.Clues.Concat(view.Revealed).GroupBy(x=>x)
            .OrderByDescending(g=>view.Hogger.Contains(g.Key)).ThenBy(g=>index.Cost(g.Key)).ToList();
        int playedLimit=Math.Min(24,Math.Max(10,27-clues.Count));
        foreach(var group in groups.Take(playedLimit))
            Item(list,index,group.First(),group.Key==""?"尚未揭示":index.Name(group.First()),group.Count(),Teal);
        if(groups.Length==0) Item(list,index,null,"等待对手出牌",0,Muted);
        if(groups.Length>playedLimit) Item(list,index,null,"更早的牌种",groups.Length-playedLimit,Muted);
        if(view.Clues.Length+view.Revealed.Length>0) {
            int limit=27-Math.Min(groups.Length,playedLimit);
            Footer(list,"牌库线索  "+(view.Clues.Length+view.Revealed.Length)+" 张    ·    复制确认 "+view.Clues.Length+" 张",Teal);
            foreach(var group in clues.Take(limit)) {
                bool hogger=view.Hogger.Contains(group.Key),copied=view.Clues.Contains(group.Key);
                string note=hogger?"霍格的复制来源可追溯到对手牌库":copied?"由复制来源确认，未计为对手出牌":"对手已展示的原牌，尚未打出";
                Item(list,index,group.Key,index.Name(group.Key),group.Count(),Gold,0,note,hogger?"霍格":copied?"复制":null);
            }
            if(clues.Count>limit) Item(list,index,null,"其余线索",clues.Count-limit,Muted);
        }
        Footer(list,"第 "+view.Round+" 回合    /    对手手牌 "+view.Hand.Length+" 张",Gold);
        return Shell(list);
    }

    // Opponent cards are fanned around a point just left of the board centre.
    // Use height-based board units so ultrawide side gutters never stretch the hand.
    internal static Point Anchor(int count,int slot) {
        double[] spans={0,0,81,177,198,211,220,226,232,236,236};
        double half=(count-1)*.5;
        double pitch=count==1?0:spans[count]/(count-1);
        double dx=(slot-1-half)*pitch;
        double peak=count%2==0 && count>=4?25:count>=3?9:0;
        double drop=count<3?0:(count==3?.00145:count==4?.00176:.00206)*(dx-peak)*(dx-peak);
        return new Point((dx-32)*1080/768,Math.Max(20,(48-drop)*1080/768+4));
    }
    static FrameworkElement Marker(HandSlot slot) {
        var g=new Grid {Width=36,Height=54};
        string edge=slot.Origin==HandOrigin.Kept?"#72F4BC":slot.Origin==HandOrigin.Replaced?"#85BEFF":
            slot.Origin==HandOrigin.Coin?Gold:slot.Origin==HandOrigin.Returned?"#F39B8F":slot.Origin==HandOrigin.Created?"#D7ACFF":"#DBD5C7";
        var medallion=new Grid {Height=34,Width=34,VerticalAlignment=VerticalAlignment.Top};
        medallion.Children.Add(new Ellipse {Fill=brass,Stroke=Ink("#ED150E08"),StrokeThickness=1.5});
        medallion.Children.Add(new Ellipse {Margin=new Thickness(3),Fill=Metal("#76502F","#352015","#1C100A"),Stroke=Ink(edge),StrokeThickness=1.2});
        medallion.Children.Add(Number(slot.Age.ToString(),slot.Age>=10?16:20,White)); g.Children.Add(medallion);
        if(slot.Mark!="") {
            var tag=Label(slot.Mark,12,edge,true); tag.TextAlignment=TextAlignment.Center;
            g.Children.Add(new Border {Background=leather,BorderBrush=brass,BorderThickness=new Thickness(1.2),
                Width=25,Height=20,CornerRadius=new CornerRadius(5),VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,30,0,0),Child=tag});
        }
        g.Effect=new DropShadowEffect {BlurRadius=3,ShadowDepth=1,Opacity=.95};
        return g;
    }
    internal static Canvas Ages(MatchView view,bool preview=false) {
        var canvas=new Canvas {Width=480,Height=120,ClipToBounds=true};
        int count=view.Hand.Length;
        if(count<1 || count>10 || view.Hand.Select(x=>x.Position).Distinct().Count()!=count ||
            view.Hand.Any(x=>x.Position<1 || x.Position>count)) return canvas;
        foreach(var slot in view.Hand) {
            var point=Anchor(count,slot.Position);
            if(preview) {
                var back=new Border {Width=103,Height=155,CornerRadius=new CornerRadius(10),BorderThickness=new Thickness(3),
                    BorderBrush=Ink("#AD8651"),Background=Blend("#183C65","#0D243C"),RenderTransformOrigin=new Point(.5,1),
                    RenderTransform=new RotateTransform(-point.X/12)};
                back.Child=new Border {Margin=new Thickness(5),CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1),BorderBrush=Ink("#7B9EAA"),
                    Background=Blend("#245578","#17243A",45)};
                Canvas.SetLeft(back,240+point.X-51); Canvas.SetTop(back,point.Y-116); canvas.Children.Add(back);
            }
            var marker=Marker(slot);
            Canvas.SetLeft(marker,240+point.X-18); Canvas.SetTop(marker,point.Y-17);
            Panel.SetZIndex(marker,2); canvas.Children.Add(marker);
        }
        return canvas;
    }
    internal static MatchView Sample() {
        var v=new MatchView {Name="示例 · 宇宙牧",PlayerArt="JAIL_430",OpponentArt="JAIL_384",Clues=new[]{"SCH_259","GDB_142"},Hogger=new[]{"SCH_259","GDB_142"},Remaining=26,Round=5,Opponent="WARRIOR",
            Plays=new[]{"DEEP_010","TSC_908","VAC_528","VAC_528"},
            Hand=new[]{new HandSlot(1,4,HandOrigin.Kept),new HandSlot(2,4,HandOrigin.Replaced),new HandSlot(3,4,HandOrigin.Coin),
                new HandSlot(4,2,HandOrigin.Drawn),new HandSlot(5,1,HandOrigin.Returned),new HandSlot(6,0,HandOrigin.Created)}};
        foreach(var id in new[]{"CFM_603","CORE_EX1_193","EX1_339","REV_246","CORE_CFM_790","REV_253","WW_384","TTN_924","TSC_032","ETC_080","MIS_919","SW_448","TTN_429","JAIL_430","WW_0700"}) v.Cards[id]=1;
        v.Cards["SCH_259"]=2; v.EnemyCopies["SCH_259"]=2;
        v.Cards["GDB_142"]=2; v.EnemyCopies["GDB_142"]=2;
        return v;
    }
    static void Load(PassThroughWindow w,FrameworkElement content) {
        content.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        w.Content=new Viewbox {Child=content};
    }
    static void Place(PassThroughWindow w,Rect r,int side,bool show) {
        if(!show) { if(w.IsVisible) w.Hide(); return; }
        var size=((Viewbox)w.Content).Child.DesiredSize;
        double scale=side==0?r.Height/1080:Math.Min(r.Height/1080,r.Width/1530);
        scale=Math.Min(scale,r.Height*.88/size.Height);
        double width=size.Width*scale,height=size.Height*scale;
        double x=side==0?r.Left+(r.Width-width)/2:side<0?r.Left+9*scale:r.Right-width-9*scale;
        double y=side==0?r.Top:r.Top+(r.Height-height)/2;
        w.Position(x,y,width,height);
    }
    [StructLayout(LayoutKind.Sequential)] struct CursorPoint { public int X,Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out CursorPoint p);
    internal static FrameworkElement Hit(PassThroughWindow window,Point screen) {
        if(!window.IsVisible) return null;
        var list=(StackPanel)((Border)((Viewbox)window.Content).Child).Child;
        if(!list.IsLoaded || PresentationSource.FromVisual(list)==null) return null;
        var p=list.PointFromScreen(screen);
        if(!new Rect(list.RenderSize).Contains(p)) return null;
        foreach(FrameworkElement row in list.Children)
            if(row.Tag is string && !string.IsNullOrEmpty((string)row.Tag) &&
                new Rect(row.TranslatePoint(new Point(),list),row.RenderSize).Contains(p)) return row;
        return null;
    }
    // Overlay HWNDs stay click-through. Observe cursor position without installing hooks.
    void CheckPointer() {
        CursorPoint p;
        if(!GetCursorPos(out p)) { ClearDetail(); return; }
        Inspect(new Point(p.X,p.Y));
    }
    internal void Inspect(Point screen) {
        var row=Hit(left,screen);
        bool onLeft=row!=null;
        if(row==null) row=Hit(right,screen);
        if(row==null) { ClearDetail(); return; }
        string id=(string)row.Tag;
        string hint=row.ToolTip as string;
        string tag=id+"/"+hint;
        if(hovered!=tag) { ClearDetail(); hovered=tag; return; }
        if(!detail.IsVisible) {
            var card=new StackPanel {Width=264};
            card.Children.Add(CardArt.Detail(tracker,id));
            if(hint!=null) Footer(card,hint,Gold);
            detail.Content=new Viewbox {Child=card};
        }
        var owner=onLeft?left:right;
        double scale=Math.Min(bounds.Height/900,bounds.Width/1200);
        double w=264*scale,h=(hint==null?405:437)*scale;
        double x=onLeft?owner.Left+owner.Width+4:owner.Left-w-4;
        double y=owner.Top+row.TranslatePoint(new Point(0,row.ActualHeight/2),owner).Y-h/2;
        detail.Position(x,Math.Max(bounds.Top,Math.Min(bounds.Bottom-h,y)),w,h);
    }
    internal PassThroughWindow DetailWindow { get { return detail; } }
    internal PassThroughWindow LibraryWindow { get { return right; } }
    public void Draw(Rect area,MatchState state,bool preview,bool own,bool opponent,bool ages) {
        if(area.IsEmpty || (!preview && (state==null || !state.Playing || state.Opening==null || !state.Opening.Constructed))) { Hide(); return; }
        bounds=area;
        if(preview!=demo || last!=state || (!preview && (revision!=state.Revision || lastDeck!=state.Selected))) {
            last=state; demo=preview;
            revision=preview?-1:state.Revision; lastDeck=preview?null:state.Selected;
            var view=preview?Sample():state.Snapshot();
            Load(right,Library(view,tracker)); Load(left,History(view,tracker)); Load(top,Ages(view,preview));
        }
        Place(left,area,-1,opponent); Place(right,area,1,own); Place(top,area,0,ages);
        if(own || opponent) hover.Start(); else { hover.Stop(); ClearDetail(); }
    }
}
}
