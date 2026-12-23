using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Mulligan {
internal class Deck {
    public string Name, Class, Key, HsId, ListKey, Format, Code;
    public string LibraryId { get { return !string.IsNullOrEmpty(HsId) && HsId!="0"?"hs/"+HsId:"list/"+Class+"/"+Format+"/"+ListKey; } }
    public Dictionary<string,int> Copies = new Dictionary<string,int>();
    public Dictionary<int,int> Cards = new Dictionary<int,int>();
    public HashSet<string> Ids = new HashSet<string>();
    public int Size { get { return Cards.Values.Sum(); } }
    public bool Fits(Hand h) {
        if(h==null || h.Class!=Class || h.Ids==null || h.Ids.Length==0) return false;
        // Only exempt a generated slot when the log identifies its creator and this deck contains it.
        if(h.Generated!=null && h.Generated.Any(x=>x) && !Ids.Contains("JAIL_430")) return false;
        var original=h.Ids.Where((id,i)=>!h.FromAzalina(i));
        foreach(var group in original.GroupBy(x=>x)) {
            int available;
            if(!Copies.TryGetValue(group.Key,out available) || group.Count()>available) return false;
        }
        return true;
    }
}

internal abstract class Tracker {
    public abstract long Stamp { get; }
    public virtual long SelectionStamp { get { return 0; } }
    public abstract void LoadCards();
    public abstract Deck Resolve(Hand hand,out string reason);
    public virtual Deck[] Collection() { return new Deck[0]; }
    public string LogDir;
    public readonly Dictionary<string,string> Effects=new Dictionary<string,string>(), Rarities=new Dictionary<string,string>();
    public readonly Dictionary<string,int> Costs=new Dictionary<string,int>();
    public int Cost(string id) { int cost; return Costs.TryGetValue(id,out cost)?cost:-1; }
    public Dictionary<string,int> Dbf = new Dictionary<string,int>();
    public Dictionary<string,string> Names = new Dictionary<string,string>();
    public string Name(string id) { string name; return Names.TryGetValue(id, out name) ? name : id; }
    public static FileStream Shared(string file) {
        return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }
}

internal class HdtTracker : Tracker {
    public readonly string Root;
    public HdtTracker(string root=null) {
        Root=root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"HearthstoneDeckTracker");
    }
    string SelectionLog { get { return Path.Combine(Root,"Logs","hdt_log.txt"); } }
    public override long SelectionStamp { get { return File.GetLastWriteTimeUtc(SelectionLog).Ticks; } }
    public override void LoadCards() {
        using(var f = Shared(Path.Combine(Root,"CardDefs","CardDefs.base.xml")))
        using(var r = XmlReader.Create(f, new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit })) {
            string id=null, en=null;
            bool naming=false;
            while(r.Read()) {
                if(r.NodeType == XmlNodeType.EndElement && r.Name=="Tag") naming=false;
                if(r.NodeType != XmlNodeType.Element) continue;
                if(r.Name=="Entity") {
                    id=r.GetAttribute("CardID"); en=null; naming=false;
                    int n;
                    if(id!=null && int.TryParse(r.GetAttribute("ID"),out n)) Dbf[id]=n;
                } else if(r.Name=="Tag") {
                    string tag=r.GetAttribute("name");
                    naming=tag=="CARDNAME";
                    int cost;
                    if(tag=="COST" && id!=null && int.TryParse(r.GetAttribute("value"),out cost)) Costs[id]=cost;
                } else if(naming && id!=null && (r.Name=="zhCN" || r.Name=="enUS")) {
                    bool zh=r.Name=="zhCN";
                    string val=r.ReadString();
                    if(!zh) en=val;
                    if(zh || !Names.ContainsKey(id)) Names[id]=string.IsNullOrEmpty(val) ? en ?? id : val;
                }
            }
        }
    }
    XElement Read(string file) { using(var f=Shared(Path.Combine(Root,file))) return XElement.Load(f); }
    public override long Stamp {
        get { return File.GetLastWriteTimeUtc(Path.Combine(Root,"config.xml")).Ticks ^
                File.GetLastWriteTimeUtc(Path.Combine(Root,"PlayerDecks.xml")).Ticks; }
    }
    static string VersionOf(XElement version) {
        return version==null ? "" : string.Join(".",new[]{"Major","Minor","Build","Revision"}.Select(k=>(string)version.Element(k) ?? "0"));
    }
    public override Deck[] Collection() {
        return Read("PlayerDecks.xml").Elements("Deck").Select(ParseDeck).Where(d=>d!=null).ToArray();
    }
    public Deck Current() {
        string reason;
        return Resolve(null,out reason);
    }
    public override Deck Resolve(Hand hand,out string reason) {
        var cfg=Read("config.xml");
        LogDir=Path.Combine((string)cfg.Element("HearthstoneDirectory") ?? "", "Logs");
        var items=Read("PlayerDecks.xml").Elements("Deck");
        string key=(string)cfg.Element("ActiveDeckIdString");
        if(hand==null) {
            reason="HDT 当前选择";
            return ParseDeck(items.FirstOrDefault(x=>(string)x.Element("DeckId")==key));
        }
        if(!hand.Constructed) { reason="本局不属于标准或狂野构筑"; return null; }
        string hint=RecentSelection(hand);
        var decks=items.Where(x=>string.Equals((string)x.Element("Class"),hand.Class,StringComparison.OrdinalIgnoreCase))
            .Select(ParseDeck).Where(x=>x!=null);
        return Identify(decks,hand,hint,key,out reason);
    }
    internal static Deck Identify(IEnumerable<Deck> decks,Hand hand,string hint,string activeKey,out string reason) {
        var fits=decks.Where(x=>x.Fits(hand)).ToList();
        if(!string.IsNullOrEmpty(hint)) {
            // If a fresh, explicit id is unknown, wait for HDT to finish updating PlayerDecks.xml.
            fits=fits.Where(x=>x.HsId==hint).ToList();
            reason="本局套牌 ID 已核对";
            if(fits.Count==0) { reason="本局套牌 ID 与本地牌表不符，等待 HDT 同步"; return null; }
        } else {
            reason="按职业和起手牌识别";
            if(fits.Count==0) { reason="本地没有符合本局职业和起手牌的套牌"; return null; }
        }
        if(fits.Select(x=>x.ListKey).Distinct().Count()>1) {
            reason="多套牌符合起手，等待本局套牌 ID";
            return null;
        }
        return fits.FirstOrDefault(x=>x.Key.StartsWith(activeKey+"/",StringComparison.Ordinal)) ?? fits[0];
    }
    string RecentSelection(Hand hand) {
        if(!hand.StartTime.HasValue || !File.Exists(SelectionLog)) return null;
        try {
            var modified=File.GetLastWriteTime(SelectionLog);
            if(modified<DateTime.Now.AddMinutes(-4)) return null;
            using(var file=Shared(SelectionLog)) {
                file.Position=Math.Max(0,file.Length-192*1024);
                using(var reader=new StreamReader(file,Encoding.UTF8)) return SelectionAt(reader,hand.StartTime.Value);
            }
        } catch(IOException) { return null; } catch(UnauthorizedAccessException) { return null; }
    }
    static readonly Regex SelectedId=new Regex(@"AutoSelectDeckById >> Trying to select deck for id=(\d+)",RegexOptions.Compiled);
    internal static string SelectionAt(TextReader reader,TimeSpan start) {
        string pending=null,confirmed=null,line;
        while((line=reader.ReadLine())!=null) {
            bool game=line.Contains("HandleGameStart >> --- Game start ---");
            bool end=line.Contains("HandleGameEnd >>");
            if(!game && !end && !line.Contains("AutoSelectDeckById >> Trying")) continue;
            TimeSpan clock;
            if(line.Length<9 || !TimeSpan.TryParse(line.Substring(0,8),out clock)) continue;
            double delta=(clock-start).TotalSeconds;
            if(delta>43200) delta-=86400;
            if(delta< -43200) delta+=86400;
            if(delta< -120 || delta>8) continue;
            if(game) {
                if(Math.Abs(delta)<=8) confirmed=pending;
                pending=null;
            } else if(end) pending=null;
            else {
                var match=SelectedId.Match(line);
                pending=match.Success && match.Groups[1].Value!="0"?match.Groups[1].Value:null;
            }
        }
        return confirmed ?? pending;
    }
    internal Deck ParseDeck(XElement deck) {
        if(deck==null || new[]{"Archived","IsArenaDeck","IsDungeonDeck","IsDuelsDeck"}.Any(k=>(string)deck.Element(k)=="true")) return null;
        string key=(string)deck.Element("DeckId");
        var result=new Deck { Name=(string)deck.Element("Name"), HsId=(string)deck.Element("HsId"),
            Class=((string)deck.Element("Class") ?? "").ToUpperInvariant() };
        string ver=VersionOf(deck.Element("SelectedVersion"));
        if(ver!="" && ver!=VersionOf(deck.Element("Version"))) {
            deck=deck.Elements("DeckHistory").Elements("Deck").FirstOrDefault(x=>VersionOf(x.Element("Version"))==ver);
            if(deck==null) return null;
        }
        foreach(var card in deck.Elements("Cards").Elements("Card")) {
            string id=(string)card.Element("Id"); int dbf,n;
            if(string.IsNullOrEmpty(id) || !Dbf.TryGetValue(id,out dbf) ||
                !int.TryParse((string)card.Element("Count"),out n) || n<1 || n>100) return null;
            result.Ids.Add(id);
            result.Copies[id]=n;
            result.Cards[dbf]=n;
        }
        result.ListKey=string.Join(",",result.Cards.OrderBy(x=>x.Key).Select(x=>x.Key+"x"+x.Value));
        result.Key=key+"/"+ver+"/"+result.ListKey;
        return result.Size>0 ? result : null;
    }
}

internal class Hand {
    public string Class, Opponent, Format, GameType;
    public TimeSpan? StartTime,PreviousStart;
    public bool Constructed {
        get {
            return (Format==null || Format=="standard" || Format=="wild") &&
                (GameType==null || GameType=="GT_RANKED" || GameType=="GT_CASUAL" || GameType=="GT_FRIENDLY" || GameType=="GT_VS_AI");
        }
    }
    public string[] Ids;
    public bool[] Generated;
    public bool FromAzalina(int i) { return Generated!=null && i<Generated.Length && Generated[i]; }
}

internal class GameReader {
    // Choice entries can still say UNKNOWN. The earlier SHOW_ENTITY carries the visible card id.
    static readonly Regex Entity = new Regex(@"(?:FULL_ENTITY - Creating ID=|SHOW_ENTITY - Updating Entity=(?:\[.*? id=)?)(\d+)(?: [^\r\n]*?\])? CardID=(\w*)", RegexOptions.Compiled);
    static readonly Regex Choice = new Regex(@"Entities\[(\d+)\]=\[.*? id=(\d+) .*?cardId=(\w*) player=(\d+)", RegexOptions.Compiled);
    static readonly Regex Tags = new Regex(@"^tag=(CONTROLLER|CARDTYPE|CLASS) value=(\w+)", RegexOptions.Compiled);
    Dictionary<string,string> cards=new Dictionary<string,string>(), heroes=new Dictionary<string,string>();
    string controller, heroClass, owner, format, gameType;
    TimeSpan? startTime,lastStart,previousStart;
    bool hero, reading, active;
    public MatchState Match;
    public Action<MatchState> Finished;
    readonly List<int> slots=new List<int>();
    List<string> offer=new List<string>();
    int count;
    public Hand Current;
    public int Starts;
    public void Clear() {
        Current=null; Match=null; active=false; format=gameType=null; startTime=null; cards.Clear(); heroes.Clear(); reading=false;
        count=0; offer.Clear(); slots.Clear(); owner=controller=heroClass=null; hero=false;
    }
    public void Feed(string line) {
        if(line.Contains("GameState.DebugPrintPower() - CREATE_GAME")) {
            Clear(); Match=new MatchState(); active=true; Starts++; previousStart=lastStart;
            TimeSpan clock;
            if(line.Length>=10 && TimeSpan.TryParse(line.Substring(2,8),out clock)) startTime=clock;
            lastStart=startTime;
            return;
        }
        if(Match==null) return;
        if(line.Contains("GameState.DebugPrintPower() - ") && line.Contains("tag=STATE value=COMPLETE")) {
            var done=Match; Clear();
            if(Finished!=null && done.Opening!=null && done.Opening.Constructed) Finished(done);
            return;
        }
        if(line.Contains("GameState.DebugPrintGame() - PlayerID=")) Match.Player(line);
        int sep=line.IndexOf("GameState.DebugPrintPower() - ",StringComparison.Ordinal);
        string s=sep<0?null:line.Substring(sep+"GameState.DebugPrintPower() - ".Length).TrimStart();
        if(s!=null) Match.Feed(s);
        if(!active) return;
        if((line.Contains("GameState.SendChoices()") && line.Contains("ChoiceType=MULLIGAN")) ||
           (s!=null && s.Contains("tag=STEP value=MAIN_"))) { Current=null; active=false; return; }
        if(line.Contains("GameState.DebugPrintGame() - FormatType=FT_")) {
            format=line.Substring(line.LastIndexOf('=')+4).Trim().ToLowerInvariant(); return;
        }
        if(line.Contains("GameState.DebugPrintGame() - GameType=")) {
            gameType=line.Substring(line.LastIndexOf('=')+1).Trim(); return;
        }
        if(Current!=null) return;
        if(s!=null) {
            if(s.StartsWith("FULL_ENTITY") || s.StartsWith("SHOW_ENTITY")) {
                reading=true; controller=heroClass=null; hero=false;
                var m=Entity.Match(s);
                if(m.Success && m.Groups[2].Length>0) cards[m.Groups[1].Value]=m.Groups[2].Value;
            } else if(reading && s.StartsWith("tag=")) {
                var t=Tags.Match(s);
                if(t.Success) {
                    string key=t.Groups[1].Value, val=t.Groups[2].Value;
                    if(key=="CONTROLLER") controller=val;
                    if(key=="CARDTYPE") hero=val=="HERO";
                    if(key=="CLASS") heroClass=val;
                    if(hero && controller!=null && heroClass!=null) heroes[controller]=heroClass;
                }
            } else reading=false;
        }
        if(!line.Contains("GameState.DebugPrintEntityChoices()")) return;
        if(line.Contains("ChoiceType=")) {
            offer.Clear(); slots.Clear(); count=0; owner=null;
            var n=Regex.Match(line,@"ChoiceType=MULLIGAN .*?CountMax=(\d+)");
            if(n.Success) count=int.Parse(n.Groups[1].Value);
            return;
        }
        if(count<3 || count>5) return;
        var c=Choice.Match(line);
        if(!c.Success || int.Parse(c.Groups[1].Value)!=offer.Count) return;
        string player=c.Groups[4].Value;
        if(owner!=null && owner!=player) { count=0; return; }
        owner=player;
        string id=c.Groups[3].Value;
        if(id=="" && !cards.TryGetValue(c.Groups[2].Value,out id)) id="";
        offer.Add(id);
        slots.Add(int.Parse(c.Groups[2].Value));
        if(offer.Count!=count) return;
        string other=owner=="1"?"2":"1";
        if(!heroes.ContainsKey(owner) || !heroes.ContainsKey(other)) return;
        var positions=Enumerable.Range(0,count).Where(i=>offer[i]!="GAME_005" && !offer[i].Contains("COIN")).ToArray();
        var ids=positions.Select(i=>offer[i]).ToArray();
        if((ids.Length==3 || ids.Length==4) && ids.All(x=>x.Length>0)) {
            int playerId=int.Parse(owner);
            Current=new Hand { Generated=positions.Select(i=>Match.IsCopy(slots[i],playerId)).ToArray(), Class=heroes[owner], Opponent=heroes[other], Ids=ids, Format=format, GameType=gameType, StartTime=startTime, PreviousStart=previousStart };
            Match.Begin(Current,playerId);
        }
    }
}

internal class LogTail {
    public GameReader Game=new GameReader();
    public Action<string,MatchState> Finished;
    public string Session { get { return path==null?null:Path.GetDirectoryName(path); } }
    GameReader NewReader() {
        return new GameReader {Finished=m=>{ if(Finished!=null) Finished(Session,m); }};
    }
    string path, pending="";
    long position;
    DateTime nextCheck, created;
    Decoder decoder=Encoding.UTF8.GetDecoder();
    byte[] buf=new byte[65536];
    char[] chars=new char[65538];
    public bool CaughtUp { get; private set; }
    // Resume a match even if its opening is many megabytes behind the tail.
    static long ResumeAt(string path) {
        const string start="GameState.DebugPrintPower() - CREATE_GAME";
        const string finish="GameState.DebugPrintPower() - TAG_CHANGE Entity=GameEntity tag=STATE value=COMPLETE";
        using(var file=Tracker.Shared(path)) {
            byte[] block=new byte[131072];
            long end=file.Length;
            while(end>0) {
                long pos=Math.Max(0,end-block.Length);
                file.Position=pos;
                string data=Encoding.ASCII.GetString(block,0,file.Read(block,0,(int)(end-pos)));
                int begin=data.LastIndexOf(start,StringComparison.Ordinal);
                int done=data.LastIndexOf(finish,StringComparison.Ordinal);
                int marker=Math.Max(begin,done);
                if(marker>=0) {
                    int nl=data.LastIndexOf('\n',marker);
                    if(nl>=0 || pos==0) return pos+nl+1;
                }
                if(pos==0) break;
                end=pos+256;
            }
            return 0;
        }
    }
    public bool Live { get { return path!=null; } }
    internal static string Latest(string root) {
        return Directory.Exists(root) ? Directory.GetDirectories(root,"Hearthstone_*").OrderByDescending(x=>x,StringComparer.Ordinal).FirstOrDefault() : null;
    }
    public void Poll(string root) {
        if(DateTime.UtcNow>=nextCheck) {
            nextCheck=DateTime.UtcNow.AddSeconds(1);
            var newest=Latest(root);
            string file=newest==null ? null : Path.Combine(newest,"Power.log");
            if(!File.Exists(file)) file=null;
            if(file!=path || (file!=null && File.GetCreationTimeUtc(file)!=created)) {
                path=file; Game=NewReader(); pending=""; decoder.Reset(); position=0;
                if(file!=null) {
                    created=File.GetCreationTimeUtc(file);
                    position=ResumeAt(file);
                }
            }
        }
        CaughtUp=false;
        if(path==null) return;
        using(var f=Tracker.Shared(path)) {
            if(f.Length<position) { position=0; Game=NewReader(); pending=""; decoder.Reset(); }
            f.Position=position;
            for(int block=0;block<16;block++) {
                int n=f.Read(buf,0,buf.Length);
                if(n==0) break;
                position+=n;
                string[] lines=(pending+new string(chars,0,decoder.GetChars(buf,0,n,chars,0))).Split('\n');
                pending=lines[lines.Length-1];
                for(int i=0;i<lines.Length-1;i++) Game.Feed(lines[i].TrimEnd('\r'));
            }
            CaughtUp=position>=f.Length;
        }
    }
}
}
