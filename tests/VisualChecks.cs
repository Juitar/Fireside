using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Mulligan;

internal static class VisualChecks {
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetStyle(IntPtr h,int index);
    internal static void Save(FrameworkElement view,int width,int height,string path) {
        view.Measure(new Size(width,height)); view.Arrange(new Rect(0,0,width,height)); view.UpdateLayout();
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        image.Render(view);
        var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
        using(var stream=File.Create(path)) png.Save(stream);
    }
    internal static void Render(Tracker tracker,Deck deck,Entry entry,Stats stats,Hand hand) {
        var cards=hand.Ids.Select(id=>new DisplayRow(tracker.Name(id),stats.Get(id),stats,deck)).ToArray();
        foreach(HudStyle mode in Enum.GetValues(typeof(HudStyle))) {
            var layout=Overlay.Layout(cards,mode,100);
            Save(layout,(int)layout.Width,(int)layout.Height,".work/overlay-"+mode+".png");
        }
        var pics=deck.Ids.Where(x=>Hud.CachedFile(x)!=null && stats.Get(x)!=null).Select(x=>new DisplayRow(tracker.Name(x),stats.Get(x),stats,deck)).OrderByDescending(x=>x.Kept).ToList();
        if(pics.Count>=4) {
            var samples=Overlay.Samples(pics.ToArray(),4);
            for(int count=3;count<=4;count++) {
                var view=Overlay.Layout(samples.Take(count).ToArray(),HudStyle.Combined,100,true);
                var preview=new Border { Background=new LinearGradientBrush(Color.FromRgb(26,40,53),Color.FromRgb(10,15,23),90), Padding=new Thickness(24,20,24,14),Child=view };
                Save(preview,(int)view.Width+48,(int)view.Height+34,".work/preview-"+count+".png");
            }
        }
    }
    internal static void Smoke() {
        var app=new Application();
        var ctrl=new Controller(Path.GetFullPath(".work"));
        var w=ctrl.Window;
        w.WindowStartupLocation=WindowStartupLocation.Manual; w.Left=-25000; w.Top=-25000;
        w.ShowInTaskbar=false; w.ShowActivated=false;
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(200)};
        var start=DateTime.UtcNow; bool pass=false, switched=false;
        timer.Tick+=delegate {
            var rows=(ListView)w.FindName("Rows");
            string label=((TextBlock)w.FindName("Heading")).Text;
            if((DateTime.UtcNow-start).TotalSeconds>15) {
                Console.WriteLine("ERROR "+label+" "+((TextBlock)w.FindName("Empty")).Text);
                timer.Stop(); w.Close(); return;
            }
            if(rows.Items.Count==0) return;
            if(!switched) {
                Console.WriteLine("UI loaded "+label+" "+rows.Items.Count);
                switched=true; var cb=(ComboBox)w.FindName("Opponent"); cb.SelectedValue="PRIEST"; Console.WriteLine("Combo "+cb.SelectedIndex+" | "+cb.SelectedValue+" | "+cb.SelectedItem+" | "+((TextBlock)w.FindName("Heading")).Text); return;
            }
            if(!label.StartsWith("对牧师")) return;
            var root=(Grid)w.Content;
            root.Background=w.Background;
            int width=(int)root.ActualWidth+52, height=(int)root.ActualHeight+38;
            var picture=new System.Windows.Shapes.Rectangle { Width=width, Height=height, Fill=new VisualBrush(root){ Stretch=Stretch.Fill } };
            var bg=new Border { Background=w.Background, Padding=new Thickness(26,22,26,16), Child=picture };
            picture.Width=width-52; picture.Height=height-38; Save(bg,width,height,".work/panel.png");
            var preview=new Overlay();
            int style=0,checks=0; pass=true;
            foreach(HudStyle mode in Enum.GetValues(typeof(HudStyle))) {
                foreach(int count in new[]{3,4}) {
                    var items=Overlay.Samples(rows.Items.Cast<DisplayRow>().ToArray(),count);
                    var panel=Overlay.Layout(items,mode,100);
                    var delta=Canvas.GetLeft(panel.Children[1])-Canvas.GetLeft(panel.Children[0]);
                    if(delta!=(count==3?340:255)) throw new Exception("Unexpected HUD spacing");
                    foreach(int clientHeight in new[]{720,1080,1440}) {
                        preview.Populate(items,"测试",100,mode,false);
                        preview.Place(new Rect(-24000,-24000,clientHeight*16/9,clientHeight),0);
                        style=GetStyle(new WindowInteropHelper(preview).Handle,-20);
                        pass=pass && (style&0x08080020)==0x08080020 && preview.IsVisible
                            && Math.Abs(preview.Width-panel.Width*clientHeight/1080)<1
                            && Math.Abs(preview.Left+preview.Width/2+24000-clientHeight*8/9-3.0*clientHeight/1080)<1;
                        checks++;
                    }
                    preview.Hide(); pass=pass && !preview.IsVisible;
                }
            }
            preview.Close();
            Console.WriteLine("HUD layouts checked "+checks);
            Console.WriteLine("UI selected "+label+" "+((TextBlock)w.FindName("Sample")).Text+" overlay flags "+style.ToString("X"));
            timer.Stop(); w.Close();
        };
        timer.Start(); app.Run(w);
        if(!pass) throw new Exception("UI smoke failed");
    }
}
