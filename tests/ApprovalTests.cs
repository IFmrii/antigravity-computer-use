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

        var ids=new System.Collections.Generic.List<string>(
            request ?
            "Allow Deny Stop Close Scope Title Clock Theme Summary Header Footer Body Risk Skill Question Permissions Toggle Notice Subtitle Dot".Split(' ') :
            "Remaining Tags Presses Revoke".Split(' '));

        if(request)
        {
            foreach(string key in
                "Disclosure Remember Selector Original Source DetailCard".Split(' '))
                if(ui.Get<FrameworkElement>(key).Visibility==
                    Visibility.Visible) ids.Add(key);

            if(ids.Contains("Selector"))
                ids.AddRange(new[]{"Timed","Session"});
            if(ids.Contains("Source")) ids.Add("Code");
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
        var doc=review.Get<RichTextBox>("Code").Document;
        Assert(new TextRange(doc.ContentStart,doc.ContentEnd).Text.Replace("\r\n","\n").TrimEnd('\n')==code,"code projection");
        review.Get<Button>("Toggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(review.Get<Border>("DetailCard").Visibility==Visibility.Visible,"expanded details");
        Render(review,"details",560,940,1,46500);
        string exact="var x = '值';\r\n\t// check\ninspect(x);  ";
        var sample=new Approval(
            "program-v2",Json("exact",exact));
        var para=(Paragraph)sample.Get<RichTextBox>("Code")
            .Document.Blocks.FirstBlock;

        string actual="";
        foreach(Run run in para.Inlines) actual+=run.Text;

        Assert(actual==exact && para.Inlines.Count>1,
            "exact runs");

        Assert(Double.IsPositiveInfinity(
            review.Get<RichTextBox>("Code").MaxHeight),
            "full source");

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
                !u.Get<Button>("Allow").IsEnabled,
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
