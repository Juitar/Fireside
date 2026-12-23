using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Mulligan {
internal sealed class RecordedSlot {
    public int Position,Age;
    public string Origin,Id;
    public string Source() {
        switch(Origin) {
            case "Kept": return "起手留牌";
            case "Replaced": return "换入";
            case "Coin": return "幸运币";
            case "Returned": return "回手";
            case "Created": return "生成";
            default: return "抽入";
        }
    }
}
internal sealed class GameRecord {
    public string Key, Date, Class, Opponent, Format, DeckName, DeckKey, Result;
    public int Round;
    public int RequiredSize() {
        if(Seen.Contains("JAIL_430")) return 20;
        if(Seen.Contains("REV_018")) return 40;
        return 0;
    }
    public string KnownBuild() {
        if(Opponent=="WARRIOR" && Seen.Contains("JAIL_384")) return RequiredSize()==40?"40 张霍格战":"霍格战";
        if(RequiredSize()==40) return "40 张王子"+Classes.Label(Opponent);
        if(RequiredSize()==20) return "阿扎莉娜"+Classes.Label(Opponent);
        return null;
    }
    public bool First;
    public string[] Seen, Plays, Clues, Hogger;
    public RecordedSlot[] Hand;
    public Candidate[] Picks;
    public static GameRecord From(string session,MatchState match) {
        var h=match.Opening;
        if(h==null || !h.Constructed || !h.StartTime.HasValue) return null;
        string folder=Path.GetFileName(session);
        DateTime start;
        if(!DateTime.TryParseExact(folder,"'Hearthstone_'yyyy_MM_dd_HH_mm_ss",CultureInfo.InvariantCulture,
            DateTimeStyles.None,out start)) start=Directory.GetCreationTime(session);
        var time=start.Date+h.StartTime.Value;
        if(time<start.AddMinutes(-1)) time=time.AddDays(1);
        var game=new GameRecord {
            Key=folder+"/"+h.StartTime.Value,Date=time.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture),
            Class=h.Class,Opponent=h.Opponent,Format=h.Format,First=h.Ids.Length==3,
            DeckName=match.Selected==null?null:match.Selected.Name,DeckKey=match.Selected==null?null:match.Selected.LibraryId,Round=(match.Turn+1)/2,Result=match.Result,
            Plays=match.PublicPlays(),Hand=match.FinalHand()
        };
        match.RecordEvidence(game);
        return game;
    }
}
internal sealed class HistoryStore {
    readonly string path;
    public readonly List<GameRecord> Items=new List<GameRecord>();
    public string Error;
    readonly JavaScriptSerializer json=new JavaScriptSerializer {MaxJsonLength=32*1024*1024};
    public HistoryStore(string home) {
        path=Path.Combine(home,"matches.json");
        if(!File.Exists(path)) return;
        try {
            var data=json.Deserialize<GameRecord[]>(File.ReadAllText(path));
            foreach(var item in data) {
                DateTime time;
                if(item==null || string.IsNullOrEmpty(item.Key) || item.Seen==null || item.Plays==null ||
                    !DateTime.TryParseExact(item.Date,"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out time)
                    || item.Seen.Concat(item.Plays).Any(string.IsNullOrEmpty)) throw new InvalidDataException();
                if(item.Picks!=null) item.Picks=item.Picks.Where(p=>p!=null && !string.IsNullOrEmpty(p.Code) &&
                    OpponentMatcher.Encode(new Entry {format=item.Format,player_class=item.Opponent,deck_list=p.Cards})==p.Code).ToArray();
                Items.Add(item);
            }
        } catch(Exception) { Error="无法读取对局记录，已保留原文件"; unreadable=true; }
    }
    bool unreadable;
    public bool Add(IEnumerable<GameRecord> records) {
        var fresh=new List<GameRecord>();
        foreach(var r in records.Where(x=>x!=null)) {
            var prior=Items.FirstOrDefault(x=>x.Key==r.Key);
            if(prior==null) { Items.Add(r); fresh.Add(r); continue; }
            if(prior.DeckKey==null && r.DeckKey!=null) {
                prior.DeckKey=r.DeckKey; prior.DeckName=r.DeckName; fresh.Add(prior);
            }
            // Enrich records made by versions which ignored copy provenance.
            if(prior.Clues!=null || r.Clues==null || r.Seen.Length<prior.Seen.Length) continue;
            if(!prior.Seen.SequenceEqual(r.Seen) || r.RequiredSize()!=0) prior.Picks=null;
            prior.Seen=r.Seen; prior.Clues=r.Clues; prior.Hogger=r.Hogger;
            fresh.Add(prior);
        }
        if(fresh.Count==0) return false;
        Items.Sort((a,b)=>string.CompareOrdinal(b.Date,a.Date));
        Save(); return true;
    }
    public void Save() {
        if(unreadable) return;
        string tmp=path+".tmp";
        try {
            File.WriteAllText(tmp,json.Serialize(Items));
            if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
            Error=null;
        } catch(Exception) { Error="记录暂未写入磁盘，请检查存储目录"; }
    }
    // Replay only the latest game session. Keep the selection timeline separate from the live reader.
    public static List<GameRecord> Replay(string session,GameTracker tracker) {
        var result=new List<GameRecord>();
        string file=Path.Combine(session,"Decks.log");
        string[] lines=new string[0];
        if(tracker!=null && File.Exists(file)) {
            try { using(var reader=new StreamReader(Tracker.Shared(file))) lines=reader.ReadToEnd().Split('\n'); }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        var readerGame=new GameReader();
        readerGame.Finished=m=>{
            var h=m.Opening;
            if(!h.StartTime.HasValue) return;
            if(lines.Length>0) {
                var selection=lines.TakeWhile(line=>{
                    TimeSpan clock;
                    if(line.Length<10 || !TimeSpan.TryParse(line.Substring(2,8),out clock)) return true;
                    double delta=(clock-h.StartTime.Value).TotalSeconds;
                    return delta<=0 && delta>=-43200 || delta>43200;
                });
                string reason;
                using(var input=new StringReader(string.Join("\n",selection))) m.Selected=tracker.ReadSelection(input,h,out reason);
            }
            var item=GameRecord.From(session,m);
            if(item!=null) result.Add(item);
        };
        using(var input=new StreamReader(Tracker.Shared(Path.Combine(session,"Power.log")))) {
            string line;
            while((line=input.ReadLine())!=null) readerGame.Feed(line);
        }
        return result;
    }
}

internal sealed class Candidate {
    public string Name,Code;
    public int Hits,Games;
    public int[][] Cards;
    public bool Tied;
}
internal static class OpponentMatcher {
    static readonly Dictionary<string,int> heroes=new Dictionary<string,int> {
        {"WARRIOR",7},{"SHAMAN",1066},{"ROGUE",930},{"PALADIN",671},{"HUNTER",31},{"DRUID",274},
        {"WARLOCK",893},{"MAGE",637},{"PRIEST",813},{"DEMONHUNTER",56550},{"DEATHKNIGHT",78065}
    };
    static void Write(Stream s,int number) {
        while(number>=128) { s.WriteByte((byte)((number&127)|128)); number>>=7; }
        s.WriteByte((byte)number);
    }
    internal static string Encode(Entry e) {
        int hero;
        if(e==null || e.player_class==null || !heroes.TryGetValue(e.player_class,out hero) ||
           (e.format!="wild" && e.format!="standard") || e.deck_list==null || e.deck_list.Length>40 ||
           e.deck_list.Any(c=>c==null || c.Length!=2 || c[0]<=0 || c[1]<1 || c[1]>2) ||
           e.deck_list.Select(c=>c[0]).Distinct().Count()!=e.deck_list.Length ||
           !(e.Size==30 || (e.Size==20 && e.deck_list.Any(c=>c[0]==126055)) ||
             (e.Size==40 && e.deck_list.Any(c=>c[0]==79767)))) return null;
        using(var s=new MemoryStream()) {
            Write(s,0); Write(s,1); Write(s,e.format=="wild"?1:2); Write(s,1); Write(s,hero);
            for(int copies=1;copies<=2;copies++) {
                var ids=e.deck_list.Where(x=>x[1]==copies).Select(x=>x[0]).OrderBy(id=>id).ToArray();
                Write(s,ids.Length);
                foreach(int id in ids) Write(s,id);
            }
            Write(s,0); Write(s,0); // no multi-copy group or sideboard in the public main list
            return Convert.ToBase64String(s.ToArray());
        }
    }
    // Some public Wild lists are labelled only "Other <class>". Name the reference
    // from combinations in its complete list, never from a single opposing play.
    internal static string Name(Entry e) {
        switch(e.archetype_name) {
            case "Ramp Druid": return "跳费德";
            case "C'Thun Demon Hunter": return "克苏恩恶魔猎手";
            case "Квест жрец": return "任务牧";
            case "Coin Rogue": return "硬币贼";
            case "C'Thun Shaman": return "克苏恩萨";
            case "BBB Control Death Knight": return "三血控制死骑";
            case "Chef Druid": return "大厨德";
            case "C'Thun Warlock": return "克苏恩术";
            case "Herald Shaman": return "先驱萨";
            case "Aura Paladin": return "光环骑";
            case "Azalina Priest": return "阿扎莉娜牧";
            case "Contraband Mage": return "走私法";
            case "Контроль воин": return "控制战";
            case "Святой Паладин": return "神圣骑";
            case "Cannon Warrior": return "火炮战";
        }
        if(!string.IsNullOrWhiteSpace(e.archetype_name) && !e.archetype_name.StartsWith("Other ")) return e.archetype_name;
        var ids=new HashSet<int>(e.deck_list.Select(c=>c[0]));
        switch(e.player_class) {
            case "PALADIN": if(ids.Contains(111644) && ids.Contains(111647)) return "圣契骑"; break;
            case "PRIEST":
                if(ids.Contains(64429) && (ids.Contains(64443) || ids.Contains(102718))) return "暗牧";
                if(ids.Contains(39941) && ids.Contains(42804)) return "巴内斯复活牧";
                break;
            case "WARRIOR": if(ids.Contains(2043) && ids.Contains(55401)) return "海盗战"; break;
            case "WARLOCK": if(ids.Contains(64723) && ids.Contains(43128)) return "野猪术"; break;
            case "DRUID": if(ids.Contains(113168) && ids.Contains(113173)) return "光子炮台德"; break;
            case "MAGE": if(ids.Contains(108328) && (ids.Contains(50120) || ids.Contains(113057))) return "元素法"; break;
        }
        return Classes.Label(e.player_class)+"参考套牌";
    }
    public static Candidate[] Find(GameRecord game,Tracker tracker,IEnumerable<Entry> pool) {
        int size=game.RequiredSize();
        var lists=pool.Where(e=>e!=null && e.player_class==game.Opponent && e.format==game.Format)
            .Select(e=>new {Entry=e,Code=Encode(e)}).Where(x=>x.Code!=null && (size==0 || x.Entry.Size==size))
            .GroupBy(x=>x.Code).Select(g=>g.OrderByDescending(x=>x.Entry.total_games).First()).ToArray();
        var evidence=game.Seen.Where(tracker.Dbf.ContainsKey).GroupBy(id=>tracker.Dbf[id]).ToDictionary(g=>g.Key,g=>g.Count());
        var freq=lists.SelectMany(x=>x.Entry.deck_list).GroupBy(c=>c[0]).ToDictionary(g=>g.Key,g=>g.Count());
        var ranked=lists.Select(x=>{
            var e=x.Entry;
            int hits=0; double weight=0;
            foreach(var c in e.deck_list) {
                int n;
                if(!evidence.TryGetValue(c[0],out n)) continue;
                int shared=Math.Min(n,c[1]);
                hits+=shared;
                weight+=shared*Math.Log((lists.Length+1.0)/freq[c[0]]);
            }
            return new {Pick=new Candidate {Name=Name(e),Code=x.Code,Hits=hits,Games=e.total_games,Cards=e.deck_list},Weight=Math.Round(weight,7)};
        }).Where(x=>x.Pick.Hits>0).OrderByDescending(x=>x.Pick.Hits).ThenByDescending(x=>x.Weight)
            .ThenByDescending(x=>x.Pick.Games).ThenBy(x=>x.Pick.Code,StringComparer.Ordinal).Take(4).ToArray();
        foreach(var r in ranked) r.Pick.Tied=ranked.Any(x=>x!=r && x.Pick.Hits==r.Pick.Hits && x.Weight==r.Weight);
        return ranked.Take(3).Select(x=>x.Pick).ToArray();
    }
}
}
