using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mulligan {
internal partial class Controller {
    sealed class HistoryRow {
        public GameRecord Game;
        public string Outcome { get { return Game.Result; } }
        public string Tint { get { return Outcome=="胜利"?"#72DFBF":Outcome=="失败"?"#FF998D":"#C1CEE2"; } }
        public string Against { get { return "对阵"+Classes.Label(Game.Opponent); } }
        public string Mine { get { return Game.DeckName??Classes.Label(Game.Class); } }
        public string Time { get { return Game.Date.Substring(5,5).Replace("-","/")+"  "+Game.Date.Substring(11,5)+"   ·   "+Game.Round+" 回合"; } }
    }
    HistoryStore history;
    string historySession;
    bool importing;
    Dictionary<int,string> reverse;
    GameRecord selectedGame;
    Candidate selectedPick;
    ListBox games;
    ComboBox picks;
    int historyRequest;
    bool InHistory { get { return Get<Grid>("HistoryPage").Visibility==Visibility.Visible; } }
    void SetupHistory(string home) {
        using(var stream=typeof(Controller).Assembly.GetManifestResourceStream("Fireside.ico")) {
            if(stream!=null) Window.Icon=new IconBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames.OrderByDescending(f=>f.PixelWidth).First();
        }
        history=new HistoryStore(home);
        games=Get<ListBox>("Games"); picks=Get<ComboBox>("Candidates");
        SetupShelf();
        Get<Button>("OpenHistory").Click+=delegate { historyFocus=browsing==null || deck==null?null:deck.LibraryId; ShowHistory(!InHistory); };
        Get<Button>("BackHome").Click+=delegate { ShowHistory(false); };
        Window.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e) {
            if(InHistory && e.Key==System.Windows.Input.Key.Escape && !picks.IsDropDownOpen) { ShowHistory(false); e.Handled=true; }
        };
        games.SelectionChanged+=delegate {
            var row=games.SelectedItem as HistoryRow;
            if(row==null) return;
            selectedGame=row.Game;
            MatchRecord(false);
        };
        picks.SelectionChanged+=delegate { RenderPick(); };
        Get<Button>("Rematch").Click+=delegate { MatchRecord(true); };
        Get<ComboBox>("EvidenceMode").SelectionChanged+=delegate { if(selectedGame!=null) RenderSeen(); };
        Get<Button>("CopyDeck").Click+=delegate {
            if(selectedPick==null) return;
            try {
                Clipboard.SetText(selectedPick.Code);
                Text("HistoryFoot","已复制参考套牌代码。回到炉石，在「我的收藏」中新建套牌即可导入。");
            } catch(System.Runtime.InteropServices.ExternalException) { Text("HistoryFoot","剪贴板正忙，请再点一次复制。"); }
        };
        log.Finished=(dir,m)=>{
            var item=GameRecord.From(dir,m);
            if(item!=null) RecordGames(new[]{item});
        };
    }
    async void RecordGames(IEnumerable<GameRecord> batch) {
        var items=batch.ToArray();
        if(!history.Add(items)) return;
        UpdateShelf();
        var keys=new HashSet<string>(items.Select(x=>x.Key));
        var fresh=history.Items.Where(x=>keys.Contains(x.Key) && x.Picks==null).ToArray();
        if(!fresh.Any(x=>x.Seen.Length>0 && x.Format!=null)) return;
        try {
            var pool=await Task.Run(()=>repo.Pool(false));
            foreach(var item in fresh.Where(x=>x.Picks==null && x.Seen.Length>0))
                item.Picks=OpponentMatcher.Find(item,tracker,pool);
            history.Save();
        } catch(Exception) { /* Keep evidence offline. Selecting a record retries the lookup. */ }
    }
    async void ImportSession(string session) {
        historySession=session; importing=true;
        if(InHistory) RefreshHistory();
        try {
            // A game may have ended on the old build immediately before a
            // client restart. Only revisit sessions already in our records.
            var legacy=new HashSet<string>(history.Items.Where(r=>r.Clues==null || r.DeckKey==null)
                .Select(r=>r.Key.Split('/')[0]),StringComparer.OrdinalIgnoreCase);
            var records=await Task.Run(()=>{
                var results=HistoryStore.Replay(session,native);
                if(legacy.Count==0) return results;
                var root=System.IO.Path.GetDirectoryName(session);
                foreach(string folder in System.IO.Directory.GetDirectories(root,"Hearthstone_*")) {
                    string name=System.IO.Path.GetFileName(folder);
                    if(folder==session || !legacy.Contains(name)) continue;
                    try { results.AddRange(HistoryStore.Replay(folder,native).Where(g=>g.Clues!=null)); }
                    catch(System.IO.IOException) {} catch(UnauthorizedAccessException) {}
                }
                return results;
            });
            RecordGames(records.Where(r=>r.Key.StartsWith(System.IO.Path.GetFileName(session)+"/",StringComparison.Ordinal)
                || history.Items.Any(old=>old.Key==r.Key)));
        } catch(Exception) { history.Error="部分历史日志无法读取，仍会记录新对局"; }
        finally {
            if(historySession==session) importing=false;
            if(InHistory) RefreshHistory();
        }
    }
    void ShowHistory(bool open) {
        if(open && InSettings) ShowOptions(false);
        var page=Get<Grid>("HistoryPage");
        page.IsEnabled=true;
        page.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        SetHomeVisible(!open);
        if(open) { SetHistoryFilters(); RefreshHistory(); }
        else { historyRequest++; Get<Button>("OpenHistory").Focus(); }
    }
    void RefreshHistory() {
        var items=FilteredGames();
        Text("HistoryTotal",RecordSummary(items));
        Text("HistoryFoot",history.Error??"仅保存在本机    ·    HSReplay 公开牌表由 Koloda 提供    ·    复制的代码仅含参考主牌");
        bool any=items.Count>0 && ready;
        Get<Grid>("HistoryDetail").Visibility=any?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("Rematch").IsEnabled=any;
        Text("HistoryEmpty",any?"":importing || !ready?"正在整理对局记录…":"还没有已结束的构筑对局\n标准或狂野对局结束后，会在这里显示对手的已见牌。");
        if(!any) {
            historyRequest++; games.ItemsSource=null; selectedGame=null; selectedPick=null;
            if(ready && !importing && historyFilter.SelectedIndex>0) Text("HistoryEmpty","这套牌还没有对局记录");
            return;
        }
        if(reverse==null) reverse=tracker.Dbf.GroupBy(x=>x.Value).ToDictionary(g=>g.Key,g=>g.First().Key);
        var list=items.Select(g=>new HistoryRow {Game=g}).ToList();
        games.ItemsSource=list;
        games.SelectedItem=list.FirstOrDefault(r=>r.Game==selectedGame)??list[0];
        games.ScrollIntoView(games.SelectedItem);
    }
    async void MatchRecord(bool force) {
        var game=selectedGame;
        if(game==null) return;
        int version=++historyRequest;
        Text("HistoryFoot",history.Error??"仅保存在本机    ·    HSReplay 公开牌表由 Koloda 提供    ·    复制的代码仅含参考主牌");
        string format=game.Format=="wild"?"狂野":game.Format=="standard"?"标准":"模式未知";
        Text("GameHeading",(game.DeckName??Classes.Label(game.Class))+"   对阵   "+Classes.Label(game.Opponent));
        Text("GameMeta",format+"  ·  "+(game.First?"先手":"后手")+"  ·  "+game.Round+" 回合");
        RenderSeen();
        bool need=(force || game.Picks==null || game.Picks.Length==0) && game.Seen.Length>0 && game.Format!=null;
        var retry=Get<Button>("Rematch");
        retry.IsEnabled=!need;
        if(need) {
            NoPick("正在查询参考牌表…");
            try {
                var pool=await Task.Run(()=>repo.Pool(force));
                var found=OpponentMatcher.Find(game,tracker,pool);
                if(version!=historyRequest) return;
                game.Picks=found; history.Save();
            } catch(Exception) {
                if(version!=historyRequest) return;
                if(game.Picks==null || game.Picks.Length==0) { NoPick("暂时无法获取牌表，联网后可重新匹配"); return; }
                Text("HistoryFoot","网络暂不可用，正在显示上次保存的参考牌表。");
            } finally { if(version==historyRequest) retry.IsEnabled=true; }
        }
        if(game.Picks==null || game.Picks.Length==0) {
            NoPick(game.Seen.Length==0?"本局未确认对手的原始牌":game.Format==null?"无法确定本局模式":
                game.KnownBuild()!=null?"已确认 "+game.Seen.Length+" 张原牌，索引中暂无符合本局构筑的完整牌表":"当前索引中没有同职业、同模式且有重合的牌表");
            return;
        }
        picks.IsEnabled=true;
        picks.ItemsSource=game.Picks.Select((x,i)=>(i+1)+"   "+x.Name+"   ·   命中 "+x.Hits+"/"+game.Seen.Length).ToList();
        picks.SelectedIndex=0;
    }
    void NoPick(string reason) {
        selectedPick=null; picks.IsEnabled=false; picks.ItemsSource=new[]{"暂无可选套牌"}; picks.SelectedIndex=0;
        Get<Button>("CopyDeck").IsEnabled=false;
        Text("PickTitle","参考套牌"); Text("MatchNote",reason);
        var panel=Get<StackPanel>("PickCards");
        panel.Children.Clear();
        var game=selectedGame;
        if(game!=null && game.KnownBuild()!=null) {
            Text("PickTitle","已确认的构筑");
            picks.ItemsSource=new[]{game.KnownBuild()+"   ·   仅部分已知"};picks.SelectedIndex=0;
            panel.Children.Add(new TextBlock {Text=game.KnownBuild(),FontSize=17,FontWeight=FontWeights.Bold,
                Foreground=Brushes.Wheat,Margin=new Thickness(3,6,0,10)});
            foreach(var id in new[]{"JAIL_384","REV_018","JAIL_430"}.Where(game.Seen.Contains))
                AddCard(panel,id,"×1",true);
            var text=new TextBlock {Text="仅展示已确认的关键牌。缺少完整牌表，暂时无法复制代码。",TextWrapping=TextWrapping.Wrap,
                FontSize=13,LineHeight=22,Foreground=Brushes.BurlyWood,Margin=new Thickness(4,14,8,0)};
            panel.Children.Add(text);
        } else Message(panel,"暂无可复制的牌表");
    }
    void RenderPick() {
        var game=selectedGame;
        int index=picks.SelectedIndex;
        if(!picks.IsEnabled || game==null || game.Picks==null || index<0 || index>=game.Picks.Length) return;
        var pick=selectedPick=game.Picks[index];
        Get<Button>("CopyDeck").IsEnabled=true;
        string note=pick.Hits<3?"证据较少":pick.Hits*2<game.Seen.Length?"重合度低":pick.Tied?"多个候选并列":index==0?"最接近的候选":"备选牌表";
        Text("MatchNote",note+"   ·   命中 "+pick.Hits+" / "+game.Seen.Length+" 张已见原牌   ·   "+pick.Games.ToString("N0")+" 局样本   ·   仅供推测");
        Text("PickTitle","参考套牌  "+pick.Cards.Sum(c=>c[1]));
        var panel=Get<StackPanel>("PickCards"); panel.Children.Clear();
        Get<ScrollViewer>("DeckScroll").ScrollToTop();
        foreach(var pair in pick.Cards.OrderBy(c=>tracker.Cost(CardId(c[0]))).ThenBy(c=>c[0])) {
            string id=CardId(pair[0]);
            int count=game.Seen.Count(x=>x==id);
            AddCard(panel,id,count>0 && count<pair[1]?count+"/"+pair[1]:"×"+pair[1],count>0);
        }
    }
    string CardId(int dbf) { string id; return reverse.TryGetValue(dbf,out id)?id:"DBF_"+dbf; }
    void RenderSeen() {
        var panel=Get<StackPanel>("SeenCards"); panel.Children.Clear();
        Get<ScrollViewer>("SeenScroll").ScrollToTop();
        int mode=Get<ComboBox>("EvidenceMode").SelectedIndex;
        if(mode==2) {
            var hand=selectedGame.Hand??new RecordedSlot[0];
            Text("SeenTitle",hand.Length+" 张");
            foreach(var slot in hand.Where(s=>s!=null)) {
                string position=slot.Position>0?"第 "+slot.Position+" 张":"位置未知";
                panel.Children.Add(new TextBlock {Text=position+"   ·   "+slot.Source()+"   ·   持有 "+slot.Age+" 回合",
                    FontSize=12,Foreground=Brushes.BurlyWood,Margin=new Thickness(2,8,0,2)});
                if(string.IsNullOrEmpty(slot.Id))
                    panel.Children.Add(new TextBlock {Text="未公开",FontSize=14,Foreground=Brushes.Wheat,Margin=new Thickness(2,3,0,8)});
                else AddCard(panel,slot.Id,"",false);
            }
            if(hand.Length==0) Message(panel,"结算时没有手牌记录");
            return;
        }
        var clues=selectedGame.Clues??new string[0];
        var hogger=selectedGame.Hogger??new string[0];
        if(mode==3) {
            Text("SeenTitle",clues.Length+" 张");
            if(clues.Length==0) Message(panel,"暂无额外复制线索");
            foreach(bool viaHogger in new[]{true,false}) {
                var section=clues.Where(id=>hogger.Contains(id)==viaHogger).ToArray();
                if(section.Length==0) continue;
                panel.Children.Add(new TextBlock {Text=(viaHogger?"霍格追溯":"其他复制")+"   ·   "+section.Length+" 张",
                    Foreground=Brushes.Wheat,FontSize=13,Margin=new Thickness(2,8,0,6)});
                foreach(var group in section.GroupBy(id=>id).OrderBy(g=>tracker.Cost(g.Key)))
                    AddCard(panel,group.Key,"×"+group.Count(),false);
            }
            return;
        }
        var ids=mode==1?selectedGame.Plays:selectedGame.Seen;
        Text("SeenTitle",mode==0 && clues.Length>0?ids.Length+" · 复制 "+clues.Length:ids.Length+" 张");
        if(mode==1) {
            for(int i=0;i<ids.Length;i++) AddCard(panel,ids[i],"#"+(i+1),false);
        } else foreach(var group in ids.GroupBy(x=>x).OrderBy(g=>tracker.Cost(g.Key)).ThenBy(g=>g.Key))
            AddCard(panel,group.Key,"×"+group.Count(),false,
                hogger.Contains(group.Key)?"霍格":clues.Contains(group.Key)?"复制":null);
        if(ids.Length==0) Message(panel,mode==1?"没有公开出牌":"没有已确认的原牌");
    }
    static void Message(Panel panel,string text) {
        panel.Children.Add(new TextBlock {Text=text,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,30,0,0),Foreground=Brushes.Tan,TextWrapping=TextWrapping.Wrap});
    }
    void AddCard(Panel panel,string id,string suffix,bool seenCard,string source=null) {
        string count=suffix.TrimStart('×');
        var dock=new DockPanel {Height=36,LastChildFill=true,Margin=new Thickness(0,0,5,1),Background=Brushes.Transparent};
        if(panel.Name=="PickCards" || count.StartsWith("#")) {
            var marker=new TextBlock {Text=(seenCard?"✓ ":"")+(count.StartsWith("#") || count.Contains("/")?count:""),
                Foreground=seenCard?Brushes.Turquoise:Brushes.Wheat,VerticalAlignment=VerticalAlignment.Center,
                FontSize=12,Width=35,TextAlignment=TextAlignment.Center,Margin=new Thickness(3,0,0,0)};
            DockPanel.SetDock(marker,Dock.Right);dock.Children.Add(marker);
            if(count.Contains("/")) count=count.Split('/')[1];
            else if(count.StartsWith("#")) count="";
        }
        var bar=MatchHud.CardBar(tracker,id,tracker.Name(id),count,"#FFDA89",0,null,source);
        bar.IsHitTestVisible=false;
        dock.Children.Add(bar);
        dock.ToolTip=new ToolTip {Content=CardArt.Detail(tracker,id),Padding=new Thickness(0),Background=Brushes.Transparent,BorderThickness=new Thickness(0)};
        ToolTipService.SetInitialShowDelay(dock,160); ToolTipService.SetShowDuration(dock,30000);
        panel.Children.Add(dock);
    }
}
}
