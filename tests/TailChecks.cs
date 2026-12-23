using System;
using System.IO;
using System.Text;
using Mulligan;

internal static class TailChecks {
    static void Append(string file,string line) { File.AppendAllText(file,line,new UTF8Encoding(false)); }
    public static void Run() {
        string root=Path.GetFullPath(Path.Combine(".work","tail-"+Guid.NewGuid().ToString("N")));
        string folder=Path.Combine(root,"Hearthstone_2026_01_01_00_00_00");
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,"Power.log");
        var watcher=new LogTail();
        string p="GameState.DebugPrintPower() - ", c="GameState.DebugPrintEntityChoices() - ";
        Append(file,p+"CREATE_GAME\r\n");
        watcher.Poll(root);
        for(int i=1;i<=2;i++) {
            Append(file,p+"FULL_ENTITY - Creating ID="+(i+64)+" CardID=HERO_0"+i+"\n"+p+"tag=CONTROLLER value="+i+"\n"+p+"tag=CARDTYPE value=HERO\n"+p+"tag=CLASS value="+(i==1?"SHAMAN":"PRIEST")+"\n");
            watcher.Poll(root);
        }
        for(int i=0;i<3;i++) Append(file,p+"SHOW_ENTITY - Updating Entity="+(10+i)+" CardID=CARD_"+i+"\n");
        Append(file,c+"id=1 ChoiceType=MULLIGAN CountMin=0 CountMax=3\n");
        for(int i=0;i<3;i++) {
            var bytes=Encoding.UTF8.GetBytes(c+"Entities["+i+"]=[entityName=未知实体 id="+(10+i)+" zone=DECK zonePos=0 cardId= player=1]\r\n");
            int cut=Array.IndexOf(bytes,(byte)0xe6)+1;
            using(var s=File.Open(file,FileMode.Append,FileAccess.Write,FileShare.ReadWrite)) {
                s.Write(bytes,0,cut); s.Flush(); watcher.Poll(root);
                if(watcher.Game.Current!=null) throw new Exception("Partial line produced a hand");
                s.Write(bytes,cut,bytes.Length-cut);
            }
            watcher.Poll(root);
        }
        var hand=watcher.Game.Current;
        if(hand==null || hand.Opponent!="PRIEST" || string.Join(",",hand.Ids)!="CARD_0,CARD_1,CARD_2") throw new Exception("Log tail lost a split line");
        Append(file,"GameState.SendChoices() - id=1 ChoiceType=MULLIGAN\r\n");
        watcher.Poll(root);
        if(watcher.Game.Current!=null) throw new Exception("Log tail did not close");
        Append(file,p+"TAG_CHANGE Entity=GameEntity tag=STEP value=MAIN_READY\n");
        Append(file,new string(' ',600000)+"\n"+new string(' ',600000)+"\n");
        var resumed=new LogTail();
        resumed.Poll(root); resumed.Poll(root);
        if(!resumed.CaughtUp || resumed.Game.Match==null || !resumed.Game.Match.Playing ||
           resumed.Game.Match.Opening==null || resumed.Game.Current!=null) throw new Exception("Lost active game on restart");
        Append(file,p+"TAG_CHANGE Entity=GameEntity tag=STATE value=COMPLETE\n");
        var finished=new LogTail(); finished.Poll(root);
        if(finished.Game.Match!=null || !finished.CaughtUp) throw new Exception("Replayed finished game on restart");
        File.Delete(file); Directory.Delete(folder); Directory.Delete(root);
        Console.WriteLine("PASS incremental Power.log");
    }
}
