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
    public string Name, Class, Key;
    public Dictionary<int,int> Cards = new Dictionary<int,int>();
    public HashSet<string> Ids = new HashSet<string>();
    public int Size { get { return Cards.Values.Sum(); } }
    public bool Fits(Hand h) {
        return h != null && h.Class == Class && h.Ids.All(Ids.Contains);
    }
}

internal class Tracker {
    public readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HearthstoneDeckTracker");
    public string LogDir;
    public Dictionary<string,int> Dbf = new Dictionary<string,int>();
    public Dictionary<string,string> Names = new Dictionary<string,string>();
    public string Name(string id) { string name; return Names.TryGetValue(id, out name) ? name : id; }
    public static FileStream Shared(string file) {
        return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }
    public void LoadCards() {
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
                } else if(r.Name=="Tag") naming=r.GetAttribute("name")=="CARDNAME";
                else if(naming && id!=null && (r.Name=="zhCN" || r.Name=="enUS")) {
                    bool zh=r.Name=="zhCN";
                    string val=r.ReadString();
                    if(!zh) en=val;
                    if(zh || !Names.ContainsKey(id)) Names[id]=string.IsNullOrEmpty(val) ? en ?? id : val;
                }
            }
        }
    }
    XElement Read(string file) { using(var f=Shared(Path.Combine(Root,file))) return XElement.Load(f); }
    public long Stamp {
        get { return File.GetLastWriteTimeUtc(Path.Combine(Root,"config.xml")).Ticks ^
                File.GetLastWriteTimeUtc(Path.Combine(Root,"PlayerDecks.xml")).Ticks; }
    }
    static string VersionOf(XElement version) {
        return version==null ? "" : string.Join(".",new[]{"Major","Minor","Build","Revision"}.Select(k=>(string)version.Element(k) ?? "0"));
    }
    public Deck Current() {
        var cfg=Read("config.xml");
        LogDir=Path.Combine((string)cfg.Element("HearthstoneDirectory") ?? "", "Logs");
        string key=(string)cfg.Element("ActiveDeckIdString");
        var deck=Read("PlayerDecks.xml").Elements("Deck").FirstOrDefault(x=>(string)x.Element("DeckId")==key);
        if(deck==null) return null;
        var result=new Deck { Name=(string)deck.Element("Name"), Class=((string)deck.Element("Class") ?? "").ToUpperInvariant() };
        string ver=VersionOf(deck.Element("SelectedVersion"));
        if(ver!="" && ver!=VersionOf(deck.Element("Version"))) {
            var old=deck.Elements("DeckHistory").Elements("Deck").FirstOrDefault(x=>VersionOf(x.Element("Version"))==ver);
            if(old==null) return null;
            deck=old;
        }
        foreach(var card in deck.Elements("Cards").Elements("Card")) {
            string id=(string)card.Element("Id"); int dbf;
            if(!Dbf.TryGetValue(id,out dbf)) throw new InvalidDataException("HDT 卡牌库中缺少 "+id);
            result.Ids.Add(id);
            result.Cards[dbf]=(int)card.Element("Count");
        }
        result.Key=key+"/"+ver+"/"+string.Join(",",result.Cards.OrderBy(x=>x.Key).Select(x=>x.Key+"x"+x.Value));
        return result.Size>0 ? result : null;
    }
}

internal class Hand {
    public string Class, Opponent;
    public string[] Ids;
}

internal class GameReader {
    // Choice entries can still say UNKNOWN. The earlier SHOW_ENTITY carries the visible card id.
    static readonly Regex Entity = new Regex(@"(?:FULL_ENTITY - Creating ID=|SHOW_ENTITY - Updating Entity=(?:\[.*? id=)?)(\d+)(?: [^\r\n]*?\])? CardID=(\w*)", RegexOptions.Compiled);
    static readonly Regex Choice = new Regex(@"Entities\[(\d+)\]=\[.*? id=(\d+) .*?cardId=(\w*) player=(\d+)", RegexOptions.Compiled);
    static readonly Regex Tags = new Regex(@"^tag=(CONTROLLER|CARDTYPE|CLASS) value=(\w+)", RegexOptions.Compiled);
    Dictionary<string,string> cards=new Dictionary<string,string>(), heroes=new Dictionary<string,string>();
    string controller, heroClass, owner;
    bool hero, reading, active;
    List<string> offer=new List<string>();
    int count;
    public Hand Current;
    public int Starts;
    public void Clear() {
        Current=null; active=false; cards.Clear(); heroes.Clear(); reading=false;
        count=0; offer.Clear(); owner=controller=heroClass=null; hero=false;
    }
    public void Feed(string line) {
        if(line.Contains("GameState.DebugPrintPower() - CREATE_GAME")) { Clear(); active=true; Starts++; return; }
        if(!active) return;
        if((line.Contains("GameState.SendChoices()") && line.Contains("ChoiceType=MULLIGAN")) ||
           line.Contains("tag=STEP value=MAIN_") || line.Contains("tag=STATE value=COMPLETE")) { Clear(); return; }
        if(Current!=null) return;
        int sep=line.IndexOf("GameState.DebugPrintPower() - ",StringComparison.Ordinal);
        if(sep>=0) {
            string s=line.Substring(sep+"GameState.DebugPrintPower() - ".Length).TrimStart();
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
            offer.Clear(); count=0; owner=null;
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
        if(offer.Count!=count) return;
        string other=owner=="1"?"2":"1";
        if(!heroes.ContainsKey(owner) || !heroes.ContainsKey(other)) return;
        var ids=offer.Where(x=>x!="GAME_005" && !x.Contains("COIN")).ToArray();
        if((ids.Length==3 || ids.Length==4) && ids.All(x=>x.Length>0))
            Current=new Hand { Class=heroes[owner], Opponent=heroes[other], Ids=ids };
    }
}

internal class LogTail {
    public GameReader Game=new GameReader();
    string path, pending="";
    long position;
    DateTime nextCheck, created;
    Decoder decoder=Encoding.UTF8.GetDecoder();
    byte[] buf=new byte[65536];
    char[] chars=new char[65538];
    public bool Live { get { return path!=null; } }
    public void Poll(string root) {
        if(DateTime.UtcNow>=nextCheck) {
            nextCheck=DateTime.UtcNow.AddSeconds(1);
            var newest=Directory.Exists(root) ? Directory.GetDirectories(root,"Hearthstone_*").OrderByDescending(x=>x).FirstOrDefault() : null;
            string file=newest==null ? null : Path.Combine(newest,"Power.log");
            if(!File.Exists(file)) file=null;
            if(file!=path || (file!=null && File.GetCreationTimeUtc(file)!=created)) {
                path=file; Game.Clear(); pending=""; decoder.Reset(); position=0;
                if(file!=null) {
                    created=File.GetCreationTimeUtc(file);
                    position=Math.Max(0,new FileInfo(file).Length-1024*1024);
                }
            }
        }
        if(path==null) return;
        using(var f=Tracker.Shared(path)) {
            if(f.Length<position) { position=0; Game.Clear(); pending=""; decoder.Reset(); }
            f.Position=position;
            for(int block=0;block<16;block++) {
                int n=f.Read(buf,0,buf.Length);
                if(n==0) break;
                position+=n;
                string[] lines=(pending+new string(chars,0,decoder.GetChars(buf,0,n,chars,0))).Split('\n');
                pending=lines[lines.Length-1];
                for(int i=0;i<lines.Length-1;i++) Game.Feed(lines[i].TrimEnd('\r'));
            }
        }
    }
}
}
