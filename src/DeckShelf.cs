using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mulligan {
internal partial class Controller {
    internal sealed class ShelfItem {
        public Deck Deck;
        public string Name {get;set;}
        public string Caption {get;set;}
        public string Score {get;set;}
        public string Art;
        public Image Cover { get {
            var art=CardArt.Tile(Art);
            art.Width=210;art.Height=64;art.HorizontalAlignment=HorizontalAlignment.Right;
            art.Margin=new Thickness(0,0,-12,0);
            var mask=new LinearGradientBrush {StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            mask.GradientStops.Add(new GradientStop(Colors.Transparent,.17));
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(40,0,0,0),.39));
            mask.GradientStops.Add(new GradientStop(Colors.Black,.80));
            art.OpacityMask=mask;
            return art;
        } }
    }
    Deck[] collection=new Deck[0];
    string browsing,historyFocus;
    bool changingShelf,changingFilter;
    ListBox shelf;
    ComboBox historyFilter;
    static string LegacyKey(string name,string cls) { return "old/"+cls+"/"+name; }
    string KeyFor(GameRecord game) {
        if(!string.IsNullOrEmpty(game.DeckKey)) return game.DeckKey;
        var matches=collection.Where(d=>d.Name==game.DeckName && d.Class==game.Class).Take(2).ToArray();
        return matches.Length==1?matches[0].LibraryId:LegacyKey(game.DeckName,game.Class);
    }
    static string Rate(int wins,int losses) {
        return wins+losses==0?"—":(100.0*wins/(wins+losses)).ToString("0.#")+"%";
    }
    internal static string RecordSummary(List<GameRecord> games) {
        int wins=games.Count(g=>g.Result=="胜利"), losses=games.Count(g=>g.Result=="失败");
        return games.Count+" 局    "+wins+" 胜  "+losses+" 负    胜率 "+Rate(wins,losses);
    }
    List<GameRecord> FilteredGames() {
        return history.Items.Where(g=>historyFocus==null || KeyFor(g)==historyFocus).ToList();
    }
    string ShelfName(Deck d) {
        var same=collection.Where(x=>x.Name==d.Name && x.Class==d.Class).ToList();
        return same.Count<2?d.Name:d.Name+" · "+(same.IndexOf(d)+1);
    }
    void SetHistoryFilters() {
        changingFilter=true;
        var options=new List<KeyValuePair<string,string>> {new KeyValuePair<string,string>("","全部套牌")};
        foreach(var d in collection) options.Add(new KeyValuePair<string,string>(d.LibraryId,ShelfName(d)+" · "+Classes.Label(d.Class)));
        foreach(var g in history.Items.Where(g=>!string.IsNullOrEmpty(g.DeckName))) {
            string key=KeyFor(g);
            if(!options.Any(o=>o.Key==key)) options.Add(new KeyValuePair<string,string>(key,g.DeckName+" · 历史"));
        }
        historyFilter.ItemsSource=options;
        historyFilter.SelectedValue=historyFocus??"";
        if(historyFilter.SelectedIndex<0) { historyFilter.SelectedIndex=0; historyFocus=null; }
        changingFilter=false;
    }
    void SetupShelf() {
        using(var stream=typeof(Controller).Assembly.GetManifestResourceStream("Table.png")) {
            if(stream!=null) {
                var texture=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                ((Grid)Window.Content).Background=new ImageBrush(texture) {Stretch=Stretch.Fill};
            }
        }
        shelf=Get<ListBox>("DeckShelf");historyFilter=Get<ComboBox>("HistoryFilter");
        historyFilter.SelectionChanged+=delegate {
            if(changingFilter) return;
            historyFocus=historyFilter.SelectedValue as string;
            if(historyFocus=="") historyFocus=null;
            RefreshHistory();
        };
        shelf.SelectionChanged+=delegate {
            var item=shelf.SelectedItem as ShelfItem;
            if(changingShelf || item==null || seen!=null) return;
            browsing=item.Deck.LibraryId;
            Reload(false);
        };
        Get<Button>("FollowGame").Click+=delegate { browsing=null; Reload(false); };
        Get<Button>("DeckHistory").Click+=delegate {
            historyFocus=deck==null?null:deck.LibraryId; ShowHistory(true);
        };
    }
    string ArtworkFor(Deck d,HashSet<string> used) {
        var ids=d.Ids.OrderByDescending(id=>id=="JAIL_430" || id=="SW_448")
            .ThenByDescending(id=>tracker.Rarities.ContainsKey(id) && tracker.Rarities[id]=="LEGENDARY")
            .ThenByDescending(id=>tracker.Cost(id)).ToList();
        return ids.FirstOrDefault(id=>used.Add(id))??ids.FirstOrDefault();
    }
    void ReadShelf() {
        try { collection=tracker.Collection().GroupBy(x=>x.LibraryId).Select(g=>g.Last()).ToArray(); }
        catch(Exception) { /* Keep the last usable collection if Hearthstone is writing the log. */ }
        if(browsing!=null && !collection.Any(x=>x.LibraryId==browsing)) browsing=null;
    }
    void UpdateShelf() {
        if(shelf==null) return;
        changingShelf=true;
        var byDeck=history.Items.ToLookup(KeyFor);
        var used=new HashSet<string>();
        var entries=collection.Select(d=>{
            var records=byDeck[d.LibraryId];
            int wins=records.Count(g=>g.Result=="胜利"),losses=records.Count(g=>g.Result=="失败");
            return new ShelfItem {Deck=d,Name=ShelfName(d),Art=ArtworkFor(d,used),
                Caption=Classes.Label(d.Class)+"  ·  "+(d.Format=="wild"?"狂野":d.Format=="standard"?"标准":d.Size+" 张"),
                Score=records.Any()?wins+"胜 "+losses+"负":"未对战"};
        }).ToList();
        shelf.ItemsSource=entries;
        shelf.IsEnabled=seen==null;
        shelf.SelectedItem=deck==null?null:entries.FirstOrDefault(x=>x.Deck.LibraryId==deck.LibraryId);
        if(shelf.SelectedItem!=null) shelf.ScrollIntoView(shelf.SelectedItem);
        Get<Button>("FollowGame").IsEnabled=seen==null;
        Get<Button>("FollowGame").Content=browsing==null || seen!=null?"✓   自动跟随炉石":"切回自动跟随";
        Text("ShelfCount",entries.Count+" 套");
        Get<TextBlock>("ShelfEmpty").Visibility=entries.Count==0?Visibility.Visible:Visibility.Collapsed;
        var recordsForDeck=deck==null?history.Items:byDeck[deck.LibraryId].ToList();
        Text("PersonalTitle",deck==null?"全部套牌战绩":"这套牌的战绩");
        Text("PersonalRecord",RecordSummary(recordsForDeck));
        changingShelf=false;
        if(InHistory) { SetHistoryFilters(); RefreshHistory(); }
    }
}
}
