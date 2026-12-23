using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mulligan;

internal static class HistoryChecks {
    static void Check(bool ok,string label) { if(!ok) throw new Exception(label); }
    static Entry Make(Deck d) {
        return new Entry {player_class=d.Class,format=d.Format,total_games=1200,
            deck_list=d.Cards.Select(p=>new[]{p.Key,p.Value}).ToArray()};
    }
    static void CopyEvidence() {
        var m=new MatchState();
        Action<int,int,string> deck=(n,player,id)=>{
            m.Feed("FULL_ENTITY - Creating ID="+n+" CardID="+id);
            m.Feed("tag=ZONE value=DECK"); m.Feed("tag=CONTROLLER value="+player);
        };
        deck(7,1,"ETC_080"); deck(11,1,"JAIL_430"); deck(16,1,"SW_448");
        deck(44,2,"JAIL_384"); deck(45,2,""); deck(46,2,"");
        m.Feed("BLOCK_START BlockType=TRIGGER Entity=11");
        foreach(int n in new[]{82,88,93,94}) {
            deck(n,1,"");m.Feed("TAG_CHANGE Entity="+n+" tag=DISPLAYED_CREATOR value=11");
        }
        m.Feed("SHOW_ENTITY - Updating Entity=88 CardID=JAIL_384");
        m.Feed("tag=CREATOR_DBID value=126055");m.Feed("tag=COPIED_FROM_ENTITY_ID value=44");
        m.Begin(new Hand {Ids=new[]{"A","B","C"}},1);
        Action<int,int,string> legendary=(n,from,id)=>{
            deck(n,1,id);m.Feed("tag=CREATOR value=88");m.Feed("tag=CREATOR_DBID value=126002");
            m.Feed("tag=COPIED_FROM_ENTITY_ID value="+from);
        };
        legendary(131,82,"SCH_259"); legendary(132,16,"SW_448");
        legendary(134,93,"ETC_080"); legendary(140,7,"ETC_080");
        legendary(141,999,"UNKNOWN_SOURCE");
        var v=m.Snapshot();
        Check(v.Hogger.Length==2 && v.Clues.Contains("SCH_259") && !v.Clues.Contains("SW_448") &&
            !v.Clues.Contains("UNKNOWN_SOURCE"),"Hogger traces only Azalina slots and ignores unlinked or own originals");
        Check(v.Cards["SCH_259"]==2 && v.Cards["ETC_080"]==4 && v.EnemyCopies["ETC_080"]==2 &&
            v.Unknown==1 && !v.EnemyCopies.ContainsKey("SW_448"),"split own and opposing copies within the same named row");
        Check(m.Evidence().Length==3 && m.Evidence().Count(id=>id=="JAIL_384")==1,"no double-count of direct reveal");
        m.Feed("SHOW_ENTITY - Updating Entity=82 CardID=SCH_259");
        m.Feed("tag=COPIED_FROM_ENTITY_ID value=45");
        m.Feed("TAG_CHANGE Entity=82 tag=ZONE value=HAND");
        m.Feed("SHOW_ENTITY - Updating Entity=45 CardID=SCH_259");
        Check(m.Evidence().Count(id=>id=="SCH_259")==1 && m.Snapshot().Cards["SCH_259"]==1,"late reveal and draw reconcile with earlier clue");
        m.Feed("SHOW_ENTITY - Updating Entity=46 CardID=ETC_080");
        Check(m.Evidence().Count(id=>id=="ETC_080")==1,"unlinked clue cannot inflate direct count");
        deck(155,1,"GDB_142");m.Feed("tag=CREATOR value=88");
        m.Feed("TAG_CHANGE Entity=155 tag=COPIED_FROM_ENTITY_ID value=94");
        Check(m.Evidence().Contains("GDB_142"),"late source tag for a hidden copied slot");
        deck(160,1,"CYCLE");m.Feed("tag=COPIED_FROM_ENTITY_ID value=161");
        deck(161,1,"CYCLE");m.Feed("tag=COPIED_FROM_ENTITY_ID value=160");
        Check(!m.Evidence().Contains("CYCLE"),"broken cyclic links do not establish provenance");
        Console.WriteLine("PASS Hogger -> Azalina -> opposing deck, identical names, stale links and late reveals");
    }

    public static void Run() {
        CopyEvidence();
        string home=Directory.CreateDirectory(Path.Combine(".work","records-"+Guid.NewGuid().ToString("N"))).FullName;
        string session=Directory.CreateDirectory(Path.Combine(home,"Logs","Hearthstone_2026_01_01_23_50_00")).FullName;
        var t=new GameTracker(home,home); t.LoadCards();
        const string code="AAECAaoICJvUB9OeBsODB/SqB4LUB4jdB9C/B9DbBwuPvgfJwAfm/QfI5QexsAfA/wfXlwfgnQftrAft5ga3/gcAAA==";
        var deck=t.Decode(code,"test","1");
        var game=new GameReader();
        var lines=new List<string>();
        Action<string> add=line=>{lines.Add(line);game.Feed(line);};
        Action<string> power=s=>add("D 00:01:10.0000000 GameState.DebugPrintPower() - "+s);
        GameRecord record=null;
        game.Finished=m=>record=GameRecord.From(session,m);
        power("CREATE_GAME");
        add("GameState.DebugPrintGame() - FormatType=FT_STANDARD");
        add("GameState.DebugPrintGame() - PlayerID=1, PlayerName=TestUser#1234");
        for(int i=1;i<=2;i++) {
            power("FULL_ENTITY - Creating ID="+(70+i)+" CardID=HERO_0"+i);
            power("tag=CONTROLLER value="+i); power("tag=CARDTYPE value=HERO");
            power("tag=CLASS value="+(i==1?"SHAMAN":"WARRIOR"));
        }
        for(int i=10;i<=15;i++) {
            power("FULL_ENTITY - Creating ID="+i+" CardID=");
            power("tag=CONTROLLER value="+(i==15?2:1)); power("tag=ZONE value=DECK");
        }
        power("BLOCK_START BlockType=TRIGGER Entity=1");
        for(int i=0;i<3;i++) power("SHOW_ENTITY - Updating Entity="+(20+i)+" CardID=TEST_A");
        string choice="GameState.DebugPrintEntityChoices() - ";
        add(choice+"id=1 ChoiceType=MULLIGAN CountMin=0 CountMax=3");
        for(int i=0;i<3;i++) add(choice+"Entities["+i+"]=[entityName=X id="+(20+i)+" zone=HAND zonePos=1 cardId=TEST_A player=2]");
        power("TAG_CHANGE Entity=GameEntity tag=STEP value=MAIN_READY");
        power("TAG_CHANGE Entity=GameEntity tag=TURN value=9");
        power("SHOW_ENTITY - Updating Entity=10 CardID=CATA_722");
        power("SHOW_ENTITY - Updating Entity=11 CardID=CATA_722");
        power("CHANGE_ENTITY - Updating Entity=12 CardID=CS2_029");
        power("SHOW_ENTITY - Updating Entity=12 CardID=CS2_029");
        power("SHOW_ENTITY - Updating Entity=13 CardID=GAME_005");
        power("TAG_CHANGE Entity=15 tag=CONTROLLER value=1");
        power("SHOW_ENTITY - Updating Entity=15 CardID=CS2_029");
        power("FULL_ENTITY - Creating ID=88 CardID=CS2_029");
        power("tag=CONTROLLER value=1"); power("tag=CREATOR value=10"); power("tag=ZONE value=HAND");
        foreach(int id in new[]{10,10,88})
            power("BLOCK_START BlockType=PLAY Entity=[entityName=X id="+id+" zone=HAND zonePos=2 cardId="+(id==88?"CS2_029":"CATA_722")+" player=1]");
        power("TAG_CHANGE Entity=88 tag=ZONE value=GRAVEYARD");
        power("TAG_CHANGE Entity=14 tag=ZONE value=HAND");
        power("TAG_CHANGE Entity=14 tag=ZONE_POSITION value=1");
        power("TAG_CHANGE Entity=TestUser#1234 tag=PLAYSTATE value=LOST");
        power("TAG_CHANGE Entity=GameEntity tag=STATE value=COMPLETE");
        Check(record!=null && record.Date=="2026-01-02 00:01:10" && record.Result=="胜利" && record.Round==5,"finish, midnight and result from opponent");
        Check(record.Seen.SequenceEqual(new[]{"CATA_722","CATA_722"}) && record.Plays.Length==3,"two copies, no repeat/coin/generated/stolen/transformed/unknown evidence");
        Check(record.Hand[0].Position==1 && record.Hand[0].Id==null && record.Hand[0].Source()=="抽入","unrevealed hand slots keep provenance only");
        var correct=Make(deck); var wrong=Make(deck);wrong.player_class="DRUID";
        var other=Make(deck);other.format="wild";
        var duplicate=Make(deck);duplicate.total_games=9999;Array.Reverse(duplicate.deck_list);
        var variant=Make(deck);
        var pair=variant.deck_list.First(c=>c[0]==t.Dbf["CATA_722"]);
        pair[1]=1;variant.deck_list=variant.deck_list.Concat(new[]{new[]{t.Dbf["CS2_029"],1}}).ToArray();
        var pool=new[]{wrong,other,variant,correct,duplicate};
        var found=OpponentMatcher.Find(record,t,pool);
        Check(found.Length==2 && found[0].Hits==2 && found[1].Hits==1 && found[0].Games==9999,"rank by confirmed counts and deduplicate lists");
        Check(correct.Matches(t.Decode(found[0].Code,"","")),"copy deckstring round trip");
        Check(OpponentMatcher.Find(record,t,new[]{wrong,other}).Length==0,"class and format required");
        Check(OpponentMatcher.Encode(new Entry {player_class="MAGE",format="wild",deck_list=new[]{new[]{1,2}}})==null,"reject incomplete reference");
        var prince=new GameRecord {Opponent="SHAMAN",Format="standard",Seen=new[]{"CATA_722","REV_018"}};
        Check(OpponentMatcher.Find(prince,t,pool).Length==0,"known 40-card build excludes 30-card reference");
        record.Picks=found;
        string powerFile=Path.Combine(session,"Power.log");
        File.WriteAllLines(powerFile,lines);
        var replay=HistoryStore.Replay(session,t);
        var store=new HistoryStore(home);
        Check(store.Add(new[]{record}) && !store.Add(replay),"live and replay deduplication");
        var loaded=new HistoryStore(home);
        Check(loaded.Items.Single().Picks[0].Code==found[0].Code && !File.ReadAllText(Path.Combine(home,"matches.json")).Contains("TestUser"),"offline candidates without names");
        var old=loaded.Items.Single();
        old.Clues=null;old.Seen=new[]{"CATA_722"};
        Check(loaded.Add(replay) && loaded.Items.Count==1 && old.Seen.Length==2 && old.Picks==null &&
            !loaded.Add(replay),"upgrade incomplete historical evidence once and invalidate old estimates");
        var tail=new LogTail(); int completed=0;
        tail.Finished=(dir,m)=>{ if(m.Evidence().Length==2) completed++; };
        tail.Poll(t.LogDir);
        File.AppendAllLines(powerFile,lines);
        tail.Poll(t.LogDir);tail.Poll(t.LogDir);
        Check(completed==1,"new live game captured once after resume");
        Directory.Delete(home,true);
        Console.WriteLine("PASS game history, visible evidence, outcome, duplicate handling, persistence, ranked alternatives and export");
    }
}
