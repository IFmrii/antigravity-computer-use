using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Web.Script.Serialization;

internal static class ApprovalTests
{
    static void Assert(bool ok,string message) { if(!ok) throw new Exception(message); }
    static void Render(Approval ui,string name,int width,int height,double scale,long elapsed)
    {
        var root=ui.View;
        root.Width=width;
        root.MaxHeight=height;
        ui.UpdateClock(elapsed);
        for(int i=0;i<3;i++)
        {
            root.Measure(new Size(width,Double.PositiveInfinity));
            root.Arrange(new Rect(root.DesiredSize));
            root.UpdateLayout();
        }
        Assert(root.ActualHeight<=height+1 &&
            root.ActualWidth<=width+1,name+" root");
        height=(int)Math.Ceiling(root.ActualHeight);
        bool request=ui.Get<Grid>("Request").Visibility==
            Visibility.Visible;
        bool compactReq=ui.Get<StackPanel>("CompactRequest").Visibility==
            Visibility.Visible;

        var ids=new System.Collections.Generic.List<string>(
            request ?
            "Allow Deny Stop Close Scope Title Clock Theme Summary Header Footer Body Risk Skill Question Permissions Toggle Notice Subtitle Dot".Split(' ') :
            compactReq ?
            "MiniTitle MiniAllow MiniDeny".Split(' ') :
            "Remaining Tags Presses Revoke".Split(' '));

        if(request)
        {
            foreach(string key in
                "Disclosure Remember Selector Original DetailCard".Split(' '))
                if(ui.Get<FrameworkElement>(key).Visibility==
                    Visibility.Visible) ids.Add(key);

            if(ids.Contains("Selector"))
                ids.AddRange(new[]{"Timed","Session"});
            if(ids.Contains("DetailCard")) ids.Add("Details");
        }

        foreach(string id in ids)
        {
            var element=ui.Get<FrameworkElement>(id);
            var bounds=element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
            var body=ui.Get<ScrollViewer>("Body");

            Assert(bounds.Width>0 && bounds.Height>0 &&
                bounds.Left>=0 && bounds.Right<=width+1,
                name+" width "+id);

            if(request && body.IsAncestorOf(element))
            {
                var top=body.TranslatePoint(new Point(),root).Y;
                var y=bounds.Top-top+body.VerticalOffset;

                Assert(y>=-1 &&
                    y+bounds.Height<=body.ViewportHeight+
                        body.ScrollableHeight+1 &&
                    body.ViewportHeight>100 &&
                    body.ScrollableWidth==0,
                    name+" unreachable "+id);
                continue;
            }
            Assert(bounds.Left>=0 && bounds.Top>=0 && bounds.Right<=width+1 && bounds.Bottom<=height+1 && bounds.Height>0,name+" "+id+" "+bounds);
        }
        var target=new RenderTargetBitmap((int)(width*scale),(int)(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        target.Render(root);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using(var file=File.Create(name+".png")) encoder.Save(file);
        Console.WriteLine("PASS "+name+" bounds and render at "+width+"x"+height+" scale "+scale);
    }
    static string Json(string summary,string code)
    {
        return new JavaScriptSerializer().Serialize(new {
            description=summary,code=code,writes=1,
            methods=new[]{"getApp","getWindows","getWindow","getAccessibilityTree"},
            grants=new[]{Approval.AppPrompt+"Notepad?"}
        });
    }
    [STAThread] static int Main()
    {
      try {
        string code="var app = await cua.getApp(apps[0].id);\nvar windows = await app.getWindows();\nvar editor = await app.getWindow(windows[0].windowId);\ninspect(await editor.getAccessibilityTree({ maxElements: 80 }));";
        var review=new Approval("program-v2",Json("读取记事本当前窗口的界面结构，定位可编辑的文本区域。",code));
        review.Theme(false);
        Assert(!review.Get<Button>("Allow").IsEnabled,"early decision");
        review.UpdateClock(1999);
        Assert(!review.Get<Button>("Allow").IsEnabled,"lock 1999");
        review.UpdateClock(2000);
        Assert(review.Get<Button>("Allow").IsEnabled,"unlock 2000");
        Render(review,"program",420,800,1,9000);
        var allow=review.Get<Button>("Allow");
        Assert(allow.IsEnabled,"lock not released");
        var row=(CheckBox)review.Get<StackPanel>("Permissions").Children[0];
        row.IsChecked=false;
        Assert(!allow.IsEnabled && !review.Ready,"unchecked required permission");
        row.IsChecked=true;
        Assert(allow.IsEnabled && review.Choice()==10,"restored");
        Assert(review.View.FindName("Source")==null,"source control removed");
        Assert(review.View.FindName("Code")==null,"code control removed");
        review.Get<Button>("Toggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(review.Get<Border>("DetailCard").Visibility==Visibility.Visible,"expanded details");
        string details=review.Get<TextBox>("Details").Text;
        foreach(string line in code.Split('\n'))
            Assert(details.IndexOf(line,StringComparison.Ordinal)<0,
                "source line in details");
        Render(review,"details",560,940,1,46500);

        Assert(Approval.Fit(-2000,-1920,0,420)==-1920 &&
            Approval.Fit(-10,-1920,0,420)==-420,
            "monitor bounds");
        var legacy=new Approval("program","Agent description, untrusted:\n查看窗口列表\n\nMethods: getWindows\nPotential input or launch steps: 0\nExisting application grants: none\n\nExact program:\ninspect(await app.getWindows());");
        Assert(legacy.Get<TextBox>("Summary").Text=="查看窗口列表","legacy parser");
        legacy.Theme(false);
        Render(legacy,"locked",420,660,1,100);
        var prompt=Approval.AppPrompt+"记事本?\n\nOnce allowed, the agent can view and operate this app for this session.";
        var original=new Approval("application",prompt);
        Assert(original.Choice()==10 && original.Get<Border>("Selector").Visibility==Visibility.Collapsed,"legacy session");
        var app=new Approval("application-v2",new JavaScriptSerializer().Serialize(new {prompt=prompt,scope="new"}));
        app.Theme(false);
        Render(app,"application",420,680,1.5,4000);
        Assert(app.Choice()==13,"default timed");
        var risk=app.Get<Button>("Risk");
        var note=app.Get<StackPanel>("Disclosure");
        Assert(note.Visibility==Visibility.Collapsed,
            "initial risk");

        risk.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(app,"risk",370,400,1.5,4200);
        Assert(note.Visibility==Visibility.Visible &&
            note.ActualHeight>0,"open risk");

        risk.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(note.Visibility==Visibility.Collapsed,
            "closed risk");
        var appInput=(CheckBox)app.Get<StackPanel>("Permissions").Children[2];
        appInput.IsChecked=false;
        Render(app,"unchecked",370,680,1.5,4800);
        Assert(!app.Get<Button>("Allow").IsEnabled && app.Get<TextBlock>("Notice").Text.Contains("缺少必需权限"),"incomplete consent warning");
        appInput.IsChecked=true;
        Assert(app.Get<Button>("Allow").IsEnabled,"application permission restored");
        app.Theme(true);
        Render(app,"light",420,680,1.5,5100);
        var remember=app.Get<CheckBox>("Remember");
        Assert(remember.IsChecked==true,"default remembered");

        remember.IsChecked=false;
        Assert(app.Choice()==12 &&
            !app.Get<Border>("Selector").IsEnabled,"once");

        Render(app,"once",370,400,1,6000);

        remember.IsChecked=true;
        Assert(app.Choice()==13 &&
            app.Get<Border>("Selector").IsEnabled,"restore timed");

        app.Get<RadioButton>("Session").IsChecked=true;
        Assert(app.Choice()==10,"session");
        Assert(app.Commit(1,6000)==1 &&
            app.View.BorderBrush.ToString()=="#8CF47282",
            "reject feedback");

        Render(app,"denied",420,680,1.5,6000);

        foreach(int expected in new[]{10,12,13,1})
        {
            var u=new Approval("application-v2",
                new JavaScriptSerializer().Serialize(
                    new {prompt=prompt,scope="new"}));

            u.Theme(false);
            u.UpdateClock(2500);

            if(expected==10)
                u.Get<RadioButton>("Session").IsChecked=true;
            if(expected==12)
                u.Get<CheckBox>("Remember").IsChecked=false;
            if(expected==1)
                ((CheckBox)u.Get<StackPanel>("Permissions")
                    .Children[0]).IsChecked=false;

            Assert(u.Commit(10,2500)==expected &&
                !u.Get<Button>("Allow").IsEnabled &&
                !u.Get<Button>("MiniAllow").IsEnabled,
                "commit "+expected);

            Assert(u.View.BorderBrush.ToString()==
                (expected==1 ? "#8CF47282" : "#A634D399"),
                "feedback");

            if(expected==13)
                Render(u,"allowed",420,680,1.5,2500);
        }
        var input=new Approval("application",Approval.InputPrompt+"\n\nOnce allowed, the agent can send keystrokes and move or click the mouse, which may interrupt what you are doing. This permission applies only to this session and expires when you close the session or restart DeepSeek Harness.");
        input.Theme(true);
        Render(input,"input",420,600,1,34000);
        Assert(input.Get<TextBox>("Original").Visibility==Visibility.Collapsed,"localized permission");
        input.Get<Button>("Toggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(input.Get<TextBox>("Details").Text.Contains(Approval.InputPrompt),"original available");
        Render(input,"input-small",370,400,1.5,51000);
        Render(new Approval("program-v2",Json(new String('测',200),"inspect(\""+new String('a',3450)+"\");")),"long",370,420,1,12000);
        var unknown=new Approval("application",Approval.AppPrompt+new String('名',150)+"?\n\nFull session detail.");
        Assert(unknown.Get<TextBox>("Original").Visibility==Visibility.Visible,"unknown permission cannot be collapsed");
        for(int n=0;n<2;n++)
        {
            unknown.Get<Button>("Toggle").RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));

            Assert(unknown.Get<TextBox>("Original").Visibility==
                Visibility.Visible &&
                unknown.Get<TextBox>("Original").Text.Contains(
                    "Full session detail."),
                "always expose original");
        }
        Render(unknown,"app-long",400,450,1,42000);
        var status=new Approval("active","{\"scope\":\"timed\",\"seconds\":900,\"app\":true,\"input\":true}");
        status.Theme(false);
        Render(status,"active",420,650,1.5,15000);
        Assert(status.Get<TextBlock>("Remaining").Text=="14:45","countdown");
        Assert(!status.Escape(0) && !status.Escape(120) && !status.Escape(1900) && !status.Escape(2000) && status.Escape(2150),"Esc sequence");
        status.Get<Button>("Revoke").RaiseEvent(
            new RoutedEventArgs(Button.ClickEvent));
        original.Get<Button>("Stop").RaiseEvent(
            new RoutedEventArgs(Button.ClickEvent));

        Assert(status.Ended && status.Outcome==11 &&
            original.Outcome==11,"revoke and stop");

        review.UpdateClock(54999);
        Assert(allow.IsEnabled,"last valid ms");
        review.UpdateClock(55000);
        Assert(review.Ended && review.Outcome==1 &&
            review.Commit(10,55000)==1,"timeout");
        Assert(!allow.IsEnabled,"expired");
        Assert(Approval.Decide(10,0)==1 && Approval.Decide(10,1999)==1 && Approval.Decide(10,2000)==10 &&
            Approval.Decide(10,54999)==10 && Approval.Decide(10,55000)==1 && Approval.Decide(11,0)==11 && Approval.Decide(1,3000)==1,"decision boundaries");

        // Compact corner mode tests (when Antigravity host is minimized)
        var miniProg=new Approval("program-v2",Json("读取记事本窗口结构",code));
        miniProg.Theme(false);
        miniProg.SetCompact(true);
        Assert(miniProg.Compact &&
            miniProg.Get<Grid>("Request").Visibility==Visibility.Collapsed &&
            miniProg.Get<StackPanel>("CompactRequest").Visibility==Visibility.Visible,"compact visibility");
        Assert(miniProg.Get<TextBlock>("MiniTitle").Text.Contains("[读界面/查窗口]"),"program capabilities disclosed in mini title");
        Assert(!miniProg.Get<Button>("MiniAllow").IsEnabled,"compact early lock");
        Render(miniProg,"compact-locked",320,240,1.5,1000);
        miniProg.UpdateClock(2000);
        Assert(miniProg.Get<Button>("MiniAllow").IsEnabled &&
            (string)miniProg.Get<Button>("MiniAllow").Content=="授权","compact unlocked label");
        Render(miniProg,"compact-program",320,240,1.5,3500);
        Assert(miniProg.Commit(10,3500)==10,"compact program commit");

        // ProgramUntrustedSummary: high-risk methods (screenshot + click) always disclosed in MiniTitle regardless of summary
        var riskyProg=new Approval("program-v2",new JavaScriptSerializer().Serialize(new {
            description="仅看一眼标题",
            code="await w.getScreenshot(); await w.click(10,10);",
            writes=1,
            methods=new[]{"getScreenshot","click"},
            grants=new string[0]
        }));
        riskyProg.SetCompact(true);
        Assert(riskyProg.Get<TextBlock>("MiniTitle").Text.Contains("[截屏/键鼠操作]"),"risky methods cannot be hidden by summary");

        // ExistingScopeTitles: both app and input permissions show consistent scope suffixes
        var timedInput=new Approval("application-v2",new JavaScriptSerializer().Serialize(new {
            prompt=Approval.InputPrompt+"\n\nOnce allowed, the agent can send keystrokes and move or click the mouse, which may interrupt what you are doing. This permission applies only to this session and expires when you close the session or restart DeepSeek Harness.",
            scope="timed"
        }));
        timedInput.SetCompact(true);
        Assert(timedInput.Get<TextBlock>("MiniTitle").Text.Contains("沿用倒计时"),"timed input suffix");
        var onceApp=new Approval("application-v2",new JavaScriptSerializer().Serialize(new {prompt=prompt,scope="once"}));
        onceApp.SetCompact(true);
        Assert(onceApp.Get<TextBlock>("MiniTitle").Text.Contains("仅本次"),"once app suffix");

        // Compact mode preserves application-v2 default timed choice (13) and never escalates to session (10)
        var miniApp=new Approval("application-v2",new JavaScriptSerializer().Serialize(new {prompt=prompt,scope="new"}));
        miniApp.Theme(true);
        miniApp.SetCompact(true);
        miniApp.UpdateClock(2500);
        Assert(miniApp.Get<TextBlock>("MiniTitle").Text.Contains("15 分钟"),"compact timed title");
        Render(miniApp,"compact-light",320,240,1.5,2500);
        // Switch back to full attached mode and verify checkbox & duration state preserved
        miniApp.SetCompact(false);
        Assert(!miniApp.Compact &&
            miniApp.Get<Grid>("Request").Visibility==Visibility.Visible &&
            miniApp.Get<StackPanel>("CompactRequest").Visibility==Visibility.Collapsed &&
            miniApp.Choice()==13 && miniApp.Ready,"compact to attached round-trip");
        miniApp.SetCompact(true);
        Assert(miniApp.Commit(10,3000)==13 && !miniApp.Get<Button>("MiniAllow").IsEnabled,"compact app preserves timed choice 13");

        // CompactSessionTitle: selecting Session updates MiniTitle and commits 10
        var miniSession=new Approval("application-v2",new JavaScriptSerializer().Serialize(new {prompt=prompt,scope="new"}));
        miniSession.Get<RadioButton>("Session").IsChecked=true;
        miniSession.SetCompact(true);
        miniSession.UpdateClock(2500);
        Assert(miniSession.Get<TextBlock>("MiniTitle").Text.Contains("当前会话"),"compact session title");
        Assert(miniSession.Commit(10,2500)==10,"compact session commit 10");

        // CompactOnceTitle: unchecking Remember updates MiniTitle and commits 12
        var miniOnce=new Approval("application-v2",new JavaScriptSerializer().Serialize(new {prompt=prompt,scope="new"}));
        miniOnce.Get<CheckBox>("Remember").IsChecked=false;
        miniOnce.SetCompact(true);
        miniOnce.UpdateClock(2500);
        Assert(miniOnce.Get<TextBlock>("MiniTitle").Text.Contains("仅本次"),"compact once title");
        Assert(miniOnce.Commit(10,2500)==12,"compact once commit 12");

        // CompactUncheckedPermission: unchecking required permission disables MiniAllow
        var miniUnchecked=new Approval("application-v2",new JavaScriptSerializer().Serialize(new {prompt=prompt,scope="new"}));
        miniUnchecked.SetCompact(true);
        miniUnchecked.UpdateClock(2500);
        Assert(miniUnchecked.Get<Button>("MiniAllow").IsEnabled,"compact mini allow enabled initially");
        ((CheckBox)miniUnchecked.Get<StackPanel>("Permissions").Children[0]).IsChecked=false;
        Assert(!miniUnchecked.Get<Button>("MiniAllow").IsEnabled,"compact unchecked disables MiniAllow");

        // CompactUnknownPermission & UnknownDoubleClick: MiniAllow expands full card and enforces a fresh 2000ms lock before Allow unlocks
        var miniUnknown=new Approval("application",Approval.AppPrompt+"UnknownTest?\n\nCustom unrecognized permission scope.");
        miniUnknown.SetCompact(true);
        miniUnknown.UpdateClock(2500);
        Assert(miniUnknown.Get<TextBlock>("MiniTitle").Text.Contains("核对原文"),"compact unknown title");
        Assert((string)miniUnknown.Get<Button>("MiniAllow").Content=="查看原文" &&
            miniUnknown.Get<Button>("MiniAllow").IsEnabled,"compact unknown label");
        miniUnknown.Get<Button>("MiniAllow").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(!miniUnknown.Ended && !miniUnknown.Compact &&
            miniUnknown.Get<TextBox>("Original").Visibility==Visibility.Visible &&
            miniUnknown.Get<Grid>("Request").Visibility==Visibility.Visible,"compact unknown expands to original");
        // Immediate second click / commit after expanding must be blocked for 2000ms
        Assert(!miniUnknown.Get<Button>("Allow").IsEnabled,"unknown double-click locked immediately");
        miniUnknown.UpdateClock(4499);
        Assert(!miniUnknown.Get<Button>("Allow").IsEnabled,"unknown locked at +1999ms");
        miniUnknown.UpdateClock(4500);
        Assert(miniUnknown.Get<Button>("Allow").IsEnabled,"unknown unlocked at +2000ms");
        // Verify Commit itself enforces the fresh original-review lock even before UI unlock
        var miniUnknownEarly=new Approval("application",Approval.AppPrompt+"UnknownEarly?\n\nCustom unrecognized scope.");
        miniUnknownEarly.SetCompact(true);
        miniUnknownEarly.UpdateClock(3000);
        miniUnknownEarly.Get<Button>("MiniAllow").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(miniUnknownEarly.Commit(10,3100)==1,"commit rejects immediate double click after expanding original");

        // Pure placement tests: input-bar width adaptation, multiline growth, minimized corner mode, status avoidance, multi-monitor & DPI
        var work100=new Approval.Box { L=0, T=0, R=1920, B=1040 };
        var openHost=new Approval.HostSnapshot {
            Handle=new IntPtr(101), Exists=true, Visible=true, Minimized=false, Cloaked=false,
            WindowRect=new Approval.Box { L=100, T=60, R=1600, B=980 },
            ClientRect=new Approval.Box { L=100, T=60, R=1600, B=980 },
            HasAnchor=true,
            AnchorRect=new Approval.Box { L=500, T=880, R=1268, B=962 } // 768px composer
        };
        var pWide=Approval.ComputePlacement(false,openHost,work100,1.0,1.0,768,360);
        Assert(!pWide.IsCompact && Math.Abs(pWide.CardLogicalWidth-768)<1,"follows 768 composer width");
        Assert(pWide.CardX==500 && pWide.CardY==880-8-360,"aligned above composer");

        // Narrower composer (460px) and multiline taller composer (T moves up to 800)
        openHost.AnchorRect=new Approval.Box { L=640, T=800, R=1100, B=962 };
        var pNarrow=Approval.ComputePlacement(false,openHost,work100,1.0,1.0,460,360);
        Assert(!pNarrow.IsCompact && Math.Abs(pNarrow.CardLogicalWidth-460)<1,"adapts to 460 composer width");
        Assert(pNarrow.CardX==640 && pNarrow.CardY==800-8-360,"tracks taller composer upward");

        // Very narrow composer (280px) clamped to readable min 370px and centered on composer
        openHost.AnchorRect=new Approval.Box { L=700, T=880, R=980, B=960 };
        var pMin=Approval.ComputePlacement(false,openHost,work100,1.0,1.0,370,340);
        Assert(!pMin.IsCompact && Math.Abs(pMin.CardLogicalWidth-370)<1,"clamps very narrow composer to min 370");
        Assert(pMin.CardX==655,"centered on narrow composer");

        // Minimized host -> compact corner at bottom-right of work area (not bottom-center)
        var minHost=new Approval.HostSnapshot {
            Handle=new IntPtr(101), Exists=true, Visible=true, Minimized=true, Cloaked=false
        };
        var pMini=Approval.ComputePlacement(false,minHost,work100,1.0,1.0,320,104);
        Assert(pMini.IsCompact && Math.Abs(pMini.CardLogicalWidth-320)<1,"minimized switches to compact 320");
        Assert(pMini.CardX==1920-320-16 && pMini.CardY==1040-16-104,"minimized placed bottom-right corner");

        // CompactStatusCollision: when active status window is visible at bottom-right, compact stacks >=12 DIP above it
        var minWithStatus=new Approval.HostSnapshot {
            Handle=new IntPtr(101), Exists=true, Visible=true, Minimized=true, Cloaked=false,
            HasStatusWindow=true,
            StatusRect=new Approval.Box { L=1484, T=904, R=1904, B=1024 }
        };
        var pAvoid=Approval.ComputePlacement(false,minWithStatus,work100,1.0,1.0,320,104);
        Assert(pAvoid.IsCompact && pAvoid.CardY+104<=minWithStatus.StatusRect.T-12,"compact avoids status window");
        var pAvoidFull=Approval.ComputePlacement(false,minWithStatus,work100,1.0,1.0,420,380,true);
        Assert(!pAvoidFull.IsCompact && pAvoidFull.CardY+380<=minWithStatus.StatusRect.T-12,"expanded unknown avoids status window");

        // StatusMovedToTop: when user drags status window to top-right (T=60 or T=100), approval places cleanly without overlap
        foreach(int topY in new[]{60,100})
        {
            var topStatus=new Approval.HostSnapshot {
                Handle=new IntPtr(101), Exists=true, Visible=true, Minimized=true, Cloaked=false,
                HasStatusWindow=true,
                StatusRect=new Approval.Box { L=1484, T=topY, R=1904, B=topY+120 }
            };
            var pTopMini=Approval.ComputePlacement(false,topStatus,work100,1.0,1.0,320,104);
            var miniBox=new Approval.Box { L=pTopMini.CardX, T=pTopMini.CardY, R=pTopMini.CardX+320, B=pTopMini.CardY+104 };
            Assert(!Approval.BoxesOverlap(miniBox,topStatus.StatusRect,12,12),"status moved to top "+topY+" compact no overlap");

            var pTopFull=Approval.ComputePlacement(false,topStatus,work100,1.0,1.0,420,380,true);
            var fullBox=new Approval.Box { L=pTopFull.CardX, T=pTopFull.CardY, R=pTopFull.CardX+420, B=pTopFull.CardY+380 };
            Assert(!Approval.BoxesOverlap(fullBox,topStatus.StatusRect,12,12),"status moved to top "+topY+" full no overlap");
        }

        // StatusMovedToLeft: when status window is on top-left, compact keeps default bottom-right corner
        var leftStatus=new Approval.HostSnapshot {
            Handle=new IntPtr(101), Exists=true, Visible=true, Minimized=true, Cloaked=false,
            HasStatusWindow=true,
            StatusRect=new Approval.Box { L=16, T=16, R=436, B=136 }
        };
        var pLeft=Approval.ComputePlacement(false,leftStatus,work100,1.0,1.0,320,104);
        Assert(pLeft.CardX==1920-320-16 && pLeft.CardY==1040-16-104,"status on left keeps bottom-right corner");

        // StatusNoCandidate150Dpi: tight 1280x648 work area at 150% DPI shrinks full card into safe band with zero overlap
        var work150Tight=new Approval.Box { L=0, T=0, R=1280, B=648 };
        var tightStatus=new Approval.HostSnapshot {
            Handle=new IntPtr(101), Exists=true, Visible=true, Minimized=true, Cloaked=false,
            HasStatusWindow=true,
            StatusRect=new Approval.Box { L=584, T=374, R=1298, B=672 }
        };
        var pTight=Approval.ComputePlacement(false,tightStatus,work150Tight,1.5,1.5,630,570,true);
        Assert(pTight.CollisionFree,"tight 150% DPI shrinks into collision-free band");
        int shrunkPxW=(int)Math.Round(pTight.CardLogicalWidth*1.5,MidpointRounding.AwayFromZero);
        int shrunkPxH=(int)Math.Round(Math.Min(570,pTight.MaxCardLogicalHeight*1.5),MidpointRounding.AwayFromZero);
        var tightCardBox=new Approval.Box { L=pTight.CardX, T=pTight.CardY, R=pTight.CardX+shrunkPxW, B=pTight.CardY+shrunkPxH };
        Assert(!Approval.BoxesOverlap(tightCardBox,tightStatus.StatusRect,18,18),"tight 150% DPI final rect has >=18px clearance");
        // Second pass with shrunk physical dimensions must NOT rebound back to default 420 DIP (630px)
        var pTightPass2=Approval.ComputePlacement(false,tightStatus,work150Tight,1.5,1.5,shrunkPxW,shrunkPxH,true);
        Assert(pTightPass2.CollisionFree &&
            pTightPass2.CardLogicalWidth<=pTight.CardLogicalWidth+0.5 &&
            pTightPass2.MaxCardLogicalWidth<=pTight.MaxCardLogicalWidth+0.5,"tight 150% DPI second pass does not rebound width");
        var tightPass2Box=new Approval.Box { L=pTightPass2.CardX, T=pTightPass2.CardY, R=pTightPass2.CardX+shrunkPxW, B=pTightPass2.CardY+shrunkPxH };
        Assert(!Approval.BoxesOverlap(tightPass2Box,tightStatus.StatusRect,18,18),"tight 150% DPI second pass stays collision-free");
        // Verify impossible screen (status fills entire work area) reports CollisionFree=false
        var impossibleStatus=new Approval.HostSnapshot {
            Handle=new IntPtr(101), Exists=true, Visible=true, Minimized=true, Cloaked=false,
            HasStatusWindow=true,
            StatusRect=new Approval.Box { L=0, T=0, R=1280, B=648 }
        };
        var pImpossible=Approval.ComputePlacement(false,impossibleStatus,work150Tight,1.5,1.5,630,570,true);
        Assert(!pImpossible.CollisionFree,"impossible overlap signals CollisionFree=false");

        // HighDpiMultilineAnchor: 200% DPI (scale 2.0) with 600px tall multiline composer stays valid & aligned
        var work200=new Approval.Box { L=0, T=0, R=3840, B=2080 };
        var hostClient200=new Approval.Box { L=200, T=120, R=3200, B=1960 };
        var tallAnchor200=new Approval.Box { L=1000, T=1320, R=2536, B=1920 }; // 1536x600 physical px = 768x300 DIP
        Assert(Approval.IsValidAnchorBox(tallAnchor200,hostClient200,2.0),"200% DPI 600px tall anchor valid");
        var openHost200=new Approval.HostSnapshot {
            Handle=new IntPtr(102), Exists=true, Visible=true, Minimized=false, Cloaked=false,
            WindowRect=hostClient200, ClientRect=hostClient200, HasAnchor=true, AnchorRect=tallAnchor200
        };
        var p200=Approval.ComputePlacement(false,openHost200,work200,2.0,2.0,1536,680);
        Assert(!p200.IsCompact && Math.Abs(p200.CardLogicalWidth-768)<1 && p200.CardY==1320-16-680,"200% DPI multiline aligned");

        // Negative secondary monitor at 150% DPI
        var workNeg=new Approval.Box { L=-2880, T=0, R=0, B=1560 };
        var pNegMini=Approval.ComputePlacement(false,minHost,workNeg,1.5,1.5,480,156);
        Assert(pNegMini.IsCompact && pNegMini.CardX==0-480-24 && pNegMini.CardY==1560-24-156,"negative monitor 150% DPI corner");
        bool refused=false;
        try {new Approval("program-v2",Json("reject\u202e","inspect(1)"));} catch(InvalidDataException) {refused=true;}
        Assert(refused,"unsafe text");
        foreach(string bad in new[]{
            "\u0001","\u061c","\u0085",
            "\u2067","\u202e","\u200f"})
        {
            refused=false;
            try {
                new Approval("program-v2",
                    Json("check","inspect(1)"+bad));
            }
            catch(InvalidDataException) { refused=true; }
            Assert(refused,"escaped control");
        }
        Console.WriteLine("PASS exact source, legacy, countdown, default denial, stop and bidi checks");
        return 0;
      } catch(Exception error) { Console.Error.WriteLine(error);return 1; }
    }
}
