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
    readonly Tracker tracker;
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
    bool initializing,ready,previewing,dirty=true;
    string detection="", resolvedFormat;
    long selectionStamp;
    Hand resolvedHand;
    long stamp;
    string SelectedClass { get { return opponent.SelectedItem==null ? "any" : ((KeyValuePair<string,string>)opponent.SelectedItem).Key; } }
    T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
    void Text(string name,string value) { Get<TextBlock>(name).Text=value; }
    public Controller(string dataDir=null,string trackerRoot=null) {
        tracker=new Tracker(trackerRoot);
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
        if(initializing) return;
        int v=generation;
        try {
            if(!ready) {
                initializing=true; refresh.IsEnabled=false;
                await Task.Run(()=>tracker.LoadCards());
                ready=true; initializing=false;
            }
            stamp=tracker.Stamp;
            selectionStamp=tracker.SelectionStamp;
            var hand=seen;
            var found=tracker.Resolve(hand,out detection);
            string format=hand==null?null:hand.Format;
            if(!force && resolvedHand==hand && resolvedFormat==format && deck!=null &&
                found!=null && found.Key==deck.Key && found.Name==deck.Name) return;
            resolvedHand=hand; resolvedFormat=format;
            v=++generation; request++;
            refresh.IsEnabled=false;
            nextRefresh=DateTime.UtcNow.AddHours(6);
            deck=found; entry=null; overall=current=null; dirty=true;
            notice=""; previewing=false;
            if(overlay.IsVisible) overlay.Hide();
            Text("TitleDeck",deck==null?(hand==null?"未选择套牌":"正在识别本局套牌"):deck.Name+"  ·  "+Classes.Label(deck.Class));
            if(deck==null) {
                Text("Details",hand==null?"请在 HDT 中选中用于对战的套牌。":detection);
                Render(hand==null?"等待 HDT 当前套牌":"本局暂不显示留牌建议");
                return;
            }
            Text("Details",detection+"  ·  正在匹配 "+deck.Size+" 张卡牌…");
            Render("正在匹配 HSReplay 套牌…");
            var pool=await Task.Run(()=>repo.Pool(force));
            if(v!=generation) return;
            entry=Entry.Find(pool,deck,format);
            if(entry==null) {
                Text("Details","未找到有共同卡牌的同职业牌表");
                Render("当前统计索引没有可供参考的牌表。");
                return;
            }
            string mode=entry.format=="standard"?"标准":"狂野";
            Text("Details",mode+"  ·  "+entry.MatchLabel(deck)+"  ·  "+entry.RankName+"  ·  近 30 天"+
                (entry.Matches(deck)?"":"\n参考套牌  "+(entry.archetype_name??entry.deck_id)));
            var picked=entry;
            var data=await Task.Run(()=>repo.Fetch(picked,"any",force));
            if(v!=generation) return;
            overall=data;
            Select(hand!=null ? hand.Opponent : SelectedClass,force);
        } catch(Exception ex) {
            if(v!=generation) return;
            v=++generation;
            if(!ready) { tracker.Dbf.Clear(); tracker.Names.Clear(); }
            request++; current=overall=null; entry=null; deck=null; previewing=false; dirty=true;
            if(overlay.IsVisible) overlay.Hide();
            nextRefresh=DateTime.UtcNow.AddSeconds(seen==null?60:3);
            string reason=ex is WebException?"统计服务暂时无法访问，请稍后刷新。":ex.GetBaseException().Message;
            Text("Details","未能读取数据"); Render(reason);
        } finally {
            if(v==generation) { initializing=false; refresh.IsEnabled=true; }
        }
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
    Row ReferenceRow(string id) {
        int dbf;
        return entry!=null && tracker.Dbf.TryGetValue(id,out dbf) ? entry.StatFor(current,id,dbf) : null;
    }
    DisplayRow Display(string id) {
        var item=new DisplayRow(tracker.Name(id),ReferenceRow(id),current,deck);
        item.Id=id;
        if(item.Tip=="暂无数据" && entry!=null && !entry.deck_list.Any(c=>c[0]==tracker.Dbf[id]))
            item.Tip="参考牌表无此牌";
        return item;
    }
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
        rows.ItemsSource=has ? deck.Ids.OrderByDescending(x=>{var r=ReferenceRow(x);return r==null?null:r.keep_percentage;}).Select(Display).ToArray() : null;
        dirty=true;
    }
    void Tick() {
        var now=DateTime.UtcNow;
        if(now>=nextConfig) {
            nextConfig=now.AddSeconds(1);
            if(!initializing && (now>=nextRefresh || (ready && (tracker.Stamp!=stamp ||
                (seen!=null && tracker.SelectionStamp!=selectionStamp))))) Reload(now>=nextRefresh);
        }
        if(!ready || tracker.LogDir==null) return;
        try { log.Poll(tracker.LogDir); }
        catch(IOException) { overlay.Hide(); Text("Monitor","正在等待日志文件可读…"); return; }
        catch(UnauthorizedAccessException) { overlay.Hide(); Text("Monitor","无法读取炉石日志目录"); return; }
        var h=log.Game.Current;
        if(h!=seen) {
            seen=h; dirty=true; previewing=false;
            expire=now.AddSeconds(75);
            Reload(false);
        }
        bool active=seen!=null && now<expire;
        opponent.IsEnabled=overall!=null && !active;
        if(active && SelectedClass!=seen.Opponent) opponent.SelectedValue=seen.Opponent;
        preview.IsEnabled=current!=null && !active;
        Text("Monitor",active ? (deck!=null && deck.Fits(seen) ? detection+"  ·  对阵"+Classes.Label(seen.Opponent)+"  ·  "+(seen.Ids.Length==3?"先手":"后手") : detection) :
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
            string label=(previewing?"预览  ·  ":"")+(entry.Matches(deck)?"":entry.MatchLabel(deck)+"  ·  ")+
                Scope()+"  ·  "+deck.Name+"  ·  "+entry.RankName+"  ·  "+current.games.ToString("N0")+" 局";
            overlay.Populate(items,label,gap.Value,(HudStyle)style.SelectedIndex,previewing); dirty=false;
        }
        overlay.Place(bounds,height.Value);
    }
}
}
