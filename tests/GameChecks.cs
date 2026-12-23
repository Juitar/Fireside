using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Mulligan;

internal static class GameChecks {
    const string Original="AAECAaoICJvUB9OeBsODB/SqB4LUB4jdB9C/B9DbBwuPvgfJwAfm/QfI5QexsAfA/wfXlwfgnQftrAft5ga3/gcAAA==";
    const string Variant="AAECAaoICo++B5vUB9OeBsODB/SqB4LUB4jdB9C/B9DbB7sCCsnAB+b9B8jlB7GwB8D/B9eXB+CdB+2sB+3mBrf+BwAA";
    static string Record(string time,string name,string id,string code,bool queue) {
        string p="I "+time+".3450000 ";
        return (queue?p+"Finding Game With Deck:\n":"")+p+"### "+name+"\n"+p+"# Deck ID: "+id+"\n"+p+code+"\n";
    }
    static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
    static string Temp() {
        return Directory.CreateDirectory(Path.GetFullPath(Path.Combine(".work","native-"+Guid.NewGuid().ToString("N")))).FullName;
    }
    public static void Run() {
        string root=Temp(), config=Path.Combine(root,"log.config");
        const string before="[Other]\r\nFlag=原样\r\n[Power]\r\nFilePrinting=False\r\nVerbose=True\r\n";
        File.WriteAllText(config,before);
        Check(GameSetup.EnableLogs(config) && File.ReadAllText(config+".mulligan.bak")==before,"config backup");
        string updated=File.ReadAllText(config);
        Check(updated.StartsWith("[Other]\r\nFlag=原样\r\n") && updated.Contains("[Decks]") && updated.Contains("[Power]\r\nFilePrinting=True\r\nVerbose=True\r\nLogLevel=1") &&
            !GameSetup.EnableLogs(config) && File.ReadAllText(config)==updated,"idempotent log setup");
        var tracker=new GameTracker(root,root); tracker.LoadCards();
        var deck=tracker.Decode(Original,"原牌","1");
        Check(deck.Size==30 && deck.Class=="SHAMAN" && deck.Format=="standard" && deck.Copies["CATA_722"]==2 && tracker.Name("CS2_029")=="火球术","embedded catalog");
        var raw=Convert.FromBase64String(Original);
        var side=Convert.ToBase64String(raw.Take(raw.Length-1).Concat(new byte[]{1,1,1,2,0,0}).ToArray());
        Check(tracker.Decode(side,"后备","2").ListKey==deck.ListKey,"ignore sideboard");
        Check(tracker.Decode("AAECAAAA","错误","3")==null && tracker.Decode("AAE!","错误","3")==null,"reject malformed codes");
        string session=Directory.CreateDirectory(Path.Combine(root,"Logs","Hearthstone_2026_01_01_23_50_00")).FullName;
        string path=Path.Combine(session,"Decks.log"), reason;
        var hand=new Hand { Class="SHAMAN",Opponent="PRIEST",Ids=new[]{"CATA_722","CATA_565","BE_349"},
            StartTime=new TimeSpan(0,0,3),GameType="GT_RANKED",Format="standard" };
        var first=Record("23:59:40","原牌","9812345678",Original,false);
        var second=Record("23:59:41","改牌","9812345679",Variant,false);
        File.WriteAllText(path,first+second);
        Check(tracker.Resolve(null,out reason)==null && tracker.Resolve(hand,out reason)==null && reason.Contains("多套"),"collection is not selection");
        Check(tracker.Collection().Length==2 && tracker.Collection().Select(x=>x.LibraryId).Distinct().Count()==2,"shelf retains both IDs");
        File.AppendAllText(path,Record("23:59:42","改名","9812345678",Original,false));
        Check(tracker.Collection().Length==2 && tracker.Collection().Single(x=>x.HsId=="9812345678").Name=="改名","rename does not duplicate deck");
        File.WriteAllText(path,first+second);
        hand.Ids[1]="CATA_722";
        Check(tracker.Resolve(hand,out reason).Name=="原牌","unique duplicate match");
        string queue=Record("23:59:52","改牌","9812345679",Variant,true);
        File.AppendAllText(path,queue.TrimEnd());
        Check(tracker.Resolve(null,out reason)==null,"reject partial record");
        File.AppendAllText(path,"\n");
        Check(tracker.Resolve(hand,out reason)==null,"reject conflicting hand");
        hand.Ids[1]="CATA_565";
        Check(tracker.Resolve(hand,out reason).HsId=="9812345679","midnight selection");
        hand.PreviousStart=new TimeSpan(23,59,55);
        Check(tracker.Resolve(hand,out reason)==null,"do not reuse last game");
        hand.PreviousStart=null; hand.GameType="GT_UNDERGROUND_ARENA";
        Check(tracker.Resolve(hand,out reason)==null,"skip arena");
        Directory.CreateDirectory(Path.Combine(root,"Logs","Hearthstone_2026_01_02_00_05_00"));
        Check(tracker.Resolve(null,out reason)==null,"do not reuse earlier session");
        Check(tracker.Collection().Length==2 && tracker.Resolve(null,out reason)==null,"offline shelf never becomes a game selection");
        string next=Path.Combine(root,"Logs","Hearthstone_2026_01_02_00_05_00","Decks.log");
        File.WriteAllText(next,queue);
        Check(tracker.Collection().Length==2 && tracker.Resolve(null,out reason).Name=="改牌","one queue keeps the saved collection");
        File.WriteAllText(next,"I 00:05:03.0000000 Deck Contents Received:\n"+second);
        Check(tracker.Collection().Length==1 && tracker.Resolve(null,out reason)==null,"full collection supersedes saved decks");
        Directory.Delete(root,true);
        Console.WriteLine("PASS independent card index, config backup, deckstrings, collection, hand validation, midnight and session change");
    }
    public static void Switch() {
        string root=Temp();
        var tracker=new GameTracker(root,root);
        tracker.LoadCards();
        var source=tracker.Decode(Original,"原牌","11");
        var session=Directory.CreateDirectory(Path.Combine(root,"Logs","Hearthstone_2026_01_01_12_00_00")).FullName;
        var cache=Directory.CreateDirectory(Path.Combine(root,"cache")).FullName;
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var entry=new Entry { player_class="SHAMAN",deck_id="nativeTest",format="standard",rank="diamond",slices_with_data=2,
            deck_list=source.Cards.Select(x=>new[]{x.Key,x.Value}).ToArray() };
        File.WriteAllText(Path.Combine(cache,"decks.json"),json.Serialize(new {data=new[]{entry}}));
        foreach(string opponent in new[]{"any","PRIEST"}) {
            var data=new Stats { deck_id=entry.deck_id,format="standard",rank="diamond",source="hsreplay",scope="deck",games=3000,
                as_of=DateTimeOffset.UtcNow.ToString("o"),period="last_30_days",initiative="all",opponent_class=opponent,base_winrate=50,
                rows=source.Ids.Select(id=>new Row {card_id=id,dbf_id=tracker.Dbf[id],keep_percentage=opponent=="any"?90:10,opening_hand_winrate=50}).ToArray() };
            File.WriteAllText(Path.Combine(cache,"nativeTest_standard_diamond_"+opponent+".json"),json.Serialize(new {data}));
        }
        string decks=Path.Combine(session,"Decks.log"),power=Path.Combine(session,"Power.log");
        File.WriteAllText(decks,"");
        File.WriteAllText(power,"");
        var local=new HistoryStore(root);
        local.Add(new[]{
            new GameRecord {Key="demo/1",Date="2026-01-01 12:01:00",DeckKey="hs/11",DeckName="原牌",Class="SHAMAN",Opponent="MAGE",Result="胜利",Seen=new string[0],Plays=new string[0],Clues=new string[0]},
            new GameRecord {Key="demo/2",Date="2026-01-01 12:01:05",DeckKey="hs/22",DeckName="原牌",Class="SHAMAN",Opponent="MAGE",Result="失败",Seen=new string[0],Plays=new string[0],Clues=new string[0]}
        });
        var app=new Application();
        var controller=new Controller(root,new GameTracker(root,root));
        var w=controller.Window;
        w.WindowStartupLocation=WindowStartupLocation.Manual; w.Left=w.Top=-25000;
        w.ShowInTaskbar=false; w.ShowActivated=false;
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
        int stage=-1,ticks=0;
        timer.Tick+=delegate {
            var rows=((ListView)w.FindName("Rows")).Items.Cast<DisplayRow>().ToArray();
            string name=((TextBlock)w.FindName("TitleDeck")).Text,detail=((TextBlock)w.FindName("Details")).Text;
            string heading=((TextBlock)w.FindName("Heading")).Text;
            if(++ticks>120) {
                Console.WriteLine("Timeout {0} {1} {2} {3}",stage,name,detail,heading); timer.Stop(); w.Close(); return;
            }
            var settings=(StackPanel)w.FindName("SettingsBody");
            if(stage==-1 && name=="等待对战" && ((Button)w.FindName("Refresh")).IsEnabled) {
                Check(((Button)w.FindName("Preview")).IsEnabled && !settings.IsVisible && !((Border)w.FindName("Statistics")).IsVisible,"idle mode");
                MatchChecks.Render(tracker);
                var rootGrid=(Grid)w.Content;
                VisualChecks.Save(rootGrid,(int)rootGrid.ActualWidth,(int)rootGrid.ActualHeight,".work/fireside.png");
                Action<string> click=k=>((Button)w.FindName(k)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                click("OpenSettings");w.UpdateLayout();
                Check(((StackPanel)w.FindName("AppearancePane")).IsVisible,"open settings");
                VisualChecks.Save(rootGrid,(int)rootGrid.ActualWidth,(int)rootGrid.ActualHeight,".work/settings.png");
                ((RadioButton)w.FindName("Skin1")).IsChecked=true;
                ((Slider)w.FindName("Dimming")).Value=21;
                VisualChecks.Save(rootGrid,(int)rootGrid.ActualWidth,(int)rootGrid.ActualHeight,".work/settings-ice.png");
                string tmp=Path.Combine(root,"picture.png");
                File.Copy("src/Tavern.png",tmp);
                Check(controller.UseWallpaper(tmp),"import wallpaper");File.Delete(tmp);
                Check(!controller.UseWallpaper(decks),"invalid import");
                ((RadioButton)w.FindName("FitImage")).IsChecked=true;
                ((CheckBox)w.FindName("StartSmall")).IsChecked=true;
                ((CheckBox)w.FindName("OnlineArt")).IsChecked=false;
                click("CloseSettings");
                string prefs=Path.Combine(root,"preferences.json");
                var stored=Preferences.Read(prefs);
                Check(stored.Fit && stored.Skin==1 && stored.Dim==21 && stored.StartSmall && stored.OfflineArt && stored.Custom &&
                    Preferences.Decode(File.ReadAllBytes(Path.Combine(root,"wallpaper.img"))).PixelWidth>0,"persist custom skin independently of original");
                click("OpenSettings");click("DefaultLook");
                Check(!File.Exists(Path.Combine(root,"wallpaper.img")) && Preferences.Read(prefs).Skin==0 && controller.StartSmall,"restore appearance only");
                ((RadioButton)w.FindName("OverlayTab")).IsChecked=true;
                Check(settings.IsVisible,"HUD tab");VisualChecks.Save(rootGrid,(int)rootGrid.ActualWidth,(int)rootGrid.ActualHeight,".work/settings-hud.png");
                ((CheckBox)w.FindName("ShowAges")).IsChecked=false;
                Check(controller.PreviewItems().Length==3,"three sample cards");
                ((RadioButton)w.FindName("Second")).IsChecked=true;
                ((RadioButton)w.FindName("Gauge")).IsChecked=true;
                ((Slider)w.FindName("GapSlider")).Value=120;
                ((Slider)w.FindName("HeightSlider")).Value=-25;
                Check(controller.PreviewItems().Length==4 && ((TextBlock)w.FindName("GapLabel")).Text=="120%","four cards and slider feedback");
                ((Button)w.FindName("Reset")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(((Slider)w.FindName("GapSlider")).Value==100 && ((Slider)w.FindName("HeightSlider")).Value==0,"position reset");
                ((RadioButton)w.FindName("GeneralTab")).IsChecked=true;
                Check(((StackPanel)w.FindName("GeneralPane")).IsVisible,"general options");
                Check(((Button)w.FindName("QuickPreview")).IsEnabled,"preview still enabled when homepage is hidden");
                w.Width=940;w.Height=680;w.UpdateLayout();
                VisualChecks.Save(rootGrid,940,680,".work/settings-general.png");
                w.Width=1110;w.Height=812;w.UpdateLayout();
                ((CheckBox)w.FindName("StartSmall")).IsChecked=false;
                ((CheckBox)w.FindName("OnlineArt")).IsChecked=true;
                click("CloseSettings");
                File.WriteAllText(decks,Record("12:00:00","改牌","22",Variant,false)+Record("12:00:01","原牌","11",Original,true));
                stage=0;
            } else if(stage==0 && name.StartsWith("原牌") && detail.Contains("30/30") && rows.Length==19 && rows[0].Kept.HasValue) {
                Check(!settings.IsVisible && ((Border)w.FindName("Statistics")).IsVisible,"statistics mode");
                var main=(Grid)w.Content;
                VisualChecks.Save(main,(int)main.ActualWidth,(int)main.ActualHeight,".work/decks-demo.png");
                var expand=(Button)w.FindName("OpenSettings");
                ((RadioButton)w.FindName("OverlayTab")).IsChecked=true;
                expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));w.UpdateLayout();
                Check(settings.IsVisible && ((Button)w.FindName("QuickPreview")).IsVisible,"expanded preview");
                expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));w.UpdateLayout();
                Check(detail.Contains("30/30"),"original match");
                var shelf=(ListBox)w.FindName("DeckShelf");
                Check(shelf.Items.Count==2 && ((TextBlock)w.FindName("PersonalRecord")).Text.Contains("1 胜  0 负"),"shelf and personal ID record");
                shelf.SelectedIndex=0;stage=6;
            } else if(stage==6 && name.StartsWith("改牌") && detail.Contains("29/30") && rows.Length==20) {
                Check(((TextBlock)w.FindName("PersonalRecord")).Text.Contains("0 胜  1 负"),"manual deck record is independent of name");
                ((Button)w.FindName("DeckHistory")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var games=(ListBox)w.FindName("Games");
                Check(games.Items.Count==1 && ((TextBlock)w.FindName("HistoryTotal")).Text.Contains("0 胜  1 负"),"open history scoped to browsed list");
                ((ComboBox)w.FindName("HistoryFilter")).SelectedIndex=0;
                Check(games.Items.Count==2 && ((TextBlock)w.FindName("HistoryTotal")).Text.Contains("50%"),"switch back to full history");
                ((Button)w.FindName("BackHome")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((Button)w.FindName("FollowGame")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                stage=7;
            } else if(stage==7 && name.StartsWith("原牌") && rows.Length==19 && rows[0].Kept.HasValue) {
                File.AppendAllText(decks,Record("12:02:11","改牌","22",Variant,true).TrimEnd());
                stage=1;
            } else if(stage==1 && rows.Length==0) {
                const string p="D 12:02:18.0000000 GameState.DebugPrintPower() - ",c="D 12:02:18.0000000 GameState.DebugPrintEntityChoices() - ";
                var lines=new List<string>{p+"CREATE_GAME","GameState.DebugPrintGame() - GameType=GT_RANKED","GameState.DebugPrintGame() - FormatType=FT_STANDARD"};
                for(int i=1;i<=2;i++) {
                    lines.Add(p+"FULL_ENTITY - Creating ID="+(70+i)+" CardID=HERO_0"+i);
                    lines.Add(p+"tag=CONTROLLER value="+i); lines.Add(p+"tag=CARDTYPE value=HERO");
                    lines.Add(p+"tag=CLASS value="+(i==1?"SHAMAN":"PRIEST"));
                }
                lines.Add(c+"id=1 ChoiceType=MULLIGAN CountMin=0 CountMax=3");
                string[] ids={"CATA_722","CATA_565","BE_349"};
                for(int i=0;i<3;i++) lines.Add(c+"Entities["+i+"]=[entityName=test id="+(i+4)+" zone=HAND zonePos="+(i+1)+" cardId="+ids[i]+" player=1]");
                ((ListBox)w.FindName("DeckShelf")).SelectedIndex=1;
                File.AppendAllLines(power,lines); stage=2;
            } else if(stage==2 && name.Contains("正在识别") && rows.Length==0) {
                File.AppendAllText(decks,"\n"); stage=3;
            } else if(stage==3 && name.StartsWith("改牌") && heading=="对牧师" && rows.Length==20) {
                Check(detail.Contains("29/30") && rows.Single(x=>x.Id=="CS2_029").Tip=="参考牌表无此牌" &&
                    rows.Where(x=>x.Id!="CS2_029").All(x=>x.Tip=="建议换"),"matchup advice");
                File.AppendAllText(power,"GameState.SendChoices() - id=1 ChoiceType=MULLIGAN\n"); stage=4;
            } else if(stage==4 && ((System.Windows.Controls.Button)w.FindName("Preview")).IsEnabled && name.StartsWith("原牌")) {
                stage=5; timer.Stop(); w.Close();
            }
        };
        timer.Start(); app.Run(w);
        Check(stage==5,"standalone WPF switch");
        Check(File.ReadAllLines(Path.Combine(root,"layout.txt")).SequenceEqual(new[]{"0","100","1","2","1","1","1","0"}),"dashboard settings saved");
        Directory.Delete(root,true);
        Console.WriteLine("PASS WPF deck shelf, history filter, manual selection, live override, restore, 3/4 previews, settings -> 30/30 -> incomplete queue -> hand -> 29/30 vs priest -> close");
    }
}
