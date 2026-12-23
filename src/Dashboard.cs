using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Shapes;

namespace Mulligan {
internal partial class Controller {
    RadioButton[] styles;
    int StyleIndex { get { return Array.FindIndex(styles,x=>x.IsChecked==true); } }
    int HandIndex { get { return Get<RadioButton>("Second").IsChecked==true?1:0; } }
    bool? showingStats;
    readonly DisplayRow[] examples=MakeExamples();

    static DisplayRow[] MakeExamples() {
        var stats=new Stats { games=1000,base_winrate=52 };
        var ids=new[]{"CATA_722","EDR_856","BE_870","TLC_603"};
        var keeps=new[]{84.2,45.7,18.3,72.1};
        var wins=new[]{58.6,52.3,47.8,54.1};
        stats.rows=ids.Select((id,i)=>new Row {card_id=id,keep_percentage=keeps[i],opening_hand_winrate=wins[i]}).ToArray();
        return stats.rows.Select((r,i)=>new DisplayRow("示例牌 "+(i+1),r,stats)).ToArray();
    }
    internal DisplayRow[] PreviewItems() {
        var all=current==null?examples:rows.ItemsSource.Cast<DisplayRow>().ToArray();
        return Overlay.Samples(all,HandIndex==1?4:3);
    }
    void SetupDashboard() {
        WindowChrome.SetWindowChrome(Window,new WindowChrome {CaptionHeight=61,ResizeBorderThickness=new Thickness(6),
            CornerRadius=new CornerRadius(0),GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        WindowChrome.SetIsHitTestVisibleInChrome(Get<StackPanel>("HeaderTools"),true);
        Get<Button>("CloseWindow").Click+=delegate { Window.Close(); };
        Get<Button>("Minimize").Click+=delegate { Window.WindowState=WindowState.Minimized; };
        Get<Button>("Maximize").Click+=delegate {
            Window.WindowState=Window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
        };
        Window.StateChanged+=delegate {
            bool max=Window.WindowState==WindowState.Maximized;
            Get<Button>("Maximize").ToolTip=max?"还原":"最大化";
            Get<Path>("MaxIcon").Data=Geometry.Parse(max?"M0 3 H8 V11 H0 Z M3 3 V0 H11 V8 H8":"M0 0 H10 V10 H0 Z");
            ((Grid)Window.Content).Margin=max?new Thickness(7):new Thickness(0);
        };
        using(var file=typeof(Controller).Assembly.GetManifestResourceStream("Tavern.png")) {
            var bitmap=new BitmapImage();
            bitmap.BeginInit(); bitmap.CacheOption=BitmapCacheOption.OnLoad; bitmap.StreamSource=file; bitmap.EndInit(); bitmap.Freeze();
            Get<Border>("Artwork").Background=new ImageBrush(bitmap) {Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Center};
        }
        Get<Border>("Artwork").SizeChanged+=delegate(object sender,SizeChangedEventArgs e) {
            Get<StackPanel>("BannerContent").MaxWidth=Math.Min(565,Math.Max(300,e.NewSize.Width*.55));
        };
        Get<Button>("QuickPreview").Click+=delegate { TogglePreview(); };
        Get<TextBlock>("Monitor").SetBinding(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=Get<TextBlock>("Monitor")});
        Text("ModeText",native==null?"HDT 模式":"独立模式");
        styles=new[]{"Combined","Classic","Gauge"}.Select(Get<RadioButton>).ToArray();
        for(int i=0;i<styles.Length;i++) {
            Get<Viewbox>(styles[i].Name+"Sample").Child=Hud.Card(examples[0],(HudStyle)i);
            styles[i].Checked+=delegate { dirty=true; };
        }
        foreach(var name in new[]{"First","Second"}) Get<RadioButton>(name).Checked+=delegate { dirty=true; };
        height.ValueChanged+=delegate { UpdatePositionLabels(); };
        gap.ValueChanged+=delegate { UpdatePositionLabels(); dirty=true; };
        UpdatePositionLabels();
    }
    void UpdatePositionLabels() {
        Text("HeightLabel",height.Value.ToString("+0;-0;0")+" px");
        Text("GapLabel",gap.Value.ToString("0")+"%");
    }
    void ArrangeDashboard(bool has,string message) {
        bool showMessage=!has && !string.IsNullOrEmpty(message);
        Get<StackPanel>("ModeLine").Visibility=has || showMessage?Visibility.Collapsed:Visibility.Visible;
        Get<TextBlock>("Empty").Visibility=showMessage?Visibility.Visible:Visibility.Collapsed;
        if(showingStats==has) return;
        showingStats=has;
        Get<Border>("Statistics").Visibility=has?Visibility.Visible:Visibility.Collapsed;
        Get<RowDefinition>("DataRow").Height=has?new GridLength(1,GridUnitType.Star):new GridLength(0);
        Get<RowDefinition>("BannerRow").Height=has?new GridLength(153):new GridLength(1,GridUnitType.Star);
        Get<StackPanel>("BannerContent").Visibility=Visibility.Visible;
        Get<TextBlock>("TitleDeck").FontSize=has?23:32;
        Get<TextBlock>("Details").Margin=new Thickness(0,has?3:8,0,0);
        preview.Margin=new Thickness(0,has?10:22,0,0);
        preview.Padding=has?new Thickness(14,7,14,7):new Thickness(19,11,19,11);
    }
}
}
