using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Mulligan {
internal sealed class GameTracker : Tracker {
    readonly string home, configPath;
    readonly Dictionary<int,string> ids=new Dictionary<int,string>(), heroes=new Dictionary<int,string>();
    public bool RestartNeeded;
    public GameTracker(string home,string gameDir=null) {
        this.home=home;
        if(gameDir!=null) LogDir=Path.Combine(gameDir,"Logs"); // isolated log replay
        else configPath=GameSetup.ConfigPath;
    }
    internal void SetDirectory(string dir) {
        if(!GameSetup.Installed(dir)) throw new IOException("请选择炉石安装目录下的 Hearthstone.exe。");
        File.WriteAllText(Path.Combine(home,"game-path.txt"),dir);
        LogDir=Path.Combine(dir,"Logs");
    }
    internal void Configure() {
        if(configPath==null) return;
        if(LogDir==null) {
            var dir=GameSetup.Locate(home);
            if(dir!=null) LogDir=Path.Combine(dir,"Logs");
        }
        if(LogDir!=null && GameSetup.EnableLogs(configPath))
            RestartNeeded=System.Diagnostics.Process.GetProcessesByName("Hearthstone").Length>0;
    }
    public override void LoadCards() {
        ids.Clear(); heroes.Clear();
        using(var stream=typeof(GameTracker).Assembly.GetManifestResourceStream("Cards.tsv.gz"))
        using(var zip=new GZipStream(stream,CompressionMode.Decompress))
        using(var reader=new StreamReader(zip,Encoding.UTF8)) {
            string line;
            while((line=reader.ReadLine())!=null) {
                var row=line.Split('\t');
                int dbf=int.Parse(row[0]);
                ids[dbf]=row[1]; Dbf[row[1]]=dbf; Names[row[1]]=row[3];
                if(row.Length>4) Costs[row[1]]=int.Parse(row[4]);
                if(row.Length>6) { Rarities[row[1]]=row[5]; Effects[row[1]]=row[6]; }
                if(row[2]!="") heroes[dbf]=row[2];
            }
        }
        Configure();
    }
    string DeckFile {
        get {
            string session=LogTail.Latest(LogDir);
            return session==null?null:Path.Combine(session,"Decks.log");
        }
    }
    public override long Stamp {
        get {
            try {
                string file=DeckFile;
                if(file==null) return 0;
                var info=new FileInfo(file);
                return file.GetHashCode() ^ (info.Exists ? info.LastWriteTimeUtc.Ticks ^ info.Length : 0);
            } catch(IOException) { return -1; } catch(UnauthorizedAccessException) { return -1; }
        }
    }
    static int ReadNumber(Stream stream) {
        int value=0;
        for(int shift=0;shift<=28;shift+=7) {
            int b=stream.ReadByte();
            if(b<0 || (shift==28 && b>7)) throw new FormatException();
            value|=(b&127)<<shift;
            if(b<128) return value;
        }
        throw new FormatException();
    }
    // Deckstrings use unsigned varints, grouped by copy count. Sideboards are not part of the opening deck.
    internal Deck Decode(string code,string name,string key) {
        if(string.IsNullOrEmpty(code) || code.Length>4096) return null;
        try {
            using(var s=new MemoryStream(Convert.FromBase64String(code))) {
                if(s.ReadByte()!=0 || ReadNumber(s)!=1) return null;
                int format=ReadNumber(s);
                string cls;
                if((format!=1 && format!=2) || ReadNumber(s)!=1 || !heroes.TryGetValue(ReadNumber(s),out cls)) return null;
                var d=new Deck {Class=cls,Name=string.IsNullOrWhiteSpace(name)?Classes.Label(cls)+"套牌":name,
                    HsId=key,Code=code,Format=format==1?"wild":"standard"};
                for(int block=1;block<=3;block++) {
                    int count=ReadNumber(s);
                    if(count>100) return null;
                    for(int i=0;i<count;i++) {
                        int dbf=ReadNumber(s), copies=block==3?ReadNumber(s):block;
                        string id;
                        if(dbf<=0 || copies<1 || copies>100 || d.Cards.ContainsKey(dbf)) return null;
                        // Keep unfamiliar new cards in the denominator, without inventing a Power.log ID for them.
                        if(!ids.TryGetValue(dbf,out id)) id="DBF_"+dbf;
                        d.Cards[dbf]=copies; d.Copies[id]=copies; d.Ids.Add(id);
                    }
                }
                if(d.Size==0 || d.Size>100) return null;
                int extra=s.ReadByte();
                if(extra==1) {
                    for(int block=1;block<=3;block++) {
                        int count=ReadNumber(s);
                        if(count>100) return null;
                        for(int i=0;i<count;i++) {
                            ReadNumber(s); if(block==3) ReadNumber(s); ReadNumber(s);
                        }
                    }
                } else if(extra>1) return null;
                if(s.Position!=s.Length) return null;
                d.ListKey=string.Join(",",d.Cards.OrderBy(x=>x.Key).Select(x=>x.Key+"x"+x.Value));
                d.Key=key+"/"+cls+"/"+format+"/"+d.ListKey;
                return d;
            }
        } catch(FormatException) { return null; }
    }
    static readonly Regex Line=new Regex(@"^[A-Z]\s+(\d\d:\d\d:\d\d)(?:\.\d+)?\s+(.*)$",RegexOptions.Compiled);
    static readonly Regex Id=new Regex(@"^#\s*Deck ID:\s*(\d+)",RegexOptions.Compiled);
    static double Seconds(TimeSpan a,TimeSpan b) {
        double delta=(a-b).TotalSeconds;
        return delta>43200?delta-86400:delta< -43200?delta+86400:delta;
    }
    internal Deck ReadSelection(TextReader reader,Hand hand,out string reason,Dictionary<string,Deck> library=null) {
        var known=new Dictionary<string,Deck>();
        string line,name=null,key=null;
        Deck selected=null;
        bool selecting=false, explicitSelection=false;
        TimeSpan queued=TimeSpan.Zero;
        while((line=reader.ReadLine())!=null) {
            var match=Line.Match(line);
            if(!match.Success) continue;
            string text=match.Groups[2].Value.Trim();
            if(text.StartsWith("Finding Game With Deck:")) {
                selected=null; selecting=explicitSelection=true; name=key=null;
                if(!TimeSpan.TryParse(match.Groups[1].Value,out queued)) selecting=false;
            } else if(text.StartsWith("Finding Game With Hero:")) {
                selecting=false; explicitSelection=true; selected=null; name=key=null;
            } else if(text.StartsWith("Deck Contents Received:") || text.StartsWith("Finished Editing Deck:")) {
                selecting=false; name=key=null;
            } else if(text.StartsWith("###")) {
                if(name!=null) selecting=false;
                name=text.Substring(3).Trim(); key=null;
            } else if(name!=null && Id.IsMatch(text)) key=Id.Match(text).Groups[1].Value;
            else if(name!=null && text.StartsWith("AAE",StringComparison.Ordinal)) {
                Deck item=Decode(text,name,key);
                if(selecting) selected=item;
                if(library!=null && item!=null) library[item.LibraryId]=item;
                if(key!=null) {
                    if(item!=null) known[key]=item;
                    else known.Remove(key);
                }
                selecting=false; name=key=null;
            }
        }
        if(hand==null) {
            reason=selected!=null?"炉石选牌记录":explicitSelection?"等待炉石写入完整套牌代码":"进入对战后，自动识别套牌、提示留牌并记牌。";
            return selected;
        }
        if(explicitSelection) {
            if(selected==null) { reason="等待炉石写入完整套牌代码"; return null; }
            // Compare local log clocks across midnight, and never borrow a queue from before the previous game.
            double age=hand.StartTime.HasValue?Seconds(hand.StartTime.Value,queued):double.PositiveInfinity;
            if(age < -10 || age>900 || (hand.PreviousStart.HasValue && Seconds(queued,hand.PreviousStart.Value)<=0)) {
                reason="等待本局选牌记录"; return null;
            }
            if(!selected.Fits(hand)) { reason="本局职业或起手牌和套牌代码不符"; return null; }
            reason="炉石套牌代码已核对"; return selected;
        }
        // Collection dumps are not selections. Only a unique matching list can identify the hand.
        var candidates=known.Values.Where(x=>x.Fits(hand)).GroupBy(x=>x.ListKey).Select(x=>x.First()).Take(2).ToArray();
        if(candidates.Length==1) { reason="炉石牌库与起手牌唯一匹配"; return candidates[0]; }
        reason=candidates.Length==0?"等待炉石选牌记录":"多套牌符合起手，等待炉石选牌记录";
        return null;
    }
    // Browsing is independent of the queue selection. Keep the last collection
    // locally so that a fresh, still-empty log cannot wipe the offline shelf.
    public override Deck[] Collection() {
        var collection=new Dictionary<string,Deck>();
        string source=DeckFile, cache=Path.Combine(home,"collection.tsv");
        bool fullList=false;
        if(File.Exists(source)) using(var reader=new StreamReader(Shared(source))) {
            string raw=reader.ReadToEnd(), reason;
            fullList=raw.Contains("Deck Contents Received:");
            using(var input=new StringReader(raw.Substring(0,raw.LastIndexOf('\n')+1)))
                ReadSelection(input,null,out reason,collection);
        }
        // A single queue or edit cannot invalidate the rest of the saved collection.
        bool hasUpdates=collection.Count>0;
        if((!fullList || !hasUpdates) && File.Exists(cache)) {
            foreach(string line in File.ReadLines(cache)) {
                var cols=line.Split('\t');
                if(cols.Length!=3) continue;
                var d=Decode(cols[2],cols[1],cols[0]);
                if(d!=null && !collection.ContainsKey(d.LibraryId)) collection[d.LibraryId]=d;
            }
        }
        if(hasUpdates) {
            try {
                string text=string.Join("\n",collection.Values.Select(d=>d.HsId+"\t"+d.Name.Replace('\t',' ')+"\t"+d.Code));
                if(!File.Exists(cache) || File.ReadAllText(cache)!=text) {
                    File.WriteAllText(cache+".tmp",text);
                    if(File.Exists(cache)) File.Replace(cache+".tmp",cache,null); else File.Move(cache+".tmp",cache);
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        return collection.Values.ToArray();
    }
    public override Deck Resolve(Hand hand,out string reason) {
        if(hand!=null && !hand.Constructed) { reason="本局不属于标准或狂野构筑"; return null; }
        if(LogDir==null) { reason="未找到炉石安装目录，请到「设置 → 常规与数据」定位炉石。"; return null; }
        string file=DeckFile;
        if(!File.Exists(file)) {
            reason=RestartNeeded?"已启用选牌日志，请重启炉石一次。":"进入对战后，自动识别套牌、提示留牌并记牌。";
            return null;
        }
        RestartNeeded=false;
        using(var f=Shared(file)) {
            f.Position=Math.Max(0,f.Length-1024*1024);
            using(var r=new StreamReader(f,Encoding.UTF8)) {
                string data=r.ReadToEnd();
                // A partly flushed base64 line can look like a complete, shorter deck.
                using(var lines=new StringReader(data.Substring(0,data.LastIndexOf('\n')+1)))
                    return ReadSelection(lines,hand,out reason);
            }
        }
    }
}
}
