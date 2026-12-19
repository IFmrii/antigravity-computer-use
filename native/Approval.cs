using System;
using System.Windows.Media.Animation;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using System.Windows.Threading;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal sealed class ProgramReview
{
    public string description { get; set; }
    public string code { get; set; }
    public string[] methods { get; set; }
    public string[] grants { get; set; }
    public string workspace { get; set; }
    public string prompt { get; set; }
    public string scope { get; set; }
    public int seconds { get; set; }
    public bool app { get; set; }
    public bool input { get; set; }
    public bool other { get; set; }
    public int writes { get; set; }
}

internal sealed class Approval
{
    internal const string AppPrompt =
        "Allow computer use to launch if needed, read, capture, and control ";

    internal const string InputPrompt =
        "Allow the agent to directly control your keyboard and mouse?";

    const int LifetimeMs = 55000;
    const int LockMs = 2000;

    const double ShadowL = 28;
    const double ShadowT = 18;
    const double ShadowR = 28;
    const double ShadowB = 32;

    const double SidebarWidth = 230;
    const double WideHostThreshold = 900;
    const double MorphStartHeight = 98;

    internal readonly Border View;
    internal int Outcome { get; private set; }

    readonly Stopwatch clock = new Stopwatch();

    readonly DispatcherTimer timer = new DispatcherTimer
    {
        Interval = TimeSpan.FromMilliseconds(150)
    };

    readonly System.Collections.Generic.List<CheckBox> required =
        new System.Collections.Generic.List<CheckBox>();

    readonly string themePath = Path.GetFullPath(
        Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            @"..\..\.state\light-theme"));

    static readonly string[] StaggerNames =
    {
        "HeaderBar",
        "IdentitySection",
        "DetailSection",
        "Footer"
    };

    static readonly int[] StaggerDelays =
    {
        150, 190, 230, 260
    };

    Window window;
    Border outerRing;
    Grid shell;

    DispatcherTimer closeTimer;

    bool active;
    bool selectable;
    bool light;
    bool ended;
    bool moved;
    bool riskOpen;
    bool entering;
    bool exiting;
    bool placing;
    bool pulseRunning;
    bool riskTracking;
    bool originalClip;

    int esc;
    int lastSecond = -1;
    int motionVersion;
    int riskVersion;

    long lastPress;
    long deadline;

    string scope;
    string hint;
    string context;

    IntPtr host;

    SizeToContent savedSizeToContent;
    double savedWindowHeight;
    VerticalAlignment savedRingAlignment;

    static readonly Regex UnsafeText = new Regex(
        @"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F-\x9F\u061C\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]");

    static readonly Regex Tokens = new Regex(
        @"(?<comment>//[^\r\n]*)|(?<str>""(?:\\.|[^""\\\r\n])*""|'(?:\\.|[^'\\\r\n])*')|(?<key>\b(?:var|let|const|await|true|false|null|undefined)\b)|(?<fn>\b[A-Za-z_$][A-Za-z0-9_$]*(?=\s*\())|(?<num>\b\d+\b)",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(300));

    internal T Get<T>(string name) where T : FrameworkElement
    {
        return (T)View.FindName(name);
    }

    static Color ParseColor(string value)
    {
        return (Color)ColorConverter.ConvertFromString(value);
    }

    static SolidColorBrush ColorOf(string value)
    {
        var b = new SolidColorBrush(ParseColor(value));
        b.Freeze();
        return b;
    }

    static SolidColorBrush MutableColor(string value)
    {
        return new SolidColorBrush(ParseColor(value));
    }

    static void Check(string text, int limit)
    {
        if (String.IsNullOrWhiteSpace(text) ||
            text.Length > limit ||
            UnsafeText.IsMatch(text))
            throw new InvalidDataException();
    }

    // Keep supporting sessions established by 1.0.0/1.0.1
    // until their next restart.
    static ProgramReview Legacy(string text)
    {
        var m = Regex.Match(
            text,
            @"\AAgent description, untrusted:\n(?<summary>[\s\S]+?)\n\nMethods: (?<methods>[a-zA-Z, ]+)\nPotential input or launch steps: (?<n>[0-9]{1,2})\nExisting application grants: (?<grants>[^\r\n]*)\n\nExact program:\n(?<code>[\s\S]+)\z");

        if (!m.Success ||
            Regex.Matches(text, "\n\nExact program:\n").Count != 1)
        {
            return new ProgramReview
            {
                description = "旧版请求无法分栏，请核对下方的完整原文。",
                code = text,
                methods = new string[0],
                grants = new string[0]
            };
        }

        var methods = m.Groups["methods"].Value;
        var grants = m.Groups["grants"].Value;

        return new ProgramReview
        {
            description = m.Groups["summary"].Value,
            code = m.Groups["code"].Value,
            methods = methods == "inspect only"
                ? new string[0]
                : methods.Split(
                    new[] { ", " },
                    StringSplitOptions.None),
            grants = grants == "none"
                ? new string[0]
                : new[] { grants },
            writes = Int32.Parse(m.Groups["n"].Value)
        };
    }

    internal Approval(string kind, string text)
    {
        Outcome = 1;

        bool json =
            kind == "program-v2" ||
            kind == "application-v2" ||
            kind == "active";

        Check(text, json ? 40000 : 8500);

        using (var stream =
            Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("Approval.xaml"))
        {
            View = (Border)XamlReader.Load(stream);
        }

        var data = json ? Parse(text) : null;

        active = kind == "active";

        Theme(File.Exists(themePath));
        ResetStagger();

        if (active)
        {
            Outcome = 11;

            Hide("Request");
            ShowPart("Status");

            UpdateStatus(data);

            Get<Button>("Revoke").Click += delegate
            {
                Finish(11);
            };

            Get<FrameworkElement>("Handle").MouseLeftButtonDown += Drag;
        }
        else
        {
            context =
                "Skill   antigravity-computer-use\n" +
                "Server  antigravity-computer-use · stdio\n" +
                "Path    " +
                Path.GetFullPath(
                    Path.Combine(
                        AppDomain.CurrentDomain.BaseDirectory,
                        @"..\..\skills\antigravity-computer-use"));

            if (data != null && data.workspace != null)
            {
                Check(data.workspace, 1024);
                context += "\nWorkspace  " + data.workspace;
            }

            if (kind == "program-v2" || kind == "program")
            {
                var review = kind == "program"
                    ? Legacy(text)
                    : data;

                Check(review.description, 200);
                Check(review.code, kind == "program" ? 8500 : 3500);

                if (review.methods == null ||
                    review.grants == null ||
                    review.methods.Length > 22 ||
                    review.grants.Length > 8 ||
                    review.writes < 0 ||
                    review.writes > 22)
                    throw new InvalidDataException();

                foreach (var name in review.methods)
                    Check(name, 64);

                foreach (var grant in review.grants)
                    Check(grant, kind == "program" ? 1600 : 180);

                ProgramContent(review);
                SetAppIcon("terminal");
            }
            else if (kind == "application" ||
                     kind == "application-v2")
            {
                scope = json ? data.scope : "session";
                selectable = json && scope == "new";

                PermissionContent(json ? data.prompt : text);
            }
            else
            {
                throw new InvalidDataException();
            }

            Get<Button>("Toggle").Click += delegate
            {
                ToggleDetails();
            };

            Get<Button>("Risk").Click += delegate
            {
                ToggleRisk();
            };

            Get<Button>("Deny").Click += delegate
            {
                Finish(1);
            };

            Get<Button>("Close").Click += delegate
            {
                Finish(1);
            };

            Get<Button>("Stop").Click += delegate
            {
                Finish(11);
            };

            Get<Button>("Allow").Click += delegate
            {
                Finish(10);
            };

            Get<Button>("Theme").Click += delegate
            {
                if (ended)
                    return;

                Theme(!light);

                try
                {
                    if (light)
                    {
                        Directory.CreateDirectory(
                            Path.GetDirectoryName(themePath));

                        File.WriteAllText(themePath, "light");
                    }
                    else
                    {
                        File.Delete(themePath);
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            };

            Get<DockPanel>("Header").MouseLeftButtonDown += Drag;
        }

        timer.Tick += delegate
        {
            UpdateClock(clock.ElapsedMilliseconds);
        };

        UpdateClock(0);
    }

    static ProgramReview Parse(string text)
    {
        var data = new JavaScriptSerializer
        {
            RecursionLimit = 5,
            MaxJsonLength = 40000
        }.Deserialize<ProgramReview>(text);

        if (data == null)
            throw new InvalidDataException();

        return data;
    }

    void Drag(object sender, MouseButtonEventArgs e)
    {
        if (window != null &&
            !ended &&
            e.LeftButton == MouseButtonState.Pressed)
        {
            if (entering)
                CompleteEnter();

            moved = true;
            window.DragMove();
        }
    }

    void Hide(string name)
    {
        Get<FrameworkElement>(name).Visibility =
            Visibility.Collapsed;
    }

    void ShowPart(string name)
    {
        Get<FrameworkElement>(name).Visibility =
            Visibility.Visible;
    }

    void Label(string name, string value)
    {
        Get<TextBlock>(name).Text = value;
    }

    // Theme resources

    internal void Theme(bool day)
    {
        if (entering)
            CompleteEnter();

        light = day;

        string[] keys = (
            "Paper Ink TitleInk Muted SubtleMuted " +
            "SkillInk HelperInk Subtle IconBg Line " +
            "HeaderLine FooterLine Foot Alert Accent " +
            "Selected Warm RiskNoteInk Green Reverse " +
            "Secondary SecondaryBorder SecondaryHover " +
            "SecondaryHoverBorder SecondaryInk CheckBg " +
            "CheckBorder CheckHoverBorder ScrollThumb " +
            "ScrollThumbHover"
        ).Split(' ');

        string[] palette = (day
            ? (
                "#FFFFFF #18181B #09090B #52525B #62626B " +
                "#65656E #52525B #F5F5F7 #F0F0F3 #D4D4D8 " +
                "#E4E4E7 #E4E4E7 #FAFAFB #B42339 #18181B " +
                "#E4E4E7 #925000 #844600 #047857 #FFFFFF " +
                "#F4F4F5 #D4D4D8 #E8E8EC #A1A1AA #27272A " +
                "#FFFFFF #A1A1AA #52525B #30000000 #52000000"
            )
            : (
                "#141416 #ECECEF #F4F4F5 #A1A1AA #71717A " +
                "#6E6E73 #9A9AA2 #18181B #1D1D21 #14FFFFFF " +
                "#12FFFFFF #0DFFFFFF #04FFFFFF #F47282 #F4F4F5 " +
                "#2A2A30 #E5A94C #D6B889 #34D399 #09090B " +
                "#1E1E22 #323238 #27272C #45454D #E4E4E7 " +
                "#18181B #3F3F46 #71717A #1AFFFFFF #2EFFFFFF"
            )
        ).Split(' ');

        for (int i = 0; i < keys.Length; i++)
            View.Resources[keys[i]] = ColorOf(palette[i]);

        View.SetResourceReference(
            Border.BackgroundProperty,
            "Paper");

        Paint(active ? 11 : ended ? Outcome : 0);

        Get<System.Windows.Shapes.Path>("Symbol").Data =
            Geometry.Parse(day
                ? "M21,12.79 A9,9 0 1 1 11.21,3 " +
                  "A7,7 0 0 0 21,12.79 Z"
                : "M12,8 A4,4 0 1 1 11.99,8 " +
                  "M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 " +
                  "M5,5 L6.5,6.5 M17.5,17.5 L19,19 " +
                  "M5,19 L6.5,17.5 M17.5,6.5 L19,5");
    }

    static string BorderValue(int state)
    {
        return state == 0
            ? "#94D99B43"
            : state == 1
                ? "#8CF47282"
                : "#A634D399";
    }

    static string RingValue(int state)
    {
        return state == 0
            ? "#1FD99B43"
            : state == 1
                ? "#29F47282"
                : "#3334D399";
    }

    string RestBackground()
    {
        return light ? "#F4F4F6" : "#161618";
    }

    string RestBorder()
    {
        return light ? "#D4D4D8" : "#2B2B30";
    }

    string PaperValue()
    {
        return light ? "#FFFFFF" : "#141416";
    }

    void Paint(int state)
    {
        string rgb = state == 0
            ? "D99B43"
            : state == 1
                ? "F47282"
                : "34D399";

        View.BorderBrush = ColorOf(BorderValue(state));

        var wash = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };

        wash.GradientStops.Add(
            new GradientStop(
                ParseColor(
                    (state == 0
                        ? "#17"
                        : state == 1
                            ? "#14"
                            : "#1A") + rgb),
                0));

        wash.GradientStops.Add(
            new GradientStop(
                ParseColor(
                    (state == 0 ? "#05" : "#00") + rgb),
                state == 0 ? .625 : .875));

        wash.GradientStops.Add(
            new GradientStop(
                ParseColor("#00" + rgb),
                1));

        wash.Freeze();

        Get<Border>("Wash").Background = wash;

        if (outerRing != null)
            outerRing.BorderBrush = ColorOf(RingValue(state));
    }

    // Vector application icons

    static System.Windows.Shapes.Path IconPath(
        string geometry,
        Brush fill,
        Brush stroke,
        double thickness)
    {
        return new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(geometry),
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.None,
            IsHitTestVisible = false
        };
    }

    static Border IconRectangle(
        double x,
        double y,
        double width,
        double height,
        double radius,
        Brush fill,
        Brush stroke,
        double thickness)
    {
        var rect = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(radius),
            Background = fill,
            BorderBrush = stroke,
            BorderThickness = new Thickness(thickness),
            IsHitTestVisible = false
        };

        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);

        return rect;
    }

    static bool ContainsIgnoreCase(string text, string value)
    {
        return text != null &&
            text.IndexOf(
                value,
                StringComparison.OrdinalIgnoreCase) >= 0;
    }

    void SetApplicationIcon(string target)
    {
        if (ContainsIgnoreCase(target, "nvidia"))
        {
            SetAppIcon("nvidia");
        }
        else if (ContainsIgnoreCase(target, "terminal") ||
                 ContainsIgnoreCase(target, "powershell") ||
                 ContainsIgnoreCase(target, "cmd"))
        {
            SetAppIcon("terminal");
        }
        else
        {
            SetAppIcon("application");
        }
    }

    void SetAppIcon(string type)
    {
        var root = Get<Grid>("AppIcon");

        root.Children.Clear();

        var canvas = new Canvas
        {
            Width = 20,
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            ClipToBounds = false
        };

        root.Children.Add(canvas);

        if (type == "terminal")
        {
            var surface = new LinearGradientBrush(
                ParseColor("#343B46"),
                ParseColor("#151920"),
                90);

            canvas.Children.Add(
                IconRectangle(
                    1, 2.5, 18, 15, 3,
                    surface,
                    ColorOf("#758294"),
                    .8));

            canvas.Children.Add(
                IconPath(
                    "M2.2,6 H17.8",
                    null,
                    ColorOf("#738092"),
                    .7));

            canvas.Children.Add(
                IconRectangle(
                    3.3, 3.8, 1.1, 1.1, .55,
                    ColorOf("#B8C4D2"),
                    null,
                    0));

            canvas.Children.Add(
                IconRectangle(
                    5.3, 3.8, 1.1, 1.1, .55,
                    ColorOf("#8291A3"),
                    null,
                    0));

            canvas.Children.Add(
                IconPath(
                    "M5,8.6 L8.3,11.1 5,13.7",
                    null,
                    ColorOf("#F4F7FB"),
                    1.5));

            canvas.Children.Add(
                IconPath(
                    "M9.6,13.7 H14.4",
                    null,
                    ColorOf("#E3EAF3"),
                    1.4));

            return;
        }

        if (type == "nvidia")
        {
            var green = new LinearGradientBrush(
                ParseColor("#A4DD32"),
                ParseColor("#65A800"),
                90);

            canvas.Children.Add(
                IconPath(
                    "M9.2,1.3 Q10,0.8 10.8,1.3 " +
                    "L17.4,5.1 Q18.2,5.6 18.2,6.5 " +
                    "V13.5 Q18.2,14.4 17.4,14.9 " +
                    "L10.8,18.7 Q10,19.2 9.2,18.7 " +
                    "L2.6,14.9 Q1.8,14.4 1.8,13.5 " +
                    "V6.5 Q1.8,5.6 2.6,5.1 Z",
                    green,
                    ColorOf("#A8DD46"),
                    .6));

            canvas.Children.Add(
                IconPath(
                    "M3.7,10 " +
                    "C5.6,7.3 7.9,6.2 10.1,6.2 " +
                    "C12.7,6.2 15.1,7.8 16.4,10 " +
                    "C14.5,12.7 12.2,13.9 10.1,13.9 " +
                    "C7.8,13.9 5.5,12.5 3.7,10 Z",
                    ColorOf("#19220D"),
                    null,
                    0));

            canvas.Children.Add(
                IconPath(
                    "M5.4,10 " +
                    "C6.8,8.3 8.3,7.5 10.1,7.5 " +
                    "C12,7.5 13.5,8.5 14.7,10 " +
                    "C13.3,11.7 11.8,12.5 10.1,12.5 " +
                    "C8.2,12.5 6.7,11.6 5.4,10 Z",
                    ColorOf("#9BD328"),
                    null,
                    0));

            canvas.Children.Add(
                IconPath(
                    "M10.1,8.2 " +
                    "A1.8,1.8 0 1 1 10.09,8.2 Z",
                    ColorOf("#19220D"),
                    null,
                    0));

            canvas.Children.Add(
                IconPath(
                    "M10.1,4.9 V15.1",
                    null,
                    ColorOf("#70212C0D"),
                    .65));

            return;
        }

        if (type == "input")
        {
            canvas.Children.Add(
                IconRectangle(
                    1.2, 3.2, 17.6, 12.6, 2.6,
                    ColorOf("#263547"),
                    ColorOf("#8AB7E5"),
                    1));

            for (int row = 0; row < 2; row++)
            {
                for (int column = 0; column < 5; column++)
                {
                    canvas.Children.Add(
                        IconRectangle(
                            3.4 + column * 2.85,
                            5.5 + row * 3.1,
                            1.65,
                            1.65,
                            .4,
                            ColorOf("#CEE6FF"),
                            null,
                            0));
                }
            }

            canvas.Children.Add(
                IconRectangle(
                    5.2, 11.8, 7.6, 1.4, .6,
                    ColorOf("#CEE6FF"),
                    null,
                    0));

            canvas.Children.Add(
                IconPath(
                    "M12,9.5 L18.8,14.7 " +
                    "L15.8,15.1 17.3,18.1 " +
                    "L15.4,19 13.9,15.9 11.9,17.8 Z",
                    ColorOf("#F8FAFC"),
                    ColorOf("#263547"),
                    .9));

            return;
        }

        var blue = new LinearGradientBrush(
            ParseColor("#619FF4"),
            ParseColor("#356DCE"),
            90);

        canvas.Children.Add(
            IconRectangle(
                1.5, 2.3, 17, 15.4, 3,
                blue,
                ColorOf("#8CB9FA"),
                .7));

        canvas.Children.Add(
            IconPath(
                "M2.3,6.2 H17.7",
                null,
                ColorOf("#95C3FF"),
                .8));

        canvas.Children.Add(
            IconRectangle(
                3.5, 3.8, 1.15, 1.15, .55,
                ColorOf("#E6F0FF"),
                null,
                0));

        canvas.Children.Add(
            IconRectangle(
                5.6, 3.8, 1.15, 1.15, .55,
                ColorOf("#C9E0FF"),
                null,
                0));

        canvas.Children.Add(
            IconRectangle(
                3.5, 8, 4.2, 7.3, 1,
                ColorOf("#B0D3FF"),
                null,
                0));

        canvas.Children.Add(
            IconRectangle(
                9.1, 8, 7.3, 2.7, .8,
                ColorOf("#EAF3FF"),
                null,
                0));

        canvas.Children.Add(
            IconRectangle(
                9.1, 12, 7.3, 3.3, .8,
                ColorOf("#BAD8FF"),
                null,
                0));
    }

    // Motion primitives

    bool CanAnimate
    {
        get
        {
            return window != null &&
                !active &&
                SystemParameters.ClientAreaAnimation;
        }
    }

    static KeySpline EaseOutExpo()
    {
        return new KeySpline(.22, 1, .36, 1);
    }

    static KeySpline EaseSmooth()
    {
        return new KeySpline(.4, 0, .2, 1);
    }

    static KeyTime At(int milliseconds)
    {
        return KeyTime.FromTimeSpan(
            TimeSpan.FromMilliseconds(milliseconds));
    }

    static DoubleAnimationUsingKeyFrames DoubleMotion(
        double from,
        double to,
        int delay,
        int duration,
        KeySpline spline)
    {
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = new Duration(
                TimeSpan.FromMilliseconds(delay + duration)),
            FillBehavior = FillBehavior.HoldEnd
        };

        animation.KeyFrames.Add(
            new DiscreteDoubleKeyFrame(from, At(0)));

        if (delay > 0)
        {
            animation.KeyFrames.Add(
                new DiscreteDoubleKeyFrame(from, At(delay)));
        }

        animation.KeyFrames.Add(
            new SplineDoubleKeyFrame(
                to,
                At(delay + duration),
                spline));

        return animation;
    }

    static ColorAnimationUsingKeyFrames ColorMotion(
        Color from,
        Color to,
        int delay,
        int duration,
        KeySpline spline)
    {
        var animation = new ColorAnimationUsingKeyFrames
        {
            Duration = new Duration(
                TimeSpan.FromMilliseconds(delay + duration)),
            FillBehavior = FillBehavior.HoldEnd
        };

        animation.KeyFrames.Add(
            new DiscreteColorKeyFrame(from, At(0)));

        if (delay > 0)
        {
            animation.KeyFrames.Add(
                new DiscreteColorKeyFrame(from, At(delay)));
        }

        animation.KeyFrames.Add(
            new SplineColorKeyFrame(
                to,
                At(delay + duration),
                spline));

        return animation;
    }

    static void AnimateBrush(
        SolidColorBrush brush,
        string target,
        int delay,
        int duration)
    {
        brush.BeginAnimation(
            SolidColorBrush.ColorProperty,
            ColorMotion(
                brush.Color,
                ParseColor(target),
                delay,
                duration,
                EaseSmooth()));
    }

    static TranslateTransform Translation(FrameworkElement element)
    {
        var translate = element.RenderTransform as TranslateTransform;

        if (translate == null || translate.IsFrozen)
        {
            translate = new TranslateTransform();
            element.RenderTransform = translate;
        }

        return translate;
    }

    void ResetStagger()
    {
        foreach (string name in StaggerNames)
        {
            var item = Get<FrameworkElement>(name);
            var translate = Translation(item);

            item.BeginAnimation(UIElement.OpacityProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);

            item.Opacity = 1;
            translate.Y = 0;
        }
    }

    void PrepareStagger()
    {
        foreach (string name in StaggerNames)
        {
            var item = Get<FrameworkElement>(name);
            var translate = Translation(item);

            item.BeginAnimation(UIElement.OpacityProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);

            item.Opacity = 0;
            translate.Y = 8;
        }
    }

    void AnimateStaggerIn(int version)
    {
        for (int i = 0; i < StaggerNames.Length; i++)
        {
            var item = Get<FrameworkElement>(StaggerNames[i]);
            var translate = Translation(item);

            int delay = StaggerDelays[i];

            item.BeginAnimation(
                UIElement.OpacityProperty,
                DoubleMotion(
                    0, 1, delay, 220,
                    EaseOutExpo()));

            var lift = DoubleMotion(
                8, 0, delay, 260,
                EaseOutExpo());

            if (i == StaggerNames.Length - 1)
            {
                lift.Completed += delegate
                {
                    if (version == motionVersion &&
                        entering &&
                        !ended)
                    {
                        CompleteEnter();
                    }
                };
            }

            translate.BeginAnimation(
                TranslateTransform.YProperty,
                lift);
        }
    }

    void AnimateStaggerOut()
    {
        foreach (string name in StaggerNames)
        {
            var item = Get<FrameworkElement>(name);
            var translate = Translation(item);

            double opacity = item.Opacity;
            double offset = translate.Y;

            item.BeginAnimation(
                UIElement.OpacityProperty,
                DoubleMotion(
                    opacity, 0, 160, 120,
                    EaseSmooth()));

            translate.BeginAnimation(
                TranslateTransform.YProperty,
                DoubleMotion(
                    offset, 4, 160, 120,
                    EaseSmooth()));
        }
    }

    void LockMorphLayout()
    {
        savedSizeToContent = window.SizeToContent;
        savedWindowHeight = window.Height;
        savedRingAlignment = outerRing.VerticalAlignment;
        originalClip = View.ClipToBounds;

        double currentHeight = window.ActualHeight;

        if (currentHeight <= 0)
            currentHeight = window.DesiredSize.Height;

        window.SizeToContent = SizeToContent.Manual;
        window.Height = Math.Max(1, currentHeight);

        outerRing.VerticalAlignment = VerticalAlignment.Bottom;
        outerRing.ClipToBounds = false;

        View.ClipToBounds = true;
    }

    void UnlockMorphLayout()
    {
        if (window == null || outerRing == null)
            return;

        outerRing.VerticalAlignment = savedRingAlignment;

        View.ClipToBounds = originalClip;

        if (savedSizeToContent == SizeToContent.Manual)
        {
            if (!Double.IsNaN(savedWindowHeight) &&
                savedWindowHeight > 0)
            {
                window.Height = savedWindowHeight;
            }
        }
        else
        {
            window.Height = Double.NaN;
        }

        window.SizeToContent = savedSizeToContent;
    }

    bool activeDismissing;

    void PlayActiveEnter()
    {
        if (!active || window == null || outerRing == null || ended || exiting ||
            activeDismissing || !SystemParameters.ClientAreaAnimation)
        {
            if (window != null) window.Opacity = 1;
            return;
        }

        int version = ++motionVersion;
        Window target = window;

        TranslateTransform translate = new TranslateTransform(0, 8);
        outerRing.RenderTransform = translate;

        target.BeginAnimation(UIElement.OpacityProperty, null);
        target.Opacity = 0;

        DoubleAnimationUsingKeyFrames rise =
            DoubleMotion(8, 0, 0, 200, EaseOutExpo());

        DoubleAnimationUsingKeyFrames fade =
            DoubleMotion(0, 1, 0, 200, EaseOutExpo());

        fade.Completed += delegate
        {
            if (version != motionVersion || ended || exiting ||
                activeDismissing || window != target)
            {
                return;
            }

            target.Opacity = 1;
            target.BeginAnimation(UIElement.OpacityProperty, null);

            translate.Y = 0;
            translate.BeginAnimation(TranslateTransform.YProperty, null);
        };

        translate.BeginAnimation(TranslateTransform.YProperty, rise);
        target.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    void DismissActiveQuietly()
    {
        if (window == null)
        {
            return;
        }

        Window target = window;

        if (!active || ended || exiting ||
            !SystemParameters.ClientAreaAnimation)
        {
            ++motionVersion;

            if (target.IsLoaded)
            {
                target.Close();
            }

            return;
        }

        if (activeDismissing)
        {
            return;
        }

        if (!target.IsLoaded || outerRing == null)
        {
            ++motionVersion;
            target.Close();
            return;
        }

        activeDismissing = true;
        int version = ++motionVersion;

        double currentOpacity = target.Opacity;
        double currentY = 0;

        TranslateTransform previous =
            outerRing.RenderTransform as TranslateTransform;

        if (previous != null)
        {
            currentY = previous.Y;
        }

        TranslateTransform translate =
            new TranslateTransform(0, currentY);

        outerRing.RenderTransform = translate;

        target.BeginAnimation(UIElement.OpacityProperty, null);
        target.Opacity = currentOpacity;

        DoubleAnimationUsingKeyFrames sink =
            DoubleMotion(currentY, 6, 0, 220, EaseSmooth());

        DoubleAnimationUsingKeyFrames fade =
            DoubleMotion(currentOpacity, 0, 0, 220, EaseSmooth());

        fade.Completed += delegate
        {
            if (version != motionVersion || ended || exiting ||
                window != target || !target.IsLoaded)
            {
                return;
            }

            ++motionVersion;
            target.Close();
        };

        translate.BeginAnimation(TranslateTransform.YProperty, sink);
        target.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    void PlayEnterMorph()
    {
        if (!CanAnimate || ended || outerRing == null)
        {
            window.Opacity = 1;
            return;
        }

        window.UpdateLayout();
        Place();

        double targetH = View.ActualHeight;

        if (targetH <= 0)
            targetH = View.DesiredSize.Height;

        if (targetH <= 0 ||
            Double.IsInfinity(targetH) ||
            Double.IsNaN(targetH))
        {
            window.Opacity = 1;
            ResetStagger();
            return;
        }

        entering = true;

        int version = ++motionVersion;

        double startH = Math.Min(MorphStartHeight, targetH);

        LockMorphLayout();

        View.Height = startH;

        var background = MutableColor(RestBackground());
        var border = MutableColor(RestBorder());
        var ring = MutableColor("#00D99B43");
        var wash = Get<Border>("Wash");

        View.Background = background;
        View.BorderBrush = border;

        outerRing.BorderBrush = ring;

        wash.BeginAnimation(UIElement.OpacityProperty, null);
        wash.Opacity = 0;

        PrepareStagger();

        window.Opacity = 0;

        window.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(
                0,
                1,
                TimeSpan.FromMilliseconds(60))
            {
                FillBehavior = FillBehavior.HoldEnd
            });

        View.BeginAnimation(
            FrameworkElement.HeightProperty,
            DoubleMotion(
                startH,
                targetH,
                60,
                340,
                EaseOutExpo()));

        AnimateBrush(background, PaperValue(), 60, 280);
        AnimateBrush(border, BorderValue(0), 60, 280);
        AnimateBrush(ring, RingValue(0), 60, 280);

        wash.BeginAnimation(
            UIElement.OpacityProperty,
            DoubleMotion(
                0, 1, 60, 280,
                EaseSmooth()));

        AnimateStaggerIn(version);
        StartPulse();
    }

    void CompleteEnter()
    {
        if (!entering)
            return;

        entering = false;
        motionVersion++;

        if (window != null)
        {
            window.BeginAnimation(UIElement.OpacityProperty, null);
            window.Opacity = 1;
        }

        View.BeginAnimation(FrameworkElement.HeightProperty, null);
        View.Height = Double.NaN;

        var wash = Get<Border>("Wash");

        wash.BeginAnimation(UIElement.OpacityProperty, null);
        wash.Opacity = 1;

        ResetStagger();

        View.SetResourceReference(
            Border.BackgroundProperty,
            "Paper");

        Paint(ended ? Outcome : 0);

        UnlockMorphLayout();

        if (window != null && window.IsLoaded)
        {
            window.UpdateLayout();
            Place();
        }
    }

    // Amber pulse

    static DoubleAnimationUsingKeyFrames PulseMotion(
        double first,
        double middle,
        double last)
    {
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = new Duration(
                TimeSpan.FromMilliseconds(2200)),
            RepeatBehavior = RepeatBehavior.Forever
        };

        animation.KeyFrames.Add(
            new DiscreteDoubleKeyFrame(first, At(0)));

        animation.KeyFrames.Add(
            new EasingDoubleKeyFrame(
                middle,
                At(1100),
                new SineEase
                {
                    EasingMode = EasingMode.EaseInOut
                }));

        animation.KeyFrames.Add(
            new EasingDoubleKeyFrame(
                last,
                At(2200),
                new SineEase
                {
                    EasingMode = EasingMode.EaseInOut
                }));

        return animation;
    }

    ScaleTransform PulseScale()
    {
        var pulse = Get<System.Windows.Shapes.Ellipse>("DotPulse");

        var scale = pulse.RenderTransform as ScaleTransform;

        if (scale == null)
            scale = View.FindName("DotPulseScale") as ScaleTransform;

        if (scale == null || scale.IsFrozen)
            scale = new ScaleTransform(1, 1);

        if (!Object.ReferenceEquals(pulse.RenderTransform, scale))
            pulse.RenderTransform = scale;

        pulse.RenderTransformOrigin = new Point(.5, .5);

        return scale;
    }

    void StartPulse()
    {
        if (!CanAnimate || ended || pulseRunning)
            return;

        pulseRunning = true;

        var dot = Get<System.Windows.Shapes.Ellipse>("Dot");
        var pulse = Get<System.Windows.Shapes.Ellipse>("DotPulse");
        var scale = PulseScale();

        dot.BeginAnimation(
            UIElement.OpacityProperty,
            PulseMotion(1, .72, 1));

        scale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            PulseMotion(1, 2.15, 1));

        scale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            PulseMotion(1, 2.15, 1));

        pulse.BeginAnimation(
            UIElement.OpacityProperty,
            PulseMotion(.45, 0, 0));
    }

    void StopPulse()
    {
        if (!pulseRunning)
            return;

        pulseRunning = false;

        var dot = Get<System.Windows.Shapes.Ellipse>("Dot");
        var pulse = Get<System.Windows.Shapes.Ellipse>("DotPulse");
        var scale = PulseScale();

        dot.BeginAnimation(UIElement.OpacityProperty, null);
        pulse.BeginAnimation(UIElement.OpacityProperty, null);

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        dot.Opacity = 1;
        pulse.Opacity = 0;

        scale.ScaleX = 1;
        scale.ScaleY = 1;
    }

    // Risk disclosure

    void RiskRendering(object sender, EventArgs e)
    {
        if (!riskTracking ||
            window == null ||
            !window.IsLoaded ||
            ended)
        {
            StopRiskTracking();
            return;
        }

        Place();
    }

    void StartRiskTracking()
    {
        if (riskTracking || !CanAnimate)
            return;

        riskTracking = true;

        CompositionTarget.Rendering += RiskRendering;
    }

    void StopRiskTracking()
    {
        if (!riskTracking)
            return;

        riskTracking = false;

        CompositionTarget.Rendering -= RiskRendering;
    }

    void SettleRisk()
    {
        riskVersion++;

        StopRiskTracking();

        var panel = Get<StackPanel>("Disclosure");

        panel.BeginAnimation(FrameworkElement.HeightProperty, null);
        panel.BeginAnimation(UIElement.OpacityProperty, null);

        panel.Height = Double.NaN;
        panel.Opacity = 1;

        panel.Visibility = riskOpen
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    void ToggleRisk()
    {
        if (ended)
            return;

        if (entering)
            CompleteEnter();

        var panel = Get<StackPanel>("Disclosure");

        bool visible = panel.Visibility == Visibility.Visible;

        double from = visible ? panel.ActualHeight : 0;
        double fromOpacity = visible ? panel.Opacity : 0;

        riskOpen = !riskOpen;

        AutomationProperties.SetHelpText(
            Get<Button>("Risk"),
            riskOpen ? "已展开" : "已收起");

        int version = ++riskVersion;

        panel.BeginAnimation(FrameworkElement.HeightProperty, null);
        panel.BeginAnimation(UIElement.OpacityProperty, null);

        panel.Height = Double.NaN;

        if (!CanAnimate)
        {
            SettleRisk();
            return;
        }

        ShowPart("Disclosure");

        var parent = panel.Parent as FrameworkElement;

        double width = parent != null
            ? parent.ActualWidth
            : View.ActualWidth;

        if (width <= 0)
            width = Math.Max(1, View.ActualWidth);

        panel.Measure(
            new Size(
                width,
                Double.PositiveInfinity));

        double naturalHeight = Math.Max(
            0,
            panel.DesiredSize.Height -
            panel.Margin.Top -
            panel.Margin.Bottom);

        double to = riskOpen ? naturalHeight : 0;

        panel.Height = from;
        panel.Opacity = fromOpacity;

        var slide = DoubleMotion(
            from,
            to,
            0,
            240,
            EaseOutExpo());

        slide.Completed += delegate
        {
            if (version != riskVersion)
                return;

            SettleRisk();

            if (window != null && window.IsLoaded && !ended)
            {
                window.UpdateLayout();
                Place();
            }
        };

        StartRiskTracking();

        panel.BeginAnimation(
            FrameworkElement.HeightProperty,
            slide);

        panel.BeginAnimation(
            UIElement.OpacityProperty,
            DoubleMotion(
                fromOpacity,
                riskOpen ? 1 : 0,
                0,
                200,
                EaseSmooth()));
    }

    void ToggleDetails()
    {
        if (ended)
            return;

        if (entering)
            CompleteEnter();

        bool expand =
            Get<Border>("DetailCard").Visibility != Visibility.Visible;

        if (expand)
            ShowPart("DetailCard");
        else
            Hide("DetailCard");

        Label(
            "ToggleText",
            expand ? "收起调用详情" : "查看调用详情");

        Get<System.Windows.Shapes.Path>("Arrow").Data =
            Geometry.Parse(
                expand
                    ? "M0,3 L4,7 8,3"
                    : "M1,1 L5,5 1,9");

        Get<RichTextBox>("Code").MaxHeight =
            expand ? Double.PositiveInfinity : 128;

        if (window != null)
        {
            View.Dispatcher.BeginInvoke(
                DispatcherPriority.Loaded,
                new Action(delegate
                {
                    if (window == null ||
                        !window.IsLoaded ||
                        ended)
                        return;

                    if (expand)
                        Get<Button>("Toggle").BringIntoView();
                    else
                        Get<ScrollViewer>("Body").ScrollToTop();

                    Place();
                }));
        }
    }

    // Approval content

    void Summary(string label, string text)
    {
        Label("SummaryLabel", label);

        var summary = Get<TextBox>("Summary");

        AutomationProperties.SetName(summary, label);

        summary.Text = text;
    }

    void Row(string name, string info)
    {
        var list = Get<StackPanel>("Permissions");

        if (required.Count > 0)
        {
            var line = new Border
            {
                Height = 1,
                Margin = new Thickness(14, 0, 14, 0)
            };

            line.SetResourceReference(
                Border.BackgroundProperty,
                "Line");

            list.Children.Add(line);
        }

        var body = new StackPanel();

        body.Children.Add(
            new TextBlock
            {
                Text = name,
                FontWeight = FontWeights.Medium
            });

        body.Children.Add(
            new TextBlock
            {
                Text = info,
                Margin = new Thickness(0, 3, 0, 0),
                Style = (Style)View.Resources["Caption"]
            });

        var box = new CheckBox
        {
            Content = body,
            IsChecked = true,
            Padding = new Thickness(10, 7, 10, 7)
        };

        AutomationProperties.SetName(box, name + "。" + info);

        required.Add(box);

        box.Checked += delegate
        {
            Refresh();
        };

        box.Unchecked += delegate
        {
            Refresh();
        };

        list.Children.Add(box);
    }

    internal bool Ready
    {
        get
        {
            return required.Count > 0 &&
                required.TrueForAll(
                    delegate(CheckBox box)
                    {
                        return box.IsChecked == true;
                    });
        }
    }

    void Refresh()
    {
        Label(
            "Notice",
            Ready
                ? hint
                : "缺少必需权限。请拒绝请求，或重新勾选所需项。");

        Get<TextBlock>("Notice").SetResourceReference(
            TextBlock.ForegroundProperty,
            Ready ? "Muted" : "Alert");

        Get<Button>("Allow").IsEnabled =
            !ended &&
            Ready &&
            Choice() != 1 &&
            lastSecond > 0 &&
            lastSecond <= 53;
    }

    void ProgramContent(ProgramReview review)
    {
        Label("Subtitle", "本地操作请求  ·  cua_run_code");
        Label("Scope", "仅本次");

        Summary("模型自述", review.description);

        string methods = String.Join(" ", review.methods);

        bool read = Regex.IsMatch(
            methods,
            @"\b(getAccessibilityTree|getScreenshot|listActions|getActionSchema)\b");

        bool input = Regex.IsMatch(
            methods,
            @"\b(invoke|performAction|setValue|selectText|mouseMove|click|scroll|drag|typeText|paste|pressKey)\b");

        bool change = Regex.IsMatch(
            methods,
            @"\b(launch|activate|show)\b");

        if (read)
        {
            Row(
                "读取界面内容",
                Array.IndexOf(review.methods, "getScreenshot") >= 0
                    ? "获取目标窗口截图，结果可能传给模型"
                    : "读取控件结构或可用操作，结果可能传给模型");
        }

        if (input)
        {
            Row(
                "操作控件或键鼠",
                "可能更改内容、触发点击或输入文字");
        }

        if (change)
        {
            Row(
                "管理本地窗口",
                "启动、显示或切换目标应用");
        }
        else if (Regex.IsMatch(
            methods,
            @"\b(getApp|getWindow|getWindows|listApps|findApps|getState)\b"))
        {
            Row(
                "访问应用与窗口",
                "查询应用、窗口或桌面状态");
        }

        if (required.Count == 0)
        {
            Row(
                "检查程序结果",
                "核对下方代码及其可能返回的数据");
        }

        hint =
            "请核对代码，勿轻信模型自述。删除、付款或外发前请单独确认。";

        Get<TextBox>("Details").Text =
            "调用方法  " +
            (methods.Length == 0 ? "未列出" : methods) +
            "\n可能影响应用的调用  " +
            review.writes +
            "\n最近授权记录，最多 8 项\n" +
            (review.grants.Length == 0
                ? "无"
                : String.Join("\n", review.grants)) +
            "\n\n" +
            context;

        var box = Get<RichTextBox>("Code");

        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            LineHeight = 20,
            FontFamily = box.FontFamily,
            FontSize = 13,
            Foreground = ColorOf("#E2EDF4"),
            IsHyphenationEnabled = false
        };

        var p = new Paragraph
        {
            Margin = new Thickness(0)
        };

        int at = 0;

        foreach (Match token in Tokens.Matches(review.code))
        {
            if (token.Index > at)
            {
                p.Inlines.Add(
                    new Run(
                        review.code.Substring(
                            at,
                            token.Index - at)));
            }

            var rgb = token.Groups["key"].Success
                ? "#C5B5FF"
                : token.Groups["fn"].Success
                    ? "#86D8FA"
                    : token.Groups["str"].Success
                        ? "#8DE4C6"
                        : token.Groups["num"].Success
                            ? "#FFCA94"
                            : "#ADBECC";

            p.Inlines.Add(
                new Run(token.Value)
                {
                    Foreground = ColorOf(rgb)
                });

            at = token.Index + token.Length;
        }

        if (at < review.code.Length)
        {
            p.Inlines.Add(
                new Run(review.code.Substring(at)));
        }

        doc.Blocks.Add(p);

        box.Document = doc;
    }

    void PermissionContent(string text)
    {
        Check(text, 8500);

        Hide("Source");

        var plain = text.Replace("\r\n", "\n");

        string question = plain.Split('\n')[0];

        bool app =
            question.StartsWith(
                AppPrompt,
                StringComparison.Ordinal) &&
            question.EndsWith(
                "?",
                StringComparison.Ordinal) &&
            question.Length > AppPrompt.Length + 1;

        bool knownInput =
            plain == InputPrompt +
            "\n\nOnce allowed, the agent can send keystrokes and move or click the mouse, which may interrupt what you are doing. This permission applies only to this session and expires when you close the session or restart DeepSeek Harness.";

        bool knownApp =
            app &&
            plain == question +
            "\n\nOnce allowed, the agent can view and operate this app for this session.";

        Label(
            "Subtitle",
            "本地桌面控制请求  ·  MCP stdio");

        Label(
            "Question",
            knownApp
                ? "允许智能体自动操作此应用吗？"
                : knownInput
                    ? "允许智能体控制键鼠吗？"
                    : "允许原文所列权限吗？");

        if (knownApp)
        {
            Summary(
                "目标应用",
                question.Substring(
                    AppPrompt.Length,
                    question.Length - AppPrompt.Length - 1));

            string target = Get<TextBox>("Summary").Text;

            if (target.Length <= 40)
                Label("Title", target);

            SetApplicationIcon(target);

            Row(
                "读取屏幕内容",
                "读取该应用的控件与窗口画面");

            Row(
                "操作控件与键鼠",
                "执行点击、拖拽或文本输入");

            Row(
                "管理本地窗口",
                "按需启动应用，聚焦或切换其窗口");
        }
        else if (knownInput)
        {
            SetAppIcon("input");

            Summary(
                "系统输入",
                "直接控制本机键盘和鼠标");

            Row(
                "模拟键鼠操作",
                "可能改变焦点，打断你当前的输入");
        }
        else
        {
            SetAppIcon("application");

            Summary(
                "其他权限",
                "请核对下方请求原文");

            Row(
                "接受原文所列权限",
                "无法识别此请求，仅在完全理解其范围时允许");

            ShowPart("Original");

            Get<TextBox>("Original").Text = text;
        }

        Get<TextBox>("Details").Text =
            (knownApp || knownInput
                ? "请求原文\n" + text + "\n\n"
                : "") +
            context;

        if (selectable)
        {
            ShowPart("SelectorRow");
            ShowPart("Selector");

            Hide("Shortcut");
            ShowPart("Remember");

            var remember = Get<CheckBox>("Remember");

            remember.Checked += delegate
            {
                Get<RadioButton>("Timed").IsChecked = true;
                ScopeHint();
            };

            remember.Unchecked += delegate
            {
                ScopeHint();
            };

            remember.Indeterminate += delegate
            {
                ScopeHint();
            };

            Label(
                "Scope",
                "此连接的全部应用与键鼠权限");

            foreach (string name in new[] { "Timed", "Session" })
            {
                Get<RadioButton>(name).Checked += delegate
                {
                    ScopeHint();
                };
            }

            ScopeHint();
        }
        else
        {
            Hide("SelectorRow");
            Hide("Selector");

            Label("Scope", ScopeText(scope));

            hint =
                "沿用当前授权期限。每段操作代码仍需单独确认。";
        }
    }

    void ScopeHint()
    {
        bool on = Get<CheckBox>("Remember").IsChecked == true;

        Get<Border>("Selector").IsEnabled = on;
        Get<Border>("Selector").Opacity = on ? 1 : .45;

        hint = Choice() == 10
            ? "断开连接或撤销时失效。每段代码仍需确认。"
            : Choice() == 12
                ? "本次执行结束后清除全部授权和变量。每段代码仍需确认。"
                : "到期或撤销时清除全部授权和变量。每段代码仍需确认。";

        Refresh();
    }

    internal int Choice()
    {
        if (!selectable)
            return 10;

        bool? remember = Get<CheckBox>("Remember").IsChecked;

        if (remember != true)
            return remember == false ? 12 : 1;

        bool timed = Get<RadioButton>("Timed").IsChecked == true;
        bool session = Get<RadioButton>("Session").IsChecked == true;

        return timed == session ? 1 : timed ? 13 : 10;
    }

    static string ScopeText(string value)
    {
        switch (value)
        {
            case "once":
                return "仅本次";

            case "timed":
                return "沿用 15 分钟倒计时";

            case "session":
                return "当前会话";

            default:
                throw new InvalidDataException();
        }
    }

    void UpdateStatus(ProgramReview data)
    {
        scope = data.scope;

        Label("Remaining", ScopeText(scope));

        if (scope == "timed")
        {
            if (data.seconds < 1 || data.seconds > 900)
                throw new InvalidDataException();

            deadline =
                clock.ElapsedMilliseconds +
                data.seconds * 1000L;
        }

        var tags = Get<WrapPanel>("Tags");

        tags.Children.Clear();

        if (data.app)
        {
            Tag("应用画面");
            Tag("窗口与控件");
        }

        if (data.input)
            Tag("系统键鼠");

        if (data.other)
            Tag("其他授权");

        if (tags.Children.Count == 0)
            throw new InvalidDataException();
    }

    void Tag(string text)
    {
        var tag = new Border
        {
            CornerRadius = new CornerRadius(5),
            Margin = new Thickness(0, 0, 6, 4),
            Padding = new Thickness(8, 4, 8, 4),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 12
            }
        };

        tag.SetResourceReference(
            Border.BackgroundProperty,
            "Subtle");

        Get<WrapPanel>("Tags").Children.Add(tag);
    }

    // Approval state machine

    internal bool Escape(long ms)
    {
        if (ms - lastPress > 1500)
            esc = 0;

        lastPress = ms;

        Label("Presses", ++esc + " / 3");

        return esc >= 3;
    }

    internal static int Decide(int request, long elapsed)
    {
        if (request == 11)
            return 11;

        return request == 10 &&
            elapsed >= LockMs &&
            elapsed < LifetimeMs
                ? 10
                : 1;
    }

    internal bool Ended
    {
        get
        {
            return ended;
        }
    }

    internal int Commit(int request, long ms)
    {
        if (ended)
            return Outcome;

        int result = active
            ? 11
            : Decide(request, ms);

        if (result == 10)
            result = Ready ? Choice() : 1;

        ended = true;
        Outcome = result;

        timer.Stop();
        clock.Stop();

        if (result != 11)
        {
            if (entering)
                CompleteEnter();

            StopPulse();

            if (riskTracking)
                SettleRisk();

            var wash = Get<Border>("Wash");

            wash.BeginAnimation(UIElement.OpacityProperty, null);
            wash.Opacity = 1;

            Paint(result);

            Get<Button>("Allow").IsEnabled = false;
            Get<ScrollViewer>("Body").IsEnabled = false;
            Get<CheckBox>("Remember").IsEnabled = false;
            Get<Border>("Selector").IsEnabled = false;
            Get<Button>("Theme").IsEnabled = false;
        }

        return result;
    }

    void CancelCloseTimer()
    {
        if (closeTimer == null)
            return;

        closeTimer.Stop();
        closeTimer = null;
    }

    void CloseImmediately()
    {
        CancelCloseTimer();

        motionVersion++;
        riskVersion++;

        entering = false;
        exiting = false;

        StopPulse();
        StopRiskTracking();

        if (window != null)
            window.Close();
    }

    void CloseAfterFeedback()
    {
        CancelCloseTimer();

        closeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(160)
        };

        closeTimer.Tick += delegate
        {
            CancelCloseTimer();

            if (window != null)
                window.Close();
        };

        closeTimer.Start();
    }

    void PlayExitMorph()
    {
        if (!CanAnimate ||
            outerRing == null ||
            exiting)
        {
            CloseAfterFeedback();
            return;
        }

        exiting = true;

        int version = ++motionVersion;

        StopPulse();
        StopRiskTracking();

        window.UpdateLayout();
        Place();

        double currentH = View.ActualHeight;

        if (currentH <= 0)
            currentH = View.DesiredSize.Height;

        if (currentH <= 0 ||
            Double.IsNaN(currentH) ||
            Double.IsInfinity(currentH))
        {
            exiting = false;
            CloseAfterFeedback();
            return;
        }

        LockMorphLayout();

        View.Height = currentH;

        double targetH = Math.Min(
            MorphStartHeight,
            currentH);

        var wash = Get<Border>("Wash");

        var background = MutableColor(PaperValue());
        var border = MutableColor(BorderValue(Outcome));
        var ring = MutableColor(RingValue(Outcome));

        View.Background = background;
        View.BorderBrush = border;
        outerRing.BorderBrush = ring;

        AnimateStaggerOut();

        var collapse = DoubleMotion(
            currentH,
            targetH,
            280,
            300,
            EaseOutExpo());

        View.BeginAnimation(
            FrameworkElement.HeightProperty,
            collapse);

        AnimateBrush(
            background,
            RestBackground(),
            280,
            300);

        AnimateBrush(
            border,
            RestBorder(),
            280,
            300);

        AnimateBrush(
            ring,
            Outcome == 1
                ? "#00F47282"
                : "#0034D399",
            280,
            300);

        wash.BeginAnimation(
            UIElement.OpacityProperty,
            DoubleMotion(
                wash.Opacity,
                0,
                280,
                300,
                EaseSmooth()));

        var fade = DoubleMotion(
            window.Opacity,
            0,
            440,
            140,
            EaseSmooth());

        fade.Completed += delegate
        {
            if (version != motionVersion ||
                !exiting ||
                window == null)
                return;

            exiting = false;

            window.Close();
        };

        window.BeginAnimation(
            UIElement.OpacityProperty,
            fade);
    }

    void Finish(int request)
    {
        if (window == null)
        {
            if (request != 10)
                Commit(request, clock.ElapsedMilliseconds);

            return;
        }

        if (ended)
        {
            if (request == 11 || request == 1)
            {
                Outcome = request;
                CloseImmediately();
            }

            return;
        }

        if (!clock.IsRunning && request == 10)
            return;

        if (Commit(request, clock.ElapsedMilliseconds) == 11)
        {
            CloseImmediately();
            return;
        }

        if (!CanAnimate)
        {
            CloseAfterFeedback();
            return;
        }

        PlayExitMorph();
    }

    internal void UpdateClock(long ms)
    {
        if (ended)
            return;

        if (active)
        {
            if (esc != 0 && ms - lastPress > 1500)
            {
                esc = 0;
                Label("Presses", "0 / 3");
            }

            if (scope == "timed")
            {
                var remain = Math.Max(
                    0,
                    (deadline - ms + 999) / 1000);

                Label(
                    "Remaining",
                    String.Format(
                        "{0:00}:{1:00}",
                        remain / 60,
                        remain % 60));

                if (remain <= 0)
                    Finish(11);
            }

            return;
        }

        if (ms >= LifetimeMs)
        {
            lastSecond = 0;

            Refresh();
            Finish(1);

            return;
        }

        var seconds = (int)(
            (LifetimeMs - ms + 999) / 1000);

        if (lastSecond == seconds)
            return;

        lastSecond = seconds;

        Refresh();

        Get<Button>("Allow").Content = ms >= LockMs
            ? "允许"
            : "核对 " + ((LockMs - ms + 999) / 1000) + "s";

        Label("Clock", seconds + "s");

        if (seconds <= 10)
        {
            Get<TextBlock>("Clock").SetResourceReference(
                TextBlock.ForegroundProperty,
                "Alert");
        }
    }

    void Watch(StreamReader input)
    {
        bool normalEof = false;

        try
        {
            string line;

            while ((line = input.ReadLine()) != null)
            {
                var data = Parse(line);

                View.Dispatcher.Invoke(
                    new Action(delegate
                    {
                        UpdateStatus(data);
                    }));
            }

            normalEof = true;
        }
        catch
        {
        }

        try
        {
            View.Dispatcher.BeginInvoke(
                new Action(delegate
                {
                    if (window == null)
                    {
                        return;
                    }

                    if (active && normalEof)
                    {
                        DismissActiveQuietly();
                    }
                    else
                    {
                        window.Close();
                    }
                }));
        }
        catch
        {
        }
    }

    // Native window placement

    [StructLayout(LayoutKind.Sequential)]
    struct Box
    {
        public int L, T, R, B;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public Box Screen, Work;
        public int Flags;
    }

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(
        IntPtr h,
        out Box b);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr h);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(
        IntPtr h,
        int mode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(
        IntPtr h,
        ref MonitorInfo info);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(
        IntPtr h,
        IntPtr after,
        int x,
        int y,
        int w,
        int height,
        int flags);

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr h);

    static double HostScale(IntPtr h)
    {
        if (h != IntPtr.Zero)
        {
            try
            {
                uint dpi = GetDpiForWindow(h);

                if (dpi > 0)
                    return dpi / 96.0;
            }
            catch (EntryPointNotFoundException)
            {
            }
            catch (DllNotFoundException)
            {
            }
        }

        return 1;
    }

    static IntPtr FindHost()
    {
        IntPtr best = IntPtr.Zero;
        long area = 0;

        foreach (var p in Process.GetProcessesByName("Antigravity"))
        using (p)
        {
            try
            {
                var h = p.MainWindowHandle;
                Box b;

                if (h == IntPtr.Zero ||
                    IsIconic(h) ||
                    !GetWindowRect(h, out b))
                    continue;

                long size =
                    (long)(b.R - b.L) *
                    (b.B - b.T);

                if (size > area)
                {
                    best = h;
                    area = size;
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }

        return best;
    }

    internal static int Fit(
        int value,
        int min,
        int max,
        int size)
    {
        return Math.Max(
            min,
            Math.Min(value, max - size));
    }

    static int Pixels(double dip, double scale)
    {
        return (int)Math.Round(
            dip * scale,
            MidpointRounding.AwayFromZero);
    }

    void GetWindowScale(out double scaleX, out double scaleY)
    {
        scaleX = 1;
        scaleY = 1;

        if (window == null)
            return;

        var source = PresentationSource.FromVisual(window);

        if (source == null ||
            source.CompositionTarget == null)
            return;

        var transform =
            source.CompositionTarget.TransformToDevice;

        if (transform.M11 > 0)
            scaleX = transform.M11;

        if (transform.M22 > 0)
            scaleY = transform.M22;
    }

    double InitialCardWidth(double workWidth)
    {
        double available = Math.Max(1, workWidth - 32);

        if (active)
            return Math.Min(workWidth, 420);

        Box target;

        if (host != IntPtr.Zero &&
            !IsIconic(host) &&
            GetWindowRect(host, out target))
        {
            double scale = HostScale(host);

            double hostLogicalW =
                (target.R - target.L) / scale;

            if (hostLogicalW >= WideHostThreshold)
            {
                double width = Math.Min(
                    740,
                    Math.Max(
                        460,
                        hostLogicalW - SidebarWidth - 48));

                return Math.Min(available, width);
            }
        }

        return Math.Min(available, 680);
    }

    void Place()
    {
        if (window == null ||
            !window.IsLoaded ||
            moved ||
            placing)
            return;

        placing = true;

        try
        {
            var h = new WindowInteropHelper(window).Handle;

            Box b;
            Box target = new Box();

            if (h == IntPtr.Zero ||
                !GetWindowRect(h, out b))
                return;

            bool found =
                !active &&
                host != IntPtr.Zero &&
                !IsIconic(host) &&
                GetWindowRect(host, out target);

            var info = new MonitorInfo
            {
                Size = Marshal.SizeOf(typeof(MonitorInfo))
            };

            if (!GetMonitorInfo(
                MonitorFromWindow(
                    found ? host : h,
                    2),
                ref info))
                return;

            var work = info.Work;

            if (!found)
                target = work;

            double scaleX;
            double scaleY;

            GetWindowScale(out scaleX, out scaleY);

            double logicalWorkWidth =
                (work.R - work.L) / scaleX;

            double logicalWorkHeight =
                (work.B - work.T) / scaleY;

            double maxCardHeight = Math.Max(
                1,
                logicalWorkHeight - 16);

            double maxWindowHeight =
                maxCardHeight + ShadowT + ShadowB;

            double minWindowHeight =
                Math.Min(
                    active ? 80 : 300,
                    maxCardHeight) +
                ShadowT +
                ShadowB;

            double maxWindowWidth =
                Math.Max(1, logicalWorkWidth) +
                ShadowL +
                ShadowR;

            double minWindowWidth =
                Math.Min(logicalWorkWidth, 370) +
                ShadowL +
                ShadowR;

            if (window.MinHeight != minWindowHeight)
                window.MinHeight = minWindowHeight;

            if (window.MaxHeight != maxWindowHeight)
                window.MaxHeight = maxWindowHeight;

            if (window.MinWidth != minWindowWidth)
                window.MinWidth = minWindowWidth;

            if (window.MaxWidth != maxWindowWidth)
                window.MaxWidth = maxWindowWidth;

            int shadowLeft = Pixels(ShadowL, scaleX);
            int shadowRight = Pixels(ShadowR, scaleX);
            int shadowTop = Pixels(ShadowT, scaleY);
            int shadowBottom = Pixels(ShadowB, scaleY);

            int windowWidth = b.R - b.L;
            int windowHeight = b.B - b.T;

            int cardWidth = Math.Max(
                1,
                windowWidth - shadowLeft - shadowRight);

            int cardHeight = Math.Max(
                1,
                windowHeight - shadowTop - shadowBottom);

            int contentLeft = target.L;

            if (found &&
                target.R - target.L >=
                    WideHostThreshold * scaleX)
            {
                contentLeft += Pixels(
                    SidebarWidth,
                    scaleX);
            }

            int cardX;

            if (active)
            {
                cardX =
                    work.R -
                    cardWidth -
                    Pixels(16, scaleX);
            }
            else
            {
                cardX = (int)Math.Round(
                    (contentLeft + (double)target.R - cardWidth) / 2.0,
                    MidpointRounding.AwayFromZero);
            }

            int bottom = active
                ? work.B - Pixels(16, scaleY)
                : Math.Min(target.B, work.B) -
                    Pixels(20, scaleY);

            int cardY = bottom - cardHeight;

            cardX = Fit(
                cardX,
                work.L,
                work.R,
                cardWidth);

            cardY = Fit(
                cardY,
                work.T,
                work.B,
                cardHeight);

            int x = cardX - shadowLeft;
            int y = cardY - shadowTop;

            if (b.L != x || b.T != y)
            {
                SetWindowPos(
                    h,
                    IntPtr.Zero,
                    x,
                    y,
                    0,
                    0,
                    0x15);
            }
        }
        finally
        {
            placing = false;
        }
    }

    // Window shell

    Grid BuildShell()
    {
        outerRing = new Border
        {
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(0),
            BorderBrush = ColorOf(
                RingValue(active ? 11 : 0)),
            Background = Brushes.Transparent,
            ClipToBounds = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Effect = new DropShadowEffect
            {
                BlurRadius = 36,
                ShadowDepth = 12,
                Direction = 270,
                Color = Colors.Black,
                Opacity = .50,
                RenderingBias = RenderingBias.Quality
            },
            Child = View
        };

        shell = new Grid
        {
            Margin = new Thickness(
                ShadowL,
                ShadowT,
                ShadowR,
                ShadowB),
            Background = Brushes.Transparent,
            ClipToBounds = false
        };

        shell.Children.Add(outerRing);

        return shell;
    }

    internal int Show(StreamReader input)
    {
        var work = SystemParameters.WorkArea;

        double workWidth = work.Width;
        double workHeight = work.Height;

        if (!active)
        {
            host = FindHost();

            if (host != IntPtr.Zero)
            {
                var monitor = new MonitorInfo
                {
                    Size = Marshal.SizeOf(typeof(MonitorInfo))
                };

                if (GetMonitorInfo(
                    MonitorFromWindow(host, 2),
                    ref monitor))
                {
                    double scale = HostScale(host);

                    workWidth =
                        (monitor.Work.R - monitor.Work.L) / scale;

                    workHeight =
                        (monitor.Work.B - monitor.Work.T) / scale;
                }
            }
        }

        double cardW = InitialCardWidth(workWidth);

        double maxCardH = Math.Max(
            1,
            workHeight - 16);

        window = new Window
        {
            Title = "Computer Use · 本机授权",
            Content = BuildShell(),
            WindowStyle = WindowStyle.None,
            Topmost = true,
            ShowActivated = !active,
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen,

            Width = cardW + ShadowL + ShadowR,

            MinWidth =
                Math.Min(workWidth, 370) +
                ShadowL +
                ShadowR,

            MaxWidth =
                workWidth +
                ShadowL +
                ShadowR,

            MinHeight =
                Math.Min(
                    active ? 80 : 300,
                    maxCardH) +
                ShadowT +
                ShadowB,

            MaxHeight =
                maxCardH +
                ShadowT +
                ShadowB,

            SizeToContent = SizeToContent.Height,

            Opacity = 0,
            Background = Brushes.Transparent,
            AllowsTransparency = true,

            ResizeMode = active
                ? ResizeMode.NoResize
                : ResizeMode.CanResize
        };

        WindowChrome.SetWindowChrome(
            window,
            new WindowChrome
            {
                CaptionHeight = 0,

                GlassFrameThickness = new Thickness(0),

                ResizeBorderThickness = active
                    ? new Thickness(0)
                    : new Thickness(
                        ShadowL + 4,
                        ShadowT + 4,
                        ShadowR + 4,
                        ShadowB + 4),

                CornerRadius = new CornerRadius(15),

                UseAeroCaptionButtons = false
            });

        window.Loaded += delegate
        {
            window.UpdateLayout();
            Place();

            if (active && SystemParameters.ClientAreaAnimation &&
                !ended && !exiting && !activeDismissing)
            {
                ResetStagger();
                PlayActiveEnter();
            }
            else if (!active && CanAnimate && !ended)
            {
                PlayEnterMorph();
            }
            else
            {
                window.Opacity = 1;
                ResetStagger();

                if (!active)
                {
                    Get<System.Windows.Shapes.Ellipse>("Dot")
                        .Opacity = 1;

                    Get<System.Windows.Shapes.Ellipse>("DotPulse")
                        .Opacity = 0;
                }
            }
        };

        window.SizeChanged += delegate
        {
            Place();
        };

        window.PreviewKeyDown += delegate(
            object sender,
            KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;

                if (!active)
                {
                    Finish(1);
                }
                else if (!e.IsRepeat &&
                         Escape(clock.ElapsedMilliseconds))
                {
                    Finish(11);
                }
            }
            else if (!active &&
                     e.Key == Key.Return &&
                     (e.IsRepeat ||
                      !Get<Button>("Allow").IsEnabled &&
                      Get<Button>("Allow").IsKeyboardFocused))
            {
                e.Handled = true;
            }
        };

        window.ContentRendered += delegate
        {
            if (clock.IsRunning || ended)
                return;

            clock.Start();
            timer.Start();

            if (!active)
            {
                Get<Button>("Deny").Focus();
            }
            else
            {
                Place();

                using (var output = new StreamWriter(
                    Console.OpenStandardOutput(),
                    new UTF8Encoding(false)))
                {
                    output.WriteLine("ready");
                }

                System.Threading.ThreadPool.QueueUserWorkItem(
                    delegate
                    {
                        Watch(input);
                    });
            }
        };

        window.Closed += delegate
        {
            motionVersion++;
            riskVersion++;

            entering = false;
            exiting = false;
            activeDismissing = false;

            CancelCloseTimer();
            StopRiskTracking();
            StopPulse();

            timer.Stop();
            clock.Stop();

            if (active)
            {
                View.Dispatcher.BeginInvokeShutdown(
                    DispatcherPriority.Normal);
            }
        };

        if (active)
        {
            window.Show();
            Dispatcher.Run();
        }
        else
        {
            window.ShowDialog();
        }

        return Outcome;
    }

    [STAThread]
    internal static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1)
                return 1;

            using (var reader = new StreamReader(
                Console.OpenStandardInput(),
                new UTF8Encoding(false, true)))
            {
                return new Approval(
                    args[0],
                    args[0] == "active"
                        ? reader.ReadLine()
                        : reader.ReadToEnd())
                    .Show(reader);
            }
        }
        catch
        {
            return 1;
        }
    }
}
