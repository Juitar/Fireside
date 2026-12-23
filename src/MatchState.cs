using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mulligan {
// One instance per CREATE_GAME. Only consume GameState, never its PowerTaskList echo.
internal sealed class MatchState {
    sealed class Entity {
        public int Number, Owner, OriginalOwner, Position, Entered, Creator, CopiedFrom, DealtTo;
        public string Card, OriginalId, Zone;
        public HandOrigin Origin;
        public bool CreatedByAzalina, HoggerCopy, Transformed;
    }
    sealed class Play {
        public string Card;
        public int Number;
    }
    readonly Dictionary<int,Entity> entities=new Dictionary<int,Entity>();
    readonly List<Play> plays=new List<Play>();
    Entity reading;
    bool initial=true;
    int mulligansDone;
    int me;
    public Hand Opening { get; private set; }
    public int Turn { get; private set; }
    public int Revision { get; private set; }
    public bool Playing { get; private set; }
    public Deck Selected;
    readonly Dictionary<string,int> players=new Dictionary<string,int>();
    public string Result="未知";
    public void Player(string line) {
        var info=Regex.Match(line,@"PlayerID=([12]), PlayerName=(.+)$");
        if(info.Success) players[info.Groups[2].Value.Trim()]=Number(info.Groups[1].Value);
    }
    void Outcome(string s) {
        var tag=Regex.Match(s,@"^TAG_CHANGE Entity=(.*?) tag=PLAYSTATE value=(WON|LOST|TIED|CONCEDED)\b");
        int player;
        if(me==0 || !tag.Success || !players.TryGetValue(tag.Groups[1].Value,out player)) return;
        string state=tag.Groups[2].Value;
        Result=state=="TIED"?"平局":(player==me)==(state=="WON")?"胜利":"失败";
    }
    // A copy's creator is the effect, not the card it copied. Walk the latter
    // link backwards, and stop at an original card or an Azalina deck slot.
    sealed class Sources {
        public readonly Dictionary<int,string> Inferred=new Dictionary<int,string>();
        public readonly HashSet<int> FromOpponent=new HashSet<int>();
        public string[] Seen,Clues,Hogger;
    }
    bool AzalinaSlot(Entity card) {
        Entity creator;
        return card.OriginalOwner==0 && card.DealtTo==me &&
            (card.CreatedByAzalina || (entities.TryGetValue(card.Creator,out creator) &&
             creator.OriginalId=="JAIL_430" && creator.OriginalOwner==me));
    }
    Sources ResolveSources() {
        var info=new Sources();
        var direct=entities.Values.Where(c=>c.OriginalOwner==3-me && Usable(c.OriginalId))
            .OrderBy(c=>c.Number).Select(c=>c.OriginalId).ToList();
        var traced=new Dictionary<int,string>();
        var unlinked=new Dictionary<int,string>();
        var hogger=new HashSet<string>();
        foreach(var copy in entities.Values.Where(c=>Usable(c.OriginalId) && (c.CopiedFrom!=0 || AzalinaSlot(c)))) {
            var current=copy;
            var path=new HashSet<int>();
            bool byHogger=false;
            while(path.Add(current.Number)) {
                if(current.OriginalOwner!=0) {
                    if(current.OriginalOwner==3-me && current!=copy) {
                        if(current.OriginalId==null) traced[current.Number]=copy.OriginalId;
                        info.FromOpponent.UnionWith(path);
                        if(byHogger) hogger.Add(copy.OriginalId);
                    }
                    break;
                }
                if(AzalinaSlot(current)) {
                    // Before the slot itself is drawn, Hogger can reveal its identity.
                    if(current.OriginalId==null) info.Inferred[current.Number]=copy.OriginalId;
                    if(current.CopiedFrom==0) {
                        unlinked[current.Number]=copy.OriginalId;
                        info.FromOpponent.UnionWith(path);
                        if(byHogger) hogger.Add(copy.OriginalId);
                        break;
                    }
                }
                Entity parent,creator;
                if(current.CopiedFrom==0 || !entities.TryGetValue(current.CopiedFrom,out parent) ||
                    parent.Transformed || (parent.OriginalId!=null && parent.OriginalId!=copy.OriginalId)) break;
                if(current.HoggerCopy || (entities.TryGetValue(current.Creator,out creator) && creator.OriginalId=="JAIL_384"))
                    byHogger=true;
                current=parent;
            }
        }
        // A direct sighting and an unlinked Azalina slot may refer to the same
        // physical card. Count the larger multiset, never add both blindly.
        var extra=traced.Values.ToList();
        foreach(var g in unlinked.Values.GroupBy(x=>x)) {
            int count=g.Count()-direct.Count(id=>id==g.Key)-extra.Count(id=>id==g.Key);
            if(count>0) extra.AddRange(Enumerable.Repeat(g.Key,count));
        }
        info.Seen=direct.Concat(extra).ToArray();
        info.Clues=extra.ToArray();
        info.Hogger=extra.Where(hogger.Contains).Distinct().ToArray();
        return info;
    }
    static bool Usable(string id) { return !string.IsNullOrEmpty(id) && id!="GAME_005" && !id.Contains("COIN"); }
    public string[] Evidence() { return ResolveSources().Seen; }
    public void RecordEvidence(GameRecord record) {
        var info=ResolveSources();
        record.Seen=info.Seen; record.Clues=info.Clues; record.Hogger=info.Hogger;
    }
    public RecordedSlot[] FinalHand() {
        return entities.Values.Where(c=>c.Owner==3-me && c.Zone=="HAND")
            .OrderBy(c=>c.Position).ThenBy(c=>c.Number)
            .Select(c=>new RecordedSlot {Position=c.Position,Age=Math.Max(0,(Turn-c.Entered)/2),
                Origin=c.Origin.ToString(),Id=c.Card}).ToArray();
    }
    public string[] PublicPlays() { return plays.Where(p=>!string.IsNullOrEmpty(p.Card)).Select(p=>p.Card).ToArray(); }
    public void Begin(Hand hand,int player) {
        Opening=hand; me=player;
        // The initial deal is already in HAND when either player's choices arrive.
        // Mark entities, not positions. The client reorders the remaining hand after every play.
        var opening=entities.Values.Where(x=>x.Owner==3-me && x.Zone=="HAND").ToArray();
        foreach(var card in opening) {
            bool coin=card.Card=="GAME_005" || (card.Card??"").Contains("COIN") ||
                (opening.Length==5 && hand.Ids.Length==3 && card.Position==5 && card.OriginalOwner==0);
            card.Origin=coin?HandOrigin.Coin:HandOrigin.Kept;
        }
        Revision++;
    }
    public bool IsCopy(int number,int player) {
        Entity card,source;
        return entities.TryGetValue(number,out card) && card.Owner==player &&
            (card.CreatedByAzalina || (entities.TryGetValue(card.Creator,out source) &&
            source.Card=="JAIL_430" && source.Owner==player));
    }
    static readonly Regex Update=new Regex(@"^(?:FULL_ENTITY - Creating ID=|(?:SHOW|CHANGE)_ENTITY - Updating Entity=(?:\[.*? id=)?)(\d+)(?: .*?\])? CardID=(\w*)",RegexOptions.Compiled);
    static readonly Regex Change=new Regex(@"^(?:TAG_CHANGE |HIDE_ENTITY - )Entity=(?:\[.*? id=)?(\d+|GameEntity)(?: .*?\])? tag=(ZONE|ZONE_POSITION|CONTROLLER|CREATOR|DISPLAYED_CREATOR|COPIED_FROM_ENTITY_ID|CREATOR_DBID|TURN|STEP) value=(\w+)",RegexOptions.Compiled);
    static readonly Regex Tag=new Regex(@"^tag=(ZONE|ZONE_POSITION|CONTROLLER|CREATOR|DISPLAYED_CREATOR|COPIED_FROM_ENTITY_ID|CREATOR_DBID) value=(\w+)",RegexOptions.Compiled);
    static readonly Regex Played=new Regex(@"^BLOCK_START BlockType=PLAY Entity=\[.*? id=(\d+) zone=HAND .*?cardId=(\w*) player=(\d+)\]",RegexOptions.Compiled);
    static int Number(string s) { int n; return int.TryParse(s,out n)?n:0; }
    Entity Get(int number) {
        Entity card;
        if(!entities.TryGetValue(number,out card))
            entities[number]=card=new Entity {Number=number};
        return card;
    }
    void Set(Entity card,string key,string value) {
        switch(key) {
            case "CONTROLLER": card.Owner=Number(value); break;
            case "ZONE_POSITION": card.Position=Number(value); break;
            case "CREATOR": case "DISPLAYED_CREATOR":
                if(!card.Transformed && Number(value)>0) card.Creator=Number(value);
                break;
            case "COPIED_FROM_ENTITY_ID":
                if(!card.Transformed && card.CopiedFrom==0) card.CopiedFrom=Number(value);
                break;
            case "CREATOR_DBID":
                if(!card.Transformed) {
                    card.CreatedByAzalina|=value=="126055";
                    card.HoggerCopy|=value=="126002";
                }
                break;
            case "ZONE":
                if(card.Zone==value) return;
                if(value=="HAND") {
                    card.Entered=Math.Max(1,Turn);
                    if(card.Zone!=null) card.Position=0;
                    if(card.Zone=="PLAY" || card.Zone=="GRAVEYARD") card.Origin=HandOrigin.Returned;
                    else if(card.Zone=="DECK") card.Origin=Opening!=null && !Playing && mulligansDone<2 && card.Owner==3-me
                        ?HandOrigin.Replaced:HandOrigin.Drawn;
                    else card.Origin=HandOrigin.Created;
                }
                card.Zone=value;
                break;
            default: return;
        }
        // Freeze origin before the first trigger. Transform effects may assign a new creator much later.
        if(card.Zone=="DECK" && card.Owner!=0 && card.DealtTo==0) card.DealtTo=card.Owner;
        if(initial && card.Zone=="DECK") card.OriginalOwner=card.Creator==0 && card.CopiedFrom==0 && !card.CreatedByAzalina?card.Owner:0;
        Revision++;
    }
    public void Feed(string s) {
        if(s.StartsWith("tag=",StringComparison.Ordinal)) {
            if(reading!=null) {
                var tag=Tag.Match(s);
                if(tag.Success) Set(reading,tag.Groups[1].Value,tag.Groups[2].Value);
            }
            return;
        }
        reading=null;
        if(s.Contains(" tag=PLAYSTATE value=")) { Outcome(s); return; }
        if(s.StartsWith("TAG_CHANGE ",StringComparison.Ordinal) && s.Contains(" tag=MULLIGAN_STATE value=DONE")) mulligansDone++;
        if(s.StartsWith("BLOCK_START",StringComparison.Ordinal)) {
            initial=false;
            if(me==0 || !s.StartsWith("BLOCK_START BlockType=PLAY ",StringComparison.Ordinal)) return;
            var play=Played.Match(s);
            if(!play.Success || Number(play.Groups[3].Value)!=3-me) return;
            int id=Number(play.Groups[1].Value);
            // The PLAY block often precedes SHOW_ENTITY. Keep secrets anonymous until revealed.
            string played=play.Groups[2].Value;
            var source=Get(id);
            if(played!="" && source.OriginalId==null && !source.Transformed) source.OriginalId=played;
            plays.Add(new Play {Number=id,Card=played});
            Revision++; return;
        }
        var update=Update.Match(s);
        if(update.Success) {
            reading=Get(Number(update.Groups[1].Value));
            if(s.StartsWith("CHANGE_ENTITY",StringComparison.Ordinal)) reading.Transformed=true;
            string id=update.Groups[2].Value;
            if(id.Length>0) {
                reading.Card=id;
                if(reading.OriginalId==null && !reading.Transformed) reading.OriginalId=id;
                foreach(var play in plays)
                    if(play.Number==reading.Number && play.Card=="") play.Card=id;
                Revision++;
            }
            return;
        }
        var change=Change.Match(s);
        if(!change.Success) return;
        string entity=change.Groups[1].Value,key=change.Groups[2].Value,value=change.Groups[3].Value;
        if(entity=="GameEntity" || entity=="1") {
            if(key=="TURN") { Turn=Number(value); initial=false; Revision++; }
            if(key=="STEP" && value.StartsWith("MAIN_") && !Playing) { Playing=true; Revision++; }
        } else Set(Get(Number(entity)),key,value);
    }

    public MatchView Snapshot() {
        var view=new MatchView {Round=(Turn+1)/2,Opponent=Opening.Opponent,Name=Selected==null?"未识别套牌":Selected.Name};
        var info=ResolveSources();
        view.Clues=info.Clues; view.Hogger=info.Hogger; view.PlayerArt=Selected==null?Opening.Ids.FirstOrDefault():
            Selected.Ids.Contains("JAIL_430")?"JAIL_430":Selected.Ids.FirstOrDefault();
        view.OpponentArt=info.Seen.Contains("JAIL_384")?"JAIL_384":info.Seen.FirstOrDefault();
        var mine=entities.Values.Where(c=>c.Owner==me && c.Zone=="DECK").ToList();
        view.Remaining=mine.Count;
        view.Hand=entities.Values.Where(c=>c.Owner==3-me && c.Zone=="HAND")
            .OrderBy(c=>c.Position).ThenBy(c=>c.Number)
            .Select(c=>new HandSlot(c.Position,Math.Max(0,(Turn-c.Entered)/2),c.Origin)).ToArray();
        view.Plays=plays.Select(x=>x.Card).Reverse().ToArray();
        var played=new HashSet<int>(plays.Select(p=>p.Number));
        view.Revealed=entities.Values.Where(c=>c.OriginalOwner==3-me && Usable(c.OriginalId) && !played.Contains(c.Number))
            .Select(c=>c.OriginalId).ToArray();
        // Start with the original multiset. A copied or discovered entity with the same ID must not consume it.
        var originals=entities.Values.Where(c=>c.OriginalOwner==me).ToList();
        bool trusted=Selected!=null && originals.Count==Selected.Size;
        if(trusted) {
            var known=new Dictionary<string,int>(Selected.Copies);
            foreach(var c in originals.Where(x=>x.Zone!="DECK" || x.Owner!=me || x.Card!=x.OriginalId)) {
                int count;
                if(c.OriginalId==null || !known.TryGetValue(c.OriginalId,out count) || count<=0) { trusted=false; break; }
                known[c.OriginalId]=count-1;
            }
            if(trusted) foreach(var pair in known.Where(x=>x.Value>0)) view.Cards.Add(pair.Key,pair.Value);
        }
        foreach(var c in mine) {
            if(trusted && c.OriginalOwner==me && c.Card==c.OriginalId) continue;
            string id=c.Card;
            if(string.IsNullOrEmpty(id) && (c.Transformed || !info.Inferred.TryGetValue(c.Number,out id))) continue;
            int n; view.Cards.TryGetValue(id,out n); view.Cards[id]=n+1;
            if(!c.Transformed && info.FromOpponent.Contains(c.Number)) {
                view.EnemyCopies.TryGetValue(id,out n); view.EnemyCopies[id]=n+1;
            }
        }
        return view;
    }
}
internal enum HandOrigin { Drawn, Kept, Replaced, Coin, Returned, Created }
internal sealed class HandSlot {
    public readonly int Position,Age;
    public readonly HandOrigin Origin;
    public HandSlot(int position,int age,HandOrigin origin) { Position=position; Age=age; Origin=origin; }
    public string Mark {
        get {
            switch(Origin) {
                case HandOrigin.Kept: return "留";
                case HandOrigin.Replaced: return "换";
                case HandOrigin.Coin: return "币";
                case HandOrigin.Returned: return "回";
                case HandOrigin.Created: return "生";
                default: return "";
            }
        }
    }
}
internal sealed class MatchView {
    public int Round,Remaining;
    public string Opponent,Name,PlayerArt,OpponentArt;
    public string[] Clues=new string[0],Hogger=new string[0],Revealed=new string[0];
    public readonly Dictionary<string,int> EnemyCopies=new Dictionary<string,int>();
    public string[] Plays;
    public HandSlot[] Hand;
    public int[] Ages { get { return Hand.Select(x=>x.Age).ToArray(); } }
    public readonly Dictionary<string,int> Cards=new Dictionary<string,int>();
    public int Unknown { get { return Math.Max(0,Remaining-Cards.Values.Sum()); } }
    public string Chance(int n) {
        if(Remaining==0 || n>Remaining) return "—";
        return (100.0*n/Remaining).ToString("0.#")+"%";
    }
}
}
