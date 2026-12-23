using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Collections.Generic;
using Mulligan;
class Checks {
    static void Expect(bool test,string message) { if(!test) throw new Exception(message); }
    static void Synthetic() {
        var g=new GameReader();
        Action<string> power=s=>g.Feed("D 00:00:00 GameState.DebugPrintPower() - "+s);
        Action<string> choice=s=>g.Feed("D 00:00:00 GameState.DebugPrintEntityChoices() - "+s);
        power("CREATE_GAME");
        for(int i=1;i<=2;i++) {
            power("FULL_ENTITY - Creating ID="+(70+i)+" CardID=HERO_0"+i);
            power("    tag=CONTROLLER value="+i);
            power("    tag=CARDTYPE value=HERO");
            power("    tag=CLASS value="+(i==1?"WARRIOR":"SHAMAN"));
        }
        for(int i=0;i<5;i++) power("SHOW_ENTITY - Updating Entity="+(10+i)+" CardID="+new[]{"ONE","TWO","ONE","THREE","VAC_COIN2"}[i]);
        foreach(int p in new[]{1,2}) {
            choice("id=1 ChoiceType=MULLIGAN CountMin=0 CountMax=5");
            for(int i=0;i<5;i++) choice("  Entities["+i+"]=[entityName=UNKNOWN ENTITY [cardType=INVALID] id="+((p==1?20:10)+i)+" zone=DECK zonePos=0 cardId= player="+p+"]");
            if(p==1) Expect(g.Current==null,"hidden opponent cards");
        }
        Expect(g.Current!=null && g.Current.Opponent=="WARRIOR" && g.Current.Class=="SHAMAN" && string.Join(",",g.Current.Ids)=="ONE,TWO,ONE,THREE","reveal, coin and order");
        g.Feed("GameState.SendChoices() - id=1 ChoiceType=MULLIGAN");
        Expect(g.Current==null,"hide on submit");
        var d=new Deck {Class="SHAMAN"}; d.Cards[10]=2; d.Cards[20]=1;
        var e=new Entry {player_class="SHAMAN",deck_list=new[]{new[]{20,1},new[]{10,2}}};
        Expect(e.Matches(d),"deck order"); e.deck_list[1][1]=1;
        Expect(!e.Matches(d),"reject partial match");
        var sample=new Stats{base_winrate=55,games=2351};
        var r=new Row{keep_percentage=90,opening_hand_winrate=57};
        Expect(r.Advice(sample)=="建议留","keep"); r.keep_percentage=9; r.opening_hand_winrate=47;
        Expect(r.Advice(sample)=="建议换","toss"); r.opening_hand_winrate=62;
        Expect(r.Advice(sample)=="看搭配","conflict"); r.keep_percentage=null;
        Expect(r.Advice(sample)=="待判断","missing");
        Console.WriteLine("PASS synthetic");
    }
    [STAThread] static void Main(string[] args) {
        Console.OutputEncoding=Encoding.UTF8;
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        Synthetic(); TailChecks.Run(); MatchingChecks.Run(); GameChecks.Run(); MatchChecks.Run(); HistoryChecks.Run();
        if(args.Contains("--native")) {
            try { GameChecks.Switch(); }
            catch(Exception ex) {
                for(var e=ex;e!=null;e=e.InnerException) {
                    Console.Error.WriteLine(e.GetType().Name);
                    try {Console.Error.WriteLine(e.Message);} catch(Exception) {}
                    Console.Error.WriteLine(e.StackTrace);
                }
                Environment.ExitCode=1;
            }
            return;
        }
        if(args.Length==0) return;
        if(args.Contains("--switch")) { MatchingChecks.SwitchDeck(); return; }
        var t=new HdtTracker(); t.LoadCards(); var deck=t.Current();
        Console.WriteLine("HDT {0} cards, {1} / {2}",t.Dbf.Count,deck.Name,deck.Size);
        var repo=new Repository(".work/cache");
        bool online=args.Contains("--online");
        Entry[] pool=online ? repo.Pool(true) : repo.Pool(false);
        if(args.Contains("--history")) { MatchingChecks.History(t,pool,args.Contains("--fetch")); return; }
        var entry=Entry.Find(pool,deck);
        Expect(entry!=null,"No reference deck");
        Console.WriteLine("Pool {0}, reference {1} {2} {3}",pool.Length,entry.deck_id,entry.rank,entry.format);
        var stats=online ? repo.Fetch(entry,"PRIEST",true) : repo.Fetch(entry,"PRIEST",false);
        Expect(stats.Valid(entry,"PRIEST") && !stats.Valid(entry,"MAGE"),"matchup validation");
        Console.WriteLine("{0} games, {1} rows",stats.games,stats.rows.Length);
        bool rendered=false; int total=0,hands=0,fit=0,three=0,four=0,closed=0;
        foreach(var file in Directory.GetFiles(t.LogDir,"Power_old.log",SearchOption.AllDirectories).OrderByDescending(x=>x)) {
            var g=new GameReader();
            foreach(string line in File.ReadLines(file)) {
                var previous=g.Current;
                g.Feed(line);
                if(previous!=null && g.Current==null) closed++;
                if(previous!=null || g.Current==null) continue;
                var h=g.Current; hands++;
                if(h.Ids.Length==3) three++; else if(h.Ids.Length==4) four++;
                Expect(h.Ids.All(x=>x!="" && !x.Contains("COIN") && x!="GAME_005"),"invalid card");
                if(deck.Fits(h)) {
                    fit++;
                    if(fit==1) Console.WriteLine(h.Opponent+" "+string.Join(" ",h.Ids.Select(x=>t.Name(x))));
                    if(h.Opponent=="PRIEST" && h.Ids.Length==3) {
                        if(!rendered) { VisualChecks.Render(t,deck,entry,stats,h); rendered=true; } foreach(var id in h.Ids) {
                            var row=entry.StatFor(stats,id,t.Dbf[id]); if(row==null)continue;
                            Console.WriteLine("{0} {1} {2} {3}",t.Name(id),row.keep_percentage,row.opening_hand_winrate,row.Advice(stats));
                        }
                    }
                }
            }
            total+=g.Starts;
        }
        Console.WriteLine("Starts {0}, offers {1}, first {2}, coin {3}, fit {4}, closed {5}",total,hands,three,four,fit,closed);
        Expect(hands>0 && closed==hands && fit>0,"log replay"); if(args.Contains("--ui")) VisualChecks.Smoke();
    }
}
