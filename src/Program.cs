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
        using(var mutex=new Mutex(true,@"Local\Fireside.Tracker.1",out first)) {
            if(!first) { MessageBox.Show("Fireside 已在运行，请从任务栏切回。"); return; }
            try {
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                var app=new Application {ShutdownMode=ShutdownMode.OnMainWindowClose};
                var controller=new Controller(null,Environment.GetCommandLineArgs().Contains("--hdt") ? new HdtTracker() : null);
                if(controller.StartSmall || Environment.GetCommandLineArgs().Contains("--minimized")) {
                    controller.Window.ShowActivated=false;
                    controller.Window.WindowState=WindowState.Minimized;
                }
                app.Run(controller.Window);
            } catch(Exception ex) { MessageBox.Show(ex.GetBaseException().Message,"Fireside"); }
        }
    }
    public static Window ReadWindow() {
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml")) return (Window)XamlReader.Load(s);
    }
}

internal partial class Controller {
    public readonly Window Window=Program.ReadWindow();
    readonly Tracker tracker;
    readonly GameTracker native;
    readonly LogTail log=new LogTail();
    readonly MatchHud matchHud;
    readonly CheckBox showLibrary,showPlays,showAges;
    readonly Overlay overlay=new Overlay();
    readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(220)};
    readonly Repository repo;
    readonly string settings;
    readonly ComboBox opponent;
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
    Dictionary<int,Stats> supplementalRows=new Dictionary<int,Stats>();
    long selectionStamp;
    Hand resolvedHand;
    long stamp;
    string SelectedClass { get { return opponent.SelectedItem==null ? "any" : ((KeyValuePair<string,string>)opponent.SelectedItem).Key; } }
    static string FiresideDataPath() {
        string root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string modern=Path.Combine(root,"FiresideData");
        string legacy=Path.Combine(root,"MulliganCompanion");
        return !Directory.Exists(modern) && Directory.Exists(legacy)?legacy:modern;
    }
    T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
    void Text(string name,string value) { Get<TextBlock>(name).Text=value; }
    public Controller(string dataDir=null,Tracker source=null) {
        string home=dataDir ?? FiresideDataPath();
        if(dataDir==null) CardArt.Enable(home);
        tracker=source ?? new GameTracker(home);
        native=tracker as GameTracker;
        matchHud=new MatchHud(tracker);
        showLibrary=Get<CheckBox>("ShowLibrary"); showPlays=Get<CheckBox>("ShowPlays"); showAges=Get<CheckBox>("ShowAges");
        var locate=Get<Button>("Locate");
        if(native==null) locate.Visibility=Visibility.Collapsed;
        locate.Click+=delegate {
            var dialog=new Microsoft.Win32.OpenFileDialog {Title="选择炉石传说", Filter="炉石传说|Hearthstone.exe"};
            if(dialog.ShowDialog(Window)!=true) return;
            try {
                native.SetDirectory(Path.GetDirectoryName(dialog.FileName)); UpdateFolder();
                Reload(true);
            } catch(Exception ex) { MessageBox.Show(Window,ex.Message,"定位炉石"); }
        };
        repo=new Repository(Path.Combine(home,"cache")); settings=Path.Combine(home,"layout.txt");
        opponent=Get<ComboBox>("Opponent"); enabled=Get<CheckBox>("Enabled");
        preview=Get<Button>("Preview"); refresh=Get<Button>("Refresh"); rows=Get<ListView>("Rows");
        height=Get<Slider>("HeightSlider"); gap=Get<Slider>("GapSlider");
        SetupDashboard();
        SetupHistory(home);
        height.IsSnapToTickEnabled=gap.IsSnapToTickEnabled=true;
        try {
            if(File.Exists(settings)) {
                var vals=File.ReadAllLines(settings);
                enabled.IsChecked=vals[2]=="1";
                if(vals.Length>=8) {
                    showLibrary.IsChecked=vals[5]=="1"; showPlays.IsChecked=vals[6]=="1"; showAges.IsChecked=vals[7]=="1";
                }
                if(vals.Length>=5) {
                    height.Value=int.Parse(vals[0]); gap.Value=int.Parse(vals[1]);
                    styles[Math.Max(0,Math.Min(2,int.Parse(vals[3])))].IsChecked=true;
                    Get<RadioButton>(vals[4]=="1"?"Second":"First").IsChecked=true;
                }
            }
        } catch(Exception) { height.Value=0; gap.Value=100; }
        SetupPreferences(home);
        opponent.ItemsSource=Classes.Labels.ToList(); opponent.SelectedIndex=0;
        opponent.SelectionChanged+=delegate { if(seen==null || DateTime.UtcNow>=expire) Select(SelectedClass,false); };
        preview.Click+=delegate { TogglePreview(); };

        refresh.Click+=delegate { Reload(true); };
        Get<Button>("Reset").Click+=delegate { height.Value=0; gap.Value=100; };
        Get<Button>("QuickPreview").IsEnabled=false;
        preview.IsEnabled=opponent.IsEnabled=false; timer.Tick+=delegate { Tick(); };
        Window.Loaded+=delegate { Reload(false); timer.Start(); };
        Window.Closed+=delegate {
            timer.Stop(); overlay.Close(); matchHud.Close();
            SaveOptions();
        };
    }
    async void Reload(bool force) {
        if(initializing) return;
        int v=generation;
        bool identified=false;
        try {
            if(!ready) {
                initializing=true; refresh.IsEnabled=false;
                await Task.Run(()=>tracker.LoadCards());
                ready=true; initializing=false; UpdateFolder();
                if(InHistory) RefreshHistory();
            } else if(force && native!=null) native.Configure();
            if(force || collection.Length==0 || stamp!=tracker.Stamp) ReadShelf();
            stamp=tracker.Stamp;
            selectionStamp=tracker.SelectionStamp;
            var hand=seen;
            var found=hand==null && browsing!=null?collection.FirstOrDefault(d=>d.LibraryId==browsing):null;
            if(found==null) found=tracker.Resolve(hand,out detection);
            else detection="手动浏览";
            identified=found!=null;
            if(hand!=null && log.Game.Match!=null) log.Game.Match.Selected=found;
            string format=(hand==null?null:hand.Format) ?? (found==null?null:found.Format);
            if(!force && resolvedHand==hand && resolvedFormat==format && deck!=null &&
                found!=null && found.Key==deck.Key && found.Name==deck.Name) { UpdateShelf(); return; }
            resolvedHand=hand; resolvedFormat=format;
            v=++generation; request++;
            refresh.IsEnabled=false;
            nextRefresh=DateTime.UtcNow.AddHours(6);
            deck=found; UpdateShelf(); entry=null; overall=current=null; dirty=true;
            supplementalRows.Clear();
            notice=""; previewing=false;
            if(overlay.IsVisible) overlay.Hide();
            Text("TitleDeck",deck==null?(hand==null?"等待对战":"正在识别本局套牌"):deck.Name+"  ·  "+Classes.Label(deck.Class));
            if(deck==null) {
                if(native!=null && tracker.LogDir==null) nextRefresh=DateTime.UtcNow.AddSeconds(10);
                Text("Details",hand==null && native==null?"请在 HDT 中选中用于对战的套牌。":detection);
                Render(hand==null?"":"本局暂不显示留牌建议");
                return;
            }
            Text("Details",detection+"  ·  正在匹配 "+deck.Size+" 张卡牌…");
            Render("正在匹配 HSReplay 套牌…");
            var pool=await Task.Run(()=>repo.Pool(force));
            if(v!=generation) return;
            entry=Entry.Find(pool,deck,format);
            if(entry==null) {
                Text("Details","没有重合的参考牌表 · 换牌时使用本地规则");
                Render("当前统计索引没有可供参考的牌表。");
                return;
            }
            string mode=entry.format=="standard"?"标准":"狂野";
            Text("Details",mode+"  ·  "+entry.MatchLabel(deck)+"  ·  "+entry.RankName+"  ·  近 30 天"+
                (entry.Matches(deck)?"":"\n参考套牌  "+OpponentMatcher.Name(entry)));
            var picked=entry;
            var data=await Task.Run(()=>repo.Fetch(picked,"any",force));
            if(v!=generation) return;
            overall=data;
            Select(hand!=null ? hand.Opponent : SelectedClass,force);
            if(NeedsSupplement(found,picked,data)) {
                var extra=await Task.Run(()=>LoadSupplement(pool,found,picked,format));
                if(v!=generation) return;
                supplementalRows=extra; Render("");
            }
        } catch(Exception ex) {
            if(v!=generation) return;
            v=++generation;
            if(!ready) { tracker.Dbf.Clear(); tracker.Names.Clear(); }
            bool statsFailed=identified;
            request++; current=overall=null; entry=null; if(!identified) deck=null; UpdateShelf(); previewing=false; dirty=true;
            if(overlay.IsVisible) overlay.Hide();
            nextRefresh=DateTime.UtcNow.AddSeconds(identified || seen==null?60:3);
            string reason=ex is WebException?"统计服务暂时无法访问，请稍后刷新。":ex.GetBaseException().Message;
            Text("Details",statsFailed?"已识别套牌 · 暂用本地留牌规则":"未能读取数据"); Render(reason);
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
    bool NeedsSupplement(Deck currentDeck,Entry primary,Stats stats) {
        if(currentDeck==null || primary==null || stats==null) return false;
        int matched=currentDeck.Ids.Count(id => {
            int dbf; return tracker.Dbf.TryGetValue(id,out dbf) && primary.StatFor(stats,id,dbf)!=null;
        });
        return matched<Math.Min(6,currentDeck.Ids.Count) ||
            primary.Shared(currentDeck)*2<Math.Max(currentDeck.Size,primary.Size);
    }
    Dictionary<int,Stats> LoadSupplement(Entry[] pool,Deck currentDeck,Entry primary,string format) {
        var extra=new Dictionary<int,Stats>();
        foreach(var candidate in Entry.FindCandidates(pool,currentDeck,format,5).Where(x=>x.deck_id!=primary.deck_id)) {
            try {
                var stats=repo.Fetch(candidate,"any",false);
                foreach(var id in currentDeck.Ids) {
                    int dbf;
                    if(!tracker.Dbf.TryGetValue(id,out dbf) || extra.ContainsKey(dbf)) continue;
                    var row=candidate.StatFor(stats,id,dbf);
                    if(row!=null && row.keep_percentage.HasValue && row.opening_hand_winrate.HasValue) extra[dbf]=stats;
                }
            } catch(WebException) {} catch(InvalidDataException) {} catch(IOException) {}
        }
        return extra;
    }
    DisplayRow Display(string id) {
        int dbf;
        bool indexed=tracker.Dbf.TryGetValue(id,out dbf);
        var row=entry==null || !indexed?null:entry.StatFor(current,id,dbf);
        Stats stats=current,extra;
        if(row==null && indexed && supplementalRows.TryGetValue(dbf,out extra)) {
            stats=extra; row=extra.rows.First(r=>r.card_id==id && r.dbf_id==dbf);
        }
        var item=new DisplayRow(tracker.Name(id),row,stats,deck) {Id=id,Supplement=stats!=current};
        if(item.Supplement) {
            item.Source="同职业参考 · 全职业对局 · "+stats.games+" 局 · "+stats.DateLabel+" UTC";
        }
        if(!indexed) item.Tip="卡牌索引未收录";
        else if(item.Tip=="暂无数据" && entry!=null && !entry.deck_list.Any(c=>c[0]==dbf)) item.Tip="参考牌表无此牌";
        return item;
    }
    internal static DisplayRow OpeningRow(Tracker tracker,Hand hand,int slot,DisplayRow data) {
        var id=hand.Ids[slot];
        bool copy=hand.FromAzalina(slot);
        if(!copy && data.Kept.HasValue && data.Impact.HasValue && data.Tip!="待判断") return data;
        int cost=tracker.Cost(id);
        bool pressure=hand.Opponent=="HUNTER" || hand.Opponent=="DEMONHUNTER";
        string tip=cost<0?"看搭配":cost<=2?"建议留":cost>=4?"建议换":"看搭配";
        switch(id) {
            case "TSC_908": tip="看搭配"; break; // Finley exchanges the rest of the hand.
            case "DEEP_010": tip=pressure?"建议留":"建议换"; break;
            case "EX1_339": tip=pressure?"建议换":"建议留"; break;
            case "SCH_514": case "TRL_097": tip="建议换"; break;
            case "CFM_603": tip=pressure?"建议留":"看搭配"; break;
        }
        return new DisplayRow(tracker.Name(id),null,null) {Id=id,Local=true,Copy=copy,Tip=tip,
            Source=(copy?"阿扎莉娜复制牌 · ":"")+"无可靠统计，按卡牌、费用和对手职业给出本地建议",
            Accent=tip=="建议留"?"#65E1BF":tip=="建议换"?"#FF978A":"#F6CC7E"};
    }
    string Scope() {
        if(current==null) return "无统计";
        string scope=current.opponent_class=="any"?"全职业":"对"+Classes.Label(current.opponent_class);
        if(notice!="") scope=Classes.Label(target)+notice+"，显示全职业";
        if(current.scope!="deck") scope+=" · "+current.ScopeName;
        if(supplementalRows.Count>0) scope+=" · 含全职业参考";
        if(current.Cached || current.stale) scope+=" · 旧数据";
        return scope;
    }
    void Render(string empty) {
        bool has=current!=null && deck!=null;
        bool opening=seen!=null && deck!=null && deck.Fits(seen);
        Get<Button>("QuickPreview").IsEnabled=preview.IsEnabled=seen==null;
        bool browseList=deck!=null && seen==null;
        ArrangeDashboard(has || opening || browseList,empty);
        opponent.IsEnabled=overall!=null && seen==null;
        Text("Empty",has?"":empty);
        Text("Heading",has?Scope():opening?"对"+Classes.Label(seen.Opponent)+" · 本地规则":browseList?empty:"单卡统计");
        Text("Sample",has?current.games.ToString("N0")+" 局   ·   参考胜率 "+Row.Pct(current.base_winrate):"");
        Text("Footer","HSReplay 经 Koloda 提供  ·  先后手合计"+(has?"  ·  数据日期 "+current.DateLabel+" UTC":""));
        var list=new List<DisplayRow>();
        if(opening) {
            for(int i=0;i<seen.Ids.Length;i++) {
                var item=OpeningRow(tracker,seen,i,Display(seen.Ids[i]));

                item.Order="起手";
                list.Add(item);
            }
        }
        if(has || browseList) {
            var shown=new HashSet<string>(list.Where(x=>!x.Copy).Select(x=>x.Id));
            int order=0;
            foreach(var item in deck.Ids.Where(x=>!shown.Contains(x)).Select(Display).OrderByDescending(x=>x.Kept).ThenBy(x=>tracker.Cost(x.Id))) {
                item.Order=(++order).ToString("00"); list.Add(item);
            }
        }
        foreach(var item in list) {
            item.Tracker=tracker;
            if(!item.Copy) deck.Copies.TryGetValue(item.Id,out item.DeckCopies);
        }
        rows.ItemsSource=list;
        dirty=true;
    }
    MatchState recovered;
    long recoveryStamp;
    void Tick() {
        var now=DateTime.UtcNow;
        if(now>=nextConfig) {
            nextConfig=now.AddSeconds(1);
            if(!initializing && (now>=nextRefresh || (ready && (tracker.Stamp!=stamp ||
                (seen!=null && tracker.SelectionStamp!=selectionStamp))))) Reload(now>=nextRefresh);
        }
        if(!ready) return;
        if(tracker.LogDir==null) { Text("Monitor","等待定位炉石安装目录"); PaintOverlay(); return; }
        try { log.Poll(tracker.LogDir); }
        catch(IOException) { overlay.Hide(); matchHud.Hide(); Text("Monitor","正在等待日志文件可读…"); return; }
        catch(UnauthorizedAccessException) { overlay.Hide(); matchHud.Hide(); Text("Monitor","无法读取炉石日志目录"); return; }
        if(log.Session!=null && historySession!=log.Session) ImportSession(log.Session);
        if(!log.CaughtUp && log.Live) { overlay.Hide(); matchHud.Hide(); Text("Monitor","正在恢复本局记录…"); return; }
        var match=log.Game.Match;
        var h=log.Game.Current;
        if(h!=seen) {
            seen=h; dirty=true; previewing=false;
            expire=now.AddSeconds(75);
            Reload(false);
        }
        if(h==null && match!=null && match.Opening!=null && match.Opening.Constructed && match.Selected==null && (match!=recovered || recoveryStamp!=stamp)) {
            string reason;
            try { match.Selected=tracker.Resolve(match.Opening,out reason); recovered=match; recoveryStamp=stamp; }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        bool active=seen!=null && now<expire;
        opponent.IsEnabled=overall!=null && !active;
        if(active && SelectedClass!=seen.Opponent) opponent.SelectedValue=seen.Opponent;
        Get<Button>("QuickPreview").IsEnabled=preview.IsEnabled=seen==null;
        Get<System.Windows.Shapes.Ellipse>("StatusDot").Fill=log.Live?System.Windows.Media.Brushes.MediumTurquoise:(System.Windows.Media.Brush)Window.FindResource("Gold");
        Text("Monitor",active ? (deck!=null && deck.Fits(seen) ? detection+"  ·  对阵"+Classes.Label(seen.Opponent)+"  ·  "+(seen.Ids.Length==3?"先手":"后手") : detection) :
           match!=null && match.Playing && match.Opening!=null && match.Opening.Constructed ?
           "第 "+((match.Turn+1)/2)+" 回合  ·  对阵"+Classes.Label(match.Opening.Opponent)+"  ·  记牌中":
           native!=null && native.RestartNeeded?"请重启炉石以启用选牌日志":
           !log.Live?"等待炉石传说启动":native!=null?"独立模式  ·  正在监听炉石日志":"HDT 模式  ·  等待换牌");
        PaintOverlay();
    }
    void TogglePreview() {
        if(seen!=null) return;
        previewing=!previewing;
        previewUntil=DateTime.UtcNow.AddSeconds(10);
        dirty=true;
        PaintOverlay();
    }
    void PaintOverlay() {
        if(previewing && DateTime.UtcNow>=previewUntil) previewing=false;
        string action=previewing?"关闭预览":"预览悬浮窗";
        Text("PreviewLabel",action);
        Get<Button>("QuickPreview").Content=action;
        var bounds=Screen.GameRect(Window);
        if(previewing && bounds.IsEmpty) bounds=SystemParameters.WorkArea;
        matchHud.Draw(bounds,log.Game.Match,previewing,showLibrary.IsChecked==true,showPlays.IsChecked==true,showAges.IsChecked==true);
        if(!previewing && (deck==null || enabled.IsChecked!=true || !deck.Fits(seen) || DateTime.UtcNow>=expire)) {
            if(overlay.IsVisible) overlay.Hide();
            return;
        }
        if(dirty) {
            DisplayRow[] items;
            if(previewing) {
                items=PreviewItems();
            } else items=seen.Ids.Select((id,i)=>OpeningRow(tracker,seen,i,Display(id))).ToArray();
            string label;
            if(previewing) label="预览  ·  记牌面板为示例"+(current==null?"  ·  示例留牌数据":"  ·  "+deck.Name);
            else if(items.All(x=>x.Local)) label=deck.Name+"  ·  对"+Classes.Label(seen.Opponent)+"  ·  本地规则，暂无可靠统计";
            else label=(entry.Matches(deck)?"":entry.MatchLabel(deck)+"  ·  ")+Scope()+"  ·  "+deck.Name+"  ·  "+entry.RankName+"  ·  "+current.games.ToString("N0")+" 局";
            overlay.Populate(items,label,gap.Value,(HudStyle)StyleIndex,previewing); dirty=false;
        }
        overlay.Place(bounds,height.Value);
    }
}
}
