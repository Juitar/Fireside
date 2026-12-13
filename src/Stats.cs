using System;
using System.Linq;
using System.Net;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;
using System.Globalization;

namespace Mulligan {
internal class Envelope<T> { public T data {get;set;} }
internal class Entry {
    public string deck_id {get;set;}
    public string format {get;set;}
    public string player_class {get;set;}
    public string rank {get;set;}
    public int total_games {get;set;}
    public int slices_with_data {get;set;}
    public int[][] deck_list {get;set;}
    public string RankName {
        get { switch(rank) { case "legend": return "传说"; case "diamond_4to1": return "钻石 4–1"; case "diamond": return "钻石"; default:return "青铜–黄金"; } }
    }
    public bool Matches(Deck d) {
        if(d==null || player_class!=d.Class || deck_list==null || deck_list.Length!=d.Cards.Count) return false;
        return deck_list.All(x=>x!=null && x.Length==2 && d.Cards.ContainsKey(x[0]) && d.Cards[x[0]]==x[1])
            && deck_list.Select(x=>x[0]).Distinct().Count()==d.Cards.Count;
    }
    public static Entry Find(IEnumerable<Entry> pool,Deck d) {
        return pool.Where(x=>x.slices_with_data>0 && x.Matches(d))
          .OrderBy(x=>x.rank=="bronze_gold"?1:0).ThenByDescending(x=>x.total_games).FirstOrDefault();
    }
}
internal class Row {
    public string card_id {get;set;}
    public int dbf_id {get;set;}
    public double? keep_percentage {get;set;}
    public double? opening_hand_winrate {get;set;}
    public static string Pct(double? x) { return x.HasValue ? x.Value.ToString("0.0",CultureInfo.InvariantCulture)+"%" : "—"; }
    public string Advice(Stats stats) {
        if(!keep_percentage.HasValue || !opening_hand_winrate.HasValue || stats==null || !stats.base_winrate.HasValue || stats.games<200) return "待判断";
        double impact=opening_hand_winrate.Value-stats.base_winrate.Value;
        if(keep_percentage>=70 && impact>=-2) return "建议留";
        if(keep_percentage<=30 && impact<=2) return "建议换";
        return "看搭配";
    }
}
internal class Stats {
    public string source {get;set;}
    public string deck_id {get;set;}
    public string format {get;set;}
    public string rank {get;set;}
    public string opponent_class {get;set;}
    public string[] opponent_classes {get;set;}
    public string scope {get;set;}
    public string period {get;set;}
    public string initiative {get;set;}
    public string as_of {get;set;}
    public int games {get;set;}
    public bool no_data {get;set;}
    public bool stale {get;set;}
    public double? base_winrate {get;set;}
    public Row[] rows {get;set;}
    public bool Cached;
    public string ScopeName { get { return scope=="deck"?"此套牌":scope=="archetype"?"同体系":"同职业"; } }
    public string DateLabel { get { return (as_of??"").Length>=10 ? as_of.Substring(5,5).Replace("-","/") : ""; } }
    public Row Get(string id) { return rows.FirstOrDefault(x=>x.card_id==id); }
    public bool Valid(Entry e,string opponent) {
        DateTimeOffset stamp;
        return source=="hsreplay" && deck_id==e.deck_id && format==e.format && rank==e.rank &&
            opponent_class==opponent && period=="last_30_days" && initiative=="all" &&
            !no_data && games>0 && (scope=="deck" || scope=="archetype" || scope=="class") &&
            DateTimeOffset.TryParse(as_of,out stamp) && stamp>=DateTimeOffset.UtcNow.AddDays(-7) &&
            rows!=null && rows.Length>0 && rows.All(r=>r!=null && !string.IsNullOrEmpty(r.card_id) &&
              !(r.keep_percentage<0 || r.keep_percentage>100 || r.opening_hand_winrate<0 || r.opening_hand_winrate>100));
    }
}
internal static class Classes {
    public static readonly Dictionary<string,string> Labels=new Dictionary<string,string> {
        {"any","全职业"},{"DEATHKNIGHT","死亡骑士"},{"DEMONHUNTER","恶魔猎手"},{"DRUID","德鲁伊"},
        {"HUNTER","猎人"},{"MAGE","法师"},{"PALADIN","圣骑士"},{"PRIEST","牧师"},{"ROGUE","潜行者"},
        {"SHAMAN","萨满"},{"WARLOCK","术士"},{"WARRIOR","战士"}
    };
    public static string Label(string key) { return key!=null && Labels.ContainsKey(key) ? Labels[key] : "未知职业"; }
}
internal class Repository {
    const string Base="https://api.kolodahearthstone.com/v1/hsreplay/mulligan";
    readonly string cache;
    public Repository(string path) { cache=path; Directory.CreateDirectory(path); }
    public static T Parse<T>(string raw) {
        return new JavaScriptSerializer().Deserialize<Envelope<T>>(raw).data;
    }
    static string Download(string url) {
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.Timeout=6500; req.ReadWriteTimeout=6500; req.UserAgent="HDT-MulliganCompanion/1.0";
        req.AutomaticDecompression=DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using(var response=req.GetResponse())
        using(var s=new StreamReader(response.GetResponseStream(),Encoding.UTF8)) {
            string data=s.ReadToEnd();
            if(data.Length>2000000) throw new InvalidDataException("数据过大");
            return data;
        }
    }
    T Load<T>(string name,string url,Func<T,bool> valid,bool refresh) where T:class {
        string file=Path.Combine(cache,name+".json");
        T prior=null;
        if(File.Exists(file) && File.GetLastWriteTimeUtc(file)>DateTime.UtcNow.AddDays(-7)) {
            try {
                var parsed=Parse<T>(File.ReadAllText(file));
                if(parsed!=null && valid(parsed)) prior=parsed;
            } catch(Exception) { prior=null; }
        }
        if(!refresh && prior!=null && File.GetLastWriteTimeUtc(file)>DateTime.UtcNow.AddHours(-6)) return prior;
        try {
            string raw=Download(url);
            var item=Parse<T>(raw);
            if(item==null || !valid(item)) throw new InvalidDataException("没有可用的统计");
            string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllText(tmp,raw);
                if(File.Exists(file)) File.Replace(tmp,file,null); else File.Move(tmp,file);
            } catch(IOException) { if(File.Exists(tmp)) File.Delete(tmp); }
            return item;
        } catch(Exception) {
            if(prior==null) throw;
            var s=prior as Stats;
            if(s!=null) s.Cached=true;
            return prior;
        }
    }
    public Entry[] Pool(bool refresh) {
        return Load<Entry[]>("decks",Base+"/decks?limit=1000",p=>p.Length>0,refresh);
    }
    public Stats Fetch(Entry e,string opponent,bool refresh) {
        if(!Regex.IsMatch(e.deck_id,@"^[a-zA-Z0-9]{8,40}$") || !Regex.IsMatch(e.rank,@"^(legend|diamond_4to1|diamond|bronze_gold)$") ||
           (e.format!="standard" && e.format!="wild") || !Classes.Labels.ContainsKey(opponent)) throw new InvalidDataException();
        string key=e.deck_id+"_"+e.format+"_"+e.rank+"_"+opponent;
        string url=Base+"?deck="+e.deck_id+"&format="+e.format+"&rank="+e.rank+"&opponent_class="+opponent+"&period=last_30_days&initiative=all";
        return Load<Stats>(key,url,s=>s.Valid(e,opponent),refresh);
    }
}
}
