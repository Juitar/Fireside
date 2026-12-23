using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Collections.Generic;
using Mulligan;

internal static class MatchingChecks {
    static void Check(bool ok,string name) { if(!ok) throw new Exception(name); }
    static Entry Candidate(int changes,int games) {
        var cards=Enumerable.Range(1,15).Select(x=>new[]{x,2}).ToList();
        for(int i=0;i<changes;i++) { cards[i][1]--; cards.Add(new[]{30+i,1}); }
        return new Entry { deck_id="reference"+changes,player_class="ROGUE",format="standard",
            total_games=games,rank="diamond",slices_with_data=1,deck_list=cards.ToArray() };
    }
    public static void Run() {
        var d=new Deck { Class="ROGUE" };
        for(int i=1;i<=15;i++) d.Cards.Add(i,2);
        var exact=Candidate(0,100);var near=Candidate(1,1000);var far=Candidate(2,100000);
        Check(Entry.Find(new[]{near,exact,far},d)==exact,"prefer exact");
        Check(Entry.Find(new[]{far,near},d)==near && near.Shared(d)==29 && far.Shared(d)==28,"29/30 beats 28/30");
        var wild=Candidate(0,500000); wild.format="wild";
        var other=Candidate(0,700000); other.player_class="SHAMAN";
        Check(Entry.Find(new[]{other,wild,near},d,"standard")==near,"exclude wrong class and format");
        Check(Entry.Find(new[]{other,near},d,"wild")==null,"no cross-format fallback");
        var broken=Candidate(0,700000); broken.deck_list[1][0]=1;
        Check(Entry.Find(new[]{broken},d)==null,"no duplicate rows");
        var different=Candidate(0,1000); different.deck_list=new[]{new[]{1000,1}};
        Check(Entry.Find(new[]{different},d)==null,"no overlap");
        var expanded=Candidate(0,1000); expanded.deck_list=expanded.deck_list.Concat(new[]{new[]{55,10}}).ToArray();
        Check(Entry.Find(new[]{expanded,near},d)==near,"deck size penalty");
        var generic=Candidate(0,4000); generic.deck_id="generic"; generic.deck_list=new[]{new[]{999,1}};
        Check(Entry.FindCandidates(new[]{generic},d,"standard").Length==0,"skip unrelated same-class lists");
        var dupA=Candidate(0,100); dupA.deck_id="same"; var dupB=Candidate(0,900); dupB.deck_id="same"; dupB.rank="bronze_gold";
        Check(Entry.FindCandidates(new[]{dupA,dupB},d,"standard").Single()==dupA,"candidate deck id dedupe");
        var stats=new Stats {deck_id=near.deck_id,rows=new[]{new Row{card_id="X",dbf_id=1},new Row{card_id="Y",dbf_id=99}}};
        Check(near.StatFor(stats,"X",1)!=null && near.StatFor(stats,"Y",99)==null,"substituted card");
        var now=new TimeSpan(0,0,5);
        const string selection="23:59:55|Info|DeckManager.AutoSelectDeckById >> Trying to select deck for id=9876543210\n";
        const string start="00:00:04|Info|GameEventHandler.HandleGameStart >> --- Game start ---\n";
        Check(HdtTracker.SelectionAt(new StringReader(selection+start),now)=="9876543210","midnight selection");
        Check(HdtTracker.SelectionAt(new StringReader(selection+start),now.Add(TimeSpan.FromSeconds(50)))==null,"previous round not reused");
        Check(HdtTracker.SelectionAt(new StringReader(selection+start),now.Add(TimeSpan.FromMinutes(10)))==null,"stale selection");
        var tracker=new HdtTracker();
        tracker.Dbf["A"]=1; tracker.Dbf["B"]=2; tracker.Dbf["C"]=3; tracker.Dbf["D"]=4;
        var xml=XElement.Parse("<Deck><DeckId>old</DeckId><HsId>11</HsId><Class>Rogue</Class><Cards><Card><Id>A</Id><Count>2</Count></Card><Card><Id>B</Id><Count>1</Count></Card><Card><Id>C</Id><Count>1</Count></Card></Cards></Deck>");
        var old=tracker.ParseDeck(xml);
        xml.Element("DeckId").Value="new";xml.Element("HsId").Value="22";
        xml.Element("Cards").Elements().Last().Element("Id").Value="D";
        var fresh=tracker.ParseDeck(xml);
        var local=new[]{old,fresh}; string reason;
        var hand=new Hand {Class="ROGUE",Ids=new[]{"A","A","B"}};
        Check(HdtTracker.Identify(local,hand,"22","old",out reason)==fresh,"live ID overrides stale config");
        Check(HdtTracker.Identify(local,hand,null,"old",out reason)==null,"ambiguous");
        hand.Ids=new[]{"A","B","D"};
        Check(HdtTracker.Identify(local,hand,null,"old",out reason)==fresh,"unique hand");
        Check(HdtTracker.Identify(local,hand,"11","old",out reason)==null,"conflicting id");
        hand.Ids=new[]{"A","B","B"};
        Check(!fresh.Fits(hand),"duplicate count");
        hand.GameType="GT_UNDERGROUND_ARENA"; hand.Format="wild";
        Check(!hand.Constructed,"arena is not wild constructed");
        Console.WriteLine("PASS nearest deck, format, alternate cards, game identity and ambiguity");
    }

    public static void History(HdtTracker tracker,Entry[] pool,bool fetch) {
        var decks=XElement.Load(Path.Combine(tracker.Root,"PlayerDecks.xml")).Elements("Deck")
            .Select(tracker.ParseDeck).Where(x=>x!=null).ToArray();
        int exact=0,similar=0,ranked=0,byId=0,byCards=0,unknown=0,unsupported=0;
        foreach(var deck in decks) {
            var match=Entry.Find(pool,deck);
            if(match==null)continue;
            if(match.Matches(deck))exact++; else similar++;
            if(!match.Matches(deck) && match.Shared(deck)>=28) {
                Console.WriteLine("{0} {1} {2}",deck.Name,match.MatchLabel(deck),match.format);
                if(fetch) {
                    var data=new Repository(".work/cache").Fetch(match,"any",false);
                    int hits=deck.Ids.Count(id=>match.StatFor(data,id,tracker.Dbf[id])!=null);
                    Check(hits>0,"missing reference stats");
                    Console.WriteLine("  {0} games, {1}/{2} card types with stats",data.games,hits,deck.Ids.Count);
                }
            }
        }
        Console.WriteLine("Local constructed {0}, exact {1}, nearest with overlap {2}",decks.Length,exact,similar);
        var logs=Directory.GetFiles(Path.Combine(tracker.Root,"Logs"),"hdt_log*.txt");
        foreach(var file in Directory.GetFiles(tracker.LogDir,"Power_old.log",SearchOption.AllDirectories)) {
            var stamp=File.GetLastWriteTime(file);
            var hdt=logs.Where(x=>Math.Abs((File.GetLastWriteTime(x)-stamp).TotalHours)<15)
                .OrderBy(x=>Math.Abs((File.GetLastWriteTime(x)-stamp).TotalMinutes))
                .Select(x=>{ using(var f=Tracker.Shared(x)) using(var r=new StreamReader(f)) return r.ReadToEnd(); }).ToArray();
            var game=new GameReader();
            foreach(var line in File.ReadLines(file)) {
                var prior=game.Current;game.Feed(line);var hand=game.Current;
                if(prior!=null || hand==null) continue;
                Check(hand.StartTime.HasValue && hand.GameType!=null && hand.Format!=null,"power metadata");
                if(!hand.Constructed) { unsupported++;continue; }
                ranked++;
                string hint=hdt.Select(text=>HdtTracker.SelectionAt(new StringReader(text),hand.StartTime.Value)).FirstOrDefault(x=>x!=null);
                string reason;
                var detected=HdtTracker.Identify(decks,hand,hint,"",out reason);
                if(detected==null) { unknown++; Console.WriteLine("Unresolved {0} {1}",hand.StartTime,reason);continue; }
                if(hint!=null) byId++; else byCards++;
                Check(detected.Fits(hand) && (hint==null || hint==detected.HsId),"wrong deck id");
                var match=Entry.Find(pool,detected,hand.Format);
                Check(match==null || match.format==hand.Format,"wrong live format");
            }
        }
        Console.WriteLine("Constructed {0}, identified by game id {1}, by hand only {2}, unresolved {3}, skipped non-constructed {4}",
            ranked,byId,byCards,unknown,unsupported);
    }
    // Isolated WPF test. Both local decks contain the same opening hand. Only the selected id can distinguish them.
    public static void SwitchDeck() {
        var root=Path.GetFullPath(Path.Combine(".work","switch-"+Guid.NewGuid().ToString("N")));
        var path=Path.Combine(root,"Logs","Hearthstone_test");
        Directory.CreateDirectory(path);
        Directory.CreateDirectory(Path.Combine(root,"CardDefs"));
        var cache=Directory.CreateDirectory(Path.Combine(root,"cache")).FullName;
        var ids=Enumerable.Range(1,17).ToArray();
        new XElement("CardDefs",ids.Select(n=>new XElement("Entity",new XAttribute("CardID","C"+n),new XAttribute("ID",n)))).Save(Path.Combine(root,"CardDefs","CardDefs.base.xml"));
        new XElement("Config",new XElement("ActiveDeckIdString","old"),new XElement("HearthstoneDirectory",root)).Save(Path.Combine(root,"config.xml"));
        Func<int[][],XElement> cards=list=>new XElement("Cards",list.Select(x=>new XElement("Card",new XElement("Id","C"+x[0]),new XElement("Count",x[1]))));
        var original=Candidate(0,3000);
        var changed=original.deck_list.Select(x=>new[]{x[0],x[1]}).ToList();
        changed[0][1]=1; changed.Add(new[]{16,1});
        new XElement("Decks",new XElement("Deck",new XElement("Name","旧套牌"),new XElement("Class","Rogue"),new XElement("DeckId","old"),new XElement("HsId","11"),cards(original.deck_list)),
            new XElement("Deck",new XElement("Name","本局套牌"),new XElement("Class","Rogue"),new XElement("DeckId","new"),new XElement("HsId","22"),cards(changed.ToArray())))
            .Save(Path.Combine(root,"PlayerDecks.xml"));
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        File.WriteAllText(Path.Combine(cache,"decks.json"),json.Serialize(new {data=new[]{original}}));
        foreach(var opponent in new[]{"any","PRIEST"}) {
            var data=new Stats { deck_id=original.deck_id,format="standard",rank="diamond",source="hsreplay",
                as_of=DateTimeOffset.UtcNow.ToString("o"),games=3000,scope="deck",period="last_30_days",initiative="all",
                base_winrate=54,opponent_class=opponent,rows=ids.Select(n=>new Row{card_id="C"+n,dbf_id=n,
                    keep_percentage=opponent=="any"?90:5,opening_hand_winrate=opponent=="any"?59:50}).ToArray() };
            File.WriteAllText(Path.Combine(cache,original.deck_id+"_standard_diamond_"+opponent+".json"),json.Serialize(new {data}));
        }
        var power=Path.Combine(path,"Power.log");
        File.WriteAllText(power,"");
        var app=new System.Windows.Application();
        var ctrl=new Controller(root,new HdtTracker(root));
        var w=ctrl.Window;
        w.WindowStartupLocation=System.Windows.WindowStartupLocation.Manual;w.Left=-25000;w.Top=-25000;
        w.ShowInTaskbar=false; w.ShowActivated=false;
        var timer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
        int stage=0, ticks=0;
        timer.Tick+=delegate {
            var rows=(System.Windows.Controls.ListView)w.FindName("Rows");
            var title=((System.Windows.Controls.TextBlock)w.FindName("TitleDeck")).Text;
            var detail=((System.Windows.Controls.TextBlock)w.FindName("Details")).Text;
            var heading=((System.Windows.Controls.TextBlock)w.FindName("Heading")).Text;
            if(++ticks>120) {
                Console.WriteLine("Switch timeout: {0} {1} {2} {3}",stage,title,detail,heading);
                timer.Stop(); w.Close(); return;
            }
            if(stage==0 && title.StartsWith("旧套牌") && rows.Items.Count==15 && rows.Items.Cast<DisplayRow>().First().Kept.HasValue) {
                Check(rows.Items.Cast<DisplayRow>().All(x=>x.Tip=="建议留"),"initial suggestions");
                const string p="D 12:00:00.0000000 GameState.DebugPrintPower() - ";
                const string c="D 12:00:00.0000000 GameState.DebugPrintEntityChoices() - ";
                var lines=new List<string>{p+"CREATE_GAME","GameState.DebugPrintGame() - GameType=GT_RANKED","GameState.DebugPrintGame() - FormatType=FT_STANDARD"};
                for(int i=1;i<=2;i++) {
                    lines.Add(p+"FULL_ENTITY - Creating ID="+(70+i)+" CardID=HERO_0"+i);
                    lines.Add(p+"tag=CONTROLLER value="+i);lines.Add(p+"tag=CARDTYPE value=HERO");
                    lines.Add(p+"tag=CLASS value="+(i==1?"ROGUE":"PRIEST"));
                }
                lines.Add(c+"id=1 ChoiceType=MULLIGAN CountMin=0 CountMax=3");
                for(int i=0;i<3;i++) lines.Add(c+"Entities["+i+"]=[entityName=test id="+(i+4)+" zone=HAND zonePos="+(i+1)+" cardId=C"+(i+2)+" player=1]");
                File.AppendAllLines(power,lines); stage=1;
            } else if(stage==1 && rows.Items.Count==0 && detail.Contains("多套牌")) {
                File.WriteAllText(Path.Combine(root,"Logs","hdt_log.txt"),
                    "11:59:57|Info|DeckManager.AutoSelectDeckById >> Trying to select deck for id=22\n12:00:00|Info|GameEventHandler.HandleGameStart >> --- Game start ---\n");
                stage=2;
            } else if(stage==2 && title.StartsWith("本局套牌") && heading=="对牧师" && rows.Items.Count==16) {
                Check(detail.Contains("29/30"),"nearest label");
                var display=rows.Items.Cast<DisplayRow>().ToArray();
                Check(display.Single(x=>x.Id=="C16").Tip=="参考牌表无此牌","no invented stats");
                Check(display.Where(x=>x.Id!="C16").All(x=>x.Tip=="建议换"),"matchup suggestions");
                File.AppendAllText(power,"GameState.SendChoices() - id=1 ChoiceType=MULLIGAN\n"); stage=3;
            } else if(stage==3 && title.StartsWith("旧套牌") && rows.Items.Count==15) {
                stage=4; timer.Stop();w.Close();
            }
        };
        timer.Start();app.Run(w);
        Check(stage==4,"deck switch integration");
        Console.WriteLine("PASS UI old deck -> ambiguous hand -> delayed game id -> 29/30 vs priest -> close");
    }
}
