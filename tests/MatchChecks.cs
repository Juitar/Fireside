using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Mulligan;

internal static class MatchChecks {
    static void Verify(bool ok,string reason) { if(!ok) throw new Exception(reason); }
    // The 20-card list contains Azalina and Thoughtsteal. No player or account identifiers.
    const string Priest="AAEBAZHxBhQetbsC5ogD184D+9EDu/cDvp8Ex7IE8tsEuNwExeQE/cQFz/YFyPgFw5wG0Z4Gr6gGwrYG59gHrNkHAAABA6G2BP3EBfLbBP3EBentBv3EBQAA";
    static void Markers() {
        var game=new MatchState();
        for(int n=10;n<16;n++) {
            game.Feed("FULL_ENTITY - Creating ID="+n+" CardID=");
            game.Feed("tag=ZONE value=DECK"); game.Feed("tag=CONTROLLER value=2");
        }
        game.Feed("BLOCK_START BlockType=TRIGGER Entity=1");
        game.Feed("TAG_CHANGE Entity=1 tag=TURN value=1");
        for(int n=10;n<14;n++) {
            game.Feed("TAG_CHANGE Entity="+n+" tag=ZONE value=HAND");
            game.Feed("TAG_CHANGE Entity="+n+" tag=ZONE_POSITION value="+(n-9));
        }
        game.Feed("FULL_ENTITY - Creating ID=80 CardID=");
        game.Feed("tag=ZONE value=HAND"); game.Feed("tag=CONTROLLER value=2"); game.Feed("tag=ZONE_POSITION value=5");
        game.Begin(new Hand {Ids=new[]{"A","B","C"}},1);
        game.Feed("TAG_CHANGE Entity=14 tag=ZONE value=HAND");
        game.Feed("TAG_CHANGE Entity=14 tag=ZONE_POSITION value=2");
        game.Feed("TAG_CHANGE Entity=11 tag=ZONE value=DECK");
        game.Feed("TAG_CHANGE Entity=GameEntity tag=STEP value=MAIN_READY");
        Verify(string.Concat(game.Snapshot().Hand.Select(x=>x.Mark))=="留换留留币","opening entity provenance and coin");
        game.Feed("TAG_CHANGE Entity=10 tag=ZONE value=PLAY");
        game.Feed("TAG_CHANGE Entity=14 tag=ZONE_POSITION value=1");
        game.Feed("TAG_CHANGE Entity=12 tag=ZONE_POSITION value=2");
        game.Feed("TAG_CHANGE Entity=13 tag=ZONE_POSITION value=3");
        game.Feed("TAG_CHANGE Entity=80 tag=ZONE_POSITION value=4");
        game.Feed("TAG_CHANGE Entity=GameEntity tag=TURN value=7");
        game.Feed("TAG_CHANGE Entity=10 tag=ZONE value=HAND");
        game.Feed("TAG_CHANGE Entity=10 tag=ZONE_POSITION value=5");
        game.Feed("TAG_CHANGE Entity=15 tag=ZONE value=HAND");
        game.Feed("TAG_CHANGE Entity=15 tag=ZONE_POSITION value=6");
        var hand=game.Snapshot().Hand;
        Verify(string.Concat(hand.Select(x=>x.Mark))=="换留留币回" && hand[5].Origin==HandOrigin.Drawn &&
            hand[0].Age==3 && hand[4].Age==0,"marks follow entity after play, shift, return and draw");
        for(int count=1;count<=10;count++) {
            var view=new MatchView {Hand=Enumerable.Range(1,count).Select(i=>new HandSlot(i,12,HandOrigin.Kept)).ToArray()};
            var panel=MatchHud.Ages(view);
            Verify(panel.Children.Count==count,"one marker per card");
            for(int i=1;i<=count;i++) {
                var point=MatchHud.Anchor(count,i);
                Verify(point.Y>=17 && point.Y+35<=panel.Height && (i==1 || point.X-MatchHud.Anchor(count,i-1).X>=36),"hand marker clipping or overlap");
            }
            if(count==10) VisualChecks.Save(MatchHud.Ages(view,true),480,120,".work/ten.png");
        }
        Verify(MatchHud.Ages(new MatchView {Hand=new[]{new HandSlot(0,1,HandOrigin.Drawn)}}).Children.Count==0,"do not invent position");
        Console.WriteLine("PASS kept/replaced/coin, redraw, return, 1-10 card fan and incomplete position");
    }
    public static void Run() {
        Directory.CreateDirectory(".work");
        Markers();
        var tracker=new GameTracker(".work",".work");
        tracker.LoadCards();
        var reader=new GameReader();
        Action<string> feed=s=>reader.Feed("D 10:00:10.0000000 GameState.DebugPrintPower() - "+s);
        feed("CREATE_GAME");
        reader.Feed("GameState.DebugPrintGame() - FormatType=FT_WILD");
        for(int i=1;i<=2;i++) {
            feed("FULL_ENTITY - Creating ID="+(76+i)+" CardID=HERO_0"+i);
            feed("tag=CONTROLLER value="+i); feed("tag=CARDTYPE value=HERO");
            feed("tag=CLASS value="+(i==1?"PRIEST":"WARRIOR"));
        }
        for(int i=4;i<=23;i++) {
            feed("FULL_ENTITY - Creating ID="+i+" CardID=");
            feed("tag=ZONE value=DECK"); feed("tag=CONTROLLER value=1");
        }
        feed("BLOCK_START BlockType=TRIGGER Entity=17");
        feed("SHOW_ENTITY - Updating Entity=17 CardID=JAIL_430");
        feed("tag=CONTROLLER value=1"); feed("tag=ZONE value=DECK");
        for(int i=81;i<=100;i++) {
            feed("FULL_ENTITY - Creating ID="+i+" CardID=");
            feed("tag=ZONE value=DECK"); feed("tag=CONTROLLER value=1");
            feed("TAG_CHANGE Entity="+i+" tag=DISPLAYED_CREATOR value=17");
        }
        feed("TAG_CHANGE Entity=1 tag=TURN value=1");
        var ids=new[]{"TSC_908","DEEP_010","EX1_339"}; var slots=new[]{99,86,4};
        for(int i=0;i<3;i++) {
            feed("SHOW_ENTITY - Updating Entity="+slots[i]+" CardID="+ids[i]);
            feed("tag=CONTROLLER value=1"); feed("tag=ZONE value=HAND");
            if(i==1) feed("tag=CREATOR_DBID value=126055");
        }
        string choice="GameState.DebugPrintEntityChoices() - ";
        reader.Feed(choice+"id=1 ChoiceType=MULLIGAN CountMin=0 CountMax=3");
        for(int i=0;i<3;i++) reader.Feed(choice+"Entities["+i+"]=[entityName=UNKNOWN ENTITY [cardType=INVALID] id="+slots[i]+" zone=DECK zonePos=0 cardId= player=1]");
        var h=reader.Current;
        Verify(h!=null && h.Generated.SequenceEqual(new[]{true,true,false}),"copy creator per slot");
        string reason,queue="I 10:00:00.0000000 ";
        var selection=string.Join("\n",new[]{"Finding Game With Deck:","### 宇宙脏","# Deck ID: 123",Priest}.Select(x=>queue+x));
        var deck=tracker.ReadSelection(new StringReader(selection),h,out reason);
        Verify(deck!=null && deck.Size==20 && deck.Name=="宇宙脏","generated opening resolution");
        Verify(!deck.Fits(new Hand {Ids=ids,Class="PRIEST"}),"no exemption without provenance");
        var advice=ids.Select((id,i)=>Controller.OpeningRow(tracker,h,i,new DisplayRow(id,null,null))).ToArray();
        Verify(advice.All(x=>x.Local && x.AdviceLabel.StartsWith("本地") && x.Keep=="—" && x.Win=="—") && advice.Select(x=>x.Tip).SequenceEqual(new[]{"看搭配","建议换","建议留"}),"offline guidance without invented stats");
        var hud=Overlay.Layout(advice,HudStyle.Combined,100);
        Directory.CreateDirectory(".work");
        VisualChecks.Save(hud,(int)hud.Width,(int)hud.Height,".work/cosmic.png");
        var match=reader.Match; match.Selected=deck;
        var before=match.Snapshot();
        Verify(before.Remaining==37 && before.Unknown==18 && !before.Cards.ContainsKey("EX1_339"),"initial deck counts");
        reader.Feed("GameState.SendChoices() - ChoiceType=MULLIGAN");
        feed("HIDE_ENTITY - Entity=[entityName=test id=86 zone=HAND zonePos=2 cardId=DEEP_010 player=1] tag=ZONE value=DECK");
        feed("TAG_CHANGE Entity=86 tag=ZONE value=DECK");
        feed("SHOW_ENTITY - Updating Entity=18 CardID=CFM_603"); feed("tag=ZONE value=HAND");
        feed("TAG_CHANGE Entity=GameEntity tag=STEP value=MAIN_READY");
        Verify(reader.Current==null && reader.Match==match && match.Playing,"continue after mulligan");
        var after=match.Snapshot();
        Verify(after.Remaining==37 && after.Cards["DEEP_010"]==1 && !after.Cards.ContainsKey("CFM_603"),"replacement and duplicate events");
        feed("FULL_ENTITY - Creating ID=105 CardID=REV_246"); feed("tag=CONTROLLER value=1"); feed("tag=ZONE value=HAND");
        Verify(match.Snapshot().Cards["REV_246"]==1,"generated hand does not remove an original");
        feed("TAG_CHANGE Entity=18 tag=ZONE value=PLAY");
        feed("CHANGE_ENTITY - Updating Entity=[entityName=test id=18 zone=PLAY zonePos=1 cardId=CFM_603 player=1] CardID=CORE_ICC_038");
        feed("tag=CREATOR value=39");
        Verify(match.Snapshot().Unknown==after.Unknown && match.Snapshot().Cards["REV_246"]==1,"transform retains original deck provenance");
        feed("FULL_ENTITY - Creating ID=55 CardID="); feed("tag=CONTROLLER value=2"); feed("tag=ZONE value=HAND"); feed("tag=ZONE_POSITION value=2");
        feed("TAG_CHANGE Entity=GameEntity tag=TURN value=5");
        feed("FULL_ENTITY - Creating ID=56 CardID="); feed("tag=CONTROLLER value=2"); feed("tag=ZONE value=HAND"); feed("tag=ZONE_POSITION value=1");
        Verify(match.Snapshot().Ages.SequenceEqual(new[]{0,2}),"opponent age by hand position");
        feed("BLOCK_START BlockType=PLAY Entity=[entityName=hero id=78 zone=PLAY zonePos=0 cardId=HERO_01bp player=2]");
        feed("BLOCK_START BlockType=PLAY Entity=[entityName=UNKNOWN ENTITY [cardType=INVALID] id=55 zone=HAND zonePos=2 cardId= player=2]");
        Verify(match.Snapshot().Plays.Single()=="","hidden play is anonymous");
        feed("SHOW_ENTITY - Updating Entity=[entityName=UNKNOWN ENTITY [cardType=INVALID] id=55 zone=HAND zonePos=2 cardId= player=2] CardID=VAC_528");
        feed("tag=ZONE value=PLAY");
        Verify(match.Snapshot().Plays.Single()=="VAC_528" && match.Snapshot().Ages.Length==1,"late reveal and remove hand slot");
        feed("TAG_CHANGE Entity=GameEntity tag=STATE value=COMPLETE");
        Verify(reader.Match==null,"clear finished game");
        feed("CREATE_GAME"); Verify(reader.Match.Opening==null && reader.Match!=match,"isolate games");
        Console.WriteLine("PASS Azalina generated opening, offline advice, deck returns, hidden plays, hand ages and reset");
    }
    static void CheckBars(Tracker tracker) {
        var samples=new StackPanel {Background=Brushes.SaddleBrown,Width=320};
        int[] widths={217,262,320};
        int n=0;
        foreach(int cost in new[]{0,1,4,10,12,100}) {
            int sampleWidth=widths[n++%3];
            string id=ManaCrystal.Frame(tracker,cost);
            foreach(int width in widths) {
                var item=new DisplayRow(tracker.Name(id),null,null) {Tracker=tracker,Id=id,DeckCopies=2};
                var row=width==262?MatchHud.CardBar(tracker,id,item.Card,"2"):(Grid)item.CardBar;
                row.Width=width; row.HorizontalAlignment=HorizontalAlignment.Left;
                row.Measure(new Size(width,34));row.Arrange(new Rect(0,0,width,34));row.UpdateLayout();
                var socket=row.Children.OfType<Grid>().Single(x=>x.Width==34);
                Verify(socket.TranslatePoint(new Point(),row)==new Point() && socket.ActualHeight==34 &&
                    socket.ActualWidth==34 && row.ActualWidth==width,"cost socket is anchored to the frame");
                var strip=row.Children.OfType<Grid>().SingleOrDefault(x=>x.ColumnDefinitions.Count==3);
                if(strip!=null) Verify(strip.ColumnDefinitions[0].ActualWidth==49 && strip.ColumnDefinitions[2].ActualWidth==34 &&
                    strip.ColumnDefinitions[1].ActualWidth==width-83,"only the card illustration may stretch");
                if(width==sampleWidth) samples.Children.Add(row);
            }
        }
        VisualChecks.Save(new Viewbox {Child=samples},960,612,".work/mana.png");
    }
    public static void Render(Tracker tracker) {
        CheckBars(tracker);
        foreach(int cost in Enumerable.Range(0,14).Concat(new[]{20,25,100})) {
            string frame=ManaCrystal.Frame(tracker,cost);
            Verify(frame!=null && tracker.Cost(frame)==cost,"card frame must match displayed cost");
            var icon=ManaCrystal.Icon(tracker,cost);
            Verify(icon.Width==34 && icon.Height==34,"cost fits card row");
            if(CardArt.Cached(frame,true)!=null && icon.Children[0] is Image) {
                var source=((Image)icon.Children[0]).Source;
                Verify(source.IsFrozen && source==((Image)ManaCrystal.Icon(tracker,cost,23).Children[0]).Source,
                    "reuse card image across HUD scales");
            }
        }
        Verify(((TextBlock)ManaCrystal.Icon(tracker,99).Children[0]).Text=="99","unknown cost uses plain text");
        var wrong=new GameTracker(".work",".work");
        wrong.Costs[ManaCrystal.Frame(tracker,3)]=5;
        Verify(ManaCrystal.Frame(wrong,3)==null,"never borrow a number from a rebalanced card");
        var windows=new MatchHud(tracker);
        windows.Draw(new Rect(-25000,-25000,1920,1080),null,true,true,true,true);
        windows.Draw(new Rect(-25000,-25000,1280,720),null,true,false,true,false);
        var libraryWindow=windows.LibraryWindow;
        windows.Draw(new Rect(-25000,-25000,1920,1080),null,true,true,true,true);
        libraryWindow.UpdateLayout();
        var list=(StackPanel)((Border)((Viewbox)libraryWindow.Content).Child).Child;
        var row=(FrameworkElement)list.Children[1];
        var inside=row.PointToScreen(new Point(40,15));
        Verify(MatchHud.Hit(libraryWindow,inside)==row,"pointer maps through pass-through window to card");
        windows.Inspect(inside); windows.Inspect(inside);
        Verify(windows.DetailWindow.IsVisible,"hover shows full card");
        windows.Inspect(new Point(-100000,-100000));
        Verify(!windows.DetailWindow.IsVisible,"leaving row hides full card");
        windows.Hide(); windows.Close();
        var view=MatchHud.Sample();
        var grid=new StackPanel {Orientation=Orientation.Horizontal,Background=new SolidColorBrush(Color.FromRgb(12,18,28))};
        var left=new StackPanel {Margin=new Thickness(18)};
        var hand=MatchHud.Ages(view,true); hand.Margin=new Thickness(0,0,0,18); left.Children.Add(hand);
        var history=MatchHud.History(view,tracker); history.HorizontalAlignment=HorizontalAlignment.Left; left.Children.Add(history);
        grid.Children.Add(left);
        var library=MatchHud.Library(view,tracker); library.Margin=new Thickness(0,18,18,18); grid.Children.Add(library);
        grid.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        VisualChecks.Save(grid,(int)Math.Ceiling(grid.DesiredSize.Width),(int)Math.Ceiling(grid.DesiredSize.Height),".work/tracking.png");
    }
}
