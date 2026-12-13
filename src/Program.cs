using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Threading;
using System.Net;
using System.Reflection;

namespace Mulligan {
internal class Program {
    [STAThread] public static void Main() {
        bool first;
        using(var mutex=new Mutex(true,@"Local\Mulligan.HdtCompanion.1",out first)) {
            if(!first) { MessageBox.Show("起手助手已在运行，请从任务栏切回。"); return; }
            try {
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                var app=new Application {ShutdownMode=ShutdownMode.OnMainWindowClose};
                var controller=new Controller();
                app.Run(controller.Window);
            } catch(Exception ex) { MessageBox.Show(ex.GetBaseException().Message,"起手助手"); }
        }
    }
    public static Window ReadWindow() {
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml")) return (Window)XamlReader.Load(s);
    }
}

internal class Controller {
    public readonly Window Window=Program.ReadWindow();
    readonly Tracker tracker=new Tracker();
    readonly LogTail log=new LogTail();
    readonly Overlay overlay=new Overlay();
    readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(220)};
    readonly Repository repo;
    readonly string settings;
    readonly ComboBox opponent,style,handSize;
    readonly Slider height,gap;
    readonly CheckBox enabled;
    readonly Button preview,refresh;
    readonly ListView rows;
    Deck deck;
    Entry entry;
    Stats overall,current;
    Hand seen;
    DateTime expire,previewUntil,nextConfig,nextRefresh;
    string target="any", notice="";
    int generation, request;
    bool loading,ready,previewing,dirty=true;
    long stamp;
    string SelectedClass { get { return opponent.SelectedItem==null ? "any" : ((KeyValuePair<string,string>)opponent.SelectedItem).Key; } }
    T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
    void Text(string name,string value) { Get<TextBlock>(name).Text=value; }
    public Controller(string dataDir=null) {
        string home=dataDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MulliganCompanion");
        repo=new Repository(Path.Combine(home,"cache")); settings=Path.Combine(home,"layout.txt");
        opponent=Get<ComboBox>("Opponent"); enabled=Get<CheckBox>("Enabled");
        preview=Get<Button>("Preview"); refresh=Get<Button>("Refresh"); rows=Get<ListView>("Rows");
        height=Get<Slider>("HeightSlider"); gap=Get<Slider>("GapSlider");
        style=Get<ComboBox>("StyleChoice"); handSize=Get<ComboBox>("PreviewSize");
        style.SelectedIndex=handSize.SelectedIndex=0;
        height.IsSnapToTickEnabled=gap.IsSnapToTickEnabled=true;
        try {
            if(File.Exists(settings)) {
                var vals=File.ReadAllLines(settings);
                enabled.IsChecked=vals[2]=="1";
                if(vals.Length>=5) {
                    height.Value=int.Parse(vals[0]); gap.Value=int.Parse(vals[1]);
                    style.SelectedIndex=Math.Max(0,Math.Min(2,int.Parse(vals[3])));
                    handSize.SelectedIndex=vals[4]=="1"?1:0;
                }
            }
        } catch(Exception) { height.Value=0; gap.Value=100; }
        opponent.ItemsSource=Classes.Labels.ToList(); opponent.SelectedIndex=0;
        opponent.SelectionChanged+=delegate { if(seen==null || DateTime.UtcNow>=expire) Select(SelectedClass,false); };
        preview.Click+=delegate {
            if(current==null) return; previewing=!previewing; previewUntil=DateTime.UtcNow.AddSeconds(10); dirty=true; PaintOverlay();
        };
        refresh.Click+=delegate { Reload(true); };
        Get<Button>("Reset").Click+=delegate { height.Value=0; gap.Value=100; };
        gap.ValueChanged+=delegate { dirty=true; };
        style.SelectionChanged+=delegate { dirty=true; };
        handSize.SelectionChanged+=delegate { dirty=true; };
        preview.IsEnabled=opponent.IsEnabled=false; timer.Tick+=delegate { Tick(); };
        Window.Loaded+=delegate { Reload(false); timer.Start(); };
        Window.Closed+=delegate {
            timer.Stop(); overlay.Close();
            try { File.WriteAllLines(settings,new[]{((int)height.Value).ToString(),((int)gap.Value).ToString(),enabled.IsChecked==true?"1":"0",style.SelectedIndex.ToString(),handSize.SelectedIndex.ToString()}); }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
        };
    }
    async void Reload(bool force) {
        if(loading) return;
        loading=true; refresh.IsEnabled=false; nextRefresh=DateTime.UtcNow.AddHours(6);
        try {
            if(!ready) { await Task.Run(()=>tracker.LoadCards()); ready=true; }
            long now=tracker.Stamp;
            var found=tracker.Current();
            stamp=now;
            if(!force && deck!=null && found!=null && found.Key==deck.Key) return;
            deck=found; entry=null; overall=current=null; generation++; request++; dirty=true;
            notice=""; previewing=false;
            Text("TitleDeck",deck==null?"未选择套牌":deck.Name+"  ·  "+Classes.Label(deck.Class));
            Text("Details",deck==null?"请在 HDT 中选中用于对战的套牌。":"正在匹配 "+deck.Size+" 张卡牌…");
            Render(deck==null?"等待读取 HDT 当前套牌":"正在匹配 HSReplay 套牌…");
            if(deck==null) return;
            Entry[] pool=await Task.Run(()=>repo.Pool(force));
            entry=Entry.Find(pool,deck);
            if(entry==null) {
                Text("Details","公开索引中没有完全相同的牌表");
                Render("暂时没有这套牌的统计。切换 HDT 套牌后将自动重新匹配。");
                return;
            }
            Text("Details",(entry.format=="standard"?"标准":"狂野")+"   ·   "+deck.Size+" / "+deck.Size+" 张匹配   ·   "+entry.RankName+"   ·   近 30 天");
            var picked=entry;
            overall=await Task.Run(()=>repo.Fetch(picked,"any",force));
            Select(seen!=null ? seen.Opponent : SelectedClass,force);
        } catch(Exception ex) {
            if(!ready) { tracker.Dbf.Clear(); tracker.Names.Clear(); }
            stamp=tracker.Stamp; generation++; request++; current=overall=null; entry=null; deck=null; previewing=false; dirty=true;
            nextRefresh=DateTime.UtcNow.AddMinutes(2);
            string reason=ex is WebException?"统计服务暂时无法访问，请稍后刷新。":ex.GetBaseException().Message;
            Text("Details","未能读取数据"); Render(reason);
        } finally { loading=false; refresh.IsEnabled=true; }
    }
    async void Select(string key,bool force) {
        target=key ?? "any"; notice=""; request++; dirty=true;
        if(overall==null || entry==null) return;
        current=overall;
        if(target=="any") { Render(""); return; }
        if(overall.opponent_classes!=null && !overall.opponent_classes.Contains(target)) {
            notice="缺少对局样本"; Render(""); return;
        }
        notice="加载中"; Render("");
        int v=generation, q=request; var chosen=entry; string matchup=target;
        try {
            var exact=await Task.Run(()=>repo.Fetch(chosen,matchup,force));
            if(v!=generation || q!=request) return;
            current=exact; notice="";
        } catch(Exception) {
            if(v!=generation || q!=request) return;
            notice="分职业数据不可用";
        }
        dirty=true; Render("");
    }
    DisplayRow Display(string id) { return new DisplayRow(tracker.Name(id),current==null?null:current.Get(id),current,deck); }
    string Scope() {
        if(current==null) return "无统计";
        string scope=current.opponent_class=="any"?"全职业":"对"+Classes.Label(current.opponent_class);
        if(notice!="") scope=Classes.Label(target)+notice+"，显示全职业";
        if(current.scope!="deck") scope+=" · "+current.ScopeName;
        if(current.Cached || current.stale) scope+=" · 旧数据";
        return scope;
    }
    void Render(string empty) {
        bool has=current!=null && deck!=null;
        preview.IsEnabled=has && seen==null;
        opponent.IsEnabled=overall!=null && seen==null;
        Text("Empty",has?"":empty);
        Text("Heading",has?Scope():"单卡统计");
        Text("Sample",has?current.games.ToString("N0")+" 局   ·   胜率 "+Row.Pct(current.base_winrate):"");
        Text("Footer","HSReplay 经 Koloda 提供  ·  先后手合计  ·  本地规则建议"+(has?"  ·  数据日期 "+current.DateLabel+" UTC":""));
        rows.ItemsSource=has ? deck.Ids.OrderByDescending(x=>{var r=current.Get(x);return r==null?null:r.keep_percentage;}).Select(Display).ToArray() : null;
        dirty=true;
    }
    void Tick() {
        var now=DateTime.UtcNow;
        if(now>=nextConfig) {
            nextConfig=now.AddSeconds(1);
            if(!loading && (now>=nextRefresh || (ready && tracker.Stamp!=stamp))) Reload(now>=nextRefresh);
        }
        if(!ready || tracker.LogDir==null) return;
        try { log.Poll(tracker.LogDir); }
        catch(IOException) { overlay.Hide(); Text("Monitor","正在等待日志文件可读…"); return; }
        catch(UnauthorizedAccessException) { overlay.Hide(); Text("Monitor","无法读取炉石日志目录"); return; }
        var h=log.Game.Current;
        if(h!=seen) {
            seen=h; dirty=true; previewing=false;
            expire=now.AddSeconds(75);
            Select(h==null?SelectedClass:h.Opponent,false);
        }
        bool active=seen!=null && now<expire;
        opponent.IsEnabled=overall!=null && !active;
        if(active && SelectedClass!=seen.Opponent) opponent.SelectedValue=seen.Opponent;
        preview.IsEnabled=current!=null && !active;
        Text("Monitor",active ? (deck!=null && deck.Fits(seen) ? "换牌中  ·  对阵"+Classes.Label(seen.Opponent)+"  ·  "+(seen.Ids.Length==3?"先手":"后手") : "套牌与起手不符，已暂停提示") :
           !Directory.Exists(tracker.LogDir)?"找不到游戏日志目录，请检查 HDT 设置":!log.Live?"等待炉石传说启动  ·  正在跟随 HDT":"正在监听对局  ·  等待换牌");
        PaintOverlay();
    }
    void PaintOverlay() {
        if(previewing && DateTime.UtcNow>=previewUntil) previewing=false;
        preview.Content=previewing?"关闭预览":"预览悬浮窗";
        if(current==null || deck==null || (!previewing && (enabled.IsChecked!=true || !deck.Fits(seen) || DateTime.UtcNow>=expire))) {
            if(overlay.IsVisible) overlay.Hide();
            return;
        }
        var bounds=Screen.GameRect(Window);
        if(previewing && bounds.IsEmpty) bounds=SystemParameters.WorkArea;
        if(dirty) {
            DisplayRow[] items;
            if(previewing) {
                var all=rows.ItemsSource.Cast<DisplayRow>().ToArray();
                items=Overlay.Samples(all,handSize.SelectedIndex==1?4:3);
            } else items=seen.Ids.Select(Display).ToArray();
            string label=(previewing?"预览  ·  ":"")+Scope()+"  ·  "+entry.RankName+"  ·  "+current.games.ToString("N0")+" 局";
            overlay.Populate(items,label,gap.Value,(HudStyle)style.SelectedIndex,previewing); dirty=false;
        }
        overlay.Place(bounds,height.Value);
    }
}
}
