using System;
using System.Threading.Tasks;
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
    const double CompactCardWidth = 320;
    const double ComposerGap = 8;
    const double CornerMargin = 16;
    const double MinAttachedCardWidth = 370;
    const double MaxAttachedCardWidth = 860;
    const string ApprovalWindowTitle = "Computer Use · 本机授权";
    const string StatusWindowTitle = "Computer Use · 授权状态";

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
    bool compact;
    bool expandedForOriginal;
    bool selectable;
    bool unknownPermission;
    bool knownInputPermission;
    string targetAppName;
    string programSummary;
    string programCapabilities;
    long originalShownAt = -1;
    uint cachedHostPid;
    long lastStatusScanMs = -10000;
    IntPtr cachedStatusMonitor;
    bool cachedHasStatus;
    Box cachedStatusRect;
    static readonly uint SelfPid = (uint)Process.GetCurrentProcess().Id;
    static readonly string SelfProcessName = Process.GetCurrentProcess().ProcessName;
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
    bool modeApplied;

    int esc;
    int lastSecond = -1;
    int lastStatusMask = -1;
    long lastActiveRemain = -1;
    int motionVersion;
    int riskVersion;
    int anchorTick;
    int anchorVersion;
    volatile bool anchorBusy;

    long lastPress;
    long deadline;
    long lastElapsed;

    string scope;
    string hint;
    string context;

    IntPtr host;
    IntPtr cachedAnchorHost;
    AutomationElement cachedComposer;
    bool hasCachedAnchor;
    Box cachedAnchorRect;
    readonly object anchorLock = new object();
    HwndSource hwndSource;

    SizeToContent savedSizeToContent;
    double savedWindowHeight;
    VerticalAlignment savedRingAlignment;

    static readonly Regex UnsafeText = new Regex(
        @"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F-\x9F\u061C\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]");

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
                description = "旧版请求未提供可识别的调用信息，请确认操作目的。",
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

            Get<Button>("Toggle").Click += delegate { ToggleDetails(); };
            Get<Button>("Risk").Click += delegate { ToggleRisk(); };
            BindFinish("Deny", 1);
            BindFinish("Close", 1);
            BindFinish("Stop", 11);
            BindFinish("Allow", 10);
            BindFinish("MiniDeny", 1);

            Get<Button>("MiniAllow").Click += delegate
            {
                if (unknownPermission && compact)
                {
                    expandedForOriginal = true;
                    originalShownAt = clock.IsRunning ? clock.ElapsedMilliseconds : lastElapsed;
                    SetCompact(false);
                    if (window != null && window.IsLoaded)
                    {
                        Get<Button>("Deny").Focus();
                        window.UpdateLayout();
                        Place(CaptureHostSnapshot(), true);
                    }
                    return;
                }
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
            if (!active && !ended && !exiting)
            {
                SyncHostAndPlacement();
            }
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

    void BindFinish(string name, int code)
    {
        Get<Button>(name).Click += delegate { Finish(code); };
    }

    void Label(string name, string value)
    {
        Get<TextBlock>(name).Text = value;
    }

    // Theme resources

    static readonly string[] ThemeKeys = (
        "Paper Ink TitleInk Muted SubtleMuted " +
        "SkillInk HelperInk Subtle IconBg Line " +
        "HeaderLine FooterLine Foot Alert Accent " +
        "Selected Warm RiskNoteInk Green Reverse " +
        "Secondary SecondaryBorder SecondaryHover " +
        "SecondaryHoverBorder SecondaryInk CheckBg " +
        "CheckBorder CheckHoverBorder ScrollThumb " +
        "ScrollThumbHover"
    ).Split(' ');

    static readonly string[] LightPalette = (
        "#FFFFFF #18181B #09090B #52525B #62626B " +
        "#65656E #52525B #F5F5F7 #F0F0F3 #D4D4D8 " +
        "#E4E4E7 #E4E4E7 #FAFAFB #B42339 #18181B " +
        "#E4E4E7 #925000 #844600 #047857 #FFFFFF " +
        "#F4F4F5 #D4D4D8 #E8E8EC #A1A1AA #27272A " +
        "#FFFFFF #A1A1AA #52525B #30000000 #52000000"
    ).Split(' ');

    static readonly string[] DarkPalette = (
        "#141416 #ECECEF #F4F4F5 #A1A1AA #71717A " +
        "#6E6E73 #9A9AA2 #18181B #1D1D21 #14FFFFFF " +
        "#12FFFFFF #0DFFFFFF #04FFFFFF #F47282 #F4F4F5 " +
        "#2A2A30 #E5A94C #D6B889 #34D399 #09090B " +
        "#1E1E22 #323238 #27272C #45454D #E4E4E7 " +
        "#18181B #3F3F46 #71717A #1AFFFFFF #2EFFFFFF"
    ).Split(' ');

    static Geometry FrozenGeometry(string data)
    {
        var geo = Geometry.Parse(data);
        if (geo.CanFreeze)
            geo.Freeze();
        return geo;
    }

    internal void Theme(bool day)
    {
        if (entering)
            CompleteEnter();

        light = day;

        string[] palette = day ? LightPalette : DarkPalette;

        for (int i = 0; i < ThemeKeys.Length; i++)
            View.Resources[ThemeKeys[i]] = ColorOf(palette[i]);

        View.SetResourceReference(
            Border.BackgroundProperty,
            "Paper");

        Paint(active ? 11 : ended ? Outcome : 0);

        Get<System.Windows.Shapes.Path>("Symbol").Data =
            FrozenGeometry(day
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
            Data = FrozenGeometry(geometry),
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
            surface.Freeze();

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
            green.Freeze();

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
        blue.Freeze();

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

    void SetStagger(double opacity, double offsetY)
    {
        foreach (string name in StaggerNames)
        {
            var item = Get<FrameworkElement>(name);
            var translate = Translation(item);

            item.BeginAnimation(UIElement.OpacityProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);

            item.Opacity = opacity;
            translate.Y = offsetY;
        }
    }

    void ResetStagger() { SetStagger(1, 0); }

    void PrepareStagger() { SetStagger(0, 8); }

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

    void PlaySlideFadeEnter(double fromY, int durationMs, bool requireActive)
    {
        if ((requireActive && (!active || activeDismissing)) ||
            window == null || outerRing == null || ended || exiting ||
            !SystemParameters.ClientAreaAnimation)
        {
            if (window != null) window.Opacity = 1;
            return;
        }

        int version = ++motionVersion;
        Window target = window;

        var translate = new TranslateTransform(0, fromY);
        outerRing.RenderTransform = translate;

        target.BeginAnimation(UIElement.OpacityProperty, null);
        target.Opacity = 0;

        var rise = DoubleMotion(fromY, 0, 0, durationMs, EaseOutExpo());
        var fade = DoubleMotion(0, 1, 0, durationMs, EaseOutExpo());

        fade.Completed += delegate
        {
            if (version != motionVersion || ended || exiting ||
                (requireActive && activeDismissing) || window != target)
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

    void PlayActiveEnter() { PlaySlideFadeEnter(8, 200, true); }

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
            FrozenGeometry(
                expand
                    ? "M0,3 L4,7 8,3"
                    : "M1,1 L5,5 1,9");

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

    static string Shorten(string text, int maxLen)
    {
        if (String.IsNullOrEmpty(text))
            return "";

        string flat = text.Replace("\r", " ").Replace("\n", " ").Trim();

        while (flat.Contains("  "))
            flat = flat.Replace("  ", " ");

        if (flat.Length <= maxLen)
            return flat;

        return flat.Substring(0, Math.Max(1, maxLen - 1)) + "…";
    }

    internal bool Compact
    {
        get { return compact; }
    }

    internal void SetCompact(bool enabled)
    {
        if (active)
            return;

        if (compact == enabled && modeApplied)
            return;

        bool wasLoaded = window != null && window.IsLoaded;

        if (wasLoaded)
        {
            if (entering)
                CompleteEnter();

            StopRiskTracking();
            StopPulse();
        }

        compact = enabled;
        moved = false;

        if (compact)
        {
            Hide("Request");
            ShowPart("CompactRequest");
        }
        else
        {
            Hide("CompactRequest");
            ShowPart("Request");
        }

        if (window != null)
        {
            window.Height = Double.NaN;
            window.SizeToContent = SizeToContent.Height;

            window.ResizeMode = compact
                ? ResizeMode.NoResize
                : ResizeMode.CanResize;

            var chrome = WindowChrome.GetWindowChrome(window);
            if (chrome != null)
            {
                chrome.ResizeBorderThickness = compact
                    ? new Thickness(0)
                    : new Thickness(
                        ShadowL + 4,
                        ShadowT + 4,
                        ShadowR + 4,
                        ShadowB + 4);
            }
        }

        modeApplied = true;
        Refresh();
        UpdateAllowLabels(lastElapsed);
    }

    string ScopeSuffix()
    {
        if (selectable)
        {
            int c = Choice();
            return c == 12 ? "（仅本次）" : c == 10 ? "（当前会话）" : "（15 分钟）";
        }
        if (scope == "once")
            return "（仅本次）";
        if (scope == "timed")
            return "（沿用倒计时）";
        if (scope == "session")
            return "（当前会话）";
        return "";
    }

    bool OriginalReviewLocked(long ms)
    {
        return originalShownAt >= 0 && (ms - originalShownAt) < LockMs;
    }

    void RefreshMiniTitle()
    {
        if (active)
            return;

        if (unknownPermission)
        {
            Label("MiniTitle", "未识别权限请求（需核对原文）");
            return;
        }

        if (knownInputPermission)
        {
            Label("MiniTitle", "允许系统键鼠控制" + ScopeSuffix());
            return;
        }

        if (!String.IsNullOrEmpty(targetAppName))
        {
            Label("MiniTitle", "允许操作 " + Shorten(targetAppName, 24) + ScopeSuffix());
            return;
        }

        string cap = String.IsNullOrEmpty(programCapabilities) ? "桌面操作" : programCapabilities;
        string miniSummary = Shorten(programSummary, 28);
        Label(
            "MiniTitle",
            String.IsNullOrEmpty(miniSummary)
                ? "授权[" + cap + "]"
                : "授权[" + cap + "]：" + miniSummary);
    }

    void UpdateAllowLabels(long ms)
    {
        if (active)
            return;

        long baseRemain = Math.Max(0, LockMs - ms);
        long origRemain = originalShownAt >= 0 ? Math.Max(0, LockMs - Math.Max(0, ms - originalShownAt)) : 0;
        long allowRemain = Math.Max(baseRemain, origRemain);

        Get<Button>("Allow").Content = allowRemain <= 0
            ? "允许"
            : "核对 " + ((allowRemain + 999) / 1000) + "s";

        if (unknownPermission)
        {
            Get<Button>("MiniAllow").Content = "查看原文";
        }
        else
        {
            Get<Button>("MiniAllow").Content = baseRemain <= 0
                ? "授权"
                : "核对 " + ((baseRemain + 999) / 1000) + "s";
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

        bool baseReady =
            !ended &&
            Ready &&
            Choice() != 1 &&
            lastElapsed >= LockMs &&
            lastElapsed < LifetimeMs;

        bool canAllow = baseReady && !OriginalReviewLocked(lastElapsed);

        Get<Button>("Allow").IsEnabled = canAllow;
        Get<Button>("MiniAllow").IsEnabled = unknownPermission ? !ended : baseReady;
        RefreshMiniTitle();
    }

    void ProgramContent(ProgramReview review)
    {
        Label("Subtitle", "本地操作请求  ·  cua_run_code");
        Label("Scope", "仅本次");

        Summary("模型自述", review.description);
        programSummary = review.description;

        string methods = String.Join(" ", review.methods);
        var caps = new System.Collections.Generic.List<string>();

        bool hasShot = Array.IndexOf(review.methods, "getScreenshot") >= 0;
        bool hasUiRead = Regex.IsMatch(
            methods,
            @"\b(getAccessibilityTree|listActions|getActionSchema)\b");
        bool read = hasShot || hasUiRead;

        bool input = Regex.IsMatch(
            methods,
            @"\b(invoke|performAction|setValue|selectText|mouseMove|click|scroll|drag|typeText|paste|pressKey)\b");

        bool change = Regex.IsMatch(
            methods,
            @"\b(launch|activate|show)\b");

        bool queryWin = Regex.IsMatch(
            methods,
            @"\b(getApp|getWindow|getWindows|listApps|findApps|getState|getCapabilities)\b");

        if (hasShot)
            caps.Add("截屏");
        if (hasUiRead)
            caps.Add("读界面");

        if (input)
            caps.Add("键鼠操作");

        if (change)
            caps.Add("控窗口");
        else if (queryWin)
            caps.Add("查窗口");

        programCapabilities = caps.Count > 0 ? String.Join("/", caps.ToArray()) : "其他操作";
        RefreshMiniTitle();

        if (read)
        {
            Row(
                "读取界面内容",
                hasShot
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
        else if (queryWin)
        {
            Row(
                "访问应用与窗口",
                "查询应用、窗口或桌面状态");
        }

        if (required.Count == 0)
        {
            Row(
                "确认操作范围",
                "核对操作目的及可能返回的数据");
        }

        hint =
            "请核对操作范围和调用详情，勿轻信模型自述。删除、付款或外发前请单独确认。";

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
    }

    void PermissionContent(string text)
    {
        Check(text, 8500);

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

            targetAppName = target;
            RefreshMiniTitle();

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

            knownInputPermission = true;
            RefreshMiniTitle();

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

            unknownPermission = true;
            RefreshMiniTitle();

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
                "沿用当前授权期限。每次操作仍需单独确认。";
            RefreshMiniTitle();
        }
    }

    void ScopeHint()
    {
        bool on = Get<CheckBox>("Remember").IsChecked == true;

        Get<Border>("Selector").IsEnabled = on;
        Get<Border>("Selector").Opacity = on ? 1 : .45;

        hint = Choice() == 10
            ? "断开连接或撤销时失效。每次操作仍需单独确认。"
            : Choice() == 12
                ? "本次执行结束后清除全部授权和变量。每次操作仍需单独确认。"
                : "到期或撤销时清除全部授权和变量。每次操作仍需单独确认。";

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
        lastActiveRemain = -1;

        Label("Remaining", ScopeText(scope));

        if (scope == "timed")
        {
            if (data.seconds < 1 || data.seconds > 900)
                throw new InvalidDataException();

            deadline =
                clock.ElapsedMilliseconds +
                data.seconds * 1000L;
        }

        int mask = (data.app ? 1 : 0) | (data.input ? 2 : 0) | (data.other ? 4 : 0);
        if (mask == 0)
            throw new InvalidDataException();

        if (mask == lastStatusMask)
            return;

        lastStatusMask = mask;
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

        if (result == 10 && OriginalReviewLocked(ms))
            result = 1;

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
            Get<Button>("MiniAllow").IsEnabled = false;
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

        if (compact || !CanAnimate)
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

                if (remain != lastActiveRemain)
                {
                    lastActiveRemain = remain;
                    Label(
                        "Remaining",
                        String.Format(
                            "{0:00}:{1:00}",
                            remain / 60,
                            remain % 60));
                }

                if (remain <= 0)
                    Finish(11);
            }

            return;
        }

        lastElapsed = ms;

        if (ms >= LifetimeMs)
        {
            lastSecond = 0;

            Refresh();
            Finish(1);

            return;
        }

        var seconds = (int)(
            (LifetimeMs - ms + 999) / 1000);

        bool unlockCrossed =
            ms >= LockMs &&
            !OriginalReviewLocked(ms) &&
            !Get<Button>("Allow").IsEnabled &&
            Ready &&
            Choice() != 1;

        if (lastSecond == seconds && !unlockCrossed)
            return;

        lastSecond = seconds;

        Refresh();
        UpdateAllowLabels(ms);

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
    internal struct Box
    {
        public int L, T, R, B;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PointStruct
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public Box Screen, Work;
        public int Flags;
    }

    internal struct HostSnapshot
    {
        public IntPtr Handle;
        public bool Exists;
        public bool Visible;
        public bool Minimized;
        public bool Cloaked;
        public Box WindowRect;
        public Box ClientRect;
        public bool HasAnchor;
        public Box AnchorRect;
        public bool HasStatusWindow;
        public Box StatusRect;

        public bool IsAttachedReady
        {
            get
            {
                return Exists &&
                    Visible &&
                    !Minimized &&
                    !Cloaked &&
                    ClientRect.R - ClientRect.L >= 200 &&
                    ClientRect.B - ClientRect.T >= 160;
            }
        }
    }

    internal struct PlacementResult
    {
        public bool IsCompact;
        public bool CollisionFree;
        public double CardLogicalWidth;
        public double MinCardLogicalWidth;
        public double MaxCardLogicalWidth;
        public double MinCardLogicalHeight;
        public double MaxCardLogicalHeight;
        public int CardX;
        public int CardY;
    }

    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

    const int SWP_NOSIZE = 0x0001;
    const int SWP_NOMOVE = 0x0002;
    const int SWP_NOZORDER = 0x0004;
    const int SWP_NOACTIVATE = 0x0010;
    const int SWP_SHOWWINDOW = 0x0040;
    const int SWP_NOOWNERZORDER = 0x0200;
    const int SW_SHOWNOACTIVATE = 4;
    const int GWL_EXSTYLE = -20;
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int DWMWA_CLOAKED = 14;
    const int WM_DPICHANGED = 0x02E0;
    const uint GW_OWNER = 4;

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(
        IntPtr h,
        out Box b);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(
        IntPtr h,
        out Box b);

    [DllImport("user32.dll")]
    static extern bool ClientToScreen(
        IntPtr h,
        ref PointStruct pt);

    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr h);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr h);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr h);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(
        IntPtr h,
        out uint pid);

    [DllImport("user32.dll")]
    static extern int GetWindowLong(
        IntPtr h,
        int index);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(
        EnumWindowsProc callback,
        IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(
        IntPtr h,
        int cmdShow);

    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(
        IntPtr h,
        uint cmd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(
        IntPtr h,
        StringBuilder lpString,
        int nMaxCount);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(
        IntPtr h,
        int attr,
        out int value,
        int size);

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

    static bool IsWindowCloaked(IntPtr h)
    {
        try
        {
            int cloaked;
            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0)
                return cloaked != 0;
        }
        catch (EntryPointNotFoundException)
        {
        }
        catch (DllNotFoundException)
        {
        }

        return false;
    }

    static bool TryGetClientScreenRect(IntPtr h, out Box rect)
    {
        rect = new Box();

        Box client;
        if (!GetClientRect(h, out client))
            return false;

        int w = client.R - client.L;
        int hh = client.B - client.T;

        if (w <= 0 || hh <= 0)
            return false;

        PointStruct tl = new PointStruct { X = client.L, Y = client.T };
        if (!ClientToScreen(h, ref tl))
            return false;

        rect.L = tl.X;
        rect.T = tl.Y;
        rect.R = tl.X + w;
        rect.B = tl.Y + hh;
        return true;
    }

    static bool IsAntigravityProcess(uint pid, System.Collections.Generic.HashSet<uint> pids)
    {
        return pid != 0 && pids.Contains(pid);
    }

    static System.Collections.Generic.HashSet<uint> GetAntigravityPids()
    {
        var pids = new System.Collections.Generic.HashSet<uint>();

        foreach (var p in Process.GetProcessesByName("Antigravity"))
        using (p)
        {
            try
            {
                pids.Add((uint)p.Id);
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }

        return pids;
    }

    IntPtr FindHost(IntPtr preferred)
    {
        // Fast path: reuse verified bound host handle without enumerating OS processes every tick/frame
        if (preferred != IntPtr.Zero && IsWindow(preferred) && cachedHostPid != 0)
        {
            uint prefPid;
            GetWindowThreadProcessId(preferred, out prefPid);
            if (prefPid == cachedHostPid)
                return preferred;
        }

        var pids = GetAntigravityPids();
        if (pids.Count == 0)
        {
            cachedHostPid = 0;
            return IntPtr.Zero;
        }

        // Keep already-bound host handle even while minimized so mode switches back cleanly
        if (preferred != IntPtr.Zero && IsWindow(preferred))
        {
            uint prefPid;
            GetWindowThreadProcessId(preferred, out prefPid);
            if (IsAntigravityProcess(prefPid, pids))
            {
                cachedHostPid = prefPid;
                return preferred;
            }
        }

        IntPtr foreground = GetForegroundWindow();
        IntPtr bestVisible = IntPtr.Zero;
        long bestVisibleArea = 0;
        IntPtr bestMinimized = IntPtr.Zero;

        EnumWindows(
            delegate(IntPtr h, IntPtr lParam)
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (!IsAntigravityProcess(pid, pids))
                    return true;

                int exStyle = GetWindowLong(h, GWL_EXSTYLE);
                if ((exStyle & WS_EX_TOOLWINDOW) != 0)
                    return true;

                if (!IsWindowVisible(h))
                    return true;

                bool minimized = IsIconic(h);
                bool cloaked = IsWindowCloaked(h);

                if (minimized || cloaked)
                {
                    if (bestMinimized == IntPtr.Zero)
                        bestMinimized = h;
                    return true;
                }

                Box b;
                if (!GetWindowRect(h, out b))
                    return true;

                int w = b.R - b.L;
                int hh = b.B - b.T;
                if (w < 200 || hh < 160)
                    return true;

                if (h == foreground)
                {
                    bestVisible = h;
                    bestVisibleArea = Int64.MaxValue;
                    return false;
                }

                long area = (long)w * hh;
                if (area > bestVisibleArea)
                {
                    bestVisible = h;
                    bestVisibleArea = area;
                }

                return true;
            },
            IntPtr.Zero);

        IntPtr chosen = bestVisible != IntPtr.Zero ? bestVisible : bestMinimized;

        if (chosen == IntPtr.Zero)
        {
            // Fallback to MainWindowHandle if EnumWindows saw only hidden main handles
            foreach (var p in Process.GetProcessesByName("Antigravity"))
            using (p)
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && IsWindow(p.MainWindowHandle))
                    {
                        chosen = p.MainWindowHandle;
                        break;
                    }
                }
                catch (InvalidOperationException)
                {
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
            }
        }

        if (chosen != IntPtr.Zero)
        {
            uint chosenPid;
            GetWindowThreadProcessId(chosen, out chosenPid);
            cachedHostPid = chosenPid;
        }
        else
        {
            cachedHostPid = 0;
        }

        return chosen;
    }

    internal static bool IsValidAnchorBox(Box anchor, Box hostClient, double scale)
    {
        if (scale <= 0)
            scale = 1;

        int w = anchor.R - anchor.L;
        int h = anchor.B - anchor.T;
        int hostW = hostClient.R - hostClient.L;
        int hostH = hostClient.B - hostClient.T;

        int minW = Pixels(160, scale);
        int minH = Pixels(24, scale);
        int maxH = Pixels(460, scale);
        int padX = Pixels(40, scale);
        int padB = Pixels(20, scale);

        if (w < minW || h < minH || h > maxH || hostW <= 0 || hostH <= 0)
            return false;

        if (anchor.R < hostClient.L + padX || anchor.L > hostClient.R - padX)
            return false;

        if (anchor.B < hostClient.T + hostH / 3 || anchor.T > hostClient.B + padB)
            return false;

        return true;
    }

    static bool TryReadElementBox(AutomationElement element, out Box box)
    {
        box = new Box();
        if (element == null)
            return false;

        try
        {
            if (element.Current.IsOffscreen)
                return false;

            Rect r = element.Current.BoundingRectangle;
            if (r.IsEmpty ||
                Double.IsNaN(r.Left) || Double.IsInfinity(r.Left) ||
                Double.IsNaN(r.Top) || Double.IsInfinity(r.Top) ||
                Double.IsNaN(r.Width) || Double.IsInfinity(r.Width) ||
                Double.IsNaN(r.Height) || Double.IsInfinity(r.Height) ||
                r.Width <= 0 || r.Height <= 0)
            {
                return false;
            }

            box.L = (int)Math.Round(r.Left, MidpointRounding.AwayFromZero);
            box.T = (int)Math.Round(r.Top, MidpointRounding.AwayFromZero);
            box.R = (int)Math.Round(r.Right, MidpointRounding.AwayFromZero);
            box.B = (int)Math.Round(r.Bottom, MidpointRounding.AwayFromZero);
            return true;
        }
        catch
        {
            return false;
        }
    }

    static AutomationElement LocateComposerElement(IntPtr hostHandle, Box hostClient, double hostScale)
    {
        try
        {
            var root = AutomationElement.FromHandle(hostHandle);
            if (root == null)
                return null;

            // Primary: Antigravity chat input ("Message input" ComboBox)
            var primaryCond = new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox),
                new PropertyCondition(AutomationElement.NameProperty, "Message input"));

            AutomationElement inputEl = root.FindFirst(TreeScope.Descendants, primaryCond);

            // Secondary fallback: bottom-most visible, on-screen Edit control in host window
            if (inputEl == null)
            {
                var editCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit);
                var edits = root.FindAll(TreeScope.Descendants, editCond);
                int bestBottom = Int32.MinValue;

                for (int i = 0; i < edits.Count; i++)
                {
                    try
                    {
                        if (edits[i].Current.IsOffscreen)
                            continue;
                    }
                    catch
                    {
                        continue;
                    }

                    Box eb;
                    if (!TryReadElementBox(edits[i], out eb))
                        continue;

                    if (!IsValidAnchorBox(eb, hostClient, hostScale))
                        continue;

                    if (eb.B > bestBottom)
                    {
                        bestBottom = eb.B;
                        inputEl = edits[i];
                    }
                }
            }

            if (inputEl == null)
                return null;

            // Walk ancestors to find the outer composer card (surface-composer) for exact outer width & border alignment
            AutomationElement best = inputEl;
            var walker = TreeWalker.RawViewWalker;
            AutomationElement cur = inputEl;

            for (int depth = 0; depth < 8 && cur != null; depth++)
            {
                try
                {
                    string cls = cur.Current.ClassName ?? "";
                    Box cb;
                    if (TryReadElementBox(cur, out cb) && IsValidAnchorBox(cb, hostClient, hostScale))
                    {
                        if (cls.IndexOf("surface-composer", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            best = cur;
                            if (cls.IndexOf("surface-composer-card", StringComparison.OrdinalIgnoreCase) < 0)
                                break;
                        }
                    }
                    cur = walker.GetParent(cur);
                }
                catch
                {
                    break;
                }
            }

            return best;
        }
        catch
        {
            return null;
        }
    }

    void ClearAnchorCache()
    {
        lock (anchorLock)
        {
            cachedAnchorHost = IntPtr.Zero;
            cachedComposer = null;
            hasCachedAnchor = false;
            cachedAnchorRect = new Box();
            anchorVersion++;
        }
    }

    void RequestAnchorRefresh(IntPtr targetHost, Box hostClient, bool synchronousWait, int waitMs)
    {
        if (targetHost == IntPtr.Zero || anchorBusy)
            return;

        anchorBusy = true;
        int ver;
        AutomationElement existing;
        double hostScale = HostScale(targetHost);

        lock (anchorLock)
        {
            ver = anchorVersion;
            existing = cachedAnchorHost == targetHost ? cachedComposer : null;
        }

        Task task = Task.Factory.StartNew(
            delegate
            {
                try
                {
                    AutomationElement composer = existing;
                    Box rect = new Box();
                    bool ok = false;

                    if (composer != null &&
                        TryReadElementBox(composer, out rect) &&
                        IsValidAnchorBox(rect, hostClient, hostScale))
                    {
                        ok = true;
                    }
                    else
                    {
                        composer = LocateComposerElement(targetHost, hostClient, hostScale);
                        if (composer != null &&
                            TryReadElementBox(composer, out rect) &&
                            IsValidAnchorBox(rect, hostClient, hostScale))
                        {
                            ok = true;
                        }
                    }

                    bool changed = false;

                    lock (anchorLock)
                    {
                        if (ver == anchorVersion)
                        {
                            if (ok)
                            {
                                changed =
                                    !hasCachedAnchor ||
                                    cachedAnchorHost != targetHost ||
                                    Math.Abs(cachedAnchorRect.L - rect.L) >= 2 ||
                                    Math.Abs(cachedAnchorRect.T - rect.T) >= 2 ||
                                    Math.Abs(cachedAnchorRect.R - rect.R) >= 2 ||
                                    Math.Abs(cachedAnchorRect.B - rect.B) >= 2;

                                cachedAnchorHost = targetHost;
                                cachedComposer = composer;
                                cachedAnchorRect = rect;
                                hasCachedAnchor = true;
                            }
                            else
                            {
                                cachedAnchorHost = targetHost;
                                cachedComposer = null;
                                hasCachedAnchor = false;
                            }
                        }
                    }

                    if (changed && window != null && !ended && !exiting)
                    {
                        try
                        {
                            View.Dispatcher.BeginInvoke(
                                new Action(delegate
                                {
                                    if (!ended && !exiting && !compact)
                                        Place();
                                }));
                        }
                        catch
                        {
                        }
                    }
                }
                finally
                {
                    anchorBusy = false;
                }
            });

        if (synchronousWait && waitMs > 0)
        {
            try
            {
                task.Wait(waitMs);
            }
            catch
            {
            }
        }
    }

    static bool IsSameApprovalBinary(uint pid)
    {
        if (pid == 0 || pid == SelfPid)
            return false;

        try
        {
            using (var p = Process.GetProcessById((int)pid))
            {
                return String.Equals(
                    p.ProcessName,
                    SelfProcessName,
                    StringComparison.OrdinalIgnoreCase);
            }
        }
        catch
        {
            return false;
        }
    }

    static bool TryFindStatusWindow(IntPtr targetMonitor, IntPtr selfHwnd, out Box statusRect)
    {
        Box found = new Box();
        bool hasFound = false;
        var sb = new StringBuilder(64);

        EnumWindows(
            delegate(IntPtr h, IntPtr lParam)
            {
                if (h == selfHwnd || !IsWindowVisible(h) || IsIconic(h) || IsWindowCloaked(h))
                    return true;

                sb.Clear();
                int len = GetWindowText(h, sb, sb.Capacity);
                if (len <= 0 || sb.ToString() != StatusWindowTitle)
                    return true;

                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (!IsSameApprovalBinary(pid))
                    return true;

                if (targetMonitor != IntPtr.Zero && MonitorFromWindow(h, 2) != targetMonitor)
                    return true;

                Box r;
                if (!GetWindowRect(h, out r))
                    return true;

                if (r.R - r.L < 200 || r.B - r.T < 40)
                    return true;

                found = r;
                hasFound = true;
                return false;
            },
            IntPtr.Zero);

        statusRect = found;
        return hasFound;
    }

    HostSnapshot CaptureHostSnapshot()
    {
        IntPtr prevHost = host;
        host = FindHost(host);

        if (host != prevHost)
            ClearAnchorCache();

        var snap = new HostSnapshot
        {
            Handle = host,
            Exists = host != IntPtr.Zero && IsWindow(host)
        };

        if (snap.Exists)
        {
            snap.Visible = IsWindowVisible(host);
            snap.Minimized = IsIconic(host);
            snap.Cloaked = IsWindowCloaked(host);

            if (snap.Visible && !snap.Minimized && !snap.Cloaked)
            {
                Box wr;
                if (GetWindowRect(host, out wr))
                {
                    snap.WindowRect = wr;

                    Box cr;
                    if (!TryGetClientScreenRect(host, out cr))
                        cr = wr;

                    snap.ClientRect = cr;
                    double hostScale = HostScale(host);

                    lock (anchorLock)
                    {
                        if (hasCachedAnchor &&
                            cachedAnchorHost == host &&
                            IsValidAnchorBox(cachedAnchorRect, cr, hostScale))
                        {
                            snap.HasAnchor = true;
                            snap.AnchorRect = cachedAnchorRect;
                        }
                    }
                }
                else
                {
                    snap.Visible = false;
                }
            }
        }

        if (!snap.IsAttachedReady)
        {
            ClearAnchorCache();

            if (!active)
            {
                IntPtr selfHwnd = window != null
                    ? new WindowInteropHelper(window).Handle
                    : IntPtr.Zero;

                IntPtr targetMonitor = snap.Exists
                    ? MonitorFromWindow(host, 2)
                    : (selfHwnd != IntPtr.Zero
                        ? MonitorFromWindow(selfHwnd, 2)
                        : MonitorFromWindow(IntPtr.Zero, 1));

                long nowMs = clock.IsRunning ? clock.ElapsedMilliseconds : 0;
                if (!clock.IsRunning ||
                    targetMonitor != cachedStatusMonitor ||
                    nowMs - lastStatusScanMs >= 250)
                {
                    Box statusRect;
                    cachedHasStatus = TryFindStatusWindow(targetMonitor, selfHwnd, out statusRect);
                    cachedStatusRect = statusRect;
                    cachedStatusMonitor = targetMonitor;
                    lastStatusScanMs = nowMs;
                }

                if (cachedHasStatus)
                {
                    snap.HasStatusWindow = true;
                    snap.StatusRect = cachedStatusRect;
                }
            }
        }

        return snap;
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

    internal static PlacementResult ComputePlacement(
        bool isActiveStatus,
        HostSnapshot hostSnap,
        Box work,
        double scaleX,
        double scaleY,
        int currentCardWidthPx,
        int currentCardHeightPx)
    {
        return ComputePlacement(
            isActiveStatus,
            hostSnap,
            work,
            scaleX,
            scaleY,
            currentCardWidthPx,
            currentCardHeightPx,
            false);
    }

    internal static bool BoxesOverlap(Box a, Box b, int marginX, int marginY)
    {
        return a.L < b.R + marginX &&
            a.R + marginX > b.L &&
            a.T < b.B + marginY &&
            a.B + marginY > b.T;
    }

    static bool PlaceAvoidingStatus(
        Box work,
        Box status,
        int cw,
        int ch,
        int marginX,
        int marginY,
        int gapX,
        int gapY,
        out int outX,
        out int outY)
    {
        int rightX = Fit(work.R - cw - marginX, work.L, work.R, cw);
        int bottomY = Fit(work.B - marginY - ch, work.T, work.B, ch);

        int[] candX =
        {
            rightX,
            rightX,
            rightX,
            status.L - gapX - cw,
            status.L - gapX - cw,
            status.R + gapX,
            work.L + marginX,
            work.L + marginX
        };

        int[] candY =
        {
            bottomY,
            status.T - gapY - ch,
            status.B + gapY,
            bottomY,
            status.T,
            bottomY,
            bottomY,
            work.T + marginY
        };

        for (int i = 0; i < candX.Length; i++)
        {
            int fx = Fit(candX[i], work.L, work.R, cw);
            int fy = Fit(candY[i], work.T, work.B, ch);
            var rect = new Box { L = fx, T = fy, R = fx + cw, B = fy + ch };
            if (!BoxesOverlap(rect, status, gapX, gapY))
            {
                outX = fx;
                outY = fy;
                return true;
            }
        }

        outX = rightX;
        outY = bottomY;
        return false;
    }

    internal static PlacementResult ComputePlacement(
        bool isActiveStatus,
        HostSnapshot hostSnap,
        Box work,
        double scaleX,
        double scaleY,
        int currentCardWidthPx,
        int currentCardHeightPx,
        bool forceFullCard)
    {
        if (scaleX <= 0) scaleX = 1;
        if (scaleY <= 0) scaleY = 1;

        double logicalWorkW = Math.Max(1, (work.R - work.L) / scaleX);
        double logicalWorkH = Math.Max(1, (work.B - work.T) / scaleY);

        var res = new PlacementResult
        {
            CollisionFree = true
        };

        if (isActiveStatus)
        {
            res.IsCompact = false;
            res.CardLogicalWidth = Math.Min(logicalWorkW, 420);
            res.MinCardLogicalWidth = Math.Min(logicalWorkW, 370);
            res.MaxCardLogicalWidth = logicalWorkW;
            res.MaxCardLogicalHeight = Math.Max(1, logicalWorkH - 16);
            res.MinCardLogicalHeight = Math.Min(80, res.MaxCardLogicalHeight);

            int cw = currentCardWidthPx > 0 ? currentCardWidthPx : Pixels(res.CardLogicalWidth, scaleX);
            int ch = currentCardHeightPx > 0 ? currentCardHeightPx : Pixels(120, scaleY);

            res.CardX = Fit(work.R - cw - Pixels(CornerMargin, scaleX), work.L, work.R, cw);
            res.CardY = Fit(work.B - Pixels(CornerMargin, scaleY) - ch, work.T, work.B, ch);
            return res;
        }

        // Antigravity host minimized / hidden / cloaked / missing -> bottom-right corner dialog (compact by default, or full card when user expands unknown permission text)
        if (!hostSnap.IsAttachedReady)
        {
            res.IsCompact = !forceFullCard;
            int marginX = Pixels(CornerMargin, scaleX);
            int marginY = Pixels(CornerMargin, scaleY);
            int gapX = Pixels(12, scaleX);
            int gapY = Pixels(12, scaleY);

            if (forceFullCard)
            {
                res.CardLogicalWidth = Math.Min(Math.Max(1, logicalWorkW - 32), 420);
                res.MinCardLogicalWidth = Math.Min(logicalWorkW, MinAttachedCardWidth);
                res.MaxCardLogicalWidth = logicalWorkW;
                double maxH = logicalWorkH - 32;
                if (hostSnap.HasStatusWindow)
                {
                    double aboveH = (hostSnap.StatusRect.T - gapY - work.T) / scaleY - 12;
                    double belowH = (work.B - marginY - (hostSnap.StatusRect.B + gapY)) / scaleY;
                    double bestBand = Math.Max(aboveH, belowH);
                    if (bestBand >= 240)
                        maxH = Math.Min(maxH, bestBand);
                }
                res.MaxCardLogicalHeight = Math.Max(1, maxH);
                res.MinCardLogicalHeight = Math.Min(260, res.MaxCardLogicalHeight);
            }
            else
            {
                res.CardLogicalWidth = Math.Min(Math.Max(1, logicalWorkW - 32), CompactCardWidth);
                res.MinCardLogicalWidth = Math.Min(logicalWorkW, 280);
                res.MaxCardLogicalWidth = Math.Min(logicalWorkW, 380);
                res.MaxCardLogicalHeight = Math.Max(1, Math.Min(240, logicalWorkH - 32));
                res.MinCardLogicalHeight = Math.Min(80, res.MaxCardLogicalHeight);
            }

            int cw = currentCardWidthPx > 0 ? currentCardWidthPx : Pixels(res.CardLogicalWidth, scaleX);
            int ch = currentCardHeightPx > 0 ? currentCardHeightPx : Pixels(forceFullCard ? 360 : 104, scaleY);

            if (hostSnap.HasStatusWindow)
            {
                int ax;
                int ay;
                if (PlaceAvoidingStatus(work, hostSnap.StatusRect, cw, ch, marginX, marginY, gapX, gapY, out ax, out ay))
                {
                    res.CardX = ax;
                    res.CardY = ay;
                    res.CollisionFree = true;

                    // Prevent rebound expansion on subsequent passes if default width/height would collide with status window
                    if (currentCardWidthPx > 0)
                    {
                        int defCw = Pixels(res.CardLogicalWidth, scaleX);
                        int tx;
                        int ty;
                        if (defCw > cw && !PlaceAvoidingStatus(work, hostSnap.StatusRect, defCw, ch, marginX, marginY, gapX, gapY, out tx, out ty))
                        {
                            double capW = Math.Max(1, cw / scaleX);
                            res.CardLogicalWidth = Math.Min(res.CardLogicalWidth, capW);
                            res.MaxCardLogicalWidth = Math.Min(res.MaxCardLogicalWidth, capW);
                            res.MinCardLogicalWidth = Math.Min(res.MinCardLogicalWidth, res.CardLogicalWidth);
                        }
                    }

                    if (currentCardHeightPx > 0)
                    {
                        int defCh = Pixels(res.MaxCardLogicalHeight, scaleY);
                        int tx;
                        int ty;
                        int effCw = Pixels(res.CardLogicalWidth, scaleX);
                        if (defCh > ch && !PlaceAvoidingStatus(work, hostSnap.StatusRect, Math.Min(cw, effCw), defCh, marginX, marginY, gapX, gapY, out tx, out ty))
                        {
                            double capH = Math.Max(1, ch / scaleY);
                            res.MaxCardLogicalHeight = Math.Min(res.MaxCardLogicalHeight, capH);
                            res.MinCardLogicalHeight = Math.Min(res.MinCardLogicalHeight, res.MaxCardLogicalHeight);
                        }
                    }
                }
                else
                {
                    // All default-size candidates collided: shrink into the largest collision-free band around status window
                    Box[] bands =
                    {
                        // Above status
                        new Box { L = work.L, T = work.T, R = work.R, B = Math.Min(work.B, hostSnap.StatusRect.T - gapY) },
                        // Below status
                        new Box { L = work.L, T = Math.Max(work.T, hostSnap.StatusRect.B + gapY), R = work.R, B = work.B },
                        // Left of status
                        new Box { L = work.L, T = work.T, R = Math.Min(work.R, hostSnap.StatusRect.L - gapX), B = work.B },
                        // Right of status
                        new Box { L = Math.Max(work.L, hostSnap.StatusRect.R + gapX), T = work.T, R = work.R, B = work.B }
                    };

                    int minSafeW = Pixels(forceFullCard ? 300 : 240, scaleX);
                    int minSafeH = Pixels(forceFullCard ? 160 : 76, scaleY);

                    int bestIdx = -1;
                    long bestArea = -1;
                    int bestW = 0;
                    int bestH = 0;

                    for (int i = 0; i < bands.Length; i++)
                    {
                        int bw = bands[i].R - bands[i].L;
                        int bh = bands[i].B - bands[i].T;
                        if (bw < minSafeW || bh < minSafeH)
                            continue;

                        int fitW = Math.Min(cw, bw);
                        int fitH = Math.Min(ch, bh);
                        long area = (long)fitW * fitH;
                        if (area > bestArea)
                        {
                            bestArea = area;
                            bestIdx = i;
                            bestW = fitW;
                            bestH = fitH;
                        }
                    }

                    if (bestIdx >= 0)
                    {
                        Box band = bands[bestIdx];
                        double shrunkLogicalW = Math.Max(1, bestW / scaleX);
                        double shrunkLogicalH = Math.Max(1, bestH / scaleY);

                        res.CardLogicalWidth = shrunkLogicalW;
                        res.MaxCardLogicalWidth = Math.Min(res.MaxCardLogicalWidth, shrunkLogicalW);
                        res.MinCardLogicalWidth = Math.Min(res.MinCardLogicalWidth, shrunkLogicalW);
                        res.MaxCardLogicalHeight = Math.Min(res.MaxCardLogicalHeight, shrunkLogicalH);
                        res.MinCardLogicalHeight = Math.Min(res.MinCardLogicalHeight, res.MaxCardLogicalHeight);

                        int bx = Fit(work.R - bestW - marginX, band.L, band.R, bestW);
                        int by = bestIdx == 0
                            ? Fit(band.B - bestH, band.T, band.B, bestH)
                            : bestIdx == 1
                                ? Fit(band.T, band.T, band.B, bestH)
                                : Fit(work.B - marginY - bestH, band.T, band.B, bestH);

                        var shrunkRect = new Box { L = bx, T = by, R = bx + bestW, B = by + bestH };
                        res.CardX = bx;
                        res.CardY = by;
                        res.CollisionFree = !BoxesOverlap(shrunkRect, hostSnap.StatusRect, gapX, gapY);
                    }
                    else
                    {
                        // Physically impossible to place without overlapping status window; mark CollisionFree = false
                        res.CardX = ax;
                        res.CardY = ay;
                        res.CollisionFree = false;
                    }
                }
            }
            else
            {
                res.CardX = Fit(work.R - cw - marginX, work.L, work.R, cw);
                res.CardY = Fit(work.B - marginY - ch, work.T, work.B, ch);
                res.CollisionFree = true;
            }

            return res;
        }

        // Antigravity host open -> embedded/attached above the real input bar, adapting to its width & position
        res.IsCompact = false;
        double availableW = Math.Max(1, logicalWorkW - 32);
        res.MinCardLogicalWidth = Math.Min(logicalWorkW, MinAttachedCardWidth);
        res.MaxCardLogicalWidth = logicalWorkW;

        Box target = hostSnap.ClientRect;
        double hostLogicalW = (target.R - target.L) / scaleX;

        if (hostSnap.HasAnchor)
        {
            double anchorLogicalW = (hostSnap.AnchorRect.R - hostSnap.AnchorRect.L) / scaleX;
            double desiredW = Math.Min(MaxAttachedCardWidth, Math.Max(MinAttachedCardWidth, anchorLogicalW));
            res.CardLogicalWidth = Math.Min(availableW, desiredW);

            int bottomAnchor = Math.Min(hostSnap.AnchorRect.T, work.B) - Pixels(ComposerGap, scaleY);
            double availableAbove = (bottomAnchor - Math.Max(target.T, work.T)) / scaleY - 12;
            double maxAllowedH = Math.Max(260, Math.Min(logicalWorkH - 16, availableAbove > 260 ? availableAbove : logicalWorkH - 16));
            res.MaxCardLogicalHeight = Math.Max(1, Math.Min(logicalWorkH - 16, maxAllowedH));
            res.MinCardLogicalHeight = Math.Min(300, res.MaxCardLogicalHeight);

            int cw = currentCardWidthPx > 0 ? currentCardWidthPx : Pixels(res.CardLogicalWidth, scaleX);
            int ch = currentCardHeightPx > 0 ? currentCardHeightPx : Pixels(340, scaleY);

            int centerX = (int)Math.Round(
                (hostSnap.AnchorRect.L + (double)hostSnap.AnchorRect.R - cw) / 2.0,
                MidpointRounding.AwayFromZero);

            res.CardX = Fit(centerX, work.L, work.R, cw);
            res.CardY = Fit(bottomAnchor - ch, work.T, work.B, ch);
            return res;
        }

        // Fallback when UIA anchor hasn't resolved yet: align to host chat area bottom
        double fallbackW;
        if (hostLogicalW >= WideHostThreshold)
        {
            fallbackW = Math.Min(740, Math.Max(420, hostLogicalW - SidebarWidth - 48));
        }
        else
        {
            fallbackW = Math.Min(680, Math.Max(MinAttachedCardWidth, hostLogicalW - 32));
        }

        res.CardLogicalWidth = Math.Min(availableW, fallbackW);
        res.MaxCardLogicalHeight = Math.Max(1, logicalWorkH - 16);
        res.MinCardLogicalHeight = Math.Min(300, res.MaxCardLogicalHeight);

        int fcw = currentCardWidthPx > 0 ? currentCardWidthPx : Pixels(res.CardLogicalWidth, scaleX);
        int fch = currentCardHeightPx > 0 ? currentCardHeightPx : Pixels(340, scaleY);

        int contentLeft = target.L;
        if (target.R - target.L >= WideHostThreshold * scaleX)
            contentLeft += Pixels(SidebarWidth, scaleX);

        int cardX = (int)Math.Round(
            (contentLeft + (double)target.R - fcw) / 2.0,
            MidpointRounding.AwayFromZero);

        int bottom = Math.Min(target.B, work.B) - Pixels(20, scaleY);

        res.CardX = Fit(cardX, work.L, work.R, fcw);
        res.CardY = Fit(bottom - fch, work.T, work.B, fch);
        return res;
    }

    static bool IsExternalOwner(IntPtr ownerHwnd)
    {
        if (ownerHwnd == IntPtr.Zero)
            return false;

        uint ownerPid;
        GetWindowThreadProcessId(ownerHwnd, out ownerPid);
        return ownerPid != 0 && ownerPid != SelfPid;
    }

    static IntPtr EffectiveExternalOwner(IntPtr h)
    {
        IntPtr raw = GetWindow(h, GW_OWNER);
        return IsExternalOwner(raw) ? raw : IntPtr.Zero;
    }

    bool TrySetOwner(IntPtr h, IntPtr desiredOwner)
    {
        if (EffectiveExternalOwner(h) == desiredOwner)
            return true;

        try
        {
            new WindowInteropHelper(window).Owner = desiredOwner;
        }
        catch
        {
        }

        return EffectiveExternalOwner(h) == desiredOwner;
    }

    void ApplyOwnerAndZOrder(IntPtr h, IntPtr desiredOwner, bool desiredTopmost, int x, int y, bool moveWindow, bool forceZOrder)
    {
        if (window == null || h == IntPtr.Zero)
            return;

        IntPtr currentOwner = EffectiveExternalOwner(h);
        bool ownerChanged = currentOwner != desiredOwner;
        bool topmostChanged = window.Topmost != desiredTopmost;
        bool hidden = !IsWindowVisible(h);

        if (desiredOwner == IntPtr.Zero)
        {
            // Detach external Owner FIRST so Windows never keeps the dialog hidden with a minimized owner
            // Note: with ShowInTaskbar=false, WPF may attach its own in-process hidden owner; EffectiveExternalOwner treats that as detached.
            if (ownerChanged)
            {
                bool detached = TrySetOwner(h, IntPtr.Zero);
                if (!detached)
                {
                    // Explicit degrade: keep topmost true and attempt visibility restore without pretending detached
                    desiredTopmost = true;
                }
            }

            if (window.Topmost != desiredTopmost)
            {
                window.Topmost = desiredTopmost;
                topmostChanged = true;
            }
        }
        else
        {
            // Clear Topmost FIRST before binding Owner to host window
            if (window.Topmost)
            {
                window.Topmost = false;
                topmostChanged = true;
                SetWindowPos(
                    h,
                    HWND_NOTOPMOST,
                    0,
                    0,
                    0,
                    0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }

            if (ownerChanged)
            {
                bool bound = TrySetOwner(h, desiredOwner);
                if (!bound)
                {
                    // Fallback to independent topmost if cross-integrity or stale host prevented Owner binding
                    desiredTopmost = true;
                    if (!window.Topmost)
                    {
                        window.Topmost = true;
                        topmostChanged = true;
                    }
                }
            }
        }

        int flags = SWP_NOSIZE | SWP_NOACTIVATE;
        if (!moveWindow)
            flags |= SWP_NOMOVE;

        if (ownerChanged || topmostChanged || forceZOrder || hidden)
        {
            flags |= SWP_SHOWWINDOW;
            bool ok = SetWindowPos(
                h,
                desiredTopmost ? HWND_TOPMOST : HWND_NOTOPMOST,
                x,
                y,
                0,
                0,
                flags);

            if (!ok || !IsWindowVisible(h))
                ShowWindow(h, SW_SHOWNOACTIVATE);

            if (!ok && moveWindow)
            {
                SetWindowPos(
                    h,
                    IntPtr.Zero,
                    x,
                    y,
                    0,
                    0,
                    SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER);
            }
        }
        else if (moveWindow)
        {
            flags |= SWP_NOZORDER | SWP_NOOWNERZORDER;
            SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, flags);
            if (!IsWindowVisible(h))
                ShowWindow(h, SW_SHOWNOACTIVATE);
        }
    }

    void SyncHostAndPlacement()
    {
        if (window == null || !window.IsLoaded || active || ended || exiting)
            return;

        var snap = CaptureHostSnapshot();

        if (snap.IsAttachedReady)
            expandedForOriginal = false;

        bool shouldBeCompact = !snap.IsAttachedReady && !expandedForOriginal;
        bool modeChanged = shouldBeCompact != compact;

        if (modeChanged)
        {
            if (shouldBeCompact)
            {
                var h = new WindowInteropHelper(window).Handle;
                if (h != IntPtr.Zero)
                {
                    TrySetOwner(h, IntPtr.Zero);
                }
            }

            SetCompact(shouldBeCompact);
            window.UpdateLayout();
            Place(snap, true);
        }
        else if (!compact && snap.IsAttachedReady)
        {
            // Periodically refresh real composer bounds in background (~300ms) for smooth resize/sidebar adaptation
            anchorTick++;
            if (!snap.HasAnchor || (anchorTick % 2 == 0))
            {
                RequestAnchorRefresh(snap.Handle, snap.ClientRect, false, 0);
            }

            if (!entering)
            {
                Place(snap, false);
            }
        }
        else if (compact || expandedForOriginal)
        {
            // Ensure corner window stays visible & avoids overlapping status window
            Place(snap, false);
        }
    }

    void Place()
    {
        var snap = active ? new HostSnapshot() : CaptureHostSnapshot();
        Place(snap, false);
    }

    void Place(HostSnapshot snap, bool forceZOrder)
    {
        if (window == null ||
            !window.IsLoaded ||
            placing)
            return;

        placing = true;

        try
        {
            var h = new WindowInteropHelper(window).Handle;

            if (!active && !ended && !exiting)
            {
                if (snap.IsAttachedReady)
                    expandedForOriginal = false;

                bool desiredCompact = !snap.IsAttachedReady && !expandedForOriginal;
                if (desiredCompact != compact)
                {
                    if (desiredCompact && h != IntPtr.Zero)
                        TrySetOwner(h, IntPtr.Zero);

                    SetCompact(desiredCompact);
                    window.UpdateLayout();
                    forceZOrder = true;
                }
            }

            Box b;
            if (h == IntPtr.Zero ||
                !GetWindowRect(h, out b))
                return;

            IntPtr monitorHandle =
                !active && snap.Exists
                    ? MonitorFromWindow(snap.Handle, 2)
                    : MonitorFromWindow(h, 2);

            var info = new MonitorInfo
            {
                Size = Marshal.SizeOf(typeof(MonitorInfo))
            };

            if (!GetMonitorInfo(monitorHandle, ref info))
                return;

            var work = info.Work;

            double scaleX;
            double scaleY;

            GetWindowScale(out scaleX, out scaleY);

            int shadowLeft = Pixels(ShadowL, scaleX);
            int shadowRight = Pixels(ShadowR, scaleX);
            int shadowTop = Pixels(ShadowT, scaleY);
            int shadowBottom = Pixels(ShadowB, scaleY);

            bool forceFull = !active && expandedForOriginal && !snap.IsAttachedReady;

            // First compute target card width & limits
            var initialCalc = ComputePlacement(
                active,
                snap,
                work,
                scaleX,
                scaleY,
                0,
                0,
                forceFull);

            double minWindowW = initialCalc.MinCardLogicalWidth + ShadowL + ShadowR;
            double maxWindowW = initialCalc.MaxCardLogicalWidth + ShadowL + ShadowR;
            double minWindowH = initialCalc.MinCardLogicalHeight + ShadowT + ShadowB;
            double maxWindowH = initialCalc.MaxCardLogicalHeight + ShadowT + ShadowB;

            if (Math.Abs(window.MinWidth - minWindowW) >= 1)
                window.MinWidth = minWindowW;

            if (Math.Abs(window.MaxWidth - maxWindowW) >= 1)
                window.MaxWidth = maxWindowW;

            if (Math.Abs(window.MinHeight - minWindowH) >= 1)
                window.MinHeight = minWindowH;

            if (Math.Abs(window.MaxHeight - maxWindowH) >= 1)
                window.MaxHeight = maxWindowH;

            double desiredWindowW = initialCalc.CardLogicalWidth + ShadowL + ShadowR;
            bool widthChanged = !entering && Math.Abs(window.Width - desiredWindowW) >= 2.0;
            bool heightOverflow = (b.B - b.T) > Pixels(maxWindowH, scaleY) + 2;

            if (widthChanged || heightOverflow)
            {
                if (widthChanged)
                    window.Width = desiredWindowW;

                window.UpdateLayout();
                if (!GetWindowRect(h, out b))
                    return;
            }

            int windowWidth = b.R - b.L;
            int windowHeight = b.B - b.T;

            int cardWidth = Math.Max(1, windowWidth - shadowLeft - shadowRight);
            int cardHeight = Math.Max(1, windowHeight - shadowTop - shadowBottom);

            var finalCalc = ComputePlacement(
                active,
                snap,
                work,
                scaleX,
                scaleY,
                cardWidth,
                cardHeight,
                forceFull);

            if (!finalCalc.CollisionFree && !active && snap.HasStatusWindow)
            {
                // Never cover the status window's revoke button when screen space cannot fit safely; deny and close immediately
                Commit(1, clock.ElapsedMilliseconds);
                CloseImmediately();
                return;
            }

            // If finalCalc shrunk bounds to avoid status collision, tighten monotonically (never expand back during status avoidance)
            double finalMinW = finalCalc.MinCardLogicalWidth + ShadowL + ShadowR;
            double finalMaxW = finalCalc.MaxCardLogicalWidth + ShadowL + ShadowR;
            double finalMinH = finalCalc.MinCardLogicalHeight + ShadowT + ShadowB;
            double finalMaxH = finalCalc.MaxCardLogicalHeight + ShadowT + ShadowB;
            double finalDesiredW = finalCalc.CardLogicalWidth + ShadowL + ShadowR;

            if (!active && snap.HasStatusWindow)
            {
                finalMaxW = Math.Min(maxWindowW, finalMaxW);
                finalMaxH = Math.Min(maxWindowH, finalMaxH);
                finalDesiredW = Math.Min(desiredWindowW, finalDesiredW);
                finalMinW = Math.Min(finalMinW, finalDesiredW);
                finalMinH = Math.Min(finalMinH, finalMaxH);
            }

            bool tightenHeight = finalMaxH < window.MaxHeight - 0.5 || (b.B - b.T) > Pixels(finalMaxH, scaleY) + 1;
            bool tightenWidth = finalDesiredW < window.Width - 1.0 || (!snap.HasStatusWindow && Math.Abs(window.Width - finalDesiredW) >= 2.0);

            if (!entering && (tightenHeight || tightenWidth))
            {
                window.MinWidth = finalMinW;
                window.MaxWidth = finalMaxW;
                window.MinHeight = finalMinH;
                window.MaxHeight = finalMaxH;
                window.Width = finalDesiredW;
                window.UpdateLayout();

                if (GetWindowRect(h, out b))
                {
                    int cw2 = Math.Max(1, (b.R - b.L) - shadowLeft - shadowRight);
                    int ch2 = Math.Max(1, (b.B - b.T) - shadowTop - shadowBottom);
                    finalCalc = ComputePlacement(
                        active,
                        snap,
                        work,
                        scaleX,
                        scaleY,
                        cw2,
                        ch2,
                        forceFull);
                    cardWidth = cw2;
                    cardHeight = ch2;
                }
            }

            int safeX = finalCalc.CardX - shadowLeft;
            int safeY = finalCalc.CardY - shadowTop;
            int x = safeX;
            int y = safeY;

            var currentCardBox = new Box
            {
                L = b.L + shadowLeft,
                T = b.T + shadowTop,
                R = b.L + shadowLeft + cardWidth,
                B = b.T + shadowTop + cardHeight
            };

            int statusGapX = Pixels(12, scaleX);
            int statusGapY = Pixels(12, scaleY);

            bool collidesStatus =
                !active &&
                snap.HasStatusWindow &&
                BoxesOverlap(
                    currentCardBox,
                    snap.StatusRect,
                    statusGapX,
                    statusGapY);

            bool clampedOutOfWork =
                moved &&
                !forceZOrder &&
                !compact &&
                !collidesStatus &&
                (currentCardBox.L < work.L ||
                 currentCardBox.R > work.R ||
                 currentCardBox.T < work.T ||
                 currentCardBox.B > work.B);

            if (clampedOutOfWork)
            {
                int cx = Fit(currentCardBox.L, work.L, work.R, cardWidth);
                int cy = Fit(currentCardBox.T, work.T, work.B, cardHeight);
                x = cx - shadowLeft;
                y = cy - shadowTop;
            }

            bool allowMove = !moved || forceZOrder || compact || collidesStatus || clampedOutOfWork;

            // Final physical-rect collision gate AFTER all coordinate adjustments and BEFORE ApplyOwnerAndZOrder
            if (!active && snap.HasStatusWindow)
            {
                int effCardX = allowMove ? (x + shadowLeft) : currentCardBox.L;
                int effCardY = allowMove ? (y + shadowTop) : currentCardBox.T;
                var effCardBox = new Box
                {
                    L = effCardX,
                    T = effCardY,
                    R = effCardX + cardWidth,
                    B = effCardY + cardHeight
                };

                if (BoxesOverlap(effCardBox, snap.StatusRect, statusGapX, statusGapY))
                {
                    // Revert clamped/manual coordinates back to the verified collision-free safe target
                    x = safeX;
                    y = safeY;
                    allowMove = true;
                    collidesStatus = true;

                    var safeCardBox = new Box
                    {
                        L = safeX + shadowLeft,
                        T = safeY + shadowTop,
                        R = safeX + shadowLeft + cardWidth,
                        B = safeY + shadowTop + cardHeight
                    };

                    if (!finalCalc.CollisionFree ||
                        BoxesOverlap(safeCardBox, snap.StatusRect, statusGapX, statusGapY))
                    {
                        Commit(1, clock.ElapsedMilliseconds);
                        CloseImmediately();
                        return;
                    }
                }
            }

            int moveThreshold = (collidesStatus || clampedOutOfWork) ? 1 : 2;
            bool needsMove = allowMove && (Math.Abs(b.L - x) >= moveThreshold || Math.Abs(b.T - y) >= moveThreshold);

            IntPtr desiredOwner = (!active && !finalCalc.IsCompact && snap.IsAttachedReady)
                ? snap.Handle
                : IntPtr.Zero;

            bool desiredTopmost = active || finalCalc.IsCompact || !snap.IsAttachedReady;
            IntPtr currentExternalOwner = EffectiveExternalOwner(h);

            if (needsMove || forceZOrder || currentExternalOwner != desiredOwner || window.Topmost != desiredTopmost || !IsWindowVisible(h))
            {
                ApplyOwnerAndZOrder(h, desiredOwner, desiredTopmost, x, y, needsMove, forceZOrder);
            }
        }
        finally
        {
            placing = false;
        }
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DPICHANGED && window != null && !ended && !exiting)
        {
            try
            {
                View.Dispatcher.BeginInvoke(
                    DispatcherPriority.Loaded,
                    new Action(delegate
                    {
                        if (!ended && !exiting)
                            Place();
                    }));
            }
            catch
            {
            }
        }

        return IntPtr.Zero;
    }

    void PlayCompactEnter() { PlaySlideFadeEnter(6, 150, false); }

    // Window shell

    static DropShadowEffect BuildShadow()
    {
        var shadow = new DropShadowEffect
        {
            BlurRadius = 36,
            ShadowDepth = 12,
            Direction = 270,
            Color = Colors.Black,
            Opacity = .50,
            RenderingBias = RenderingBias.Quality
        };
        if (shadow.CanFreeze)
            shadow.Freeze();
        return shadow;
    }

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
            Effect = BuildShadow(),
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
        var workArea = SystemParameters.WorkArea;
        Box workBox = new Box
        {
            L = (int)Math.Round(workArea.Left),
            T = (int)Math.Round(workArea.Top),
            R = (int)Math.Round(workArea.Right),
            B = (int)Math.Round(workArea.Bottom)
        };
        double scale = 1;

        HostSnapshot initialSnap = new HostSnapshot();

        if (!active)
        {
            initialSnap = CaptureHostSnapshot();

            if (initialSnap.IsAttachedReady)
            {
                // Bounded quick UIA lookup (up to 350ms) so first frame snaps accurately to the real input bar
                RequestAnchorRefresh(initialSnap.Handle, initialSnap.ClientRect, true, 350);
                initialSnap = CaptureHostSnapshot();
            }

            if (initialSnap.Exists)
            {
                var monitor = new MonitorInfo
                {
                    Size = Marshal.SizeOf(typeof(MonitorInfo))
                };

                if (GetMonitorInfo(MonitorFromWindow(initialSnap.Handle, 2), ref monitor))
                {
                    workBox = monitor.Work;
                    scale = HostScale(initialSnap.Handle);
                }
            }
            else
            {
                var monitor = new MonitorInfo
                {
                    Size = Marshal.SizeOf(typeof(MonitorInfo))
                };

                if (GetMonitorInfo(MonitorFromWindow(IntPtr.Zero, 1), ref monitor))
                {
                    workBox = monitor.Work;
                    scale = HostScale(IntPtr.Zero);
                }
            }

            SetCompact(!initialSnap.IsAttachedReady);
        }

        var initialCalc = ComputePlacement(
            active,
            initialSnap,
            workBox,
            scale,
            scale,
            0,
            0);

        bool startTopmost = active || initialCalc.IsCompact;

        window = new Window
        {
            Title = active ? StatusWindowTitle : ApprovalWindowTitle,
            Content = BuildShell(),
            WindowStyle = WindowStyle.None,
            Topmost = startTopmost,
            ShowInTaskbar = false,
            ShowActivated = !active && !initialCalc.IsCompact,
            WindowStartupLocation =
                WindowStartupLocation.Manual,

            Width = initialCalc.CardLogicalWidth + ShadowL + ShadowR,

            MinWidth =
                initialCalc.MinCardLogicalWidth +
                ShadowL +
                ShadowR,

            MaxWidth =
                initialCalc.MaxCardLogicalWidth +
                ShadowL +
                ShadowR,

            MinHeight =
                initialCalc.MinCardLogicalHeight +
                ShadowT +
                ShadowB,

            MaxHeight =
                initialCalc.MaxCardLogicalHeight +
                ShadowT +
                ShadowB,

            SizeToContent = SizeToContent.Height,

            Opacity = 0,
            Background = Brushes.Transparent,
            AllowsTransparency = true,

            ResizeMode = (active || initialCalc.IsCompact)
                ? ResizeMode.NoResize
                : ResizeMode.CanResize
        };

        WindowChrome.SetWindowChrome(
            window,
            new WindowChrome
            {
                CaptionHeight = 0,

                GlassFrameThickness = new Thickness(0),

                ResizeBorderThickness = (active || initialCalc.IsCompact)
                    ? new Thickness(0)
                    : new Thickness(
                        ShadowL + 4,
                        ShadowT + 4,
                        ShadowR + 4,
                        ShadowB + 4),

                CornerRadius = new CornerRadius(15),

                UseAeroCaptionButtons = false
            });

        window.SourceInitialized += delegate
        {
            var helper = new WindowInteropHelper(window);
            if (!active && !compact && initialSnap.IsAttachedReady)
            {
                if (!TrySetOwner(helper.Handle, initialSnap.Handle))
                {
                    window.Topmost = true;
                }
            }

            hwndSource = HwndSource.FromHwnd(helper.Handle);
            if (hwndSource != null)
                hwndSource.AddHook(WndProc);
        };

        window.Loaded += delegate
        {
            window.UpdateLayout();
            Place(initialSnap, true);

            if (active && SystemParameters.ClientAreaAnimation &&
                !ended && !exiting && !activeDismissing)
            {
                ResetStagger();
                PlayActiveEnter();
            }
            else if (!active && compact && !ended)
            {
                PlayCompactEnter();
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
                      (!Get<Button>("Allow").IsEnabled &&
                       Get<Button>("Allow").IsKeyboardFocused) ||
                      (!Get<Button>("MiniAllow").IsEnabled &&
                       Get<Button>("MiniAllow").IsKeyboardFocused)))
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
                if (!compact)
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
            ClearAnchorCache();

            if (hwndSource != null)
            {
                hwndSource.RemoveHook(WndProc);
                hwndSource = null;
            }

            timer.Stop();
            clock.Stop();

            View.Dispatcher.BeginInvokeShutdown(
                DispatcherPriority.Normal);
        };

        window.Show();
        Dispatcher.Run();

        return Outcome;
    }

    [STAThread]
    internal static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1)
                return 2;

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
        catch (Exception error)
        {
            try
            {
                Console.Error.WriteLine(error.GetType().Name);
            }
            catch
            {
            }
            return 2;
        }
    }
}
