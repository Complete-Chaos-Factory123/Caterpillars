#pragma warning disable 618
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace CaterpillarOverlay
{
    [Flags]
    public enum TraitFlags
    {
        None        = 0,
        Fearless    = 1 << 0,   // Calm near edges, bolder jumps
        Slow        = 1 << 1,   // Slower walking & jumps
        Sleepy      = 1 << 2,   // Takes naps with Zzz
        FleesMouse  = 1 << 3,   // Runs away from your mouse
        Zoomy       = 1 << 4,   // Fast & energetic
        CursorBuddy = 1 << 5,   // Follows your mouse
        Foodie      = 1 << 6,   // Sprints to snacks & eats fast
        Climber     = 1 << 7,   // Loves high windows & toolbars
        CloudHopper = 1 << 8,   // Floaty low-gravity jumps, soft landings
        Clumsy      = 1 << 9,   // Trips & tumbles easily
        Social      = 1 << 10,  // Likes hanging out with other caterpillars
        Child       = 1 << 11,  // Smaller child caterpillar with quicker steps
        Bouncy      = 1 << 12,  // Extra little bounces on landing
        Crybaby     = 1 << 13,  // Cries easily & sheds extra tears
        Sparkly     = 1 << 14,  // Shimmers with twinkling star sparkles
        Glow        = 1 << 15   // Neon colour, with light shining out all around
    }

    public class MonsterPreset
    {
        public string Key;
        public TraitFlags Traits;
        public string Name;
        public string Desc;
        public Color BodyColor;
        public Color BorderColor;
        public bool DefaultOn;
        public bool IsCustom;

        public MonsterPreset(string key, TraitFlags traits, string name, string desc, Color bodyColor, Color borderColor, bool defaultOn, bool isCustom)
        {
            Key = key;
            Traits = traits;
            Name = name;
            Desc = desc;
            BodyColor = bodyColor;
            BorderColor = borderColor;
            DefaultOn = defaultOn;
            IsCustom = isCustom;
        }

        public static Color ComputeDarkerBorder(Color body)
        {
            byte r = (byte)Math.Max(0, (int)(body.R * 0.80) - 10);
            byte g = (byte)Math.Max(0, (int)(body.G * 0.80) - 10);
            byte b = (byte)Math.Max(0, (int)(body.B * 0.80) - 10);
            return Color.FromRgb(r, g, b);
        }
    }

    public class Platform
    {
        public long Id;
        public IntPtr Hwnd;
        public double Left;
        public double Right;
        public double Y;
        public bool IsFloor;
        public bool IsWindowTop;

        public double Width { get { return Right - Left; } }
        public double CenterX { get { return 0.5 * (Left + Right); } }
    }

    public class LegState
    {
        public double Ph;
        public double Sp;
        public double Lx;
        public double Ty;
        public double Dx;
        public double Lift;
    }

    public class FoodItem
    {
        public bool IsSub;
        public Platform Plat;
        public double U;
        public double X;
        public double Y;
        public double Vy;
        public bool Falling;
        public int Bites;
        public double Sc;
        public double Sy;
        public double Flip;
        public Monster Eater;                      // apple: the caterpillar eating it
        // A sandwich can be shared: up to two caterpillars, one at each end. Each end keeps its own
        // bites and progress, so the next caterpillar carries on where the last one stopped.
        public List<Monster> Eaters = new List<Monster>(2);
        public int BitesL;                         // bites taken from the left end (Bites counts the right end)
        public double ProgR;
        public double ProgL;
    }

    public enum DrinkPhase
    {
        Falling,    // the glass is dropping in
        Fetch,      // the caterpillar leaves the screen to get its ramp
        PushRamp,   // it pushes the ramp up to the glass with its head
        Climb,      // it walks up the ramp
        Sip,        // it drinks through the straw
        Hop,        // it hops over the glass to the other side
        PushRampAway, // it pushes the ramp back off the screen
        PushOut     // it comes back and pushes the empty glass off too
    }

    // One "embeverage" drink, from the glass falling to it being pushed off the screen
    public class DrinkScene
    {
        public DrinkPhase Phase = DrinkPhase.Falling;
        public Monster Drinker;
        public bool Engaged;        // the drinker is in position for this phase (false again if it gets interrupted)
        public int Side;            // screen edge the ramp comes from and the glass leaves by: -1 left, 1 right
        public double X, Y, Vy;     // centre of the glass base
        public double Sy = 1.0;
        public double Level = 1.0;  // how full the glass is, 0 to 1
        public double RampX;        // upright face of the ramp, next to the glass
        public double RampH;
        public bool RampOut;        // the ramp has been fetched
        public Platform Ground;     // the taskbar, or null for the bottom of the screen
        public double GroundY;
        public double T;
        public bool Napping;        // the drinker dozed off where it stands and will carry on from there
        public double BreakT;       // time left before the drinker comes back from a break
        public int Breaks;          // breaks taken to visit the cursor
        public bool Tripped;        // a clumsy drinker only falls off the ramp once
        public double MoveSpd;      // how fast the drinker is walking, for its legs
    }

    public class Particle
    {
        public double X, Y, Vx, Vy, Gy, Life, MaxLife, Phase, Size, Rot, RotSpd;
        public Color Color;
        public int Kind;    // 0 = tear, 1 = crumb, 2 = Zzz, 3 = sparkle
        public int SubKind; // for sparkle: 0 = 4-point star + halo, 1 = diamond glint
    }

    public class Monster
    {
        public MonsterPreset Preset;
        public TraitFlags Traits { get { return Preset.Traits; } }
        public SolidColorBrush BodyBrush;
        public Pen BorderPen;
        public GlowArt Glow;        // null unless it glows

        public LegState[] Legs;
        public List<long> RecentIds = new List<long>();

        public double X, Y, Vx, Vy;
        public int Dir = 1;
        public int VDir = -1;
        public string State = "walk"; // walk, idle, jump, cry, eat, drag, sleep, drink, float
        public string Mood = "happy"; // happy, pleased, meh, sad, eat, sleep, sip
        public double Timer;
        public Platform Plat;
        public Platform Target;
        public Platform RouteHop;
        public Platform FollowHop;  // where it is heading to get near the pointer, and how long that holds
        public double FollowT;
        public double TargetX;
        public bool Trip;
        public bool IsBounceHop;
        public double Rot;
        public double Sy = 1.0;
        public double FallStartY;
        public double TearCd;
        public double Speed = 1.35;
        public int Turns;
        public double AirT;
        public long FromPlatId;
        public bool LookDown;
        public double EatT;
        public int EatSide = 1;
        public double FetchCd;
        public double FoodT;
        public bool ToFloor;
        public double FearT;
        public double SleepCd;
        public double ZTimer;
        public double JumpGrav = 0.42;
        public int BouncesLeft;
        public double SparkleCd;
        public double Chute;        // parachute: 0 none, up to ChuteOut it streams out, up to 1 it fills with air
        public double ChuteT;       // time spent under the filled canopy
        public double ChuteRot;     // lean of the canopy, which trails behind the caterpillar
        public double ChuteDown;    // time since touchdown, 0 while still in the air
        public double ChuteX, ChuteY;       // middle of the canopy's hem, once down
        public double ChuteEndX, ChuteEndY; // where the cords meet, once down
        public double ChuteGround;
        public double ChuteTip;     // 0 still a canopy, 1 a heap of cloth on the ground
        public double ChuteWide;
        public double ChuteSink;
        public int ChuteSide;       // which side it fell to
        public double ChuteHeadX, ChuteTailX;   // ends of the cloth: the head is where the cords pull
        public double ChuteRipple;  // moves the folds along as the cloth slides
        public int ChuteFetch;      // 0, or the way it walks to collect the cloth
        public double ChuteFetchT;
        public double ChuteSpan;    // length of the cloth when it started collecting
        public double ChutePull;    // how the cloth was stretched then, -1 to 1
        public double ChuteLoose;   // 1 while tied on, then fades to 0
        public bool Dropped;        // let go by the mouse
        public bool FeetOnFloor;    // leaning, but every foot still reaches the floor (pushing the ramp)

        public bool Has(TraitFlags f) { return (Traits & f) != 0; }
        public double SizeScale { get { return Has(TraitFlags.Child) ? 0.72 : 1.0; } }

        public Monster(MonsterPreset preset, int seedIndex, Platform startPlat, double startX, double screenH, Random rng)
        {
            Preset = preset;
            BodyBrush = new SolidColorBrush(preset.BodyColor);
            BodyBrush.Freeze();
            BorderPen = new Pen(new SolidColorBrush(preset.BorderColor), 2.6);
            BorderPen.LineJoin = PenLineJoin.Round;
            BorderPen.StartLineCap = PenLineCap.Round;
            BorderPen.EndLineCap = PenLineCap.Round;
            BorderPen.Freeze();
            if (Has(TraitFlags.Glow)) Glow = new GlowArt(preset.BodyColor, MainWindow.BodyShape);

            Legs = new LegState[11];
            for (int i = 0; i < 11; i++)
            {
                double yt = (37 * i - 11 * Math.Floor(37.0 * i / 11.0)) / 11.0;
                double mt = 0.37 * i + 0.45 * yt + 0.23 * seedIndex;
                Legs[i] = new LegState
                {
                    Ph = mt - Math.Floor(mt),
                    Sp = 0.84 + 0.34 * yt,
                    Lx = 5.15 * i - 22.5,
                    Ty = 0.36 * i - 9.2
                };
            }

            Plat = startPlat;
            X = startX;
            Y = startPlat != null ? startPlat.Y : screenH - 4;
            FallStartY = Y;
            Dir = rng.NextDouble() < 0.5 ? -1 : 1;
            VDir = (startPlat != null && Y > 0.55 * screenH) ? -1 : 1;
            Timer = 40 + rng.Next(55);
            Speed = 1.15 + 0.4 * rng.NextDouble();
            SleepCd = 180 + rng.Next(260);
            if (startPlat != null) RecentIds.Add(startPlat.Id);
        }
    }

    internal static class NativeMethods
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int WM_NCHITTEST = 0x0084;
        public const int HTTRANSPARENT = -1;
        public const int HTCLIENT = 1;
        public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        public const int DWMWA_CLOAKED = 14;

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern uint GetPixel(IntPtr hdc, int x, int y);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X, Y;
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetProp(IntPtr hWnd, string lpString, IntPtr hData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        // Windows assumes that any window covering a whole monitor is a full-screen app and drops the
        // taskbar behind it. This documented property says the window is not one. The shell reads it
        // when the window is shown, so call this after the handle exists but before the first show.
        public static void KeepTaskbarVisible(IntPtr hWnd)
        {
            SetProp(hWnd, "NonRudeHWND", new IntPtr(1));
        }

        public static void EnableDpiAwareness()
        {
            try
            {
                SetProcessDpiAwarenessContext(new IntPtr(-4));
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }
    }

    public class PlatformScanner
    {
        // Window tops are re-read about 60 times a second on a fast thread. Controls inside windows
        // (UI Automation and child windows) are slow to query, so a second thread refreshes those in
        // the background. The fast thread re-applies the cached results relative to wherever each
        // window currently is, so everything follows a window while it is being dragged.
        private const int FastIntervalMs = 12;
        private const int IdleIntervalMs = 30;       // used while nothing on the screen is moving
        private const int DeepMinGapMs = 40;
        private const double MinSurface = 34;        // narrowest edge a caterpillar can stand on
        private const int MaxPlatforms = 300;
        private const int MaxSegs = 300;             // per window
        private const bool WalkOnText = true;        // false: only borders count, never the tops of words
        private const int MaxUiaWindows = 8;
        private const int BackgroundScansPerPass = 2;

        private readonly object _lock = new object();
        private readonly object _winLock = new object();
        private readonly object _cacheLock = new object();
        private List<Platform> _latest = new List<Platform>();
        private List<WinInfo> _windows = new List<WinInfo>();
        private readonly Dictionary<IntPtr, InnerCache> _inner = new Dictionary<IntPtr, InnerCache>();
        private volatile IconSet _iconSet = new IconSet();
        private bool _iconsScanned = false;
        private int _iconsStamp = 0;
        private volatile bool _running = true;
        private volatile bool _enabled = true;
        private IntPtr _overlayHwnd = IntPtr.Zero;
        private double _scaleX = 1.0;
        private double _scaleY = 1.0;
        private double _originX = 0;
        private double _originY = 0;
        private double _screenW = 1920;
        private double _screenH = 1080;
        private volatile Rect[] _ownArt = new Rect[0];   // where the overlay itself is drawing
        private volatile int _innerVersion;          // goes up whenever _inner changes
        private Thread _fastThread;
        private Thread _deepThread;

        // scratch data owned by the fast thread
        private readonly List<Rect> _occluders = new List<Rect>();
        private readonly List<Rect> _noOccluders = new List<Rect>();
        private readonly Dictionary<IntPtr, string> _classCache = new Dictionary<IntPtr, string>();
        private readonly StringBuilder _clsBuf = new StringBuilder(128);
        private int _classCacheStamp = Environment.TickCount;
        private double[] _segAL = new double[64];
        private double[] _segAR = new double[64];
        private double[] _segBL = new double[64];
        private double[] _segBR = new double[64];

        // scratch data owned by the deep thread
        private readonly Dictionary<IntPtr, Rect> _deepLast = new Dictionary<IntPtr, Rect>();
        private readonly ScreenPatch _patch = new ScreenPatch();

        private static readonly int RectSize = Marshal.SizeOf(typeof(NativeMethods.RECT));

        private static readonly HashSet<int> GoodControlTypes = new HashSet<int>
        {
            ControlType.Button.Id,
            ControlType.Edit.Id,
            ControlType.ComboBox.Id,
            ControlType.Tab.Id,
            ControlType.TabItem.Id,
            ControlType.ToolBar.Id,
            ControlType.MenuBar.Id,
            ControlType.MenuItem.Id,
            ControlType.ListItem.Id,
            ControlType.TreeItem.Id,
            ControlType.DataItem.Id,
            ControlType.Group.Id,
            ControlType.Pane.Id,
            ControlType.Header.Id,
            ControlType.HeaderItem.Id,
            ControlType.Image.Id,
            ControlType.Hyperlink.Id,
            ControlType.Text.Id,
            ControlType.TitleBar.Id,
            ControlType.Slider.Id,
            ControlType.ProgressBar.Id,
            ControlType.Document.Id,
            ControlType.Custom.Id,
            ControlType.CheckBox.Id,
            ControlType.RadioButton.Id,
            ControlType.SplitButton.Id,
            ControlType.List.Id,
            ControlType.Tree.Id,
            ControlType.DataGrid.Id,
            ControlType.Table.Id,
            ControlType.Menu.Id,
            ControlType.StatusBar.Id,
            ControlType.Spinner.Id,
            ControlType.Calendar.Id,
            ControlType.Window.Id
        };

        // Controls whose text or picture can be seen even when they have no border of their own
        private static readonly HashSet<int> InkTypes = new HashSet<int>
        {
            ControlType.Button.Id,
            ControlType.Edit.Id,
            ControlType.ComboBox.Id,
            ControlType.TabItem.Id,
            ControlType.MenuItem.Id,
            ControlType.ListItem.Id,
            ControlType.TreeItem.Id,
            ControlType.DataItem.Id,
            ControlType.Header.Id,
            ControlType.HeaderItem.Id,
            ControlType.Image.Id,
            ControlType.Hyperlink.Id,
            ControlType.Text.Id,
            ControlType.CheckBox.Id,
            ControlType.RadioButton.Id,
            ControlType.SplitButton.Id
        };

        // Containers that hide whatever is scrolled outside them
        private static readonly HashSet<int> ScrollingTypes = new HashSet<int>
        {
            ControlType.List.Id,
            ControlType.Tree.Id,
            ControlType.DataGrid.Id,
            ControlType.Table.Id,
            ControlType.Document.Id
        };

        private class WinInfo
        {
            public IntPtr Hwnd;
            public Rect Bounds;
            public string ClassName;
            public bool IsFullScreen;
            public bool IsTaskbar;
        }

        // A surface found inside a window, stored relative to the window's top-left corner
        private class RelSeg
        {
            public double L, R, Y;
            public Rect Source;      // the control it belongs to, also relative
        }

        // A control that might have an edge worth standing on, in screen coordinates
        private class Candidate
        {
            public Rect Bounds;
            public bool HasInk;      // shows text or a picture, which can be stood on if the control has no visible border
            public bool IsText;      // may hold several lines
        }

        private class InnerCache
        {
            public double Width, Height;
            public int Stamp;
            public int Calm;         // scans in a row that found nothing new
            public bool TopVisible = true;
            public RelSeg[] Segs;
        }

        // A desktop icon surface in screen coordinates
        private class IconSeg
        {
            public double L, R, Y;
        }

        private class IconSet
        {
            public IntPtr ListView = IntPtr.Zero;
            public IconSeg[] Segs = new IconSeg[0];
        }

        private class BfsNode
        {
            public AutomationElement El;
            public int Depth;
            public Rect Clip;     // the part of the screen this element's children can show up in
        }

        public void Start(IntPtr overlayHwnd, double scaleX, double scaleY, double originX, double originY, double screenW, double screenH)
        {
            _overlayHwnd = overlayHwnd;
            _scaleX = scaleX > 0 ? scaleX : 1.0;
            _scaleY = scaleY > 0 ? scaleY : 1.0;
            _originX = originX;
            _originY = originY;
            _screenW = screenW;
            _screenH = screenH;

            _fastThread = new Thread(FastLoop);
            _fastThread.IsBackground = true;
            _fastThread.Start();

            _deepThread = new Thread(DeepLoop);
            _deepThread.SetApartmentState(ApartmentState.MTA);
            _deepThread.IsBackground = true;
            _deepThread.Start();
        }

        public void UpdateScreenBounds(double originX, double originY, double screenW, double screenH)
        {
            _originX = originX;
            _originY = originY;
            _screenW = screenW;
            _screenH = screenH;
        }

        // Tells the scanner where the caterpillars, their food and the menu are, so it never mistakes them for edges
        public void SetOwnArt(Rect[] rects) { _ownArt = rects; }

        public void SetEnabled(bool enabled) { _enabled = enabled; }
        public void Stop() { _running = false; }

        public List<Platform> GetSnapshot()
        {
            lock (_lock) { return _latest; }
        }

        // ---------------------------------------------------------------- fast loop (window tops)

        private void FastLoop()
        {
            Stopwatch sw = new Stopwatch();
            List<WinInfo> built = null;
            IconSet builtIcons = null;
            int builtVersion = 0;
            double builtW = 0, builtH = 0, builtX = 0, builtY = 0;
            int quiet = 0;
            while (_running)
            {
                if (!_enabled)
                {
                    Thread.Sleep(120);
                    continue;
                }

                sw.Reset();
                sw.Start();
                try
                {
                    List<WinInfo> wins = EnumerateWindows();
                    lock (_winLock) { _windows = wins; }
                    int version = _innerVersion;
                    IconSet icons = _iconSet;
                    bool sameWindows = SameWindows(built, wins);
                    quiet = sameWindows ? quiet + 1 : 0;
                    if (!sameWindows || version != builtVersion || icons != builtIcons ||
                        builtW != _screenW || builtH != _screenH || builtX != _originX || builtY != _originY)
                    {
                        builtW = _screenW; builtH = _screenH; builtX = _originX; builtY = _originY;
                        List<Platform> found = BuildPlatforms(wins);
                        lock (_lock) { _latest = found; }
                        built = wins;
                        builtVersion = version;
                        builtIcons = icons;
                    }
                }
                catch { built = null; }

                int wait = (quiet > 80 ? IdleIntervalMs : FastIntervalMs) - (int)sw.ElapsedMilliseconds;
                Thread.Sleep(wait > 1 ? wait : 1);
            }
        }

        private static bool SameWindows(List<WinInfo> a, List<WinInfo> b)
        {
            if (a == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Hwnd != b[i].Hwnd || a[i].Bounds != b[i].Bounds) return false;
            }
            return true;
        }

        private bool TryGetWindowBounds(IntPtr hwnd, out Rect dip)
        {
            dip = Rect.Empty;
            NativeMethods.RECT r;
            if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out r, RectSize) != 0)
            {
                if (!NativeMethods.GetWindowRect(hwnd, out r)) return false;
            }

            double sx = _scaleX;
            double sy = _scaleY;
            dip = new Rect(
                r.Left / sx - _originX,
                r.Top / sy - _originY,
                Math.Max(0, (r.Right - r.Left) / sx),
                Math.Max(0, (r.Bottom - r.Top) / sy));
            return true;
        }

        private List<WinInfo> EnumerateWindows()
        {
            double sx = _scaleX;
            double sy = _scaleY;
            double ox = _originX;
            double oy = _originY;
            double W = _screenW;
            double H = _screenH;
            IntPtr overlay = _overlayHwnd;
            List<WinInfo> windows = new List<WinInfo>(32);

            int nowTick = Environment.TickCount;
            if (unchecked(nowTick - _classCacheStamp) > 8000 || _classCache.Count > 600)
            {
                _classCache.Clear();
                _classCacheStamp = nowTick;
            }

            NativeMethods.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (hWnd == overlay) return true;
                if (!NativeMethods.IsWindowVisible(hWnd)) return true;
                if (NativeMethods.IsIconic(hWnd)) return true;

                // cheap size and position test first, so the slower DWM calls only run for plausible windows
                NativeMethods.RECT raw;
                if (!NativeMethods.GetWindowRect(hWnd, out raw)) return true;
                if ((raw.Right - raw.Left) / sx < 50 || (raw.Bottom - raw.Top) / sy < 20) return true;
                if (raw.Right / sx - ox <= 4 || raw.Left / sx - ox >= W - 4 || raw.Bottom / sy - oy <= 4 || raw.Top / sy - oy >= H - 4) return true;

                int cloaked = 0;
                if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;

                string cls;
                if (!_classCache.TryGetValue(hWnd, out cls))
                {
                    _clsBuf.Length = 0;
                    NativeMethods.GetClassName(hWnd, _clsBuf, _clsBuf.Capacity);
                    cls = _clsBuf.ToString();
                    _classCache[hWnd] = cls;
                }
                if (cls == "Progman" || cls == "WorkerW" || cls == "Windows.UI.Core.CoreWindow")
                    return true;

                NativeMethods.RECT r;
                if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out r, RectSize) != 0)
                    r = raw;

                Rect dip = new Rect(
                    r.Left / sx - ox,
                    r.Top / sy - oy,
                    Math.Max(0, (r.Right - r.Left) / sx),
                    Math.Max(0, (r.Bottom - r.Top) / sy));

                if (dip.Width < 50 || dip.Height < 20) return true;
                if (dip.Right <= 4 || dip.Left >= W - 4 || dip.Bottom <= 4 || dip.Top >= H - 4) return true;

                int ex = NativeMethods.GetWindowLong(hWnd, NativeMethods.GWL_EXSTYLE);
                bool isTaskbar = cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
                if (!isTaskbar)
                {
                    // click-through overlays are not something to stand on, and must not hide what is under them
                    if ((ex & NativeMethods.WS_EX_TRANSPARENT) != 0) return true;

                    // a window completely behind another one has no visible edges
                    for (int i = 0; i < windows.Count; i++)
                    {
                        if (windows[i].Bounds.Contains(dip)) return true;
                    }
                }
                if (!isTaskbar && (ex & NativeMethods.WS_EX_TOOLWINDOW) != 0 && dip.Width < 180)
                    return true;

                bool isFs = !isTaskbar && dip.Width >= W * 0.94 && dip.Height >= H * 0.90;
                windows.Add(new WinInfo { Hwnd = hWnd, Bounds = dip, ClassName = cls, IsFullScreen = isFs, IsTaskbar = isTaskbar });
                return windows.Count < 40;
            }, IntPtr.Zero);

            return windows;
        }

        private List<Platform> BuildPlatforms(List<WinInfo> windows)
        {
            double sx = _scaleX;
            double sy = _scaleY;
            double ox = _originX;
            double oy = _originY;
            double W = _screenW;
            double H = _screenH;

            List<Platform> result = new List<Platform>(96);
            List<Rect> occluders = _occluders;
            occluders.Clear();
            bool fullScreenBlocksDesktop = false;

            InnerCache[] caches = new InnerCache[windows.Count];
            lock (_cacheLock)
            {
                for (int i = 0; i < windows.Count; i++)
                {
                    InnerCache found;
                    if (_inner.TryGetValue(windows[i].Hwnd, out found)) caches[i] = found;
                }
            }

            for (int i = 0; i < windows.Count; i++)
            {
                WinInfo w = windows[i];

                InnerCache ic = caches[i];
                if (w.Bounds.Top >= 20 && w.Bounds.Top <= H - 10 && (ic == null || ic.TopVisible))
                {
                    AddClippedSegment(result, occluders, w.Hwnd, Math.Max(2, w.Bounds.Left + 4), Math.Min(W - 2, w.Bounds.Right - 4), w.Bounds.Top, true, w.Bounds.Left, w.Bounds.Top);
                }

                if (ic != null && result.Count < MaxPlatforms &&
                    Math.Abs(ic.Width - w.Bounds.Width) <= 3 && Math.Abs(ic.Height - w.Bounds.Height) <= 3)
                {
                    ApplyInner(ic, w, occluders, result, W, H);
                }

                occluders.Add(w.Bounds);
                if (w.IsFullScreen && i == 0)
                {
                    fullScreenBlocksDesktop = true;
                    break;
                }
            }

            if (!fullScreenBlocksDesktop)
            {
                IntPtr tb = NativeMethods.FindWindow("Shell_TrayWnd", null);
                if (tb != IntPtr.Zero && NativeMethods.IsWindowVisible(tb))
                {
                    NativeMethods.RECT tr;
                    if (NativeMethods.GetWindowRect(tb, out tr))
                    {
                        double ty = tr.Top / sy - oy;
                        if (ty > 40 && ty < H - 4)
                        {
                            AddClippedSegment(result, _noOccluders, tb, Math.Max(2, tr.Left / sx - ox), Math.Min(W - 2, tr.Right / sx - ox), ty, true, tr.Left / sx - ox, ty);
                        }
                    }
                }

                IconSet icons = _iconSet;
                IconSeg[] iconSegs = icons.Segs;
                for (int k = 0; k < iconSegs.Length && result.Count < MaxPlatforms; k++)
                {
                    IconSeg seg = iconSegs[k];
                    double cl = Math.Max(2, seg.L);
                    double cr = Math.Min(W - 2, seg.R);
                    AddClippedSegment(result, occluders, icons.ListView, cl, cr, seg.Y, false, 0, 0);
                }
            }

            if (result.Count < 4)
            {
                double[] ys = { H * 0.24, H * 0.50, H * 0.74 };
                for (int k = 0; k < ys.Length; k++)
                {
                    double lx = (k % 2 == 0) ? W * 0.06 : W * 0.20;
                    double rx = (k % 2 == 0) ? W * 0.80 : W * 0.94;
                    result.Add(new Platform
                    {
                        Id = -100 - k,
                        Hwnd = IntPtr.Zero,
                        Left = lx,
                        Right = rx,
                        Y = ys[k],
                        IsFloor = false,
                        IsWindowTop = (k == 0)
                    });
                }
            }

            return result;
        }

        // Places the cached controls of a window relative to where the window is right now
        private void ApplyInner(InnerCache ic, WinInfo w, List<Rect> occluders, List<Platform> dest, double W, double H)
        {
            double minTop = Math.Max(18, w.Bounds.Top + (w.IsFullScreen ? 18 : 10));
            double maxBot = Math.Min(H - 8, w.Bounds.Bottom - 4);
            double left = w.Bounds.Left;
            double top = w.Bounds.Top;
            RelSeg[] segs = ic.Segs;

            for (int k = 0; k < segs.Length && dest.Count < MaxPlatforms; k++)
            {
                RelSeg s = segs[k];
                double t = top + s.Y;
                if (t < minTop || t > maxBot) continue;

                double cl = Math.Max(2, left + s.L);
                double cr = Math.Min(W - 2, left + s.R);
                AddClippedSegment(dest, occluders, w.Hwnd, cl, cr, t, false, left, top);
            }
        }

        // Adds the parts of a horizontal edge that can really be seen: not behind a window above it, and not
        // doubled up with an edge that is already there. originX/originY is the corner of the window it is in.
        private void AddClippedSegment(List<Platform> dest, List<Rect> occluders, IntPtr hwnd, double l, double r, double y, bool isWinTop, double originX, double originY)
        {
            if (r - l < MinSurface) return;
            if (r < 60 || l > _screenW - 60) return;      // a sliver at the screen side: no room to stay in view
            _segAL[0] = l;
            _segAR[0] = r;
            int n = 1;

            for (int i = 0; i < occluders.Count && n > 0; i++)
            {
                Rect occ = occluders[i];
                if (y >= occ.Top - 2 && y <= occ.Bottom + 2) n = CutSegments(n, occ.Left, occ.Right);
            }
            for (int k = 0; k < dest.Count && n > 0; k++)
            {
                Platform ex = dest[k];
                if (Math.Abs(ex.Y - y) < 11) n = CutSegments(n, ex.Left, ex.Right);
            }

            for (int s = 0; s < n; s++)
            {
                double sl = _segAL[s];
                double sr = _segAR[s];

                // Measured from the window's own corner, so an edge keeps its id while its window is dragged
                long pid = ((long)hwnd.ToInt64() << 21) ^ ((long)Math.Round((y - originY) / 4.0) << 11) ^ (long)Math.Round((sl - originX) / 16.0);
                dest.Add(new Platform
                {
                    Id = pid,
                    Hwnd = hwnd,
                    Left = sl,
                    Right = sr,
                    Y = y,
                    IsFloor = false,
                    IsWindowTop = isWinTop
                });
            }
        }

        // Cuts the range l..r out of the n pieces in _segAL/_segAR and returns how many usable pieces are left
        private int CutSegments(int n, double l, double r)
        {
            int m = 0;
            for (int s = 0; s < n; s++)
            {
                double sl = _segAL[s];
                double sr = _segAR[s];
                if (r <= sl || l >= sr)
                {
                    if (m < _segBL.Length) { _segBL[m] = sl; _segBR[m] = sr; m++; }
                }
                else
                {
                    if (l - sl >= MinSurface && m < _segBL.Length) { _segBL[m] = sl; _segBR[m] = l; m++; }
                    if (sr - r >= MinSurface && m < _segBL.Length) { _segBL[m] = r; _segBR[m] = sr; m++; }
                }
            }
            double[] swapL = _segAL; _segAL = _segBL; _segBL = swapL;
            double[] swapR = _segAR; _segAR = _segBR; _segBR = swapR;
            return m;
        }

        // ---------------------------------------------------------------- deep loop (controls inside windows)

        private void DeepLoop()
        {
            while (_running)
            {
                int wait;
                if (_enabled)
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    try { DeepPass(); }
                    catch { }
                    int spent = (int)sw.ElapsedMilliseconds;
                    // never keep UI Automation busy for more than about half of the time
                    wait = Math.Max(DeepMinGapMs, Math.Min(spent, 400));
                }
                else
                {
                    wait = 250;
                }
                Thread.Sleep(wait);
            }
        }

        private void DeepPass()
        {
            List<WinInfo> wins;
            lock (_winLock) { wins = _windows; }

            int uiaCount = 0;
            int backgroundScans = 0;
            List<IntPtr> alive = new List<IntPtr>(8);

            for (int i = 0; i < wins.Count && _running && _enabled; i++)
            {
                WinInfo w = wins[i];
                alive.Add(w.Hwnd);
                bool wantUia = w.IsTaskbar || uiaCount < MaxUiaWindows;
                bool front = w.IsTaskbar || uiaCount == 0;
                if (wantUia && !w.IsTaskbar) uiaCount++;

                // the front window is kept fresh; the ones behind it take turns, a couple in each pass
                if (!front && backgroundScans >= BackgroundScansPerPass) continue;
                if (RefreshInner(wins, i, front && !w.IsTaskbar, wantUia) && !front) backgroundScans++;
                if (w.IsFullScreen && i == 0) break;
            }

            // forget windows that have not been near the top for a while
            int now = Environment.TickCount;
            lock (_cacheLock)
            {
                List<IntPtr> dead = null;
                foreach (KeyValuePair<IntPtr, InnerCache> kv in _inner)
                {
                    if (!alive.Contains(kv.Key) && unchecked(now - kv.Value.Stamp) > 4000)
                    {
                        if (dead == null) dead = new List<IntPtr>();
                        dead.Add(kv.Key);
                    }
                }
                if (dead != null)
                {
                    for (int k = 0; k < dead.Count; k++) _inner.Remove(dead[k]);
                    _innerVersion++;
                }
            }

            List<IntPtr> gone = null;
            foreach (KeyValuePair<IntPtr, Rect> kv in _deepLast)
            {
                if (!alive.Contains(kv.Key))
                {
                    if (gone == null) gone = new List<IntPtr>();
                    gone.Add(kv.Key);
                }
            }
            if (gone != null)
            {
                for (int k = 0; k < gone.Count; k++) _deepLast.Remove(gone[k]);
            }

            if (_running && _enabled && (!_iconsScanned || unchecked(Environment.TickCount - _iconsStamp) > 900))
            {
                RefreshDesktopIcons();
                _iconsScanned = true;
                _iconsStamp = Environment.TickCount;
            }
        }

        // Returns true if the window was scanned
        private bool RefreshInner(List<WinInfo> wins, int index, bool front, bool wantUia)
        {
            WinInfo w = wins[index];
            // A window that is being dragged or resized is left alone until it settles. Its cached
            // controls keep following it in the meantime.
            Rect prev;
            bool moving = false;
            if (_deepLast.TryGetValue(w.Hwnd, out prev))
            {
                moving = Math.Abs(prev.Left - w.Bounds.Left) > 0.5 || Math.Abs(prev.Top - w.Bounds.Top) > 0.5 ||
                         Math.Abs(prev.Width - w.Bounds.Width) > 0.5 || Math.Abs(prev.Height - w.Bounds.Height) > 0.5;
            }
            _deepLast[w.Hwnd] = w.Bounds;
            if (moving) return false;

            InnerCache old;
            lock (_cacheLock) { _inner.TryGetValue(w.Hwnd, out old); }

            int now = Environment.TickCount;
            bool stale = old == null ||
                         Math.Abs(old.Width - w.Bounds.Width) > 3 || Math.Abs(old.Height - w.Bounds.Height) > 3 ||
                         unchecked(now - old.Stamp) > (front ? 250 : 800) * (1 + 0.2 * Math.Min(old.Calm, 10));
            if (!stale) return false;

            InnerCache fresh = ScanWindowInner(wins, index, old, wantUia, front || w.IsFullScreen);
            if (fresh != null)
            {
                if (old != null && SameSegs(old, fresh))
                {
                    old.Stamp = fresh.Stamp;      // nothing changed, so there is nothing to rebuild
                    old.Calm++;                   // and the next look can wait a little longer
                }
                else
                {
                    lock (_cacheLock) { _inner[w.Hwnd] = fresh; _innerVersion++; }
                }
            }
            else if (old != null)
            {
                old.Stamp = now;
            }
            return true;
        }

        private static bool SameSegs(InnerCache a, InnerCache b)
        {
            if (a.TopVisible != b.TopVisible || a.Width != b.Width || a.Height != b.Height || a.Segs.Length != b.Segs.Length) return false;
            for (int i = 0; i < a.Segs.Length; i++)
            {
                RelSeg p = a.Segs[i];
                RelSeg q = b.Segs[i];
                if (p.L != q.L || p.R != q.R || p.Y != q.Y) return false;
            }
            return true;
        }

        private InnerCache ScanWindowInner(List<WinInfo> wins, int index, InnerCache old, bool wantUia, bool deep)
        {
            WinInfo w = wins[index];
            Rect b0;
            if (!TryGetWindowBounds(w.Hwnd, out b0)) return null;

            List<Candidate> found = new List<Candidate>(128);
            if (wantUia) CollectUia(w, b0, found, deep);
            if (!w.IsTaskbar && _running) CollectChildWindows(w, b0, found);

            Rect[] own = _ownArt;
            ScreenPatch shot = _patch.Capture(b0, _scaleX, _scaleY, _originX, _originY, _screenW, _screenH) ? _patch : null;

            // If the window moved while it was being scanned, the positions are not trustworthy
            Rect b1;
            if (!TryGetWindowBounds(w.Hwnd, out b1)) return null;
            if (Math.Abs(b1.Left - b0.Left) > 1.0 || Math.Abs(b1.Top - b0.Top) > 1.0 ||
                Math.Abs(b1.Width - b0.Width) > 1.0 || Math.Abs(b1.Height - b0.Height) > 1.0)
                return null;

            InnerCache cache = new InnerCache();
            cache.Width = b0.Width;
            cache.Height = b0.Height;
            cache.Stamp = Environment.TickCount;
            KeepVisible(cache, found, shot, b0, wins, index, own, old);
            return cache;
        }

        // Apps report plenty of boxes nobody can see. This keeps only the edges that show up in the pixels
        // on the screen: a visible border, or failing that the top of the text or picture inside.
        private void KeepVisible(InnerCache cache, List<Candidate> found, ScreenPatch shot, Rect wb,
                                 List<WinInfo> wins, int index, Rect[] own, InnerCache old)
        {
            List<RelSeg> segs = new List<RelSeg>(64);
            List<Rect> hidden = new List<Rect>(own);
            for (int i = 0; i < index; i++) hidden.Add(wins[i].Bounds);
            HashSet<Rect> done = new HashSet<Rect>();
            List<Rect> near = new List<Rect>();
            List<double[]> edges = new List<double[]>();

            for (int i = 0; i < found.Count && segs.Count < MaxSegs; i++)
            {
                Rect b = found[i].Bounds;
                Rect source = new Rect(b.Left - wb.Left, b.Top - wb.Top, b.Width, b.Height);
                if (!done.Add(source)) continue;

                if (shot == null)
                {
                    AddRelSeg(segs, wb, b.Left, b.Right, b.Top, source);
                    continue;
                }
                // Something of ours is in front of it, so it can't be judged now: go by what was seen before
                if (old != null && Touches(own, b) && ReuseSegs(old, source, segs)) continue;

                near.Clear();
                for (int k = 0; k < hidden.Count; k++)
                {
                    if (hidden[k].IntersectsWith(b)) near.Add(hidden[k]);
                }
                edges.Clear();
                double l, r, y;
                if (shot.FindLine(b, near, 3, 9, 0.6, out l, out r, out y)) edges.Add(new double[] { l, r, y });
                if (WalkOnText && found[i].HasInk && (edges.Count == 0 || found[i].IsText))
                    shot.FindInk(b, near, found[i].IsText ? 12 : 1, MinSurface, edges);
                for (int k = 0; k < edges.Count; k++) AddRelSeg(segs, wb, edges[k][0], edges[k][1], edges[k][2], source);
            }
            cache.Segs = segs.ToArray();

            if (shot != null && wins[index].Bounds.Top >= 20 && !wins[index].IsTaskbar)
            {
                Rect top = new Rect(wb.Left + 8, wb.Top, Math.Max(0, wb.Width - 16), 4);
                if (old != null && Touches(own, top)) cache.TopVisible = old.TopVisible;
                else
                {
                    double l, r, y;
                    cache.TopVisible = shot.VisibleSamples(top, hidden) < 10 || shot.FindLine(top, hidden, 2, 5, 0.5, out l, out r, out y);
                }
            }
        }

        private static bool Touches(Rect[] rects, Rect b)
        {
            for (int i = 0; i < rects.Length; i++)
            {
                if (rects[i].IntersectsWith(b)) return true;
            }
            return false;
        }

        private static bool ReuseSegs(InnerCache old, Rect source, List<RelSeg> segs)
        {
            bool any = false;
            for (int i = 0; i < old.Segs.Length; i++)
            {
                Rect o = old.Segs[i].Source;
                if (Math.Abs(o.Left - source.Left) > 0.6 || Math.Abs(o.Top - source.Top) > 0.6 ||
                    Math.Abs(o.Width - source.Width) > 0.6 || Math.Abs(o.Height - source.Height) > 0.6) continue;
                segs.Add(old.Segs[i]);
                any = true;
            }
            return any;
        }

        // Asks for everything needed about an element in the same call that finds it. Each separate question
        // is a round trip to the other program, so this is several times cheaper than asking one by one.
        private static CacheRequest MakeUiaRequest()
        {
            CacheRequest req = new CacheRequest();
            req.Add(AutomationElement.IsOffscreenProperty);
            req.Add(AutomationElement.BoundingRectangleProperty);
            req.Add(AutomationElement.ControlTypeProperty);
            req.TreeScope = TreeScope.Element;
            return req;
        }

        private bool TryGetCachedBounds(AutomationElement el, out Rect dip)
        {
            dip = Rect.Empty;
            Rect br = el.Cached.BoundingRectangle;
            if (br.IsEmpty || double.IsNaN(br.Left) || double.IsInfinity(br.Left) || double.IsNaN(br.Width) || double.IsInfinity(br.Width))
                return false;
            dip = new Rect(br.Left / _scaleX - _originX, br.Top / _scaleY - _originY, br.Width / _scaleX, br.Height / _scaleY);
            return true;
        }

        private void CollectUia(WinInfo win, Rect wb, List<Candidate> dest, bool deep)
        {
            try
            {
                AutomationElement root = AutomationElement.FromHandle(win.Hwnd);
                if (root == null) return;

                TreeWalker walker = TreeWalker.ControlViewWalker;
                CacheRequest req = MakeUiaRequest();
                Queue<BfsNode> q = new Queue<BfsNode>();
                q.Enqueue(new BfsNode { El = root, Depth = 0, Clip = wb });

                int seen = 0;
                int maxNodes = deep ? 900 : 400;
                int maxDepth = deep ? 24 : 14;
                int sibLimit = deep ? 160 : 80;
                long timeCap = deep ? 260 : 160;
                Stopwatch budget = Stopwatch.StartNew();

                while (q.Count > 0)
                {
                    BfsNode cur = q.Dequeue();
                    try
                    {
                        AutomationElement child = walker.GetFirstChild(cur.El, req);
                        for (int sib = 0; child != null && sib < sibLimit; sib++)
                        {
                            if (++seen > maxNodes || dest.Count >= 2 * MaxSegs || budget.ElapsedMilliseconds >= timeCap || !_running) return;

                            Rect clip = cur.Clip;
                            bool showsChildren = true;
                            Rect b;
                            if (TryGetCachedBounds(child, out b) && b.Width > 0 && b.Height > 0)
                            {
                                ControlType ct = child.Cached.ControlType;
                                if (!child.Cached.IsOffscreen) AddUiaEdge(b, ct, wb, clip, dest);
                                if (ct != null && ScrollingTypes.Contains(ct.Id))
                                {
                                    clip.Intersect(b);
                                    showsChildren = !clip.IsEmpty;
                                }
                            }
                            if (showsChildren && cur.Depth + 1 < maxDepth)
                                q.Enqueue(new BfsNode { El = child, Depth = cur.Depth + 1, Clip = clip });

                            child = walker.GetNextSibling(child, req);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // Keeps the top edge of a control if it is a kind worth standing on and really in view
        private static void AddUiaEdge(Rect b, ControlType ct, Rect wb, Rect clip, List<Candidate> dest)
        {
            if (ct == null || !GoodControlTypes.Contains(ct.Id)) return;
            if (b.Height < 8 || (b.Width > wb.Width * 0.95 && b.Height > wb.Height * 0.84)) return;
            if (b.Top < clip.Top || b.Top > clip.Bottom) return;     // scrolled out of view
            b.Intersect(clip);
            if (b.IsEmpty || b.Width < MinSurface) return;
            bool text = ct.Id == ControlType.Text.Id || ct.Id == ControlType.Hyperlink.Id;
            dest.Add(new Candidate { Bounds = b, HasInk = InkTypes.Contains(ct.Id), IsText = text });
        }

        private static void AddRelSeg(List<RelSeg> dest, Rect wb, double l, double r, double y, Rect source)
        {
            l = Math.Max(wb.Left + 2, l);
            r = Math.Min(wb.Right - 2, r);
            if (r - l < MinSurface) return;
            dest.Add(new RelSeg { L = l - wb.Left, R = r - wb.Left, Y = y - wb.Top, Source = source });
        }

        private void CollectChildWindows(WinInfo win, Rect wb, List<Candidate> dest)
        {
            double sx = _scaleX;
            double sy = _scaleY;
            double ox = _originX;
            double oy = _originY;
            int count = 0;

            NativeMethods.EnumChildWindows(win.Hwnd, delegate(IntPtr child, IntPtr lp)
            {
                if (++count > 200 || dest.Count >= 2 * MaxSegs) return false;
                if (!NativeMethods.IsWindowVisible(child)) return true;

                NativeMethods.RECT cr;
                if (!NativeMethods.GetWindowRect(child, out cr)) return true;

                double l = cr.Left / sx - ox;
                double t = cr.Top / sy - oy;
                double ri = cr.Right / sx - ox;
                double bt = cr.Bottom / sy - oy;
                double cw = ri - l;
                double chh = bt - t;

                if (chh >= 14 && !(cw > wb.Width * 0.95 && chh > wb.Height * 0.85) && t >= wb.Top && t <= wb.Bottom)
                {
                    Rect b = new Rect(l, t, Math.Max(0, cw), chh);
                    b.Intersect(wb);
                    if (!b.IsEmpty && b.Width >= MinSurface) dest.Add(new Candidate { Bounds = b });
                }
                return true;
            }, IntPtr.Zero);
        }

        private IntPtr FindDesktopListView()
        {
            IntPtr defView = IntPtr.Zero;
            IntPtr progman = NativeMethods.FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                defView = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            }

            if (defView == IntPtr.Zero)
            {
                NativeMethods.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    IntPtr child = NativeMethods.FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (child != IntPtr.Zero)
                    {
                        defView = child;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }

            if (defView == IntPtr.Zero) return IntPtr.Zero;
            return NativeMethods.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        }

        private void RefreshDesktopIcons()
        {
            double H = _screenH;

            IconSet newSet = new IconSet();
            List<IconSeg> list = new List<IconSeg>();
            try
            {
                IntPtr lv = FindDesktopListView();
                if (lv != IntPtr.Zero && NativeMethods.IsWindowVisible(lv))
                {
                    newSet.ListView = lv;
                    AutomationElement root = AutomationElement.FromHandle(lv);
                    if (root != null)
                    {
                        TreeWalker walker = TreeWalker.ControlViewWalker;
                        CacheRequest req = MakeUiaRequest();
                        AutomationElement item = walker.GetFirstChild(root, req);
                        Stopwatch budget = Stopwatch.StartNew();
                        int scanned = 0;

                        while (item != null && scanned < 250 && list.Count < 200 && budget.ElapsedMilliseconds < 300 && _running)
                        {
                            scanned++;
                            try
                            {
                                Rect b;
                                if (!item.Cached.IsOffscreen && TryGetCachedBounds(item, out b) &&
                                    b.Width >= MinSurface + 8 && b.Width <= 260 && b.Height >= 30 && b.Height <= 220)
                                {
                                    double iconY = b.Top + 4.0;
                                    if (iconY >= 12 && iconY <= H - 14)
                                        {
                                        // the picture in the middle, not the see-through box around it
                                        double half = Math.Min(26, 0.5 * b.Width - 4);
                                        double mid = b.Left + 0.5 * b.Width;
                                        list.Add(new IconSeg { L = mid - half, R = mid + half, Y = iconY });
                                    }
                                }
                            }
                            catch { }

                            try { item = walker.GetNextSibling(item, req); }
                            catch { break; }
                        }
                    }
                }
            }
            catch { }

            newSet.Segs = list.ToArray();
            if (!SameIcons(_iconSet, newSet)) _iconSet = newSet;
        }

        private static bool SameIcons(IconSet a, IconSet b)
        {
            if (a.ListView != b.ListView || a.Segs.Length != b.Segs.Length) return false;
            for (int i = 0; i < a.Segs.Length; i++)
            {
                IconSeg p = a.Segs[i];
                IconSeg q = b.Segs[i];
                if (p.L != q.L || p.R != q.R || p.Y != q.Y) return false;
            }
            return true;
        }
    }

    // A copy of the pixels in part of the screen, for checking which edges can really be seen.
    // Goes in and out in overlay coordinates; works in screen pixels inside.
    internal sealed class ScreenPatch
    {
        // Kept from one capture to the next, because a screenful of pixels is a lot of memory to keep asking for
        private int[] _px = new int[0];
        private Drawing.Bitmap _bmp;
        private int _x, _y, _w, _h;
        private double _sx, _sy, _ox, _oy;

        // Returns false if there is no picture (locked screen, for example): the caller does without
        public bool Capture(Rect area, double sx, double sy, double ox, double oy, double screenW, double screenH)
        {
            area.Inflate(5, 5);
            area.Intersect(new Rect(0, 0, screenW, screenH));
            if (area.IsEmpty) return false;
            _sx = sx; _sy = sy; _ox = ox; _oy = oy;
            _x = (int)Math.Floor((area.Left + ox) * sx);
            _y = (int)Math.Floor((area.Top + oy) * sy);
            _w = (int)Math.Floor(area.Width * sx);
            _h = (int)Math.Floor(area.Height * sy);
            if (_w < 8 || _h < 8) return false;
            try
            {
                if (_bmp == null || _bmp.Width < _w || _bmp.Height < _h)
                {
                    int bw = Math.Max(_w, _bmp != null ? _bmp.Width : 0);
                    int bh = Math.Max(_h, _bmp != null ? _bmp.Height : 0);
                    if (_bmp != null) _bmp.Dispose();
                    _bmp = null;
                    _bmp = new Drawing.Bitmap(bw, bh, Drawing.Imaging.PixelFormat.Format32bppRgb);
                }
                if (_px.Length < _w * _h) _px = new int[_bmp.Width * _bmp.Height];

                using (Drawing.Graphics g = Drawing.Graphics.FromImage(_bmp))
                    g.CopyFromScreen(_x, _y, 0, 0, new Drawing.Size(_w, _h));
                Drawing.Imaging.BitmapData data = _bmp.LockBits(new Drawing.Rectangle(0, 0, _w, _h),
                    Drawing.Imaging.ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppRgb);
                try
                {
                    for (int row = 0; row < _h; row++)
                        Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)row * data.Stride), _px, row * _w, _w);
                }
                finally { _bmp.UnlockBits(data); }
                return true;
            }
            catch { return false; }
        }

        private int PxX(double x) { return (int)Math.Round((x + _ox) * _sx) - _x; }
        private int PxY(double y) { return (int)Math.Round((y + _oy) * _sy) - _y; }
        private double DipX(int x) { return (x + _x) / _sx - _ox; }
        private double DipY(int y) { return (y + _y) / _sy - _oy; }

        private static int Diff(int a, int b)
        {
            int r = Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255));
            int g = Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255));
            int bl = Math.Abs((a & 255) - (b & 255));
            return Math.Max(r, Math.Max(g, bl));
        }

        // Which pixel columns of a row band are in plain view
        private bool[] OpenColumns(int x0, int x1, double top, double bottom, List<Rect> hidden)
        {
            bool[] open = new bool[x1 - x0];
            for (int i = 0; i < open.Length; i++) open[i] = true;
            for (int k = 0; k < hidden.Count; k++)
            {
                Rect h = hidden[k];
                if (h.Bottom < top || h.Top > bottom) continue;
                int a = Math.Max(0, PxX(h.Left) - x0);
                int b = Math.Min(open.Length, PxX(h.Right) - x0 + 1);
                for (int i = a; i < b; i++) open[i] = false;
            }
            return open;
        }

        public int VisibleSamples(Rect b, List<Rect> hidden)
        {
            int x0 = Math.Max(0, PxX(b.Left));
            int x1 = Math.Min(_w, PxX(b.Right));
            if (x1 <= x0 || PxY(b.Top) < 1) return 0;
            bool[] open = OpenColumns(x0, x1, b.Top - 3, b.Top + 3, hidden);
            int n = 0;
            for (int i = 0; i < open.Length; i++) if (open[i]) n++;
            return n;
        }

        // Looks for a horizontal line or colour change along the top of b, within reach pixels of it
        public bool FindLine(Rect b, List<Rect> hidden, int reach, int contrast, double share, out double l, out double r, out double y)
        {
            l = r = y = 0;
            int x0 = Math.Max(0, PxX(b.Left));
            int x1 = Math.Min(_w, PxX(b.Right));
            if (x1 - x0 < 8) return false;
            bool[] open = OpenColumns(x0, x1, b.Top - reach, b.Top + reach, hidden);
            int step = Math.Max(1, (x1 - x0) / 160);
            int total = 0;
            for (int i = 0; i < open.Length; i += step) if (open[i]) total++;
            if (total < 8) return false;

            int mid = PxY(b.Top);
            int bestHits = 0, bestRow = -1;
            for (int d = 0; d <= 2 * reach; d++)
            {
                int row = mid + ((d & 1) == 0 ? -d / 2 : (d + 1) / 2);      // nearest rows first
                if (row < 1 || row >= _h) continue;
                int hits = 0;
                for (int i = 0; i < open.Length; i += step)
                {
                    int at = row * _w + x0 + i;
                    if (open[i] && Diff(_px[at], _px[at - _w]) >= contrast) hits++;
                }
                if (hits > bestHits) { bestHits = hits; bestRow = row; }
            }
            if (bestRow < 0 || bestHits < share * total) return false;

            int first = -1, last = -1;
            for (int i = 0; i < open.Length; i++)
            {
                int at = bestRow * _w + x0 + i;
                if (!open[i] || Diff(_px[at], _px[at - _w]) < contrast) continue;
                if (first < 0) first = i;
                last = i;
            }
            l = DipX(x0 + first);
            r = DipX(x0 + last + 1);
            y = DipY(bestRow);
            return true;
        }

        // Finds the tops of the lines of text (or of a picture) inside b, as { left, right, top }
        public void FindInk(Rect b, List<Rect> hidden, int maxLines, double minWidth, List<double[]> dest)
        {
            const int Contrast = 40;
            int x0 = Math.Max(0, PxX(b.Left));
            int x1 = Math.Min(_w, PxX(b.Right));
            int y0 = Math.Max(0, PxY(b.Top));
            int y1 = Math.Min(_h, PxY(b.Bottom));
            if (x1 - x0 < 8 || y1 - y0 < 5) return;
            y1 = Math.Min(y1, y0 + 900);
            bool[] open = OpenColumns(x0, x1, b.Top, b.Bottom, hidden);

            // the most common colour in a sprinkling of pixels is the background
            Dictionary<int, int> tally = new Dictionary<int, int>();
            int back = 0, backCount = 0;
            int sx = Math.Max(1, (x1 - x0) / 40);
            int sy = Math.Max(1, (y1 - y0) / 20);
            for (int y = y0; y < y1; y += sy)
            {
                for (int i = 0; i < open.Length; i += sx)
                {
                    if (!open[i]) continue;
                    int c = _px[y * _w + x0 + i] & 0xFFFFFF;
                    int n;
                    tally.TryGetValue(c, out n);
                    tally[c] = ++n;
                    if (n > backCount) { backCount = n; back = c; }
                }
            }
            if (backCount == 0) return;

            int lines = 0;
            int start = -1;
            for (int y = y0; y <= y1 && lines < maxLines; y++)
            {
                bool ink = false;
                for (int i = 0; y < y1 && i < open.Length; i++)
                {
                    if (open[i] && Diff(_px[y * _w + x0 + i], back) >= Contrast) { ink = true; break; }
                }
                if (ink)
                {
                    if (start < 0) start = y;
                }
                else if (start >= 0)
                {
                    if (y - start >= 5)      // thinner than this is an underline, not letters
                    {
                        AddInkRuns(x0, start, y, open, back, Contrast, minWidth, dest);
                        lines++;
                    }
                    start = -1;
                }
            }
        }

        // Splits one line at wide gaps, so there is always something to see underfoot
        private void AddInkRuns(int x0, int top, int bottom, bool[] open, int back, int contrast, double minWidth, List<double[]> dest)
        {
            int gap = (int)(24 * _sx);
            int first = -1, last = -1, runTop = bottom;
            for (int i = 0; i <= open.Length; i++)
            {
                int inkAt = -1;
                if (i < open.Length && open[i])
                {
                    for (int y = top; y < bottom; y++)
                    {
                        if (Diff(_px[y * _w + x0 + i], back) >= contrast) { inkAt = y; break; }
                    }
                }
                if (first >= 0 && (i == open.Length || (inkAt >= 0 && i - last > gap)))
                {
                    double l = DipX(x0 + first);
                    double r = DipX(x0 + last + 1);
                    if (r - l >= minWidth) dest.Add(new double[] { l, r, DipY(runTop) });
                    first = -1;
                    runTop = bottom;
                }
                if (inkAt >= 0)
                {
                    if (first < 0) first = i;
                    last = i;
                    if (inkAt < runTop) runTop = inkAt;
                }
            }
        }
    }

    // One picture on the overlay. Windows only has to repaint the parts of the screen where a layer changed.
    public class ArtLayer : DrawingVisual
    {
        public object Subject;       // what is drawn on it, null when it is empty
        public double[] Look;        // the values it was drawn with, null if it has to be redrawn every frame

        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) { return null; }
        protected override GeometryHitTestResult HitTestCore(GeometryHitTestParameters hitTestParameters) { return null; }
    }

    // Everything that moves is drawn here, each thing on a layer of its own. With a single drawing for
    // all of them, every frame would repaint the whole area between the caterpillars furthest apart.
    public class OverlayCanvas : FrameworkElement
    {
        private readonly VisualCollection _layers;
        private int _used;

        public OverlayCanvas() { _layers = new VisualCollection(this); }

        protected override int VisualChildrenCount { get { return _layers.Count; } }
        protected override Visual GetVisualChild(int index) { return _layers[index]; }

        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters)
        {
            return new PointHitTestResult(this, hitTestParameters.HitPoint);
        }

        public void BeginFrame() { _used = 0; }

        // The next layer up, to be drawn on and closed
        public DrawingContext NextLayer(object subject)
        {
            return NextLayer(subject, null);
        }

        // The same for something that often stays still: null if it still looks the way it was last drawn
        public DrawingContext NextLayer(object subject, params double[] look)
        {
            if (_used == _layers.Count) _layers.Add(new ArtLayer());
            ArtLayer layer = (ArtLayer)_layers[_used++];
            if (look != null && layer.Subject == subject && SameLook(layer.Look, look)) return null;
            layer.Subject = subject;
            layer.Look = look;
            return layer.RenderOpen();
        }

        // Wipes the layers this frame had no use for
        public void EndFrame()
        {
            for (int i = _used; i < _layers.Count; i++)
            {
                ArtLayer layer = (ArtLayer)_layers[i];
                if (layer.Subject == null) continue;
                layer.Subject = null;
                layer.Look = null;
                layer.RenderOpen().Close();
            }
        }

        private static bool SameLook(double[] a, double[] b)
        {
            if (a == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }

    // ==================== INTERACTIVE HSV COLOR WHEEL ====================

    public class ColorWheelControl : FrameworkElement
    {
        public event EventHandler ColorChanged;

        private const int WheelSize = 148;

        // The middle of the wheel stays white and then eases into colour slowly, so the light pastel
        // shades get a big share of the wheel instead of a tiny dot in the centre.
        private const double LightCore = 0.12;
        private const double LightCurve = 1.8;

        // Darkest brightness the "Light" slider offers
        private const double MinPickBrightness = 0.25;

        private WriteableBitmap _bmp;
        private double _hue = 195.0;
        private double _sat = 0.36;
        private double _radFrac;
        private double _val = 0.98;
        private bool _dragging;

        public ColorWheelControl()
        {
            Width = WheelSize;
            Height = WheelSize;
            Cursor = Cursors.Cross;
            _radFrac = SatToRadius(_sat);
            RebuildBitmap();
        }

        // t is the distance from the centre as a fraction of the wheel radius (0..1)
        public static double RadiusToSat(double t)
        {
            if (t <= LightCore) return 0.0;
            if (t >= 1.0) return 1.0;
            return Math.Pow((t - LightCore) / (1.0 - LightCore), LightCurve);
        }

        public static double SatToRadius(double s)
        {
            if (s <= 0.0) return 0.0;
            if (s >= 1.0) return 1.0;
            return LightCore + (1.0 - LightCore) * Math.Pow(s, 1.0 / LightCurve);
        }

        public Color SelectedColor { get { return HsvToRgb(_hue, _sat, _val); } }

        public double Brightness
        {
            get { return _val; }
            set
            {
                double nv = value < 0.18 ? 0.18 : (value > 1.0 ? 1.0 : value);
                if (Math.Abs(nv - _val) > 0.001)
                {
                    _val = nv;
                    RebuildBitmap();
                    InvalidateVisual();
                    RaiseChanged();
                }
            }
        }

        // Moves the marker (and the brightness) to a colour picked from somewhere else, e.g. the screen
        public void SetColor(Color c)
        {
            double r = c.R / 255.0;
            double g = c.G / 255.0;
            double b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double delta = max - min;

            double h = _hue;
            if (delta > 0.0001)
            {
                if (max == r) h = 60.0 * (((g - b) / delta) % 6.0);
                else if (max == g) h = 60.0 * (((b - r) / delta) + 2.0);
                else h = 60.0 * (((r - g) / delta) + 4.0);
                if (h < 0) h += 360.0;
            }

            double s = max > 0.0001 ? delta / max : 0.0;
            double v = max < MinPickBrightness ? MinPickBrightness : max;

            bool brightnessChanged = Math.Abs(v - _val) > 0.001;
            _hue = h;
            _sat = s;
            _radFrac = SatToRadius(s);
            _val = v;
            if (brightnessChanged) RebuildBitmap();
            InvalidateVisual();
            RaiseChanged();
        }

        // Lets a live picker put the wheel back exactly as it was if the pick is cancelled
        public double[] SaveState()
        {
            return new double[] { _hue, _radFrac, _val };
        }

        public void RestoreState(double[] state)
        {
            if (state == null || state.Length < 3) return;
            _hue = state[0];
            _radFrac = state[1];
            _sat = RadiusToSat(_radFrac);
            _val = state[2];
            RebuildBitmap();
            InvalidateVisual();
            RaiseChanged();
        }

        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters)
        {
            return new PointHitTestResult(this, hitTestParameters.HitPoint);
        }

        private void RebuildBitmap()
        {
            if (_bmp == null)
            {
                _bmp = new WriteableBitmap(WheelSize, WheelSize, 96, 96, PixelFormats.Bgra32, null);
            }

            byte[] pixels = new byte[WheelSize * WheelSize * 4];
            double cx = WheelSize * 0.5;
            double cy = WheelSize * 0.5;
            double rad = WheelSize * 0.5 - 3.0;

            for (int y = 0; y < WheelSize; y++)
            {
                double dy = y - cy;
                for (int x = 0; x < WheelSize; x++)
                {
                    double dx = x - cx;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    if (dist <= rad + 1.0)
                    {
                        double t = dist / rad;
                        if (t > 1.0) t = 1.0;
                        double sat = RadiusToSat(t);
                        double ang = Math.Atan2(dy, dx) * 180.0 / Math.PI;
                        if (ang < 0) ang += 360.0;
                        Color c = HsvToRgb(ang, sat, _val);
                        byte alpha = dist <= rad ? (byte)255 : (byte)Math.Max(0, Math.Min(255, (int)((rad + 1.0 - dist) * 255.0)));

                        int idx = (y * WheelSize + x) * 4;
                        pixels[idx + 0] = c.B;
                        pixels[idx + 1] = c.G;
                        pixels[idx + 2] = c.R;
                        pixels[idx + 3] = alpha;
                    }
                }
            }
            _bmp.WritePixels(new Int32Rect(0, 0, WheelSize, WheelSize), pixels, WheelSize * 4, 0);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawImage(_bmp, new Rect(0, 0, WheelSize, WheelSize));

            double cx = WheelSize * 0.5;
            double cy = WheelSize * 0.5;
            double rad = WheelSize * 0.5 - 3.0;

            Pen rim = new Pen(new SolidColorBrush(Color.FromRgb(210, 185, 210)), 1.5);
            dc.DrawEllipse(null, rim, new Point(cx, cy), rad + 0.5, rad + 0.5);

            double a = _hue * Math.PI / 180.0;
            double mx = cx + Math.Cos(a) * _radFrac * rad;
            double my = cy + Math.Sin(a) * _radFrac * rad;

            dc.DrawEllipse(new SolidColorBrush(SelectedColor), new Pen(Brushes.Black, 2.8), new Point(mx, my), 6.5, 6.5);
            dc.DrawEllipse(null, new Pen(Brushes.White, 1.6), new Point(mx, my), 5.6, 5.6);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _dragging = true;
            CaptureMouse();
            UpdateFromPoint(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging) UpdateFromPoint(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            _dragging = false;
            base.OnLostMouseCapture(e);
        }

        private void UpdateFromPoint(Point p)
        {
            double cx = WheelSize * 0.5;
            double cy = WheelSize * 0.5;
            double rad = WheelSize * 0.5 - 3.0;
            double dx = p.X - cx;
            double dy = p.Y - cy;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            double t = dist / rad;
            if (t > 1.0) t = 1.0;
            _radFrac = t;
            _sat = RadiusToSat(t);
            double ang = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            if (ang < 0) ang += 360.0;
            _hue = ang;
            InvalidateVisual();
            RaiseChanged();
        }

        private void RaiseChanged()
        {
            if (ColorChanged != null) ColorChanged(this, EventArgs.Empty);
        }

        public static Color HsvToRgb(double h, double s, double v)
        {
            h = ((h % 360.0) + 360.0) % 360.0;
            double c = v * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = v - c;
            double r1 = 0, g1 = 0, b1 = 0;

            if (h < 60) { r1 = c; g1 = x; }
            else if (h < 120) { r1 = x; g1 = c; }
            else if (h < 180) { g1 = c; b1 = x; }
            else if (h < 240) { g1 = x; b1 = c; }
            else if (h < 300) { r1 = x; b1 = c; }
            else { r1 = c; b1 = x; }

            byte r = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((r1 + m) * 255.0)));
            byte g = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((g1 + m) * 255.0)));
            byte b = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((b1 + m) * 255.0)));
            return Color.FromRgb(r, g, b);
        }
    }

    // ==================== LIVE SCREEN COLOUR PICKER ====================
    // No screenshot and no zoom: while picking, the colour of the real pixel under the pointer is read
    // continuously (so video or animations keep updating), a small swatch follows the pointer, and
    // the click that finishes the pick is caught so it never reaches the program underneath.

    internal sealed class LiveScreenSampler : IDisposable
    {
        private IntPtr _dc;

        public LiveScreenSampler()
        {
            _dc = NativeMethods.GetDC(IntPtr.Zero);
        }

        public bool TryGet(int x, int y, out Color color)
        {
            color = Colors.Black;
            if (_dc == IntPtr.Zero) return false;
            uint cr = NativeMethods.GetPixel(_dc, x, y);
            if (cr == 0xFFFFFFFF) return false;
            color = Color.FromRgb((byte)(cr & 0xFF), (byte)((cr >> 8) & 0xFF), (byte)((cr >> 16) & 0xFF));
            return true;
        }

        public void Dispose()
        {
            if (_dc != IntPtr.Zero)
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, _dc);
                _dc = IntPtr.Zero;
            }
        }
    }

    // Small click-through label that follows the pointer and shows the colour under it
    internal sealed class PickerTipForm : Forms.Form
    {
        private const int TipW = 118;
        private const int TipH = 32;

        private readonly Drawing.Font _font = new Drawing.Font("Consolas", 10f, Drawing.FontStyle.Bold);
        private readonly Drawing.SolidBrush _brush = new Drawing.SolidBrush(Drawing.Color.Black);
        private Drawing.Color _color = Drawing.Color.Black;

        public PickerTipForm()
        {
            AutoScaleMode = Forms.AutoScaleMode.None;
            FormBorderStyle = Forms.FormBorderStyle.None;
            StartPosition = Forms.FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Size = new Drawing.Size(TipW, TipH);
            BackColor = Drawing.Color.FromArgb(32, 32, 32);
            Opacity = 0.97;
            SetStyle(Forms.ControlStyles.AllPaintingInWmPaint | Forms.ControlStyles.UserPaint | Forms.ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override Forms.CreateParams CreateParams
        {
            get
            {
                Forms.CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000020 | 0x08000000 | 0x00000080;   // transparent to clicks, no activation, tool window
                return cp;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _font.Dispose();
                _brush.Dispose();
            }
            base.Dispose(disposing);
        }

        public void UpdateTip(Drawing.Point pointer, Color color)
        {
            Drawing.Color c = Drawing.Color.FromArgb(color.R, color.G, color.B);
            bool changed = c != _color;
            _color = c;

            Drawing.Rectangle area = Forms.Screen.FromPoint(pointer).Bounds;
            int x = pointer.X + 22;
            int y = pointer.Y + 22;
            if (x + TipW > area.Right) x = pointer.X - 22 - TipW;
            if (y + TipH > area.Bottom) y = pointer.Y - 22 - TipH;

            if (Left != x || Top != y) Location = new Drawing.Point(x, y);
            if (changed) Invalidate();
        }

        protected override void OnPaint(Forms.PaintEventArgs e)
        {
            Drawing.Graphics g = e.Graphics;
            g.Clear(Drawing.Color.FromArgb(32, 32, 32));
            _brush.Color = _color;
            g.FillRectangle(_brush, 5, 5, 22, 22);
            g.DrawRectangle(Drawing.Pens.White, 5, 5, 21, 21);
            string hex = string.Format("#{0:X2}{1:X2}{2:X2}", _color.R, _color.G, _color.B);
            g.DrawString(hex, _font, Drawing.Brushes.White, 32, 7);
            g.DrawRectangle(Drawing.Pens.Gray, 0, 0, TipW - 1, TipH - 1);
        }
    }

    // Practically invisible full-screen window that owns the mouse while picking
    internal sealed class LivePickerForm : Forms.Form
    {
        private readonly Forms.Timer _timer = new Forms.Timer();
        private readonly LiveScreenSampler _sampler = new LiveScreenSampler();
        private readonly PickerTipForm _tip = new PickerTipForm();
        private readonly Action<Color> _onHover;
        private Color _lastColor = Colors.Black;
        private bool _hasColor;

        public bool Picked;
        public Color PickedColor = Colors.White;

        public LivePickerForm(Action<Color> onHover)
        {
            _onHover = onHover;

            AutoScaleMode = Forms.AutoScaleMode.None;
            FormBorderStyle = Forms.FormBorderStyle.None;
            StartPosition = Forms.FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Drawing.Color.Black;
            Opacity = 0.005;
            Cursor = Forms.Cursors.Cross;
            Bounds = Forms.SystemInformation.VirtualScreen;

            _timer.Interval = 15;
            _timer.Tick += OnTick;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            NativeMethods.KeepTaskbarVisible(Handle);
            base.OnHandleCreated(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Stop();
                _timer.Dispose();
                _sampler.Dispose();
                _tip.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            _tip.Show();
            OnTick(this, EventArgs.Empty);
            _timer.Start();
        }

        protected override void OnFormClosing(Forms.FormClosingEventArgs e)
        {
            _timer.Stop();
            _tip.Hide();
            base.OnFormClosing(e);
        }

        private void OnTick(object sender, EventArgs e)
        {
            Drawing.Point p = MousePosition;
            Color c;
            if (_sampler.TryGet(p.X, p.Y, out c))
            {
                if (!_hasColor || c != _lastColor)
                {
                    _lastColor = c;
                    _hasColor = true;
                    if (_onHover != null) _onHover(c);
                }
            }
            if (_hasColor) _tip.UpdateTip(p, _lastColor);
        }

        private void PickHere()
        {
            Drawing.Point p = MousePosition;
            Color c;
            if (_sampler.TryGet(p.X, p.Y, out c))
            {
                PickedColor = c;
                Picked = true;
            }
            else if (_hasColor)
            {
                PickedColor = _lastColor;
                Picked = true;
            }
            Close();
        }

        private void Nudge(int dx, int dy)
        {
            Drawing.Point p = MousePosition;
            Forms.Cursor.Position = new Drawing.Point(p.X + dx, p.Y + dy);
            OnTick(this, EventArgs.Empty);
        }

        protected override void OnMouseDown(Forms.MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == Forms.MouseButtons.Left) PickHere();
            else if (e.Button == Forms.MouseButtons.Right) Close();
        }

        protected override void OnKeyDown(Forms.KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Forms.Keys.Escape) { Close(); e.Handled = true; }
            else if (e.KeyCode == Forms.Keys.Enter || e.KeyCode == Forms.Keys.Space) { PickHere(); e.Handled = true; }
            else if (e.KeyCode == Forms.Keys.Left) { Nudge(-1, 0); e.Handled = true; }
            else if (e.KeyCode == Forms.Keys.Right) { Nudge(1, 0); e.Handled = true; }
            else if (e.KeyCode == Forms.Keys.Up) { Nudge(0, -1); e.Handled = true; }
            else if (e.KeyCode == Forms.Keys.Down) { Nudge(0, 1); e.Handled = true; }
        }
    }

    internal static class ScreenColorPicker
    {
        // Runs the live picker. onHover is called with the colour under the pointer whenever it changes.
        public static bool TryPick(Action<Color> onHover, out Color color)
        {
            color = Colors.White;
            try
            {
                using (LivePickerForm form = new LivePickerForm(onHover))
                {
                    form.ShowDialog();
                    if (form.Picked)
                    {
                        color = form.PickedColor;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }
    }

    // ==================== GLOW ====================

    // The light around a glowing caterpillar: an even halo that follows the outline of the body and fades
    // out smoothly. Drawn behind the body, in the same coordinates as the body shape.
    public class GlowArt
    {
        public const double CenterY = -21;
        public const double Reach = 68;      // how far the light gets from the centre
        private const double Spread = 27;    // how far it gets from the edge of the body

        // The halo is one picture, worked out pixel by pixel. Building it from many faint layers instead goes
        // wrong on Windows: each layer is rounded to whole colour steps, and the errors add up to a different hue.
        private static readonly Rect Area = new Rect(-68, -70, 136, 96);
        private const int PixelsPerUnit = 2;
        private static double[] _strength;   // 0 to 1 for each pixel, the same for every caterpillar

        private readonly BitmapSource _halo;

        public GlowArt(Color body, Geometry shape)
        {
            if (_strength == null) _strength = MeasureStrength(shape);
            Color c = LightFrom(body);
            byte[] px = new byte[_strength.Length * 4];
            for (int i = 0; i < _strength.Length; i++)
            {
                double k = _strength[i];
                px[4 * i] = (byte)Math.Round(c.B * k);
                px[4 * i + 1] = (byte)Math.Round(c.G * k);
                px[4 * i + 2] = (byte)Math.Round(c.R * k);
                px[4 * i + 3] = (byte)Math.Round(255 * k);
            }
            int w = (int)Area.Width * PixelsPerUnit, h = (int)Area.Height * PixelsPerUnit;
            _halo = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
            _halo.Freeze();
        }

        // Strongest at the outline of the body, fading evenly to nothing with the distance from it
        private static double[] MeasureStrength(Geometry shape)
        {
            List<Point> outline = new List<Point>();
            foreach (PathFigure f in shape.GetFlattenedPathGeometry(0.1, ToleranceType.Absolute).Figures)
            {
                outline.Add(f.StartPoint);
                foreach (PathSegment seg in f.Segments)
                {
                    PolyLineSegment many = seg as PolyLineSegment;
                    LineSegment one = seg as LineSegment;
                    if (many != null) outline.AddRange(many.Points);
                    else if (one != null) outline.Add(one.Point);
                }
            }

            int w = (int)Area.Width * PixelsPerUnit, h = (int)Area.Height * PixelsPerUnit;
            double[] strength = new double[w * h];
            for (int i = 0; i < strength.Length; i++)
            {
                double x = Area.X + (i % w + 0.5) / PixelsPerUnit;
                double y = Area.Y + (i / w + 0.5) / PixelsPerUnit;
                double nearest = double.MaxValue;
                bool inside = false;
                for (int k = 0; k < outline.Count; k++)
                {
                    Point p = outline[k], q = outline[(k + 1) % outline.Count];
                    double dx = q.X - p.X, dy = q.Y - p.Y, len = dx * dx + dy * dy;
                    double t = len > 0 ? Math.Max(0, Math.Min(1, ((x - p.X) * dx + (y - p.Y) * dy) / len)) : 0;
                    double ex = x - p.X - t * dx, ey = y - p.Y - t * dy;
                    nearest = Math.Min(nearest, ex * ex + ey * ey);
                    if ((p.Y > y) != (q.Y > y) && x < p.X + (y - p.Y) * dx / dy) inside = !inside;
                }
                double near = inside ? 1 : Math.Max(0, 1 - Math.Sqrt(nearest) / Spread);
                strength[i] = 0.75 * near * near;
            }
            return strength;
        }

        // time is in 60ths of a second
        public void Draw(DrawingContext dc, double time)
        {
            double pulse = 1 + 0.02 * Math.Sin(0.045 * time);
            MatrixTransform t = new MatrixTransform(pulse, 0, 0, pulse, 0, CenterY * (1 - pulse));
            t.Freeze();
            dc.PushTransform(t);
            dc.DrawImage(_halo, Area);
            dc.Pop();
        }

        // The colour of a caterpillar that glows: as bright as it gets. Strong colours go fully neon, while
        // light ones (pastels and white) stay light.
        public static Color Neon(Color c)
        {
            double sat = Saturation(c);
            if (sat > 0.45) sat = Math.Min(1, 0.45 + (sat - 0.45) * 2.75);   // fully neon from 0.65 up
            return Lit(c, sat);
        }

        // The light has the same hue as the body, but is a stronger tint so that it shows around light ones too
        private static Color LightFrom(Color body)
        {
            double sat = Saturation(body);
            return Lit(body, Math.Min(1, sat + Math.Min(0.35, 1.5 * sat)));
        }

        private static double Saturation(Color c)
        {
            double max = Math.Max(c.R, Math.Max(c.G, c.B));
            double min = Math.Min(c.R, Math.Min(c.G, c.B));
            return max > 0 ? (max - min) / max : 0;
        }

        // The same hue at full brightness, with the given saturation
        private static Color Lit(Color c, double sat)
        {
            double max = Math.Max(c.R, Math.Max(c.G, c.B));
            double min = Math.Min(c.R, Math.Min(c.G, c.B));
            double range = max - min;
            if (range < 1) return Colors.White;

            double r = 255 * (1 - sat * (max - c.R) / range);
            double g = 255 * (1 - sat * (max - c.G) / range);
            double b = 255 * (1 - sat * (max - c.B) / range);

            // pure blue and violet look dark on a screen, so lift them towards white until they look lit
            double lum = 0.299 * r + 0.587 * g + 0.114 * b;
            double lift = lum < 105 ? (105 - lum) / (255 - lum) : 0;
            return Color.FromRgb(Lift(r, lift), Lift(g, lift), Lift(b, lift));
        }

        private static byte Lift(double v, double amount) { return (byte)Math.Round(v + (255 - v) * amount); }
    }

    // ==================== LIVE MINI CATERPILLAR PREVIEW ====================

    public class MiniCaterpillarPreview : FrameworkElement
    {
        public Color BodyColor = Color.FromRgb(165, 228, 250);
        public Color BorderColor = MonsterPreset.ComputeDarkerBorder(Color.FromRgb(165, 228, 250));
        public TraitFlags PreviewTraits = TraitFlags.None;

        public MiniCaterpillarPreview()
        {
            Width = 140;
            Height = 98;
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Color.FromRgb(252, 246, 252)),
                new Pen(new SolidColorBrush(Color.FromRgb(228, 206, 228)), 1.5),
                new Rect(0, 0, Width, Height), 12, 12);

            double scale = ((PreviewTraits & TraitFlags.Child) != 0) ? 0.80 : 1.12;

            dc.PushClip(new RectangleGeometry(new Rect(1, 1, Width - 2, Height - 2), 11, 11));   // keeps the glow in the box
            dc.PushTransform(new TranslateTransform(Width * 0.52, Height - 14));
            dc.PushTransform(new ScaleTransform(scale, scale));

            SolidColorBrush bodyBrush = new SolidColorBrush(BodyColor);
            Pen borderPen = new Pen(new SolidColorBrush(BorderColor), 2.6);
            borderPen.LineJoin = PenLineJoin.Round;
            borderPen.StartLineCap = PenLineCap.Round;
            borderPen.EndLineCap = PenLineCap.Round;

            StreamGeometry body = new StreamGeometry();
            using (StreamGeometryContext ctx = body.Open())
            {
                ctx.BeginFigure(new Point(-32, -40), true, true);
                ctx.LineTo(new Point(-27, -40), true, false);
                ctx.BezierTo(new Point(-20, -39), new Point(-16, -26), new Point(-11, -25), true, false);
                ctx.LineTo(new Point(31, -22), true, false);
                ctx.QuadraticBezierTo(new Point(36.5, -21), new Point(38, -15.5), true, false);
                ctx.QuadraticBezierTo(new Point(37.5, -10), new Point(30, -5.5), true, false);
                ctx.LineTo(new Point(-21, -9), true, false);
                ctx.BezierTo(new Point(-30, -11), new Point(-36, -18), new Point(-37.5, -25.5), true, false);
                ctx.BezierTo(new Point(-37.5, -34), new Point(-36, -40), new Point(-32, -40), true, false);
            }
            if ((PreviewTraits & TraitFlags.Glow) != 0) new GlowArt(BodyColor, body).Draw(dc, 0);
            dc.DrawGeometry(bodyBrush, borderPen, body);

            Pen legPen = new Pen(new SolidColorBrush(Color.FromRgb(86, 76, 86)), 2.2);
            legPen.StartLineCap = PenLineCap.Round;
            legPen.EndLineCap = PenLineCap.Round;
            StreamGeometry legs = new StreamGeometry();
            using (StreamGeometryContext ctx = legs.Open())
            {
                for (int i = 0; i < 11; i++)
                {
                    double lx = 5.15 * i - 22.5;
                    double ty = 0.36 * i - 9.2;
                    double r = lx + ((i % 2 == 0) ? 1.2 : -1.2);
                    double l = -1.2;
                    ctx.BeginFigure(new Point(lx, ty), false, false);
                    ctx.LineTo(new Point(r, l), true, false);
                    ctx.BezierTo(new Point(r - 4.2, l + 0.4), new Point(r - 4.2, l - 3.4), new Point(r - 0.1, l - 2.2), true, false);
                }
            }
            dc.DrawGeometry(null, legPen, legs);

            Pen blk = new Pen(Brushes.Black, 1.9);
            blk.StartLineCap = PenLineCap.Round;
            blk.EndLineCap = PenLineCap.Round;
            StreamGeometry ant = new StreamGeometry();
            using (StreamGeometryContext ctx = ant.Open())
            {
                ctx.BeginFigure(new Point(-32.5, -39.5), false, false);
                ctx.QuadraticBezierTo(new Point(-34, -47), new Point(-26.5, -49.5), true, false);
                ctx.BeginFigure(new Point(-37.5, -31), false, false);
                ctx.QuadraticBezierTo(new Point(-43.5, -35.5), new Point(-46, -28), true, false);
            }
            dc.DrawGeometry(null, blk, ant);
            dc.DrawEllipse(Brushes.Black, null, new Point(-26.5, -49.5), 1.8, 1.8);
            dc.DrawEllipse(Brushes.Black, null, new Point(-46, -28), 1.8, 1.8);

            dc.DrawEllipse(Brushes.White, null, new Point(-33.4, -28.1), 2.4, 2.4);
            dc.DrawEllipse(Brushes.White, null, new Point(-26.0, -32.3), 4.5, 4.5);
            dc.DrawEllipse(Brushes.Black, null, new Point(-32.9, -27.9), 0.95, 0.95);
            dc.DrawEllipse(Brushes.Black, null, new Point(-26.0, -32.2), 1.35, 1.35);

            StreamGeometry smile = new StreamGeometry();
            using (StreamGeometryContext ctx = smile.Open())
            {
                ctx.BeginFigure(new Point(-34.2, -24.2), false, false);
                ctx.QuadraticBezierTo(new Point(-28.8, -20.5), new Point(-24, -27.2), true, false);
            }
            dc.DrawGeometry(null, blk, smile);

            if ((PreviewTraits & TraitFlags.Sparkly) != 0)
            {
                Pen gold = new Pen(new SolidColorBrush(Color.FromRgb(235, 195, 70)), 1.0);
                DrawPreviewStar(dc, 22, -38, 7.0, Brushes.White, gold);
                DrawPreviewStar(dc, -4, -46, 5.2, new SolidColorBrush(Color.FromRgb(255, 245, 170)), gold);
                DrawPreviewStar(dc, 38, -27, 4.8, Brushes.White, borderPen);
                DrawPreviewStar(dc, -24, -54, 4.0, bodyBrush, gold);
            }

            dc.Pop();
            dc.Pop();
            dc.Pop();
        }

        private static void DrawPreviewStar(DrawingContext dc, double cx, double cy, double r, Brush fill, Pen stroke)
        {
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(65, 255, 248, 190)), null, new Point(cx, cy), r * 1.15, r * 1.15);
            double inner = r * 0.28;
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open())
            {
                ctx.BeginFigure(new Point(cx, cy - r), true, true);
                ctx.LineTo(new Point(cx + inner, cy - inner), true, false);
                ctx.LineTo(new Point(cx + r, cy), true, false);
                ctx.LineTo(new Point(cx + inner, cy + inner), true, false);
                ctx.LineTo(new Point(cx, cy + r), true, false);
                ctx.LineTo(new Point(cx - inner, cy + inner), true, false);
                ctx.LineTo(new Point(cx - r, cy), true, false);
                ctx.LineTo(new Point(cx - inner, cy - inner), true, false);
            }
            dc.DrawGeometry(fill, stroke, g);
        }
    }

    // ==================== CUSTOM CATERPILLAR CONFIGURATOR ====================

    public class CustomCaterpillarDialog : Window
    {
        public MonsterPreset ResultPreset { get; private set; }

        private ColorWheelControl _wheel;
        private Slider _brightSlider;
        private MiniCaterpillarPreview _preview;
        private TextBlock _hexLabel;
        private TextBox _nameBox;
        private readonly List<CheckBox> _traitChecks = new List<CheckBox>();
        private readonly int _customNumber;

        private class TraitOption
        {
            public TraitFlags Flag;
            public string Label;
            public string Tip;
            public TraitOption(TraitFlags f, string l, string t) { Flag = f; Label = l; Tip = t; }
        }

        private static readonly TraitOption[] Options = new TraitOption[]
        {
            new TraitOption(TraitFlags.Fearless,    "Fearless",     "Never worried near ledges, takes bolder jumps"),
            new TraitOption(TraitFlags.Slow,        "Slow",         "Chill walking and slow-motion jumps"),
            new TraitOption(TraitFlags.Sleepy,      "Sleepy",       "Curls up for naps with floating Zzz"),
            new TraitOption(TraitFlags.FleesMouse,  "Mouse-shy",    "Bolts away from your mouse at full speed"),
            new TraitOption(TraitFlags.Zoomy,       "Zoomy",        "Fast runner and energetic jumper"),
            new TraitOption(TraitFlags.CursorBuddy, "Cursor buddy", "Follows and hangs out near your mouse"),
            new TraitOption(TraitFlags.Foodie,      "Foodie",       "Sprints to snacks and eats fast"),
            new TraitOption(TraitFlags.Climber,     "Climber",      "Prefers high toolbars and window tops"),
            new TraitOption(TraitFlags.CloudHopper, "Floaty",       "Low-gravity jumps and soft landings"),
            new TraitOption(TraitFlags.Clumsy,      "Clumsy",       "Trips off edges and tumbles more often"),
            new TraitOption(TraitFlags.Social,      "Friendly",     "Likes hanging out near other caterpillars"),
            new TraitOption(TraitFlags.Child,       "Child",        "Smaller child caterpillar with quicker steps"),
            new TraitOption(TraitFlags.Bouncy,      "Bouncy",       "Does extra little hops when landing"),
            new TraitOption(TraitFlags.Crybaby,     "Dramatic",     "Cries easily from small drops with extra tears"),
            new TraitOption(TraitFlags.Sparkly,     "Sparkly",      "Shimmers with glowing star sparkles"),
            new TraitOption(TraitFlags.Glow,        "Glow",         "Brightens its colour and shines light all around. Strong colours turn neon, light ones stay light")
        };

        public CustomCaterpillarDialog(int customNumber)
        {
            _customNumber = customNumber;
            Title = "Configure Your Own Caterpillar";
            Width = 415;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fffaff"));
            FontFamily = new FontFamily("Segoe UI");

            StackPanel root = new StackPanel();
            root.Margin = new Thickness(16);

            TextBlock hdr = new TextBlock();
            hdr.Text = "Configure Your Own Caterpillar";
            hdr.FontSize = 15.5;
            hdr.FontWeight = FontWeights.Bold;
            hdr.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3d2b3d"));
            hdr.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(hdr);

            Grid nameRow = new Grid();
            nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nameRow.Margin = new Thickness(0, 0, 0, 12);

            TextBlock nameLbl = new TextBlock();
            nameLbl.Text = "Name:";
            nameLbl.FontWeight = FontWeights.SemiBold;
            nameLbl.VerticalAlignment = VerticalAlignment.Center;
            nameLbl.Margin = new Thickness(0, 0, 8, 0);
            nameLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4d384d"));
            Grid.SetColumn(nameLbl, 0);
            nameRow.Children.Add(nameLbl);

            _nameBox = new TextBox();
            _nameBox.Text = "Buddy " + customNumber;
            _nameBox.MaxLength = 24;
            _nameBox.FontSize = 13;
            _nameBox.Padding = new Thickness(6, 3, 6, 3);
            Grid.SetColumn(_nameBox, 1);
            nameRow.Children.Add(_nameBox);
            root.Children.Add(nameRow);

            Grid colorSection = new Grid();
            colorSection.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            colorSection.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            colorSection.Margin = new Thickness(0, 0, 0, 12);

            StackPanel wheelCol = new StackPanel();
            wheelCol.HorizontalAlignment = HorizontalAlignment.Center;

            _wheel = new ColorWheelControl();
            _wheel.ColorChanged += delegate(object s, EventArgs e) { RefreshPreview(); };
            wheelCol.Children.Add(_wheel);

            Grid brightRow = new Grid();
            brightRow.Width = 152;
            brightRow.Margin = new Thickness(0, 6, 0, 0);
            brightRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            brightRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock brLbl = new TextBlock();
            brLbl.Text = "Light";
            brLbl.FontSize = 11;
            brLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#5c425b"));
            brLbl.VerticalAlignment = VerticalAlignment.Center;
            brLbl.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(brLbl, 0);
            brightRow.Children.Add(brLbl);

            _brightSlider = new Slider();
            _brightSlider.Minimum = 0.25;
            _brightSlider.Maximum = 1.0;
            _brightSlider.Value = 0.98;
            _brightSlider.VerticalAlignment = VerticalAlignment.Center;
            _brightSlider.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> e)
            {
                _wheel.Brightness = _brightSlider.Value;
            };
            Grid.SetColumn(_brightSlider, 1);
            brightRow.Children.Add(_brightSlider);
            wheelCol.Children.Add(brightRow);

            Button pickBtn = new Button();
            pickBtn.Content = "Pick from screen";
            pickBtn.ToolTip = "Move over anything on your screen to preview its colour live, click to use it (Esc or right-click cancels)";
            pickBtn.Width = 152;
            pickBtn.Margin = new Thickness(0, 8, 0, 0);
            pickBtn.Padding = new Thickness(8, 3, 8, 3);
            pickBtn.FontSize = 11;
            pickBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#efe4ff"));
            pickBtn.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#c4aae8"));
            pickBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3d2b3d"));
            pickBtn.Click += OnPickFromScreen;
            wheelCol.Children.Add(pickBtn);

            Grid.SetColumn(wheelCol, 0);
            colorSection.Children.Add(wheelCol);

            StackPanel prevCol = new StackPanel();
            prevCol.VerticalAlignment = VerticalAlignment.Center;
            prevCol.HorizontalAlignment = HorizontalAlignment.Center;

            TextBlock prevLbl = new TextBlock();
            prevLbl.Text = "Preview";
            prevLbl.FontSize = 11.5;
            prevLbl.FontWeight = FontWeights.SemiBold;
            prevLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#5c425b"));
            prevLbl.HorizontalAlignment = HorizontalAlignment.Center;
            prevLbl.Margin = new Thickness(0, 0, 0, 5);
            prevCol.Children.Add(prevLbl);

            _preview = new MiniCaterpillarPreview();
            prevCol.Children.Add(_preview);

            _hexLabel = new TextBlock();
            _hexLabel.FontSize = 11.5;
            _hexLabel.FontFamily = new FontFamily("Consolas");
            _hexLabel.HorizontalAlignment = HorizontalAlignment.Center;
            _hexLabel.Margin = new Thickness(0, 5, 0, 0);
            _hexLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#5c425b"));
            prevCol.Children.Add(_hexLabel);

            TextBlock autoNote = new TextBlock();
            autoNote.Text = "Edge darkens automatically";
            autoNote.FontSize = 10;
            autoNote.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8a6e89"));
            autoNote.HorizontalAlignment = HorizontalAlignment.Center;
            prevCol.Children.Add(autoNote);

            Grid.SetColumn(prevCol, 1);
            colorSection.Children.Add(prevCol);
            root.Children.Add(colorSection);

            TextBlock trLbl = new TextBlock();
            trLbl.Text = "Characteristics (hover any for info):";
            trLbl.FontWeight = FontWeights.SemiBold;
            trLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4d384d"));
            trLbl.Margin = new Thickness(0, 0, 0, 6);
            root.Children.Add(trLbl);

            UniformGrid grid = new UniformGrid();
            grid.Columns = 2;

            for (int i = 0; i < Options.Length; i++)
            {
                TraitOption opt = Options[i];
                CheckBox cb = new CheckBox();
                cb.Content = opt.Label;
                cb.ToolTip = opt.Tip;
                cb.Tag = opt;
                cb.Margin = new Thickness(2, 3, 6, 3);
                cb.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3d2b3d"));
                cb.Checked += delegate(object s, RoutedEventArgs e) { RefreshPreview(); };
                cb.Unchecked += delegate(object s, RoutedEventArgs e) { RefreshPreview(); };
                _traitChecks.Add(cb);
                grid.Children.Add(cb);
            }
            root.Children.Add(grid);

            StackPanel btnRow = new StackPanel();
            btnRow.Orientation = Orientation.Horizontal;
            btnRow.HorizontalAlignment = HorizontalAlignment.Right;
            btnRow.Margin = new Thickness(0, 14, 0, 0);

            Button cancelBtn = new Button();
            cancelBtn.Content = "Cancel";
            cancelBtn.Padding = new Thickness(14, 6, 14, 6);
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);
            cancelBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                DialogResult = false;
                Close();
            };
            btnRow.Children.Add(cancelBtn);

            Button spawnBtn = new Button();
            spawnBtn.Content = "Spawn Caterpillar";
            spawnBtn.FontWeight = FontWeights.Bold;
            spawnBtn.Padding = new Thickness(14, 6, 14, 6);
            spawnBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fdd3fb"));
            spawnBtn.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ddb4dc"));
            spawnBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3d2b3d"));
            spawnBtn.Click += OnSpawnClick;
            btnRow.Children.Add(spawnBtn);

            root.Children.Add(btnRow);
            Content = root;

            RefreshPreview();
        }

        // Live screen picker: the colour under the pointer shows on the wheel and the preview as you move
        // around, a click keeps it, Esc or a right-click puts everything back.
        private void OnPickFromScreen(object sender, RoutedEventArgs e)
        {
            double[] saved = _wheel.SaveState();
            Color picked;
            bool ok = ScreenColorPicker.TryPick(delegate(Color live) { ShowPickedColor(live); }, out picked);
            if (ok)
            {
                ShowPickedColor(picked);
            }
            else
            {
                _wheel.RestoreState(saved);
                SyncBrightnessSlider();
            }
            Activate();
        }

        private void ShowPickedColor(Color c)
        {
            _wheel.SetColor(c);
            SyncBrightnessSlider();
        }

        private void SyncBrightnessSlider()
        {
            double v = _wheel.Brightness;
            if (v < _brightSlider.Minimum) v = _brightSlider.Minimum;
            if (v > _brightSlider.Maximum) v = _brightSlider.Maximum;
            if (Math.Abs(_brightSlider.Value - v) > 0.0005) _brightSlider.Value = v;
        }

        private TraitFlags CollectSelectedTraits(out string desc)
        {
            TraitFlags flags = TraitFlags.None;
            List<string> labels = new List<string>();
            for (int i = 0; i < _traitChecks.Count; i++)
            {
                if (_traitChecks[i].IsChecked == true)
                {
                    TraitOption opt = (TraitOption)_traitChecks[i].Tag;
                    flags |= opt.Flag;
                    labels.Add(opt.Label);
                }
            }
            desc = labels.Count > 0 ? string.Join(", ", labels.ToArray()) : "Classic explorer";
            return flags;
        }

        private Color BodyColorFor(TraitFlags flags)
        {
            Color c = _wheel.SelectedColor;
            return (flags & TraitFlags.Glow) != 0 ? GlowArt.Neon(c) : c;
        }

        private void RefreshPreview()
        {
            if (_wheel == null || _preview == null) return;
            string dummy;
            TraitFlags flags = CollectSelectedTraits(out dummy);
            Color body = BodyColorFor(flags);
            _preview.BodyColor = body;
            _preview.BorderColor = MonsterPreset.ComputeDarkerBorder(body);
            _preview.PreviewTraits = flags;
            _preview.InvalidateVisual();
            _hexLabel.Text = string.Format("#{0:X2}{1:X2}{2:X2}", body.R, body.G, body.B);
        }

        private void OnSpawnClick(object sender, RoutedEventArgs e)
        {
            string name = (_nameBox.Text ?? "").Trim();
            if (name.Length == 0) name = "Buddy " + _customNumber;

            string desc;
            TraitFlags flags = CollectSelectedTraits(out desc);
            Color body = BodyColorFor(flags);
            Color border = MonsterPreset.ComputeDarkerBorder(body);

            ResultPreset = new MonsterPreset("custom_" + _customNumber, flags, name, desc, body, border, false, true);
            DialogResult = true;
            Close();
        }
    }

    // ==================== MAIN OVERLAY WINDOW ====================

    public class MainWindow : Window
    {
        private readonly MonsterPreset[] _presets = new MonsterPreset[]
        {
            new MonsterPreset("p0", TraitFlags.None,                                             "Pink",   "Classic — slows down & worries near edges",    Hex("#fdd3fb"), Hex("#ddb4dc"), true,  false),
            new MonsterPreset("p1", TraitFlags.Fearless,                                         "Yellow", "Fearless — bold jumps, calm at edges",         Hex("#fef0a0"), Hex("#dfc264"), true,  false),
            new MonsterPreset("p2", TraitFlags.Slow | TraitFlags.Sleepy | TraitFlags.FleesMouse, "Green",  "Slow & sleepy (naps), bolts from mouse",       Hex("#bdf2b5"), Hex("#8ac882"), true,  false),
            new MonsterPreset("p3", TraitFlags.Zoomy,                                            "Blue",   "Zoomy — walks & hops fast, rarely pauses",     Hex("#bce4ff"), Hex("#86b8dc"), false, false),
            new MonsterPreset("p4", TraitFlags.CursorBuddy,                                      "Purple", "Loves you — follows & stays near your mouse",  Hex("#dfc2ff"), Hex("#b08ad9"), false, false),
            new MonsterPreset("p5", TraitFlags.Foodie,                                           "Orange", "Foodie — sprints to snacks & eats fast",       Hex("#ffd2a6"), Hex("#de9e62"), false, false),
            new MonsterPreset("p6", TraitFlags.Climber,                                          "Red",    "Climber — loves high toolbars & window tops",  Hex("#ffb5be"), Hex("#dc7a87"), false, false),
            new MonsterPreset("p7", TraitFlags.CloudHopper | TraitFlags.Fearless,                "White",  "Floaty — low-gravity jumps & soft landings",   Hex("#f2f5fc"), Hex("#bcc6dc"), false, false)
        };

        private readonly Dictionary<string, Monster> _activeByKey = new Dictionary<string, Monster>();
        private readonly Dictionary<string, Button> _swatchButtons = new Dictionary<string, Button>();
        private readonly List<Monster> _monsterList = new List<Monster>();
        private int _customCounter = 0;

        private readonly PlatformScanner _scanner = new PlatformScanner();
        private List<Platform> _platforms = new List<Platform>();
        private readonly Random _rng = new Random();

        private FoodItem _apple;
        private readonly List<FoodItem> _subs = new List<FoodItem>();
        private double _appleTimer = 360;

        private readonly List<Rect> _ownArt = new List<Rect>();
        private DrinkScene _drink;
        private int _drinksWaiting;

        private readonly List<Particle> _particles = new List<Particle>();

        private OverlayCanvas _canvas;
        private Border _hudPanel;
        private StackPanel _hudExtras;
        private WrapPanel _customRow;
        private Button _toggleBtn;
        private TextBlock _traitLabel;

        // Taskbar tray widget
        private Forms.NotifyIcon _trayIcon;
        private IntPtr _trayIconHandle = IntPtr.Zero;
        private Forms.ToolStripMenuItem _trayToggleItem;

        private IntPtr _overlayHwnd = IntPtr.Zero;
        private bool _enabled = true;
        private bool _menuVisible = false;
        private bool _dialogOpen = false;
        private double _originX;
        private double _originY;
        private double _screenW;
        private double _screenH;
        private double _scaleX = 1.0;
        private double _scaleY = 1.0;

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _lastMs;
        private DispatcherTimer _upkeep;
        private double _tickCount;
        private TimeSpan _lastRenderingTime = TimeSpan.MinValue;

        private double _mouseX = -9999;
        private double _mouseY = -9999;
        private bool _mouseActive;
        private Monster _dragMonster;
        private double _dragOx, _dragOy, _dragVx, _dragVy, _dragLx, _dragLy, _dragLastMs;
        private FoodItem _dragSub;
        private double _dragSubOx, _dragSubOy;
        private bool _parachutes;

        private bool _clickThrough;
        private bool _draggingHud;
        private Point _hudDragStart;
        private double _hudStartRight, _hudStartBottom;
        private double _hudRight = 14;
        private double _hudBottom = 58;

        private readonly Pen _legPen;
        private readonly Pen _blackPen2;
        private readonly Pen _blackPen19;
        private readonly Pen _eatAntPen;
        private readonly SolidColorBrush _eatAntBrush;
        private readonly SolidColorBrush _tearBrush;
        private readonly SolidColorBrush _mouthDark;
        private readonly SolidColorBrush _tongueBrush;
        private readonly Pen _tongueLinePen;
        private readonly Pen _sleepMouthPen;
        private readonly Pen _sparklePen;
        private readonly SolidColorBrush _sparkleHaloBrush;
        private readonly Typeface _zTypeface;
        private readonly SolidColorBrush _zBrush;
        private readonly Color[] _subCrumbColors;
        private readonly Color[] _appleCrumbColors;
        private readonly Color[] _sparkleGoldColors;
        private readonly Color[] _drinkDropColors;

        private static readonly double[] SubBiteCutX = { 74, 50, 16, -32 };
        private static readonly double[] SubEatOffset = { 86, 74, 50, 16, -28 };
        private static readonly double[] SubBiteTimes = { 54, 116, 178, 240, 302 };
        private static readonly double[] TomatoXs = { -65, -18, 6, 48 };
        private static readonly double[][] CheeseQuads = {
            new double[] { -56,-15.5, -23,-13.5, -29,-9, -52,-11 },
            new double[] { -11,-15.5,  25,-13.5,  19,-9,  -7,-11 },
            new double[] {  21,-15.5,  62,-14,    55,-9.5, 25,-11 }
        };
        private static readonly double[] BunSlices = { -68, -52, -36, -20, -4, 12, 28, 44, 60 };

        private static Color Hex(string h)
        {
            return (Color)ColorConverter.ConvertFromString(h);
        }

        public MainWindow()
        {
            Title = "Caterpillar Overlay";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = null;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            SyncScreenBounds();

            _legPen = MakePen("#564c56", 2.2);
            _blackPen2 = MakePen("#000000", 2.0);
            _blackPen19 = MakePen("#000000", 1.9);
            _eatAntPen = MakePen("#420a10", 1.9);
            _eatAntBrush = MakeBrush("#420a10");
            _tearBrush = MakeBrush("#8ed6ec");
            _mouthDark = MakeBrush("#463946");
            _tongueBrush = MakeBrush("#79607b");
            _tongueLinePen = MakePen("#463946", 0.9);
            _sleepMouthPen = MakePen("#000000", 1.6);
            _sparklePen = MakePen("#e6bf40", 0.95);
            _sparkleHaloBrush = new SolidColorBrush(Color.FromArgb(75, 255, 248, 195));
            _sparkleHaloBrush.Freeze();
            _zTypeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            _zBrush = MakeBrush("#5a9a54");

            _subCrumbColors = new Color[]
            {
                Hex("#fce39e"), Hex("#fde0bc"), Hex("#82e224"), Hex("#ec1c30"), Hex("#ffec1c")
            };
            _appleCrumbColors = new Color[]
            {
                Hex("#ee1f25"), Hex("#ffef08"), Hex("#f6e9b2")
            };
            _sparkleGoldColors = new Color[]
            {
                Colors.White, Hex("#fff7b2"), Hex("#ffe680"), Hex("#ffd6f5")
            };
            _drinkDropColors = new Color[]
            {
                Hex("#f0b65a"), Hex("#ead29a"), Hex("#ffcf80")
            };

            BuildUI();
            InitTaskbarWidget();

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closed += OnClosed;
            Deactivated += OnDeactivated;
        }

        private void InitTaskbarWidget()
        {
            _trayIcon = new Forms.NotifyIcon();
            _trayIcon.Icon = CreateCaterpillarTrayIcon();
            _trayIcon.Text = "Caterpillars (ON) — Click for menu";
            _trayIcon.Visible = true;

            _trayIcon.MouseClick += delegate(object s, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    Dispatcher.BeginInvoke(new Action(ToggleMenuVisibility));
                }
            };

            Forms.ContextMenuStrip cms = new Forms.ContextMenuStrip();

            Forms.ToolStripMenuItem menuToggle = new Forms.ToolStripMenuItem("Show / Hide Menu");
            menuToggle.Click += delegate(object s, EventArgs e)
            {
                Dispatcher.BeginInvoke(new Action(ToggleMenuVisibility));
            };
            cms.Items.Add(menuToggle);

            Forms.ToolStripMenuItem feedItem = new Forms.ToolStripMenuItem("Feed Sandwich");
            feedItem.Click += delegate(object s, EventArgs e)
            {
                Dispatcher.BeginInvoke(new Action(delegate { if (_enabled) SpawnSub(null); }));
            };
            cms.Items.Add(feedItem);

            Forms.ToolStripMenuItem drinkItem = new Forms.ToolStripMenuItem("Embeverage");
            drinkItem.Click += delegate(object s, EventArgs e)
            {
                Dispatcher.BeginInvoke(new Action(OrderDrink));
            };
            cms.Items.Add(drinkItem);

            _trayToggleItem = new Forms.ToolStripMenuItem("Turn OFF");
            _trayToggleItem.Click += delegate(object s, EventArgs e)
            {
                Dispatcher.BeginInvoke(new Action(delegate { SetOverlayEnabled(!_enabled); }));
            };
            cms.Items.Add(_trayToggleItem);

            cms.Items.Add(new Forms.ToolStripSeparator());

            Forms.ToolStripMenuItem exitItem = new Forms.ToolStripMenuItem("Exit");
            exitItem.Click += delegate(object s, EventArgs e)
            {
                Dispatcher.BeginInvoke(new Action(Close));
            };
            cms.Items.Add(exitItem);

            _trayIcon.ContextMenuStrip = cms;
        }

        private Drawing.Icon CreateCaterpillarTrayIcon()
        {
            using (Drawing.Bitmap bmp = new Drawing.Bitmap(32, 32))
            using (Drawing.Graphics g = Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
                g.Clear(Drawing.Color.Transparent);

                // Side-profile caterpillar matching the in-app sprite
                g.TranslateTransform(17.5f, 25.0f);
                g.ScaleTransform(0.36f, 0.36f);

                // Little legs underneath
                using (Drawing.Pen legPen = new Drawing.Pen(Drawing.Color.FromArgb(86, 76, 86), 3.6f))
                {
                    legPen.StartCap = Drawing2D.LineCap.Round;
                    legPen.EndCap = Drawing2D.LineCap.Round;
                    for (int i = 0; i < 7; i++)
                    {
                        float lx = -21.0f + i * 8.2f;
                        float ty = -9.5f + i * 0.55f;
                        float dx = (i % 2 == 0) ? 1.8f : -1.8f;
                        g.DrawLine(legPen, lx, ty, lx + dx, -0.5f);
                    }
                }

                // Pink side-view body
                using (Drawing2D.GraphicsPath body = new Drawing2D.GraphicsPath())
                {
                    body.StartFigure();
                    body.AddLine(-32f, -40f, -27f, -40f);
                    body.AddBezier(-27f, -40f, -20f, -39f, -16f, -26f, -11f, -25f);
                    body.AddLine(-11f, -25f, 31f, -22f);
                    body.AddBezier(31f, -22f, 34.67f, -21.33f, 37.0f, -19.17f, 38f, -15.5f);
                    body.AddBezier(38f, -15.5f, 37.67f, -11.83f, 35.0f, -8.5f, 30f, -5.5f);
                    body.AddLine(30f, -5.5f, -21f, -9f);
                    body.AddBezier(-21f, -9f, -30f, -11f, -36f, -18f, -37.5f, -25.5f);
                    body.AddBezier(-37.5f, -25.5f, -37.5f, -34f, -36f, -40f, -32f, -40f);
                    body.CloseFigure();

                    using (Drawing.SolidBrush fill = new Drawing.SolidBrush(Drawing.Color.FromArgb(253, 211, 251)))
                    using (Drawing.Pen border = new Drawing.Pen(Drawing.Color.FromArgb(196, 134, 194), 4.6f))
                    {
                        border.LineJoin = Drawing2D.LineJoin.Round;
                        g.FillPath(fill, body);
                        g.DrawPath(border, body);
                    }
                }

                // Antennae
                using (Drawing.Pen antPen = new Drawing.Pen(Drawing.Color.Black, 3.2f))
                {
                    antPen.StartCap = Drawing2D.LineCap.Round;
                    antPen.EndCap = Drawing2D.LineCap.Round;
                    g.DrawBezier(antPen, -32.5f, -39.5f, -33.5f, -44.5f, -31.5f, -47.8f, -26.5f, -49.5f);
                    g.DrawBezier(antPen, -37.5f, -31f, -41.5f, -34f, -44.3f, -33f, -46f, -28f);
                }
                g.FillEllipse(Drawing.Brushes.Black, -26.5f - 2.6f, -49.5f - 2.6f, 5.2f, 5.2f);
                g.FillEllipse(Drawing.Brushes.Black, -46f - 2.6f, -28f - 2.6f, 5.2f, 5.2f);

                // Eyes
                g.FillEllipse(Drawing.Brushes.White, -33.4f - 3.0f, -28.1f - 3.0f, 6.0f, 6.0f);
                g.FillEllipse(Drawing.Brushes.White, -26.0f - 5.2f, -32.3f - 5.2f, 10.4f, 10.4f);
                g.FillEllipse(Drawing.Brushes.Black, -32.9f - 1.5f, -27.9f - 1.5f, 3.0f, 3.0f);
                g.FillEllipse(Drawing.Brushes.Black, -26.0f - 2.1f, -32.2f - 2.1f, 4.2f, 4.2f);

                // Smile
                using (Drawing.Pen sm = new Drawing.Pen(Drawing.Color.Black, 3.0f))
                {
                    sm.StartCap = Drawing2D.LineCap.Round;
                    sm.EndCap = Drawing2D.LineCap.Round;
                    g.DrawBezier(sm, -34.2f, -24.2f, -30.6f, -21.7f, -27.2f, -22.7f, -24f, -27.2f);
                }

                _trayIconHandle = bmp.GetHicon();
                return Drawing.Icon.FromHandle(_trayIconHandle);
            }
        }

        private void ToggleMenuVisibility()
        {
            _menuVisible = !_menuVisible;
            _hudPanel.Visibility = _menuVisible ? Visibility.Visible : Visibility.Collapsed;
            if (_menuVisible)
            {
                KeepMenuInView();
                EnsureTopmost();
            }
        }

        private void SyncScreenBounds()
        {
            double vx = SystemParameters.VirtualScreenLeft;
            double vy = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth;
            double vh = SystemParameters.VirtualScreenHeight;
            if (vw < 200 || vh < 200)
            {
                vx = 0;
                vy = 0;
                vw = SystemParameters.PrimaryScreenWidth;
                vh = SystemParameters.PrimaryScreenHeight;
            }
            bool first = _screenW <= 0;
            if (Math.Abs(vx - _originX) > 1 || Math.Abs(vy - _originY) > 1 || Math.Abs(vw - _screenW) > 1 || Math.Abs(vh - _screenH) > 1)
            {
                double dx = _originX - vx, dy = _originY - vy, wider = vw - _screenW;
                _originX = vx;
                _originY = vy;
                _screenW = vw;
                _screenH = vh;
                Left = _originX;
                Top = _originY;
                Width = _screenW;
                Height = _screenH;
                _scanner.UpdateScreenBounds(_originX, _originY, _screenW, _screenH);
                if (!first)
                {
                    KeepPlaces(dx, dy, wider);
                    if (_menuVisible) KeepMenuInView();
                }
            }
        }

        // A screen was added, removed or resized. Everything stays where it was on the desktop, or comes back into view.
        private void KeepPlaces(double dx, double dy, double wider)
        {
            for (int i = 0; i < _monsterList.Count; i++)
            {
                Monster m = _monsterList[i];
                if (m.State == "drink") continue;
                m.X = Clamp(m.X + dx, ScreenPad, _screenW - ScreenPad);
                m.Y += dy;
                m.TargetX += dx;
                m.FallStartY += dy;
                bool still = m.State != "jump" && m.State != "float" && m.State != "drag";
                if (m.Y > _screenH - 4 || (still && m.Plat == null)) m.Y = _screenH - 4;
                if (m.ChuteDown > 0) { m.Chute = 0; m.ChuteDown = 0; }
            }
            for (int i = 0; i < _subs.Count; i++)
            {
                _subs[i].X = Clamp(_subs[i].X + dx, 100, _screenW - 100);
                _subs[i].Y += dy;
            }
            if (_drink != null)
            {
                // it stays as far from its own side of the screen as it was
                double shift = _drink.Side > 0 ? wider : 0;
                _drink.X += shift;
                _drink.RampX += shift;
                if (_drink.Drinker != null && _drink.Drinker.State == "drink") _drink.Drinker.X += shift;
            }
            _particles.Clear();
        }

        // The corner of the desktop is on no screen at all when two screens differ in size. A menu that ended up
        // there, or outside the desktop, moves to the usual corner of the main screen.
        private void KeepMenuInView()
        {
            _hudPanel.UpdateLayout();
            double midX = _screenW - _hudRight - 0.5 * _hudPanel.ActualWidth;
            double midY = _screenH - _hudBottom - 0.5 * _hudPanel.ActualHeight;
            Drawing.Point mid = new Drawing.Point((int)((midX + _originX) * _scaleX), (int)((midY + _originY) * _scaleY));
            foreach (Forms.Screen screen in Forms.Screen.AllScreens)
            {
                if (screen.Bounds.Contains(mid)) return;
            }
            Drawing.Rectangle main = Forms.Screen.PrimaryScreen.Bounds;
            _hudRight = Math.Max(4, _screenW - (main.Right / _scaleX - _originX) + 14);
            _hudBottom = Math.Max(4, _screenH - (main.Bottom / _scaleY - _originY) + 58);
            _hudPanel.Margin = new Thickness(0, 0, _hudRight, _hudBottom);
        }

        private void EnsureTopmost()
        {
            if (_overlayHwnd == IntPtr.Zero || _dialogOpen) return;
            if (!_enabled && !_menuVisible) return;
            NativeMethods.SetWindowPos(_overlayHwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }

        private void OnDeactivated(object sender, EventArgs e)
        {
            EnsureTopmost();
        }

        private static Pen MakePen(string hex, double width)
        {
            SolidColorBrush b = new SolidColorBrush(Hex(hex));
            b.Freeze();
            Pen p = new Pen(b, width);
            p.LineJoin = PenLineJoin.Round;
            p.StartLineCap = PenLineCap.Round;
            p.EndLineCap = PenLineCap.Round;
            p.Freeze();
            return p;
        }

        private static SolidColorBrush MakeBrush(string hex)
        {
            SolidColorBrush b = new SolidColorBrush(Hex(hex));
            b.Freeze();
            return b;
        }

        private void BuildUI()
        {
            Grid root = new Grid();
            root.Background = null;

            _canvas = new OverlayCanvas();
            _canvas.MouseLeftButtonDown += OnCanvasMouseDown;
            _canvas.MouseMove += OnCanvasMouseMove;
            _canvas.MouseLeftButtonUp += OnCanvasMouseUp;
            _canvas.LostMouseCapture += OnCanvasLostCapture;
            root.Children.Add(_canvas);

            // Taskbar flyout menu (starts hidden; click the taskbar icon to toggle it)
            _hudPanel = new Border();
            _hudPanel.HorizontalAlignment = HorizontalAlignment.Right;
            _hudPanel.VerticalAlignment = VerticalAlignment.Bottom;
            _hudPanel.Margin = new Thickness(0, 0, _hudRight, _hudBottom);
            _hudPanel.CornerRadius = new CornerRadius(16);
            _hudPanel.Background = new SolidColorBrush(Color.FromArgb(240, 255, 250, 255));
            _hudPanel.BorderBrush = MakeBrush("#ddb4dc");
            _hudPanel.BorderThickness = new Thickness(2);
            _hudPanel.Padding = new Thickness(10, 8, 10, 8);
            _hudPanel.Width = 332;
            _hudPanel.Visibility = Visibility.Collapsed;

            StackPanel outer = new StackPanel();
            outer.Orientation = Orientation.Vertical;

            StackPanel topRow = new StackPanel();
            topRow.Orientation = Orientation.Horizontal;
            topRow.HorizontalAlignment = HorizontalAlignment.Center;
            topRow.VerticalAlignment = VerticalAlignment.Center;

            TextBlock grip = new TextBlock();
            grip.Text = "::";
            grip.FontWeight = FontWeights.Bold;
            grip.FontSize = 14;
            grip.Foreground = MakeBrush("#9c7b9b");
            grip.VerticalAlignment = VerticalAlignment.Center;
            grip.Margin = new Thickness(0, 0, 6, 0);
            grip.Cursor = Cursors.SizeAll;
            grip.ToolTip = "Drag panel";
            grip.MouseLeftButtonDown += OnHudDragDown;
            grip.MouseMove += OnHudDragMove;
            grip.MouseLeftButtonUp += OnHudDragUp;
            grip.LostMouseCapture += OnHudLostCapture;
            topRow.Children.Add(grip);

            _toggleBtn = MakePillButton("ON", "#bdf2b5", "#6eb366", "#234a1f");
            _toggleBtn.Height = 28;
            _toggleBtn.Margin = new Thickness(0, 0, 5, 0);
            _toggleBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                SetOverlayEnabled(!_enabled);
            };
            topRow.Children.Add(_toggleBtn);

            Button feedBtn = MakePillButton("Feed", "#fdd3fb", "#ddb4dc", "#3d2b3d");
            feedBtn.Height = 28;
            feedBtn.Margin = new Thickness(0, 0, 5, 0);
            feedBtn.ToolTip = "Drop a sandwich (click multiple times for multiple sandwiches!)";
            feedBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                if (_enabled) SpawnSub(null);
            };
            topRow.Children.Add(feedBtn);

            Button drinkBtn = MakePillButton("Embeverage", "#ffe3b8", "#eeb765", "#5a3a10");
            drinkBtn.Height = 28;
            drinkBtn.Margin = new Thickness(0, 0, 5, 0);
            drinkBtn.ToolTip = "Drop a drink (extra clicks line up more drinks)";
            drinkBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                OrderDrink();
            };
            topRow.Children.Add(drinkBtn);

            // Crisp, centered vector minimize icon button
            Border minBar = new Border();
            minBar.Width = 10;
            minBar.Height = 2.2;
            minBar.CornerRadius = new CornerRadius(1.1);
            minBar.Background = MakeBrush("#5c425b");
            minBar.HorizontalAlignment = HorizontalAlignment.Center;
            minBar.VerticalAlignment = VerticalAlignment.Center;

            Button hideBtn = MakeIconPillButton(minBar, "#f3e6f2", "#d1b8d0");
            hideBtn.Margin = new Thickness(0, 0, 5, 0);
            hideBtn.ToolTip = "Hide menu to taskbar";
            hideBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                _menuVisible = false;
                _hudPanel.Visibility = Visibility.Collapsed;
            };
            topRow.Children.Add(hideBtn);

            // Matching centered vector close (X) icon button
            System.Windows.Shapes.Path xShape = new System.Windows.Shapes.Path();
            xShape.Data = Geometry.Parse("M 0,0 L 8,8 M 8,0 L 0,8");
            xShape.Stroke = MakeBrush("#5c425b");
            xShape.StrokeThickness = 2.0;
            xShape.StrokeStartLineCap = PenLineCap.Round;
            xShape.StrokeEndLineCap = PenLineCap.Round;
            xShape.Width = 8;
            xShape.Height = 8;
            xShape.HorizontalAlignment = HorizontalAlignment.Center;
            xShape.VerticalAlignment = VerticalAlignment.Center;

            Button closeBtn = MakeIconPillButton(xShape, "#f3e6f2", "#d1b8d0");
            closeBtn.ToolTip = "Exit Caterpillar Overlay";
            closeBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                Close();
            };
            topRow.Children.Add(closeBtn);

            outer.Children.Add(topRow);

            _hudExtras = new StackPanel();
            _hudExtras.Orientation = Orientation.Vertical;
            _hudExtras.Margin = new Thickness(0, 7, 0, 0);

            StackPanel swatchRow = new StackPanel();
            swatchRow.Orientation = Orientation.Horizontal;
            swatchRow.HorizontalAlignment = HorizontalAlignment.Center;

            for (int i = 0; i < _presets.Length; i++)
            {
                MonsterPreset preset = _presets[i];
                Button sw = new Button();
                sw.Width = 22;
                sw.Height = 22;
                sw.Margin = new Thickness(2.5, 0, 2.5, 0);
                sw.Cursor = Cursors.Hand;
                sw.Focusable = false;
                sw.ToolTip = preset.Name + ": " + preset.Desc;

                ControlTemplate tpl = new ControlTemplate(typeof(Button));
                FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
                bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
                bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
                bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
                bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
                tpl.VisualTree = bd;
                sw.Template = tpl;

                sw.Background = new SolidColorBrush(preset.BodyColor);
                sw.BorderBrush = new SolidColorBrush(preset.BorderColor);
                sw.BorderThickness = new Thickness(2);

                sw.MouseEnter += delegate(object s, MouseEventArgs e)
                {
                    _traitLabel.Text = preset.Name + ": " + preset.Desc;
                };
                sw.MouseLeave += delegate(object s, MouseEventArgs e)
                {
                    UpdateTraitSummary();
                };
                sw.Click += delegate(object s, RoutedEventArgs e)
                {
                    TogglePresetMonster(preset);
                };

                _swatchButtons[preset.Key] = sw;
                swatchRow.Children.Add(sw);
            }

            _hudExtras.Children.Add(swatchRow);

            Button configBtn = MakePillButton("Configure your own caterpillar", "#efe4ff", "#c4aae8", "#3d2b52");
            configBtn.FontSize = 11.5;
            configBtn.Padding = new Thickness(10, 4, 10, 4);
            configBtn.Margin = new Thickness(0, 6, 0, 0);
            configBtn.HorizontalAlignment = HorizontalAlignment.Center;
            configBtn.Click += OnOpenCustomDialog;
            _hudExtras.Children.Add(configBtn);

            _customRow = new WrapPanel();
            _customRow.HorizontalAlignment = HorizontalAlignment.Center;
            _customRow.Margin = new Thickness(0, 4, 0, 0);
            _customRow.Visibility = Visibility.Collapsed;
            _hudExtras.Children.Add(_customRow);

            CheckBox chuteBox = new CheckBox();
            chuteBox.Content = "Parachutes";
            chuteBox.FontFamily = new FontFamily("Segoe UI");
            chuteBox.FontSize = 12;
            chuteBox.Foreground = MakeBrush("#3d2b3d");
            chuteBox.VerticalContentAlignment = VerticalAlignment.Center;
            chuteBox.HorizontalAlignment = HorizontalAlignment.Center;
            chuteBox.Margin = new Thickness(0, 6, 0, 0);
            chuteBox.Cursor = Cursors.Hand;
            chuteBox.Focusable = false;
            chuteBox.IsChecked = _parachutes;
            chuteBox.ToolTip = "Caterpillars you drop float down on a parachute";
            chuteBox.Checked += delegate(object s, RoutedEventArgs e) { _parachutes = true; };
            chuteBox.Unchecked += delegate(object s, RoutedEventArgs e) { _parachutes = false; };
            _hudExtras.Children.Add(chuteBox);

            _traitLabel = new TextBlock();
            _traitLabel.FontFamily = new FontFamily("Segoe UI");
            _traitLabel.FontSize = 11;
            _traitLabel.LineHeight = 14.5;
            _traitLabel.Height = 30;
            _traitLabel.Foreground = MakeBrush("#6a4f69");
            _traitLabel.HorizontalAlignment = HorizontalAlignment.Stretch;
            _traitLabel.TextAlignment = TextAlignment.Center;
            _traitLabel.TextWrapping = TextWrapping.Wrap;
            _traitLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            _traitLabel.Margin = new Thickness(0, 5, 0, 0);
            _hudExtras.Children.Add(_traitLabel);

            outer.Children.Add(_hudExtras);
            _hudPanel.Child = outer;
            root.Children.Add(_hudPanel);

            Content = root;
        }

        private Button MakePillButton(string text, string bgHex, string bdHex, string fgHex)
        {
            Button btn = new Button();
            btn.Content = text;
            btn.FontFamily = new FontFamily("Segoe UI");
            btn.FontSize = 13;
            btn.FontWeight = FontWeights.Bold;
            btn.Foreground = MakeBrush(fgHex);
            btn.Background = MakeBrush(bgHex);
            btn.BorderBrush = MakeBrush(bdHex);
            btn.BorderThickness = new Thickness(2);
            btn.Padding = new Thickness(11, 3, 11, 3);
            btn.Cursor = Cursors.Hand;
            btn.Focusable = false;

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            tpl.VisualTree = bd;
            btn.Template = tpl;
            return btn;
        }

        private Button MakeIconPillButton(UIElement iconVisual, string bgHex, string bdHex)
        {
            Button btn = new Button();
            btn.Content = iconVisual;
            btn.Width = 28;
            btn.Height = 28;
            btn.Background = MakeBrush(bgHex);
            btn.BorderBrush = MakeBrush(bdHex);
            btn.BorderThickness = new Thickness(2);
            btn.Padding = new Thickness(0);
            btn.Cursor = Cursors.Hand;
            btn.Focusable = false;

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            tpl.VisualTree = bd;
            btn.Template = tpl;
            return btn;
        }

        private void OnOpenCustomDialog(object sender, RoutedEventArgs e)
        {
            _dialogOpen = true;
            try
            {
                CustomCaterpillarDialog dlg = new CustomCaterpillarDialog(_customCounter + 1);
                dlg.Owner = this;
                bool? ok = dlg.ShowDialog();
                if (ok == true && dlg.ResultPreset != null)
                {
                    _customCounter++;
                    MonsterPreset p = dlg.ResultPreset;
                    SpawnMonster(p, _presets.Length + _customCounter);
                    AddCustomPill(p);
                    UpdateTraitSummary();
                }
            }
            finally
            {
                _dialogOpen = false;
                EnsureTopmost();
            }
        }

        private void AddCustomPill(MonsterPreset preset)
        {
            Button pill = new Button();
            pill.Content = preset.Name + " x";
            pill.FontFamily = new FontFamily("Segoe UI");
            pill.FontSize = 10.5;
            pill.FontWeight = FontWeights.SemiBold;
            pill.Padding = new Thickness(7, 2, 7, 2);
            pill.Margin = new Thickness(2, 2, 2, 2);
            pill.Cursor = Cursors.Hand;
            pill.Focusable = false;
            pill.ToolTip = preset.Name + " (" + preset.Desc + ") - Click to remove";

            double lum = 0.299 * preset.BodyColor.R + 0.587 * preset.BodyColor.G + 0.114 * preset.BodyColor.B;
            pill.Foreground = lum < 130 ? Brushes.White : MakeBrush("#2b1e2b");
            pill.Background = new SolidColorBrush(preset.BodyColor);
            pill.BorderBrush = new SolidColorBrush(preset.BorderColor);
            pill.BorderThickness = new Thickness(1.8);

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            tpl.VisualTree = bd;
            pill.Template = tpl;

            pill.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                _traitLabel.Text = preset.Name + ": " + preset.Desc + " (click to remove)";
            };
            pill.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                UpdateTraitSummary();
            };
            pill.Click += delegate(object s, RoutedEventArgs e)
            {
                RemoveMonsterByKey(preset.Key);
                _customRow.Children.Remove(pill);
                if (_customRow.Children.Count == 0) _customRow.Visibility = Visibility.Collapsed;
                UpdateTraitSummary();
            };

            _customRow.Children.Add(pill);
            _customRow.Visibility = Visibility.Visible;
        }

        private void OnHudDragDown(object sender, MouseButtonEventArgs e)
        {
            _draggingHud = true;
            _hudDragStart = e.GetPosition(this);
            _hudStartRight = _hudRight;
            _hudStartBottom = _hudBottom;
            ((UIElement)sender).CaptureMouse();
            e.Handled = true;
        }

        private void OnHudDragMove(object sender, MouseEventArgs e)
        {
            if (!_draggingHud) return;
            Point cur = e.GetPosition(this);
            double dx = cur.X - _hudDragStart.X;
            double dy = cur.Y - _hudDragStart.Y;
            _hudRight = Clamp(_hudStartRight - dx, 4, _screenW - 268);
            _hudBottom = Clamp(_hudStartBottom - dy, 4, _screenH - 120);
            _hudPanel.Margin = new Thickness(0, 0, _hudRight, _hudBottom);
        }

        // Something else took the mouse in the middle of a drag, such as a password prompt
        private void OnHudLostCapture(object sender, MouseEventArgs e) { _draggingHud = false; }

        private void OnHudDragUp(object sender, MouseButtonEventArgs e)
        {
            if (!_draggingHud) return;
            _draggingHud = false;
            ((UIElement)sender).ReleaseMouseCapture();
            e.Handled = true;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _overlayHwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.KeepTaskbarVisible(_overlayHwnd);
            int ex = NativeMethods.GetWindowLong(_overlayHwnd, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLong(_overlayHwnd, NativeMethods.GWL_EXSTYLE,
                ex | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);

            HwndSource src = HwndSource.FromHwnd(_overlayHwnd);
            if (src != null)
            {
                if (src.CompositionTarget != null)
                {
                    Matrix m = src.CompositionTarget.TransformToDevice;
                    _scaleX = m.M11;
                    _scaleY = m.M22;
                }
                src.AddHook(WndProc);
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _scanner.Start(_overlayHwnd, _scaleX, _scaleY, _originX, _originY, _screenW, _screenH);
            EnsureTopmost();

            for (int i = 0; i < _presets.Length; i++)
            {
                if (_presets[i].DefaultOn)
                {
                    SpawnMonster(_presets[i], i);
                }
                UpdateSwatchVisual(_presets[i]);
            }
            UpdateTraitSummary();

            _lastMs = _clock.Elapsed.TotalMilliseconds;
            if (_enabled) CompositionTarget.Rendering += OnCompositionRendering;
            _upkeep = new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Normal, delegate
            {
                SyncScreenBounds();
                EnsureTopmost();
            }, Dispatcher);
        }

        private void OnClosed(object sender, EventArgs e)
        {
            CompositionTarget.Rendering -= OnCompositionRendering;
            if (_upkeep != null) _upkeep.Stop();
            _scanner.Stop();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_trayIconHandle != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_trayIconHandle);
                _trayIconHandle = IntPtr.Zero;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_NCHITTEST)
            {
                int lp = unchecked((int)lParam.ToInt64());
                int px = (short)(lp & 0xFFFF);
                int py = (short)((lp >> 16) & 0xFFFF);
                double dipX = px / _scaleX - _originX;
                double dipY = py / _scaleY - _originY;

                if (WantsMouse(dipX, dipY))
                {
                    handled = true;
                    return new IntPtr(NativeMethods.HTCLIENT);
                }

                handled = true;
                return new IntPtr(NativeMethods.HTTRANSPARENT);
            }
            return IntPtr.Zero;
        }

        private bool WantsMouse(double dipX, double dipY)
        {
            return _draggingHud || _dragMonster != null || _dragSub != null || IsPointInHud(dipX, dipY) ||
                   (_enabled && (HitTestMonster(dipX, dipY) != null || HitTestSub(dipX, dipY) != null));
        }

        private bool IsPointInHud(double dipX, double dipY)
        {
            if (_hudPanel == null || _hudPanel.Visibility != Visibility.Visible || _hudPanel.ActualWidth <= 0) return false;
            Point topLeft = _hudPanel.TranslatePoint(new Point(0, 0), this);
            return dipX >= topLeft.X - 2 && dipX <= topLeft.X + _hudPanel.ActualWidth + 2 &&
                   dipY >= topLeft.Y - 2 && dipY <= topLeft.Y + _hudPanel.ActualHeight + 2;
        }

        private Monster HitTestMonster(double x, double y)
        {
            for (int i = _monsterList.Count - 1; i >= 0; i--)
            {
                Monster m = _monsterList[i];
                double s = m.SizeScale;
                if (Math.Abs(x - m.X) <= 46 * s && y >= m.Y - (m.State == "float" ? 104 : 60) * s && y <= m.Y + 12 * s)
                    return m;
            }
            return null;
        }

        private void SetOverlayEnabled(bool on)
        {
            _enabled = on;
            _scanner.SetEnabled(on);
            UpdateClickThrough();
            if (!on)
            {
                ReleaseDraggedMonster();
                ReleaseDraggedSub();
                _toggleBtn.Content = "OFF";
                _toggleBtn.Background = MakeBrush("#f0dce8");
                _toggleBtn.BorderBrush = MakeBrush("#c9a8c3");
                _toggleBtn.Foreground = MakeBrush("#6e4c6b");
                _hudExtras.Visibility = Visibility.Collapsed;
                if (_trayIcon != null) _trayIcon.Text = "Caterpillars (OFF) — Click for menu";
                if (_trayToggleItem != null) _trayToggleItem.Text = "Turn ON";
                CompositionTarget.Rendering -= OnCompositionRendering;
                RenderFrame();
            }
            else
            {
                _toggleBtn.Content = "ON";
                _toggleBtn.Background = MakeBrush("#bdf2b5");
                _toggleBtn.BorderBrush = MakeBrush("#6eb366");
                _toggleBtn.Foreground = MakeBrush("#234a1f");
                _hudExtras.Visibility = Visibility.Visible;
                if (_trayIcon != null) _trayIcon.Text = "Caterpillars (ON) — Click for menu";
                if (_trayToggleItem != null) _trayToggleItem.Text = "Turn OFF";
                _lastMs = _clock.Elapsed.TotalMilliseconds;
                CompositionTarget.Rendering -= OnCompositionRendering;
                CompositionTarget.Rendering += OnCompositionRendering;
                EnsureTopmost();
            }
        }

        private void TogglePresetMonster(MonsterPreset preset)
        {
            if (_activeByKey.ContainsKey(preset.Key))
            {
                RemoveMonsterByKey(preset.Key);
            }
            else
            {
                SpawnMonster(preset, _monsterList.Count);
            }
            UpdateSwatchVisual(preset);
            UpdateTraitSummary();
        }

        private void RemoveMonsterByKey(string key)
        {
            Monster existing;
            if (_activeByKey.TryGetValue(key, out existing))
            {
                if (_dragMonster == existing) ReleaseDraggedMonster();
                ReleaseFromFood(existing);
                if (_drink != null && _drink.Drinker == existing) _drink.Drinker = null;   // another one takes over
                _activeByKey.Remove(key);
                _monsterList.Remove(existing);
            }
        }

        private void SpawnMonster(MonsterPreset preset, int seedIndex)
        {
            Platform plat = PickDispersedStartPlatform();
            double sx;
            if (plat != null)
            {
                sx = PickDispersedXOnPlatform(plat, null);
            }
            else
            {
                double bestX = _screenW * (0.15 + 0.7 * _rng.NextDouble());
                double bestMinDist = -1;
                for (int t = 0; t < 8; t++)
                {
                    double cx = Clamp(_screenW * (0.08 + 0.84 * _rng.NextDouble()), 60, _screenW - 60);
                    double md = MinDistToOtherMonsters(cx, _screenH - 4, null);
                    if (md > bestMinDist) { bestMinDist = md; bestX = cx; }
                }
                sx = bestX;
            }
            Monster m = new Monster(preset, seedIndex, plat, sx, _screenH, _rng);
            _activeByKey[preset.Key] = m;
            _monsterList.Add(m);
        }

        private double MinDistToOtherMonsters(double x, double y, Monster exclude)
        {
            double best = 1e9;
            for (int i = 0; i < _monsterList.Count; i++)
            {
                Monster o = _monsterList[i];
                if (o == exclude) continue;
                double d = Hypot(x - o.X, y - o.Y);
                if (d < best) best = d;
            }
            return best;
        }

        private Platform PickDispersedStartPlatform()
        {
            List<Platform> good = new List<Platform>();
            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform p = _platforms[i];
                if (p.Width >= 50 && p.Y >= _screenH * 0.12 && p.Y <= _screenH * 0.85)
                    good.Add(p);
            }
            List<Platform> pool = good.Count > 0 ? good : _platforms;
            if (pool.Count == 0) return null;

            Platform best = pool[0];
            double bestScore = -1e9;
            for (int i = 0; i < pool.Count; i++)
            {
                Platform p = pool[i];
                double d = MinDistToOtherMonsters(p.CenterX, p.Y, null);
                double score = Math.Min(d, 500) + _rng.NextDouble() * 90;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = p;
                }
            }
            return best;
        }

        private double PickDispersedXOnPlatform(Platform p, Monster exclude)
        {
            double bestX = Clamp(p.Left + p.Width * (0.2 + 0.6 * _rng.NextDouble()), ScreenPad + 2, _screenW - ScreenPad - 2);
            double bestDist = -1;
            for (int k = 0; k < 4; k++)
            {
                double cx = Clamp(p.Left + p.Width * (0.15 + 0.7 * _rng.NextDouble()), ScreenPad + 2, _screenW - ScreenPad - 2);
                double md = MinDistToOtherMonsters(cx, p.Y, exclude);
                if (md > bestDist) { bestDist = md; bestX = cx; }
            }
            return bestX;
        }

        private void UpdateSwatchVisual(MonsterPreset preset)
        {
            Button sw;
            if (!_swatchButtons.TryGetValue(preset.Key, out sw)) return;
            bool active = _activeByKey.ContainsKey(preset.Key);
            sw.Opacity = active ? 1.0 : 0.36;
            sw.BorderThickness = active ? new Thickness(2.5) : new Thickness(1.5);
            sw.BorderBrush = active ? MakeBrush("#3d2b3d") : new SolidColorBrush(preset.BorderColor);
        }

        private void UpdateTraitSummary()
        {
            int c = _monsterList.Count;
            _traitLabel.Text = c == 0
                ? "Hover colors to see traits — click to spawn"
                : c + (c == 1 ? " caterpillar active (hover colors for traits)" : " caterpillars active (hover colors for traits)");
        }

        // ==================== MOUSE DRAG FOR CATERPILLARS ====================

        private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!_enabled) return;
            Point pt = e.GetPosition(this);
            Monster hit = HitTestMonster(pt.X, pt.Y);
            if (hit == null)
            {
                FoodItem subHit = HitTestSub(pt.X, pt.Y);
                if (subHit != null)
                {
                    BeginDragSub(subHit, pt);
                    e.Handled = true;
                }
                return;
            }

            ReleaseFromFood(hit);

            _dragMonster = hit;
            _dragOx = hit.X - pt.X;
            _dragOy = hit.Y - pt.Y;
            _dragLx = pt.X;
            _dragLy = pt.Y;
            _dragVx = 0;
            _dragVy = 0;
            _dragLastMs = _clock.Elapsed.TotalMilliseconds;

            hit.State = "drag";
            hit.Mood = "meh";
            hit.LookDown = true;
            hit.FearT = 0;
            hit.Plat = null;
            hit.Target = null;
            hit.RouteHop = null;
            hit.FromPlatId = 0;
            hit.Trip = false;
            hit.IsBounceHop = false;
            hit.Dropped = false;
            hit.ToFloor = false;
            hit.BouncesLeft = 0;
            hit.Vx = 0;
            hit.Vy = 0;
            hit.Sy = 1.06;

            _canvas.CaptureMouse();
            Mouse.OverrideCursor = Cursors.SizeAll;
            e.Handled = true;
        }

        private void OnCanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (!_enabled) return;
            Point pt = e.GetPosition(this);
            if (_dragSub != null)
            {
                _dragSub.X = Clamp(pt.X + _dragSubOx, 100, _screenW - 100);
                _dragSub.Y = Clamp(pt.Y + _dragSubOy, 52, _screenH - 4);
                return;
            }
            if (_dragMonster == null)
            {
                _canvas.Cursor = (HitTestMonster(pt.X, pt.Y) != null || HitTestSub(pt.X, pt.Y) != null) ? Cursors.Hand : Cursors.Arrow;
                return;
            }

            double now = _clock.Elapsed.TotalMilliseconds;
            double dt = Math.Max(0.25, (now - _dragLastMs) / 16.667);
            _dragVx = 0.5 * _dragVx + 0.5 * ((pt.X - _dragLx) / dt);
            _dragVy = 0.5 * _dragVy + 0.5 * ((pt.Y - _dragLy) / dt);
            _dragLx = pt.X;
            _dragLy = pt.Y;
            _dragLastMs = now;

            _dragMonster.X = Clamp(pt.X + _dragOx, ScreenPad, _screenW - ScreenPad);
            _dragMonster.Y = Clamp(pt.Y + _dragOy, 54, _screenH - 4);
        }

        private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e) { ReleaseDraggedMonster(); ReleaseDraggedSub(); }
        private void OnCanvasLostCapture(object sender, MouseEventArgs e) { ReleaseDraggedMonster(); ReleaseDraggedSub(); }

        // ---------------------------------------------------------------- sandwiches: dragging, sharing, finishing

        private const int MaxSubEaters = 2;            // one caterpillar at each end of a sandwich
        private const double SubMinRemaining = 40.0;   // a sandwich counts as finished when this little is left

        private FoodItem HitTestSub(double x, double y)
        {
            for (int i = _subs.Count - 1; i >= 0; i--)
            {
                FoodItem s = _subs[i];
                double right = s.Bites <= 0 ? 96.0 : SubBiteCutX[Math.Min(s.Bites, SubBiteCutX.Length) - 1] + 14.0;
                double left = s.BitesL <= 0 ? -96.0 : -SubBiteCutX[Math.Min(s.BitesL, SubBiteCutX.Length) - 1] - 14.0;
                if (x >= s.X + left * 1.12 - 4 && x <= s.X + right * 1.12 + 4 && y >= s.Y - 48 && y <= s.Y + 8)
                    return s;
            }
            return null;
        }

        private void BeginDragSub(FoodItem sub, Point pt)
        {
            ReleaseEaters(sub, 30);
            _dragSub = sub;
            _dragSubOx = sub.X - pt.X;
            _dragSubOy = sub.Y - pt.Y;
            sub.Falling = true;      // also keeps hungry caterpillars from heading for it while it is in the air
            sub.Plat = null;
            sub.Vy = 0;
            sub.Sy = 1.06;
            _canvas.CaptureMouse();
            Mouse.OverrideCursor = Cursors.SizeAll;
        }

        private void ReleaseDraggedSub()
        {
            if (_dragSub == null) return;
            FoodItem sub = _dragSub;
            _dragSub = null;
            Mouse.OverrideCursor = null;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();

            DropSub(sub, 0.5);
        }

        // Lets it fall onto the nearest surface underneath, or the floor
        private void DropSub(FoodItem sub, double speed)
        {
            Platform below = FindPlatformBelow(sub.X, sub.Y);
            sub.Falling = true;
            sub.Vy = speed;
            if (below != null)
            {
                sub.Plat = below;
                sub.U = Clamp((sub.X - below.Left) / Math.Max(1.0, below.Width), 0.03, 0.97);
            }
            else
            {
                sub.Plat = null;
            }
        }

        private Platform FindPlatformBelow(double x, double y)
        {
            Platform best = null;
            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform p = _platforms[i];
                if (p.IsFloor || p.Width < 40) continue;
                if (p.Y < y - 26) continue;                       // surface is clearly above the drop point
                if (x < p.Left + 12 || x > p.Right - 12) continue;
                if (best == null || p.Y < best.Y) best = p;
            }
            return best;
        }

        // Takes a caterpillar out of whatever it is eating. The bites stay where they are, so the next
        // caterpillar carries on from there.
        private void ReleaseFromFood(Monster m)
        {
            if (_apple != null && _apple.Eater == m) _apple.Eater = null;
            for (int i = 0; i < _subs.Count; i++) _subs[i].Eaters.Remove(m);
        }

        private void ReleaseEaters(FoodItem sub, double timer)
        {
            for (int i = 0; i < sub.Eaters.Count; i++)
            {
                Monster e = sub.Eaters[i];
                if (e.State == "eat")
                {
                    e.State = "walk";
                    e.Mood = "happy";
                    e.Timer = timer;
                }
            }
            sub.Eaters.Clear();
        }

        private static Monster EaterOnSide(FoodItem food, int side, Monster exclude)
        {
            for (int i = 0; i < food.Eaters.Count; i++)
            {
                Monster e = food.Eaters[i];
                if (e != exclude && e.EatSide == side) return e;
            }
            return null;
        }

        // Which end of a sandwich a caterpillar should eat from
        private int ChooseEatSide(Monster m, FoodItem food, double l, double r)
        {
            if (food.IsSub)
            {
                bool leftFree = EaterOnSide(food, -1, m) == null;
                bool rightFree = EaterOnSide(food, 1, m) == null;
                if (leftFree && !rightFree) return -1;
                if (rightFree && !leftFree) return 1;

                // an end that has already been bitten is picked up where the last caterpillar stopped
                if (food.Bites > food.BitesL) return 1;
                if (food.BitesL > food.Bites) return -1;
            }

            double dl = food.X - l;
            double dr = r - food.X;
            return (dl >= 34 && dr >= 34) ? (m.X < food.X ? -1 : 1) : (dr >= dl ? 1 : -1);
        }

        // How much sandwich is left between the two bitten ends (in sandwich units)
        private static double SubRemaining(FoodItem f)
        {
            double rc = f.Bites <= 0 ? 90.0 : SubBiteCutX[Math.Min(f.Bites, SubBiteCutX.Length) - 1];
            double lc = f.BitesL <= 0 ? -90.0 : -SubBiteCutX[Math.Min(f.BitesL, SubBiteCutX.Length) - 1];
            return rc - lc;
        }

        private void FinishSub(FoodItem food)
        {
            SpawnCrumbs(food.X, food.Y - 14, 12, _subCrumbColors);
            _subs.Remove(food);
            for (int i = 0; i < food.Eaters.Count; i++)
            {
                Monster e = food.Eaters[i];
                if (e.State == "eat")
                {
                    e.State = "idle";
                    e.Mood = "pleased";
                    e.Timer = 75;
                    e.Sy = 1.15;
                }
            }
            food.Eaters.Clear();
            ResetAllFoodTrackers();
        }

        // When the window a caterpillar stands on is dragged sideways, the caterpillar rides along
        private static void CarryWithPlatform(Monster m, Platform oldP, Platform newP)
        {
            if (oldP == null || newP == null || oldP.Hwnd == IntPtr.Zero || oldP.Hwnd != newP.Hwnd) return;
            double dl = newP.Left - oldP.Left;
            double dr = newP.Right - oldP.Right;
            if (Math.Abs(dl - dr) > 2.5 || Math.Abs(dl) < 0.35 || Math.Abs(dl) > 240) return;
            m.X += dl;
        }

        // Cursor-shy caterpillars run faster the closer the cursor gets: 1x at the edge of their
        // comfort zone, up to 2.5x when the cursor is right on top of them
        private static double GetFleeBoost(double mdist, double fleeRadius)
        {
            double closeness = 1.0 - mdist / fleeRadius;
            if (closeness <= 0) return 1.0;
            if (closeness > 1.0) closeness = 1.0;
            return 1.0 + 1.5 * Math.Sqrt(closeness);
        }

        private double GetFleeJumpBoost(Monster m)
        {
            if (!_mouseActive || !m.Has(TraitFlags.FleesMouse)) return 1.0;
            double fleeRadius = FleeRadius(m);
            double dist = Hypot(m.X - _mouseX, (m.Y - 22 * m.SizeScale) - _mouseY);
            return 1.0 + 0.55 * (GetFleeBoost(dist, fleeRadius) - 1.0);
        }

        private void ReleaseDraggedMonster()
        {
            if (_dragMonster == null) return;
            Monster m = _dragMonster;
            _dragMonster = null;
            Mouse.OverrideCursor = null;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();

            double stale = _clock.Elapsed.TotalMilliseconds - _dragLastMs;
            double vx = stale > 90 ? 0 : _dragVx;
            double vy = stale > 90 ? 0 : _dragVy;

            bool gentle = Hypot(vx, vy) < 8 && vy < 6;
            Platform snap = null;
            double snapX = m.X;
            double bestDist = 36;

            if (gentle)
            {
                for (int i = 0; i < _platforms.Count; i++)
                {
                    Platform p = _platforms[i];
                    if (m.X >= p.Left - 12 && m.X <= p.Right + 12)
                    {
                        double cx = Clamp(m.X, p.Left, p.Right);
                        double dy = p.Y - m.Y;
                        if (dy >= -24 && dy <= 34 && Math.Abs(dy) < bestDist)
                        {
                            bestDist = Math.Abs(dy);
                            snap = p;
                            snapX = cx;
                        }
                    }
                }
            }

            if (snap != null)
            {
                m.X = snapX;
                m.Y = snap.Y;
                m.Plat = snap;
                m.Target = null;
                m.RouteHop = null;
                RememberPlatform(m, snap.Id);
                m.Turns = 0;
                m.Vx = 0;
                m.Vy = 0;
                m.Rot = 0;
                m.Sy = 0.86;
                m.LookDown = false;
                m.Trip = false;
                m.IsBounceHop = false;
                m.State = "idle";
                m.Mood = "happy";
                m.Timer = 45;
            }
            else if (gentle && m.Y >= _screenH - 38)
            {
                m.Y = _screenH - 4;
                m.Plat = null;
                m.Target = null;
                m.RouteHop = null;
                m.Vx = 0;
                m.Vy = 0;
                m.Rot = 0;
                m.Sy = 0.86;
                m.LookDown = false;
                m.Trip = false;
                m.IsBounceHop = false;
                m.State = "idle";
                m.Mood = "happy";
                m.Timer = 45;
            }
            else
            {
                bool cloud = m.Has(TraitFlags.CloudHopper);
                bool dramatic = m.Has(TraitFlags.Crybaby);
                m.Plat = null;
                m.Target = null;
                m.RouteHop = null;
                m.FromPlatId = 0;
                m.ToFloor = false;
                m.IsBounceHop = false;
                m.State = "jump";
                m.JumpGrav = cloud ? 0.18 : 0.42;
                m.Trip = !cloud || (dramatic && Hypot(vx, vy) > 9);
                m.Dropped = true;
                m.Mood = m.Trip ? "meh" : "pleased";
                m.LookDown = m.Trip;
                m.Vx = Clamp(vx, -14, 14);
                m.Vy = Clamp(vy, -12, 12);
                m.FallStartY = m.Y;
                m.AirT = 0;
            }
        }

        // ==================== MAIN SIMULATION LOOP ====================

        private void OnCompositionRendering(object sender, EventArgs e)
        {
            // WPF can raise this more than once for the same frame; one update and redraw is enough
            RenderingEventArgs re = e as RenderingEventArgs;
            if (re != null)
            {
                if (re.RenderingTime == _lastRenderingTime) return;
                _lastRenderingTime = re.RenderingTime;
            }

            double now = _clock.Elapsed.TotalMilliseconds;
            double d = Clamp((now - _lastMs) / 16.667, 0.02, 2.0);
            _lastMs = now;
            _tickCount += d;

            NativeMethods.POINT cp;
            if (NativeMethods.GetCursorPos(out cp))
            {
                _mouseX = cp.X / _scaleX - _originX;
                _mouseY = cp.Y / _scaleY - _originY;
                _mouseActive = _mouseX >= 0 && _mouseX <= _screenW && _mouseY >= 0 && _mouseY <= _screenH;
            }

            _platforms = _scanner.GetSnapshot();

            if (_apple != null && _apple.Eater != null && _apple.Eater.State != "eat") _apple.Eater = null;
            for (int i = 0; i < _subs.Count; i++)
            {
                List<Monster> eaters = _subs[i].Eaters;
                for (int k = eaters.Count - 1; k >= 0; k--)
                {
                    if (eaters[k].State != "eat") eaters.RemoveAt(k);
                }
            }

            UpdateSubs(d);
            UpdateApple(d);
            UpdateDrink(d);

            for (int i = 0; i < _monsterList.Count; i++)
            {
                UpdateMonster(_monsterList[i], d);
            }

            UpdateParticles(d);
            ReportOwnArt();
            UpdateClickThrough();
            RenderFrame();
        }

        private static Rect GlowBounds(Monster m)
        {
            double size = 1.08 * m.SizeScale;
            double a = m.Rot;
            double cx = m.X - GlowArt.CenterY * size * Math.Sin(a);
            double cy = m.Y + GlowArt.CenterY * size * Math.Cos(a);
            double rx = GlowArt.Reach * size + 4 + 2 * Math.Abs(m.Vx);
            double ry = GlowArt.Reach * size + 4 + 2 * Math.Abs(m.Vy);
            return new Rect(cx - rx, cy - ry, 2 * rx, 2 * ry);
        }

        // Windows gives the overlay any click that lands on something it has drawn. While the pointer is on art that
        // does not respond to the mouse (glow, the drink, an apple), the whole overlay lets clicks through.
        private void UpdateClickThrough()
        {
            bool through = false;
            if (_enabled && _mouseActive && !WantsMouse(_mouseX, _mouseY))
            {
                for (int i = 0; i < _ownArt.Count && !through; i++) through = _ownArt[i].Contains(_mouseX, _mouseY);
            }
            if (through == _clickThrough || _overlayHwnd == IntPtr.Zero) return;
            _clickThrough = through;
            int ex = NativeMethods.GetWindowLong(_overlayHwnd, NativeMethods.GWL_EXSTYLE);
            ex = through ? ex | NativeMethods.WS_EX_TRANSPARENT : ex & ~NativeMethods.WS_EX_TRANSPARENT;
            NativeMethods.SetWindowLong(_overlayHwnd, NativeMethods.GWL_EXSTYLE, ex);
        }

        // Generous boxes around everything the overlay draws; the scanner ignores the screen under them
        private void ReportOwnArt()
        {
            _ownArt.Clear();
            for (int i = 0; i < _monsterList.Count; i++)
            {
                Monster m = _monsterList[i];
                double reach = 64 * m.SizeScale + 2 * Math.Max(Math.Abs(m.Vx), Math.Abs(m.Vy));
                _ownArt.Add(new Rect(m.X - reach, m.Y - reach - 6, 2 * reach, reach + 6 + (m.State == "jump" || m.State == "drag" || m.State == "float" ? reach : 10)));
                if (m.Chute > 0 && m.ChuteDown > 0)
                {
                    double around = 85 * m.SizeScale;
                    _ownArt.Add(new Rect(m.ChuteX - around, m.ChuteY - around, 2 * around, 2 * around));
                }
                else if (m.Chute > 0)
                {
                    double half = 125 * m.SizeScale + 2 * Math.Abs(m.Vx);
                    double top = 112 * m.SizeScale + 2 * Math.Abs(m.Vy);
                    _ownArt.Add(new Rect(m.X - half, m.Y - top, 2 * half, top));
                }
                if (m.Glow != null) _ownArt.Add(GlowBounds(m));
            }
            for (int i = 0; i < _subs.Count; i++)
            {
                double drop = 10 + 2 * _subs[i].Vy;
                _ownArt.Add(new Rect(_subs[i].X - 116, _subs[i].Y - 56 - drop, 232, 66 + 2 * drop));
            }
            if (_apple != null) _ownArt.Add(new Rect(_apple.X - 24, _apple.Y - 34, 48, 42));
            if (_drink != null)
            {
                _ownArt.Add(new Rect(_drink.X - 32, _drink.Y - 110, 64, 146));
                if (_drink.RampOut)
                {
                    double far = _drink.RampX + _drink.Side * (RampLen * DrinkScale + 6);
                    _ownArt.Add(new Rect(Math.Min(_drink.RampX, far) - 6, _drink.Y - 60, Math.Abs(far - _drink.RampX) + 12, 68));
                }
            }
            if (_hudPanel.Visibility == Visibility.Visible)
            {
                Point p = _hudPanel.TranslatePoint(new Point(0, 0), this);
                _ownArt.Add(new Rect(p.X - 4, p.Y - 4, _hudPanel.ActualWidth + 8, _hudPanel.ActualHeight + 8));
            }
            _scanner.SetOwnArt(_ownArt.ToArray());
        }

        private Platform RefreshPlatform(Platform oldPlat)
        {
            if (oldPlat == null) return null;
            Platform best = null;
            double bestScore = 1e9;
            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform p = _platforms[i];
                if (p.Id == oldPlat.Id) return p;
                if (p.Hwnd == oldPlat.Hwnd && Math.Abs(p.Y - oldPlat.Y) <= 18)
                {
                    double ov = Math.Min(p.Right, oldPlat.Right) - Math.Max(p.Left, oldPlat.Left);
                    if (ov > 16)
                    {
                        double sc = Math.Abs(p.Y - oldPlat.Y) + 0.2 * Math.Abs(p.CenterX - oldPlat.CenterX);
                        if (sc < bestScore)
                        {
                            bestScore = sc;
                            best = p;
                        }
                    }
                }
            }
            return best;
        }

        private bool SamePlatform(Platform a, Platform b)
        {
            if (a == null || b == null) return false;
            if (a == b || a.Id == b.Id) return true;
            return a.Hwnd == b.Hwnd && Math.Abs(a.Y - b.Y) < 16 &&
                   (Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left)) > 16;
        }

        private FoodItem GetActiveFood(Monster m)
        {
            if (DragsChute(m)) return null;
            for (int i = 0; i < _subs.Count; i++)
            {
                if (!_subs[i].Falling && _subs[i].Eaters.Contains(m)) return _subs[i];
            }
            if (_apple != null && _apple.Eater == m) return _apple;

            FoodItem bestSub = null;
            double bestDist = 1e9;
            for (int i = 0; i < _subs.Count; i++)
            {
                FoodItem s = _subs[i];
                if (!s.Falling && s.Eaters.Count < MaxSubEaters)
                {
                    double dist = Hypot(s.X - m.X, s.Y - m.Y);
                    if (dist < bestDist) { bestDist = dist; bestSub = s; }
                }
            }
            if (bestSub != null) return bestSub;

            if (_apple != null && _apple.Eater == null) return _apple;
            return null;
        }

        private bool OnSameSurfaceAsFood(Monster m, Platform p, FoodItem food)
        {
            if (food == null) return false;
            if (food.Plat != null) return SamePlatform(p, food.Plat);
            return p == null && m.Y >= _screenH - 10;
        }

        private void UpdateSubs(double d)
        {
            for (int i = _subs.Count - 1; i >= 0; i--)
            {
                FoodItem sub = _subs[i];
                sub.Sy += (1.0 - sub.Sy) * Math.Min(1.0, 0.2 * d);
                if (sub == _dragSub) continue;

                if (sub.Falling)
                {
                    sub.Vy = Math.Min(13.0, sub.Vy + 0.46 * d);
                    sub.Y += sub.Vy * d;
                    if (sub.Plat != null)
                    {
                        Platform np = RefreshPlatform(sub.Plat);
                        if (np != null)
                        {
                            sub.Plat = np;
                            sub.X = Clamp(np.Left + np.Width * sub.U, 100, _screenW - 100);
                            if (sub.Y >= np.Y)
                            {
                                sub.Y = np.Y;
                                sub.Falling = false;
                                sub.Vy = 0;
                                sub.Sy = 0.72;
                                SpawnCrumbs(sub.X, sub.Y, 6, _subCrumbColors);
                                ResetAllFoodTrackers();
                            }
                        }
                        else
                        {
                            DropSub(sub, sub.Vy);
                        }
                    }

                    if (sub.Plat == null && sub.Y >= _screenH - 4)
                    {
                        sub.Y = _screenH - 4;
                        sub.Falling = false;
                        sub.Vy = 0;
                        sub.Sy = 0.72;
                        SpawnCrumbs(sub.X, sub.Y, 6, _subCrumbColors);
                        ResetAllFoodTrackers();
                    }
                }
                else if (sub.Plat != null)
                {
                    Platform np = RefreshPlatform(sub.Plat);
                    if (np != null)
                    {
                        sub.Plat = np;
                        sub.X = Clamp(np.Left + np.Width * sub.U, 100, _screenW - 100);
                        sub.Y = np.Y;
                    }
                    else if (sub.Y < 12 || sub.Y > _screenH - 8)
                    {
                        ReleaseEaters(sub, 30);
                        _subs.RemoveAt(i);
                        SpawnSub(sub);
                    }
                    else
                    {
                        ReleaseEaters(sub, 35);
                        DropSub(sub, 1.0);
                    }
                }
                else
                {
                    sub.Y = _screenH - 4;
                    sub.X = Clamp(sub.X, 100, _screenW - 100);
                }
            }
        }

        private void UpdateApple(double d)
        {
            if (_apple != null)
            {
                _apple.Sc += (1.0 - _apple.Sc) * Math.Min(1.0, 0.18 * d);
                Platform np = RefreshPlatform(_apple.Plat);
                if (np != null)
                {
                    _apple.Plat = np;
                    _apple.X = np.Left + np.Width * _apple.U;
                    _apple.Y = np.Y;
                }
                else
                {
                    int bites = _apple.Bites;
                    Monster eater = _apple.Eater;
                    _apple = null;
                    SpawnApple(bites);
                    if (_apple == null) _appleTimer = 120;
                    if (eater != null && eater.State == "eat" && _subs.Count == 0)
                    {
                        eater.State = "walk";
                        eater.Mood = "happy";
                        eater.Timer = 40;
                    }
                }
            }
            else if (_subs.Count == 0)
            {
                _appleTimer -= d;
                if (_appleTimer <= 0)
                {
                    SpawnApple(0);
                    if (_apple == null) _appleTimer = 180;
                }
            }
        }

        private void SpawnApple(int bites)
        {
            List<Platform> all = new List<Platform>();
            List<Platform> pref = new List<Platform>();
            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform p = _platforms[i];
                if (p.Width >= 56)
                {
                    all.Add(p);
                    if (p.Y >= 0.14 * _screenH && p.Y <= 0.84 * _screenH && p.CenterX >= 0.08 * _screenW && p.CenterX <= 0.92 * _screenW)
                        pref.Add(p);
                }
            }
            List<Platform> pool = pref.Count > 0 ? pref : all;
            if (pool.Count == 0) return;

            Platform chosen = pool[_rng.Next(pool.Count)];
            double u = 0.28 + 0.44 * _rng.NextDouble();
            _apple = new FoodItem
            {
                IsSub = false,
                Plat = chosen,
                U = u,
                X = chosen.Left + chosen.Width * u,
                Y = chosen.Y,
                Bites = bites,
                Sc = 0.05,
                Sy = 1.0,
                Flip = 1.0
            };
            if (_subs.Count == 0) ResetAllFoodTrackers();
        }

        // carry is null for a brand new sandwich, or an existing one that is being respawned with its bites
        private void SpawnSub(FoodItem carry)
        {
            if (_subs.Count >= 15)
            {
                int ri = (_subs[0] == _dragSub && _subs.Count > 1) ? 1 : 0;
                FoodItem oldest = _subs[ri];
                ReleaseEaters(oldest, 30);
                _subs.RemoveAt(ri);
            }

            List<Platform> wide = new List<Platform>();
            List<Platform> mid = new List<Platform>();
            List<Platform> any = new List<Platform>();
            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform p = _platforms[i];
                if (p.Width >= 60)
                {
                    any.Add(p);
                    if (p.Y >= 0.2 * _screenH && p.Y <= 0.86 * _screenH && p.CenterX >= 0.1 * _screenW && p.CenterX <= 0.9 * _screenW)
                    {
                        mid.Add(p);
                        if (p.Width >= 150) wide.Add(p);
                    }
                }
            }

            List<Platform> pool = wide.Count > 0 ? wide : (mid.Count > 0 ? mid : any);
            List<Platform> freePool = new List<Platform>();
            for (int i = 0; i < pool.Count; i++)
            {
                bool hasSub = false;
                for (int s = 0; s < _subs.Count; s++)
                {
                    if (SamePlatform(_subs[s].Plat, pool[i])) { hasSub = true; break; }
                }
                if (!hasSub) freePool.Add(pool[i]);
            }
            if (freePool.Count > 0) pool = freePool;

            Platform chosen = pool.Count > 0 ? pool[_rng.Next(pool.Count)] : null;
            FoodItem newSub;

            if (chosen != null)
            {
                double u = 0.25 + 0.5 * _rng.NextDouble();
                double x = Clamp(chosen.Left + chosen.Width * u, 100, _screenW - 100);
                u = Clamp((x - chosen.Left) / Math.Max(1.0, chosen.Width), 0.05, 0.95);
                newSub = new FoodItem
                {
                    IsSub = true,
                    Plat = chosen,
                    U = u,
                    X = x,
                    Y = -40,
                    Vy = 1.6,
                    Falling = true,
                    Bites = 0,
                    Sc = 1.0,
                    Sy = 1.0,
                    Flip = 1.0
                };
            }
            else
            {
                newSub = new FoodItem
                {
                    IsSub = true,
                    Plat = null,
                    U = 0.5,
                    X = Clamp(_screenW * (0.15 + 0.7 * _rng.NextDouble()), 100, _screenW - 100),
                    Y = -40,
                    Vy = 1.6,
                    Falling = true,
                    Bites = 0,
                    Sc = 1.0,
                    Sy = 1.0,
                    Flip = 1.0
                };
            }
            if (carry != null)
            {
                newSub.Bites = carry.Bites;
                newSub.BitesL = carry.BitesL;
                newSub.ProgR = carry.ProgR;
                newSub.ProgL = carry.ProgL;
            }
            _subs.Add(newSub);
            ResetAllFoodTrackers();
        }

        // ==================== EMBEVERAGE: THE DRINK AND ITS RAMP ====================

        // Sizes are in art units (multiply by DrinkScale for pixels). Everything is measured outwards
        // from the glass towards the side the ramp is on.
        private const double DrinkScale = 1.08;
        private const double StrawTipX = 18, StrawTipY = 50;
        private const double RampGap = 19;             // glass centre to the upright face of the ramp
        private const double RampLen = 146;
        // Hand-drawn outline of the ramp top: distance from the upright face, and height as a share of RampH
        private static readonly double[] RampTopX = { 0, 16, 36, 52, 73, 96, 112, 128, 143, RampLen };
        private static readonly double[] RampTopY = { 0.98, 1.0, 0.975, 0.995, 1.01, 0.77, 0.60, 0.37, 0.07, 0 };
        private const double SipMouthX = 32.8, SipMouthY = 22;   // mouth position on a sipping caterpillar
        private const int MaxDrinksWaiting = 5;
        private const double DrinkNapChance = 0.002;   // per frame at 60 a second, once a sleepy one is due a nap
        private const double ScreenPad = 42;           // half a caterpillar: keeps all of it on the screen

        private void OrderDrink()
        {
            if (_enabled && _drinksWaiting < MaxDrinksWaiting) _drinksWaiting++;
        }

        private void StartDrink()
        {
            // stay clear of the menu when it is open, because it would hide the whole thing
            int side = _rng.NextDouble() < 0.5 ? -1 : 1;
            if (_menuVisible) side = _screenW - _hudRight - 0.5 * _hudPanel.ActualWidth > 0.5 * _screenW ? -1 : 1;

            double fromEdge = Math.Min(0.45 * _screenW, 240 + 180 * _rng.NextDouble());
            _drink = new DrinkScene
            {
                Side = side,
                X = side > 0 ? _screenW - fromEdge : fromEdge,
                Y = -20,
                Vy = 1.6
            };
            _drink.Ground = FindDrinkGround(side);
            _drink.GroundY = DrinkGroundTarget(_drink);
        }

        // The glass needs a surface that runs right up to the screen edge: the taskbar, or else the floor (null)
        private Platform FindDrinkGround(int side)
        {
            Platform best = null;
            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform p = _platforms[i];
                if (p.Y < 0.8 * _screenH || p.Width < 0.5 * _screenW) continue;
                if (side < 0 ? p.Left > 12 : p.Right < _screenW - 12) continue;
                if (best == null || p.Width > best.Width) best = p;
            }
            return best;
        }

        private double DrinkGroundTarget(DrinkScene s) { return s.Ground != null ? s.Ground.Y : _screenH - 4; }

        private Monster FindDrinker(DrinkScene s)
        {
            Monster best = null;
            double bestScore = 1e9;
            for (int i = 0; i < _monsterList.Count; i++)
            {
                Monster m = _monsterList[i];
                if (m.State == "drag") continue;
                double score = Hypot(m.X - s.X, m.Y - s.Y);
                if (m.State == "eat" || m.State == "sleep" || m.State == "cry") score += 3000;   // busy ones only if they must
                if (score < bestScore) { bestScore = score; best = m; }
            }
            return best;
        }

        // Height of the ramp at x, 0 when x is not on it
        private static double RampHeightAt(DrinkScene s, double x)
        {
            double q = (x - s.RampX) * s.Side / DrinkScale;
            if (q < 0 || q >= RampLen) return 0;
            int i = 1;
            while (q > RampTopX[i]) i++;
            double f = (q - RampTopX[i - 1]) / (RampTopX[i] - RampTopX[i - 1]);
            return s.RampH * (RampTopY[i - 1] + (RampTopY[i] - RampTopY[i - 1]) * f);
        }

        private void UpdateDrink(double d)
        {
            if (_drink == null)
            {
                if (_drinksWaiting == 0) return;
                _drinksWaiting--;
                StartDrink();
            }

            DrinkScene s = _drink;
            s.MoveSpd = 0;
            s.Sy += (1.0 - s.Sy) * Math.Min(1.0, 0.2 * d);

            Platform ground = RefreshPlatform(s.Ground);
            s.Ground = ground ?? FindDrinkGround(s.Side);
            s.GroundY += (DrinkGroundTarget(s) - s.GroundY) * Math.Min(1.0, 0.3 * d);

            if (s.Phase == DrinkPhase.Falling)
            {
                s.Vy = Math.Min(13.0, s.Vy + 0.46 * d);
                s.Y += s.Vy * d;
                if (s.Y < s.GroundY) return;
                s.Y = s.GroundY;
                s.Sy = 0.82;
                SpawnCrumbs(s.X, s.Y - 50 * DrinkScale, s.Vy > 5 ? 8 : 3, _drinkDropColors);
                if (s.Vy > 5) { s.Vy *= -0.3; return; }
                s.Phase = DrinkPhase.Fetch;
            }
            s.Y = s.GroundY;

            // anyone asleep where the ramp is gets woken up
            for (int i = 0; i < _monsterList.Count; i++)
            {
                Monster o = _monsterList[i];
                if (o.State != "sleep" || !TouchesRamp(o)) continue;
                o.State = "walk";
                o.Mood = "happy";
                o.Timer = 40;
                o.SleepCd = 240;
            }

            if (s.Drinker == null)
            {
                s.Engaged = false;
                s.Napping = false;
                s.BreakT = 0;
                s.Breaks = 0;
                s.Tripped = false;
                s.Drinker = FindDrinker(s);
                if (s.Drinker == null) return;     // nobody about: the drink waits
            }

            Monster m = s.Drinker;
            double ms = 1.08 * m.SizeScale;

            // the flat top is just high enough for this caterpillar's mouth to meet the straw
            double rampH = StrawTipY - SipMouthY * ms / DrinkScale;
            s.RampH = s.RampOut ? s.RampH + (rampH - s.RampH) * Math.Min(1.0, 0.1 * d) : rampH;

            if (m.State != "drink" && !TryStartDrinking(s, m, d)) return;
            if (TraitInterrupts(s, m, d)) return;
            UpdateDrinker(s, m, ms, d);
        }

        // Brings the drinker (back) to the drink once it is free, and takes over from its normal behaviour there.
        // The scene itself remembers how far things got, so it carries on from where it stopped.
        private bool TryStartDrinking(DrinkScene s, Monster m, double d)
        {
            bool shy = m.Has(TraitFlags.FleesMouse);
            if (s.Napping)
            {
                if (m.State == "sleep" && !(shy && CursorDistance(m) < FleeRadius(m))) return false;
                s.Napping = false;
                if (m.State == "sleep" || m.State == "idle" || m.State == "walk")
                {
                    m.State = "drink";      // woke up where it was
                    return true;
                }
            }

            s.Engaged = false;
            if (m.State == "drag" || m.State == "jump" || m.State == "float" || m.State == "cry" || m.State == "sleep") return false;
            if (shy && m.FearT > 0) return false;
            if (s.BreakT > 0) { s.BreakT -= d; return false; }

            ReleaseFromFood(m);
            if (Math.Abs(m.Y - s.GroundY) > 110)
            {
                LaunchJump(m, s.Ground ?? MakeFloorPlatform(), m.X, s.GroundY, m.Has(TraitFlags.Bouncy));
                return false;
            }
            m.State = "drink";
            m.Mood = "pleased";
            m.Plat = null;
            m.Target = null;
            m.RouteHop = null;
            m.LookDown = false;
            m.FearT = 0;
            return true;
        }

        private bool TouchesRamp(Monster m)
        {
            if (_drink == null || !_drink.RampOut || m.Y < _drink.GroundY - 60) return false;
            double q = (m.X - _drink.RampX) * _drink.Side;       // distance outwards from the upright face
            double body = 40 * 1.08 * m.SizeScale;
            return q > -body && q < RampLen * DrinkScale + body;
        }

        private static double FleeRadius(Monster m) { return m.Has(TraitFlags.CursorBuddy) ? 110.0 : 140.0; }

        private double CursorDistance(Monster m)
        {
            return _mouseActive ? Hypot(m.X - _mouseX, (m.Y - 22 * m.SizeScale) - _mouseY) : 1e9;
        }

        // A drinking caterpillar is still itself: shy ones bolt from the cursor, sleepy ones doze off, clumsy
        // ones fall off the ramp and cursor lovers nip off for a visit. Returns true if it stopped what it was doing.
        private bool TraitInterrupts(DrinkScene s, Monster m, double d)
        {
            if (s.Phase == DrinkPhase.Hop || m.X < ScreenPad || m.X > _screenW - ScreenPad) return false;

            if (m.Has(TraitFlags.FleesMouse) && CursorDistance(m) < FleeRadius(m))
            {
                LeaveDrink(s, m, m.X + (m.X >= _mouseX ? 90 : -90));
                m.FearT = 26;
                m.Mood = "meh";
                return true;
            }

            // no likelier than on any other walk, and never on or against the ramp
            if (m.Has(TraitFlags.Sleepy) && m.SleepCd <= 0 && !TouchesRamp(m) && _rng.NextDouble() < DrinkNapChance * d)
            {
                s.Napping = true;
                StartNap(m);
                return true;
            }

            if (m.Has(TraitFlags.Clumsy) && !s.Tripped && s.Phase == DrinkPhase.Climb && s.Engaged &&
                RampHeightAt(s, m.X) > 0.6 * s.RampH && _rng.NextDouble() < 0.03 * d)
            {
                s.Tripped = true;
                s.Engaged = false;
                TripOffLedge(m);
                return true;
            }

            if (m.Has(TraitFlags.CursorBuddy) && s.Phase == DrinkPhase.Sip && s.Breaks < 2 && _mouseActive &&
                s.Level < 0.7 - 0.35 * s.Breaks && s.Level > 0 && CursorDistance(m) > 280)
            {
                s.Breaks++;
                s.BreakT = 240;
                LeaveDrink(s, m, m.X + (_mouseX >= m.X ? 60 : -60));
                return true;
            }
            return false;
        }

        // Hands the drinker back to its normal behaviour, hopping down first if it is up on the ramp
        private void LeaveDrink(DrinkScene s, Monster m, double x)
        {
            s.Engaged = false;
            m.Rot = 0;
            if (s.GroundY - m.Y > 6)
            {
                LaunchJump(m, s.Ground ?? MakeFloorPlatform(), x, s.GroundY, false);
                return;
            }
            m.State = "walk";
            m.Timer = 45;
            m.Plat = s.Ground;
        }

        private void UpdateDrinker(DrinkScene s, Monster m, double ms, double d)
        {
            int side = s.Side;
            double edge = side > 0 ? _screenW : 0;
            double pace = GetWalkMultiplier(m, true);
            double pushSpd = 1.35 * pace;
            double behindRamp = side * (RampLen * DrinkScale + 20 * ms);   // from the ramp face to a caterpillar pushing it
            double tilt = 0;
            bool onRamp = false;

            m.Mood = "pleased";
            m.FeetOnFloor = false;

            switch (s.Phase)
            {
                case DrinkPhase.Fetch:
                    s.RampX = edge + side * 12;
                    if (!WalkDrinker(s, m, s.RampX + behindRamp, pace, d)) break;
                    s.T += d;
                    if (s.T > 20) SetDrinkPhase(s, DrinkPhase.PushRamp, true);
                    break;

                case DrinkPhase.PushRamp:
                    s.RampOut = true;
                    if (!s.Engaged)
                    {
                        s.Engaged = WalkDrinker(s, m, s.RampX + behindRamp, pace, d);
                        break;
                    }
                    double restX = s.X + side * RampGap * DrinkScale;
                    double left = Math.Abs(restX - s.RampX);
                    s.MoveSpd = pushSpd;
                    s.RampX -= side * Math.Min(left, pushSpd * d);
                    m.X = s.RampX + behindRamp;
                    m.Dir = -side;
                    tilt = -side * 0.13;                       // head down, shoving
                    m.FeetOnFloor = true;
                    if (left <= pushSpd * d)
                    {
                        s.Sy = 0.95;
                        SetDrinkPhase(s, DrinkPhase.Climb, true);
                    }
                    break;

                case DrinkPhase.Climb:
                    if (!s.Engaged)
                    {
                        s.Engaged = WalkDrinker(s, m, s.RampX + behindRamp, pace, d);
                        break;
                    }
                    onRamp = true;
                    if (WalkDrinker(s, m, s.X + side * (StrawTipX * DrinkScale + SipMouthX * ms), (m.Has(TraitFlags.Climber) ? 1.2 : 0.7) * pace, d))
                        SetDrinkPhase(s, DrinkPhase.Sip, true);
                    break;

                case DrinkPhase.Sip:
                    if (!s.Engaged) { SetDrinkPhase(s, DrinkPhase.Climb, false); break; }
                    onRamp = true;
                    m.Dir = -side;
                    if (s.Level > 0)
                    {
                        m.Mood = "sip";
                        double gulp = 1.0 + 0.8 * Math.Sin(0.2 * _tickCount);
                        s.Level = Math.Max(0, s.Level - gulp * d / (m.Has(TraitFlags.Foodie) ? 190.0 : 280.0));
                        m.Sy = 1.0 + 0.03 * Math.Sin(0.2 * _tickCount);
                        break;
                    }
                    s.T += d;                                  // a moment to enjoy it, or to cry that it is gone
                    bool upset = m.Has(TraitFlags.Crybaby);
                    if (upset)
                    {
                        m.Mood = "sad";
                        m.TearCd -= d;
                        if (m.TearCd <= 0) SpawnTear(m);
                    }
                    if (s.T > (upset ? 130 : 45))
                    {
                        m.Sy = 1.16;
                        SetDrinkPhase(s, DrinkPhase.Hop, true);
                    }
                    break;

                case DrinkPhase.Hop:
                    if (!s.Engaged) { SetDrinkPhase(s, DrinkPhase.PushRampAway, false); break; }
                    bool floaty = m.Has(TraitFlags.CloudHopper);
                    s.T += d / (floaty ? 95.0 : m.Has(TraitFlags.Zoomy) ? 36.0 : m.Has(TraitFlags.Slow) ? 70.0 : 48.0);
                    double t = Math.Min(1.0, s.T);
                    double fromX = side * (StrawTipX * DrinkScale + SipMouthX * ms);
                    m.X = s.X + fromX + (-side * 76 - fromX) * t;
                    m.Y = s.GroundY - s.RampH * DrinkScale * (1 - t) - (floaty ? 460 : 300) * t * (1 - t);
                    m.Rot = 0;
                    if (t >= 1.0)
                    {
                        m.Sy = 0.78;
                        SetDrinkPhase(s, DrinkPhase.PushRampAway, false);
                        if (m.Has(TraitFlags.Bouncy))
                            LaunchJump(m, s.Ground ?? MakeFloorPlatform(), m.X - side * 24, s.GroundY, true);
                    }
                    return;

                case DrinkPhase.PushRampAway:
                    double faceX = -side * 36.5 * ms;          // head against the upright face
                    if (!s.Engaged)
                    {
                        s.Engaged = WalkDrinker(s, m, s.RampX + faceX, pace, d);
                        break;
                    }
                    s.MoveSpd = pushSpd;
                    s.RampX += side * pushSpd * d;
                    m.X = StayInView(s.RampX + faceX, ms);
                    m.Dir = side;
                    tilt = side * 0.08;
                    m.FeetOnFloor = true;
                    if ((s.RampX - edge) * side > 4)
                    {
                        s.RampOut = false;
                        SetDrinkPhase(s, DrinkPhase.PushOut, false);
                    }
                    break;

                case DrinkPhase.PushOut:
                    double pushX = -side * (12 * DrinkScale + 36.5 * ms);
                    if (!s.Engaged)
                    {
                        s.Engaged = WalkDrinker(s, m, s.X + pushX, pace, d);
                        break;
                    }
                    s.MoveSpd = pushSpd;
                    s.X += side * pushSpd * d;
                    m.X = StayInView(s.X + pushX, ms);
                    m.Dir = side;
                    if ((s.X - edge) * side > 24 * DrinkScale)
                    {
                        _drink = null;
                        m.State = "idle";
                        m.Timer = 55;
                        m.Rot = 0;
                        m.Plat = s.Ground;
                        m.Y = DrinkGroundTarget(s);
                        return;
                    }
                    break;
            }

            // stand on whatever is underfoot, leaning with the slope
            double y = s.GroundY;
            if (onRamp)
            {
                double reach = 26 * ms;
                double hl = RampHeightAt(s, m.X - reach);
                double hr = RampHeightAt(s, m.X + reach);
                y -= Math.Max(0.5 * (hl + hr), RampHeightAt(s, m.X)) * DrinkScale;
                tilt = Math.Atan2((hl - hr) * DrinkScale, 2 * reach);
            }
            double ease = Math.Min(1.0, 0.35 * d);
            m.Y += (y - m.Y) * ease;
            m.Rot += (tilt - m.Rot) * ease;
        }

        // The last shove sends things over the edge; the caterpillar itself stops with its whole body on the screen
        private double StayInView(double x, double ms)
        {
            return Clamp(x, 42 * ms, _screenW - 42 * ms);
        }

        private static void SetDrinkPhase(DrinkScene s, DrinkPhase phase, bool engaged)
        {
            s.Phase = phase;
            s.Engaged = engaged;
            s.T = 0;
        }

        // Walks the drinker towards x (which may be off the screen), hurrying when it is far; true once it is there
        private static bool WalkDrinker(DrinkScene s, Monster m, double x, double pace, double d)
        {
            double dx = x - m.X;
            double dist = Math.Abs(dx);
            if (dist < 0.5) return true;
            m.Dir = dx > 0 ? 1 : -1;
            s.MoveSpd = 1.8 * pace * Clamp(dist / 300.0, 1.0, 2.4);
            double step = s.MoveSpd * d;
            m.X = step >= dist ? x : m.X + m.Dir * step;
            return step >= dist;
        }

        private void ResetAllFoodTrackers()
        {
            for (int i = 0; i < _monsterList.Count; i++)
            {
                Monster m = _monsterList[i];
                m.FoodT = 0;
                m.FetchCd = 0;
                m.RouteHop = null;
                if (m.Has(TraitFlags.Foodie) && m.State == "sleep")
                {
                    m.State = "walk";
                    m.Mood = "pleased";
                    m.Sy = 1.14;
                    m.Timer = 40;
                    m.SleepCd = 240;
                }
            }
        }

        private double GetWalkMultiplier(Monster m, bool hasFood)
        {
            double mult = 1.0;
            bool slow = m.Has(TraitFlags.Slow) && !(m.FearT > 0);
            bool zoom = m.Has(TraitFlags.Zoomy);
            if (slow && zoom) mult *= 1.05;
            else if (slow) mult *= 0.58;
            else if (zoom) mult *= 1.62;

            if (m.Has(TraitFlags.Foodie) && hasFood) mult *= 1.50;
            if (m.Has(TraitFlags.CursorBuddy)) mult *= 1.15;
            if (m.Has(TraitFlags.Child)) mult *= 1.12;
            return mult;
        }

        private double GetJumpGravity(Monster m, bool fleeing)
        {
            double g = 0.42;
            bool slow = m.Has(TraitFlags.Slow) && !fleeing && !(m.FearT > 0);
            bool floaty = m.Has(TraitFlags.CloudHopper);
            bool zoomy = m.Has(TraitFlags.Zoomy);

            if (slow && floaty) g = 0.13;
            else if (slow) g = 0.16;
            else if (floaty) g = 0.18;

            if (zoomy) g = slow || floaty ? Math.Min(0.34, g * 1.45) : 0.54;
            return g;
        }

        private void SpawnSparkles(Monster m, double d)
        {
            if (!m.Has(TraitFlags.Sparkly)) return;
            m.SparkleCd -= d;
            if (m.SparkleCd > 0) return;

            bool activeMove = (m.State == "jump" || m.State == "float" || m.State == "drag");
            bool walking = (m.State == "walk" || m.State == "drink");
            m.SparkleCd = activeMove ? 2.6 : (walking ? 5.2 : 13.0);

            int count = activeMove ? 2 : 1;
            double sc = m.SizeScale;
            for (int k = 0; k < count; k++)
            {
                bool isStar = _rng.NextDouble() < 0.65;
                Color col = _rng.NextDouble() < 0.35
                    ? m.Preset.BodyColor
                    : _sparkleGoldColors[_rng.Next(_sparkleGoldColors.Length)];

                _particles.Add(new Particle
                {
                    Kind = 3,
                    SubKind = isStar ? 0 : 1,
                    X = m.X + (44 * _rng.NextDouble() - 22) * sc,
                    Y = m.Y - (6 + 34 * _rng.NextDouble()) * sc,
                    Vx = (_rng.NextDouble() - 0.5) * (activeMove ? 0.9 : 0.45),
                    Vy = -0.35 - 0.55 * _rng.NextDouble(),
                    Life = 32 + _rng.Next(22),
                    MaxLife = 54,
                    Phase = 6.283 * _rng.NextDouble(),
                    Size = isStar ? (4.5 + 3.8 * _rng.NextDouble()) : (2.2 + 1.8 * _rng.NextDouble()),
                    Rot = _rng.NextDouble() * Math.PI,
                    RotSpd = (_rng.NextDouble() - 0.5) * 0.08,
                    Color = col
                });
            }
        }

        private void UpdateMonster(Monster m, double d)
        {
            if (m.FetchCd > 0) m.FetchCd -= d;
            if (m.Has(TraitFlags.Sleepy) && m.SleepCd > 0 && m.State != "sleep") m.SleepCd -= d;

            SpawnSparkles(m, d);

            if (m.State != "float" && m.Chute > 0)
            {
                UpdateLandedChute(m, d);
            }

            FoodItem food = GetActiveFood(m);
            if (food != null && m.State != "eat") m.FoodT += d;
            else if (food == null) { m.FoodT = 0; m.RouteHop = null; }

            m.Sy += (1.0 - m.Sy) * Math.Min(1.0, 0.18 * d);

            if (m.State == "drink")
            {
                // UpdateDrink moves it; only its legs are left to do here
                AnimateLegs(m, d, _drink != null ? _drink.MoveSpd : 0);
                return;
            }

            double mdx = m.X - _mouseX;
            double mdy = (m.Y - 22 * m.SizeScale) - _mouseY;
            double mdist = _mouseActive ? Hypot(mdx, mdy) : 1e9;

            double fleeRadius = FleeRadius(m);
            double followMinDist = m.Has(TraitFlags.FleesMouse) ? 200.0 : 95.0;

            if (m.Has(TraitFlags.FleesMouse) && m.State != "drag")
            {
                if (mdist < fleeRadius)
                {
                    m.FearT = 26;
                    if (m.State == "sleep")
                    {
                        m.State = "walk";
                        m.Mood = "meh";
                        m.Sy = 1.16;
                        m.Timer = 45;
                        m.SleepCd = 240;
                    }
                    else if (m.State == "idle" || m.State == "cry")
                    {
                        m.State = "walk";
                        m.Mood = "meh";
                        m.Timer = 45;
                    }
                    else if (m.State == "eat" && mdist < fleeRadius - 30)
                    {
                        ReleaseFromFood(m);
                        m.State = "walk";
                        m.Mood = "meh";
                        m.Timer = 45;
                    }
                }
                else if (m.FearT > 0)
                {
                    m.FearT -= d;
                }
            }

            if (m.Has(TraitFlags.CursorBuddy) && m.State == "sleep" && _mouseActive && mdist > 280)
            {
                m.State = "walk";
                m.Mood = "pleased";
                m.Sy = 1.12;
                m.Timer = 40;
                m.SleepCd = 240;
            }

            if (m.Plat != null)
            {
                Platform np = RefreshPlatform(m.Plat);
                if (np != null)
                {
                    if (!ReferenceEquals(np, m.Plat)) CarryWithPlatform(m, m.Plat, np);
                    m.Plat = np;
                    if (m.X < np.Left - 10 || m.X > np.Right + 10)
                    {
                        m.Plat = null;
                        m.RouteHop = null;
                        if (!TryRandomJump(m, m.Y > 0.6 * _screenH, false))
                        {
                            m.State = "jump";
                            m.JumpGrav = GetJumpGravity(m, false);
                            m.Mood = "meh";
                            m.Vy = 0;
                            m.FallStartY = m.Y;
                            m.AirT = 0;
                        }
                    }
                    else
                    {
                        m.Y = np.Y;
                    }
                }
                else
                {
                    m.Plat = null;
                    m.RouteHop = null;
                    if (!TryRandomJump(m, m.Y > 0.6 * _screenH, false))
                    {
                        m.State = "jump";
                        m.JumpGrav = GetJumpGravity(m, false);
                        m.Mood = "meh";
                        m.Vy = 0;
                        m.FallStartY = m.Y;
                        m.AirT = 0;
                    }
                }
            }

            double moveSpd = 0;

            if (m.ChuteFetch != 0 && DragsChute(m))
            {
                AnimateLegs(m, d, CollectChute(m, d));
                return;
            }

            if (m.State == "drag")
            {
                _dragVx *= Math.Pow(0.8, d);
                _dragVy *= Math.Pow(0.8, d);
                m.Mood = "meh";
                m.LookDown = true;
                double tgtRot = Clamp(-0.035 * _dragVx, -0.45, 0.45) + 0.07 * Math.Sin(0.55 * _tickCount);
                m.Rot += (tgtRot - m.Rot) * Math.Min(1.0, 0.25 * d);
            }
            else if (m.State == "sleep")
            {
                m.Rot *= Math.Pow(0.8, d);
                m.Mood = "sleep";
                m.LookDown = false;
                m.Timer -= d;
                m.ZTimer -= d;
                if (m.ZTimer <= 0)
                {
                    m.ZTimer = 44 + _rng.Next(24);
                    double sc = m.SizeScale;
                    _particles.Add(new Particle
                    {
                        Kind = 2,
                        X = m.X + (m.Dir == -1 ? -30 : 30) * sc,
                        Y = m.Y - 38 * sc,
                        Vx = m.Dir == -1 ? -0.25 : 0.25,
                        Vy = -0.48,
                        Life = 88,
                        MaxLife = 88,
                        Phase = 6.283 * _rng.NextDouble(),
                        Size = 11 + _rng.Next(4)
                    });
                }
                if (m.Timer <= 0)
                {
                    m.State = "idle";
                    m.Mood = "happy";
                    m.Timer = 35;
                    m.Sy = 1.12;
                    m.SleepCd = m.Has(TraitFlags.Zoomy) ? (520 + _rng.Next(420)) : (360 + _rng.Next(420));
                }
            }
            else if (m.State == "eat")
            {
                bool canEat = food != null && OnSameSurfaceAsFood(m, m.Plat, food) &&
                              (food.IsSub ? food.Eaters.Contains(m) : (food.Eater == null || food.Eater == m));
                if (canEat && food.IsSub)
                {
                    // Sandwich: up to two caterpillars share it, one at each end, each working on its own end
                    m.Rot *= Math.Pow(0.8, d);
                    int sd = m.EatSide != 0 ? m.EatSide : (m.X < food.X ? -1 : 1);
                    m.Dir = -sd;
                    m.Mood = "eat";
                    m.LookDown = false;

                    double eatPosX = GetEatStandX(m, food, sd);
                    double dx = eatPosX - m.X;
                    if (Math.Abs(dx) > 1.5)
                    {
                        moveSpd = (m.Has(TraitFlags.Slow) && !m.Has(TraitFlags.Zoomy)) ? 0.8 : 1.35;
                        double step = Math.Min(Math.Abs(dx), moveSpd * d);
                        m.X += (dx > 0 ? 1 : -1) * step;
                        m.Y = m.Plat != null ? m.Plat.Y : _screenH - 4;
                    }

                    double eatRate = m.Has(TraitFlags.Foodie) ? 1.45 : 1.0;
                    double prevT = m.EatT;
                    m.EatT += d * eatRate;
                    if (sd > 0) food.ProgR = m.EatT; else food.ProgL = m.EatT;

                    bool finished = false;
                    for (int b = 0; b < 4; b++)
                    {
                        if (prevT < SubBiteTimes[b] && m.EatT >= SubBiteTimes[b])
                        {
                            if (sd > 0) { if (food.Bites < b + 1) food.Bites = b + 1; }
                            else if (food.BitesL < b + 1) food.BitesL = b + 1;
                            m.Sy = m.Has(TraitFlags.Foodie) ? 0.82 : 0.88;
                            SpawnCrumbs(food.X + sd * SubBiteCutX[b], food.Y - 16, 7, _subCrumbColors);
                            if (SubRemaining(food) <= SubMinRemaining) finished = true;
                        }
                    }
                    if (m.EatT >= SubBiteTimes[4]) finished = true;
                    if (finished) FinishSub(food);
                }
                else if (canEat)
                {
                    // Apple: one caterpillar at a time, as before
                    food.Eater = m;
                    m.Rot *= Math.Pow(0.8, d);
                    int sd = m.EatSide != 0 ? m.EatSide : (m.X < food.X ? -1 : 1);
                    m.Dir = -sd;
                    food.Flip = sd;
                    m.Mood = "eat";
                    m.LookDown = false;

                    double eatPosX = GetEatStandX(m, food, sd);
                    double dx = eatPosX - m.X;
                    if (Math.Abs(dx) > 1.5)
                    {
                        moveSpd = (m.Has(TraitFlags.Slow) && !m.Has(TraitFlags.Zoomy)) ? 0.8 : 1.35;
                        double step = Math.Min(Math.Abs(dx), moveSpd * d);
                        m.X += (dx > 0 ? 1 : -1) * step;
                        m.Y = m.Plat != null ? m.Plat.Y : _screenH - 4;
                    }

                    double eatRate = m.Has(TraitFlags.Foodie) ? 1.45 : 1.0;
                    double prevT = m.EatT;
                    m.EatT += d * eatRate;

                    if (prevT < 40 && m.EatT >= 40)
                    {
                        food.Bites = 1;
                        m.Sy = 0.9;
                        SpawnCrumbs(food.X, food.Y, 5, _appleCrumbColors);
                    }
                    else if (prevT < 115 && m.EatT >= 115)
                    {
                        food.Bites = 2;
                        m.Sy = 0.9;
                        SpawnCrumbs(food.X, food.Y, 5, _appleCrumbColors);
                    }
                    else if (m.EatT >= 185)
                    {
                        SpawnCrumbs(food.X, food.Y, 7, _appleCrumbColors);
                        _apple = null;
                        ResetAllFoodTrackers();
                        _appleTimer = 2400 + _rng.Next(2000);
                        m.State = "idle";
                        m.Mood = "pleased";
                        m.Timer = 55;
                        m.Sy = 1.1;
                    }
                }
                else
                {
                    ReleaseFromFood(m);
                    m.State = "walk";
                    m.Mood = "happy";
                    m.Timer = 40;
                }
            }
            else if (m.State == "walk")
            {
                m.Rot *= Math.Pow(0.8, d);
                double mult = GetWalkMultiplier(m, food != null);
                Platform plat = m.Plat;

                if (m.Has(TraitFlags.FleesMouse) && m.FearT > 0)
                {
                    int fd = Math.Abs(m.X - _mouseX) < 4 ? m.Dir : (m.X >= _mouseX ? 1 : -1);
                    m.Dir = fd;
                    m.Mood = "meh";
                    m.LookDown = false;
                    moveSpd = 2.75 * GetFleeBoost(mdist, fleeRadius);
                    m.X += fd * moveSpd * d;

                    if (plat != null)
                    {
                        m.Y = plat.Y;
                        double margin = Math.Min(22, 0.32 * plat.Width);
                        bool atEdge = (fd == -1 && m.X <= plat.Left + margin) || (fd == 1 && m.X >= plat.Right - margin);
                        bool atWall = (fd == -1 && m.X <= ScreenPad) || (fd == 1 && m.X >= _screenW - ScreenPad);
                        Platform adj = atEdge ? FindAdjacentPlatform(plat, fd) : null;
                        if (adj != null)
                        {
                            m.Plat = adj;
                            m.X = Clamp(m.X, adj.Left + 4, adj.Right - 4);
                            m.Y = adj.Y;
                            RememberPlatform(m, adj.Id);
                        }
                        else if (atEdge || atWall)
                        {
                            if (!TryRandomJump(m, m.Y > 0.6 * _screenH, true))
                            {
                                if (atWall)
                                {
                                    m.X = Clamp(m.X, ScreenPad, _screenW - ScreenPad);
                                }
                                else
                                {
                                    m.FromPlatId = plat.Id;
                                    m.Plat = null;
                                    m.Target = null;
                                    m.RouteHop = null;
                                    m.ToFloor = false;
                                    m.IsBounceHop = false;
                                    m.State = "jump";
                                    m.JumpGrav = 0.42;
                                    m.Trip = false;
                                    m.Mood = "meh";
                                    m.Vx = 3.4 * fd;
                                    m.Vy = -5.2;
                                    m.FallStartY = m.Y;
                                    m.AirT = 0;
                                }
                            }
                        }
                    }
                    else
                    {
                        m.Y = _screenH - 4;
                        if (m.X <= ScreenPad + 2 || m.X >= _screenW - ScreenPad - 2 || (mdist < 90 && _platforms.Count > 0))
                        {
                            m.X = Clamp(m.X, ScreenPad, _screenW - ScreenPad);
                            TryRandomJump(m, true, true);
                        }
                    }
                }
                else if (food != null && OnSameSurfaceAsFood(m, plat, food))
                {
                    int sd;
                    double tx = GetEatStandX(m, food, 0, out sd);
                    double dx = tx - m.X;
                    if (Math.Abs(dx) <= 6)
                    {
                        m.X = tx;
                        m.Y = plat != null ? plat.Y : _screenH - 4;
                        m.State = "eat";
                        m.Mood = "eat";
                        m.EatSide = sd;
                        m.Dir = -sd;
                        m.LookDown = false;
                        if (food.IsSub)
                        {
                            // carry on from where the last caterpillar stopped at this end of the sandwich
                            m.EatT = sd > 0 ? food.ProgR : food.ProgL;
                            food.Eaters.Add(m);
                        }
                        else
                        {
                            m.EatT = 0;
                            food.Flip = sd;
                            food.Eater = m;
                        }
                    }
                    else
                    {
                        m.Dir = dx > 0 ? 1 : -1;
                        m.Mood = "pleased";
                        m.LookDown = false;
                        moveSpd = 1.8 * mult;
                        m.X += m.Dir * Math.Min(Math.Abs(dx), moveSpd * d);
                        m.Y = plat != null ? plat.Y : _screenH - 4;
                    }
                }
                else if (food != null)
                {
                    if (plat != null)
                    {
                        if (m.RouteHop == null || (!m.RouteHop.IsFloor && (SamePlatform(m.RouteHop, plat) || RefreshPlatform(m.RouteHop) == null)))
                            m.RouteHop = ComputeNextHopToPoint(m, food.X, food.Y, food.Plat);

                        Platform hop = m.RouteHop ?? food.Plat ?? MakeFloorPlatform();
                        double goalX = (hop.IsFloor || SamePlatform(hop, food.Plat)) ? food.X : hop.CenterX;
                        double pad = Math.Min(20, 0.28 * plat.Width);
                        double standX = goalX < plat.Left ? plat.Left + pad : (goalX > plat.Right ? plat.Right - pad : Clamp(goalX, plat.Left + pad, plat.Right - pad));
                        double dx = standX - m.X;
                        int dir = dx >= 0 ? 1 : -1;

                        Platform adj = Math.Abs(dx) < 36 ? FindAdjacentPlatform(plat, dir) : null;
                        if (adj != null && ((dir == -1 && goalX < plat.Left) || (dir == 1 && goalX > plat.Right)))
                        {
                            m.Dir = dir;
                            m.Mood = "pleased";
                            m.LookDown = false;
                            moveSpd = 1.7 * mult;
                            m.X += dir * moveSpd * d;
                            m.Y = plat.Y;
                            if ((dir == -1 && m.X <= plat.Left) || (dir == 1 && m.X >= plat.Right))
                            {
                                m.Plat = adj;
                                m.X = Clamp(m.X, adj.Left + 4, adj.Right - 4);
                                m.Y = adj.Y;
                                m.RouteHop = null;
                            }
                        }
                        else if (Math.Abs(dx) <= 10 && m.FetchCd <= 0)
                        {
                            JumpToPlatform(m, hop, food);
                        }
                        else
                        {
                            m.Dir = dir;
                            m.Mood = "pleased";
                            m.LookDown = false;
                            moveSpd = Math.Abs(dx) > 1 ? 1.7 * mult : 0;
                            m.X += dir * Math.Min(Math.Abs(dx), moveSpd * d);
                            m.Y = plat.Y;
                        }
                    }
                    else
                    {
                        if (m.FetchCd <= 0)
                        {
                            Platform hop = ComputeNextHopToPoint(m, food.X, food.Y, food.Plat);
                            JumpToPlatform(m, hop, food);
                        }
                    }
                }
                else if (m.Has(TraitFlags.CursorBuddy) && _mouseActive && mdist > followMinDist)
                {
                    Platform cursorPlat = FindPlatformNearPoint(_mouseX, _mouseY + 10);
                    double standOffset = m.Has(TraitFlags.FleesMouse) ? 145.0 : 55.0;
                    if (plat != null && cursorPlat != null && SamePlatform(plat, cursorPlat))
                    {
                        double desiredX = Clamp(_mouseX + (m.X < _mouseX ? -standOffset : standOffset), plat.Left + 18, plat.Right - 18);
                        double dx = desiredX - m.X;
                        if (Math.Abs(dx) <= 10)
                        {
                            m.Dir = _mouseX >= m.X ? 1 : -1;
                            m.State = "idle";
                            m.Mood = "pleased";
                            m.Timer = 45;
                        }
                        else
                        {
                            m.Dir = dx > 0 ? 1 : -1;
                            m.Mood = "pleased";
                            m.LookDown = false;
                            moveSpd = 1.65 * mult;
                            m.X += m.Dir * Math.Min(Math.Abs(dx), moveSpd * d);
                            m.Y = plat.Y;
                        }
                    }
                    else if (m.FetchCd <= 0)
                    {
                        // working out the way there takes a while, so it is not done again for every step
                        m.FollowT -= d;
                        Platform hop = m.FollowT > 0 ? RefreshPlatform(m.FollowHop) : null;
                        if (hop == null || SamePlatform(hop, plat))
                        {
                            hop = ComputeNextHopToPoint(m, _mouseX, _mouseY + 12, cursorPlat);
                            m.FollowT = 12;
                        }
                        m.FollowHop = hop;
                        if (hop != null && !SamePlatform(hop, plat))
                        {
                            if (plat != null)
                            {
                                double pad = Math.Min(20, 0.28 * plat.Width);
                                double sx = Clamp(hop.CenterX, plat.Left + pad, plat.Right - pad);
                                double dx = sx - m.X;
                                if (Math.Abs(dx) <= 14)
                                {
                                    JumpToPlatform(m, hop, null);
                                }
                                else
                                {
                                    m.Dir = dx > 0 ? 1 : -1;
                                    m.Mood = "pleased";
                                    moveSpd = 1.6 * mult;
                                    m.X += m.Dir * Math.Min(Math.Abs(dx), moveSpd * d);
                                    m.Y = plat.Y;
                                }
                            }
                            else
                            {
                                JumpToPlatform(m, hop, null);
                            }
                        }
                        else
                        {
                            WalkNormally(m, plat, d, mult, out moveSpd);
                        }
                    }
                    else
                    {
                        WalkNormally(m, plat, d, mult, out moveSpd);
                    }
                }
                else
                {
                    WalkNormally(m, plat, d, mult, out moveSpd);
                }
            }
            else if (m.State == "idle")
            {
                m.Timer -= d;
                m.Rot *= Math.Pow(0.8, d);
                Platform plat = m.Plat;

                if (food != null && m.FetchCd <= 0)
                {
                    if (plat != null || food.Plat == null)
                    {
                        m.State = "walk";
                        m.Timer = 35;
                    }
                    else
                    {
                        JumpToPlatform(m, ComputeNextHopToPoint(m, food.X, food.Y, food.Plat), food);
                    }
                }

                if (m.State == "idle" && plat != null)
                {
                    double pad = Math.Min(22, 0.32 * plat.Width);
                    double distEdge = m.Dir == -1 ? (m.X - plat.Left - pad) : (plat.Right - m.X - pad);
                    bool atScreenEdge = (m.Dir == -1 && plat.Left <= 12) || (m.Dir == 1 && plat.Right >= _screenW - 12);
                    double edgeWarn = Math.Min(40, Math.Max(16, 0.32 * (plat.Width - 2 * pad)));
                    bool fearless = m.Has(TraitFlags.Fearless) || m.Has(TraitFlags.CloudHopper);

                    if (!fearless && distEdge < edgeWarn && !atScreenEdge && FindAdjacentPlatform(plat, m.Dir) == null)
                    {
                        m.Mood = "meh";
                        m.LookDown = true;
                    }
                    else
                    {
                        m.LookDown = false;
                        if (m.Mood == "meh" || m.Mood == "sad" || m.Mood == "eat" || m.Mood == "sleep")
                            m.Mood = _rng.NextDouble() < 0.35 ? "pleased" : "happy";
                    }
                }

                if (m.State == "idle" && m.Timer <= 0)
                {
                    if (m.Has(TraitFlags.Sleepy) && m.SleepCd <= 0 && food == null && _rng.NextDouble() < 0.5)
                    {
                        StartNap(m);
                    }
                    else if (_rng.NextDouble() < 0.62 && TryRandomJump(m, m.Plat == null || m.Y > 0.76 * _screenH, false))
                    {
                    }
                    else if (m.Plat != null)
                    {
                        m.State = "walk";
                        if (_rng.NextDouble() < 0.5) m.Dir = -m.Dir;
                        m.Speed = 0.95 + 1.35 * _rng.NextDouble();
                        m.Timer = m.Has(TraitFlags.Zoomy) ? (25 + _rng.Next(40)) : (35 + _rng.Next(75));
                    }
                    else if (!TryRandomJump(m, true, false))
                    {
                        m.State = "walk";
                        m.Timer = 35;
                    }
                }
            }
            else if (m.State == "jump")
            {
                double prevY = m.Y;
                double gr = m.JumpGrav > 0 ? m.JumpGrav : 0.42;
                m.AirT += d * (gr < 0.3 ? 0.6 : 1.0);
                m.Vy += gr * d;

                if (!m.Trip && m.Vy > 0)
                {
                    if (m.Target != null)
                    {
                        Platform refreshed = RefreshPlatform(m.Target);
                        if (refreshed != null) m.Target = refreshed;
                        if (m.Y < m.Target.Y)
                        {
                            double dy = m.Target.Y - m.Y;
                            double tRem = (-m.Vy + Math.Sqrt(m.Vy * m.Vy + 2 * gr * dy)) / gr;
                            if (tRem > 1)
                            {
                                double desiredVx = (Clamp(m.TargetX, m.Target.Left + 6, m.Target.Right - 6) - m.X) / tRem;
                                m.Vx += (desiredVx - m.Vx) * Math.Min(1.0, 0.22 * d);
                            }
                        }
                    }
                    else if (m.ToFloor && m.Y < _screenH - 4)
                    {
                        double dy = (_screenH - 4) - m.Y;
                        double tRem = (-m.Vy + Math.Sqrt(m.Vy * m.Vy + 2 * gr * dy)) / gr;
                        if (tRem > 1)
                        {
                            m.Vx += (((m.TargetX - m.X) / tRem) - m.Vx) * Math.Min(1.0, 0.22 * d);
                        }
                    }
                }

                if (_parachutes && NeedsParachute(m))
                {
                    m.State = "float";
                    m.Trip = false;
                    m.Dropped = false;
                    m.Target = null;
                    m.FromPlatId = 0;
                    m.BouncesLeft = 0;
                    m.Chute = 0;
                    m.ChuteT = 0;
                    m.ChuteDown = 0;
                    m.ChuteRot = Math.Atan2(-m.Vx, m.Vy);
                    m.Rot = Math.IEEERemainder(m.Rot, 2 * Math.PI);
                    UpdateFloating(m, d, food);
                    AnimateLegs(m, d, moveSpd);
                    return;
                }

                m.X += m.Vx * d;
                m.Y += m.Vy * d;

                if (m.X < ScreenPad) { m.X = ScreenPad; m.Vx = 0.6 * Math.Abs(m.Vx); m.Dir = 1; }
                if (m.X > _screenW - ScreenPad) { m.X = _screenW - ScreenPad; m.Vx = -0.6 * Math.Abs(m.Vx); m.Dir = -1; }

                if (m.Trip) m.Rot += (m.Has(TraitFlags.CloudHopper) ? 0.08 : 0.14) * m.Dir * d;
                else m.Rot *= Math.Pow(0.85, d);

                if (m.Vy > 0 && !m.ToFloor)
                {
                    bool landed = false;
                    if (m.Target != null && !m.Trip)
                    {
                        Platform p = m.Target;
                        if (m.X >= p.Left - 14 && m.X <= p.Right + 14 && prevY <= p.Y + 12 && m.Y >= p.Y - 2)
                        {
                            LandOnPlatform(m, p, false, food);
                            landed = true;
                        }
                    }

                    if (!landed)
                    {
                        Platform hit = null;     // the first edge it falls onto, when it passes several in one step
                        for (int i = 0; i < _platforms.Count; i++)
                        {
                            Platform p = _platforms[i];
                            if (p.Id == m.FromPlatId && m.AirT < 14) continue;
                            if (m.Target != null && !m.Trip && p.Id != m.Target.Id && m.Y < m.Target.Y - 16) continue;
                            if (hit != null && p.Y >= hit.Y) continue;
                            if (m.X >= p.Left && m.X <= p.Right && prevY <= p.Y + 10 && m.Y >= p.Y - 2) hit = p;
                        }
                        if (hit != null && _parachutes && (m.Trip || m.Dropped) && !hit.IsFloor &&
                            FarToFall(m.X, hit.Y + 12, ChuteFallLeft + 30) && _rng.NextDouble() < SlipChance)
                        {
                            // now and then it slips through the edge, and a short fall becomes a long one
                            m.FromPlatId = hit.Id;
                            m.AirT = 0;
                        }
                        else if (hit != null)
                        {
                            double fallThreshold = m.Has(TraitFlags.Crybaby) ? 75.0 : 155.0;
                            double vyThreshold = m.Has(TraitFlags.Crybaby) ? 7.5 : 11.5;
                            bool hard = !m.IsBounceHop && (m.Trip || (m.Target == null && m.Y - m.FallStartY > fallThreshold && m.Vy > vyThreshold));
                            LandOnPlatform(m, hit, hard, food);
                        }
                    }
                }

                if (m.Y > _screenH - 4)
                {
                    m.Y = _screenH - 4;
                    m.Plat = null;
                    m.Target = null;
                    m.RouteHop = null;
                    m.Vx = 0;
                    m.Vy = 0;
                    m.Rot = 0;
                    m.Sy = 0.78;
                    m.LookDown = false;

                    bool softFloor = m.ToFloor || (_parachutes && m.Dropped) || m.IsBounceHop || (m.Has(TraitFlags.CloudHopper) && !(m.Has(TraitFlags.Crybaby) && m.Trip));
                    m.IsBounceHop = false;
                    m.Dropped = false;

                    if (softFloor)
                    {
                        bool busy = food != null || (m.Has(TraitFlags.FleesMouse) && m.FearT > 0);
                        if (m.Has(TraitFlags.Bouncy) && m.BouncesLeft > 0 && !busy)
                        {
                            m.BouncesLeft--;
                            m.ToFloor = true;
                            m.IsBounceHop = true;
                            m.TargetX = Clamp(m.X + m.Dir * 24, 40, _screenW - 40);
                            m.Vx = (m.TargetX - m.X) / 20.0;
                            m.Vy = -5.2;
                            m.JumpGrav = GetJumpGravity(m, false);
                            m.Mood = "pleased";
                            m.Sy = 1.18;
                            m.Trip = false;
                        }
                        else
                        {
                            m.ToFloor = false;
                            m.State = "walk";
                            m.Mood = "pleased";
                            m.Timer = 40;
                            m.Trip = false;
                        }
                    }
                    else
                    {
                        m.VDir = -1;
                        m.State = "cry";
                        m.Mood = "sad";
                        m.Timer = m.Has(TraitFlags.Crybaby) ? (155 + _rng.Next(65)) : (85 + _rng.Next(45));
                        m.Trip = false;
                    }
                }
            }
            else if (m.State == "float")
            {
                UpdateFloating(m, d, food);
            }
            else if (m.State == "cry")
            {
                m.Rot = 0;
                m.LookDown = false;
                m.Timer -= d;
                m.TearCd -= d;
                if (m.TearCd <= 0)
                {
                    SpawnTear(m);
                }
                if (m.Timer <= 0)
                {
                    if (!(food != null && JumpToPlatform(m, ComputeNextHopToPoint(m, food.X, food.Y, food.Plat), food)) &&
                        !TryRandomJump(m, m.Y > 0.76 * _screenH, false))
                    {
                        m.State = "walk";
                        m.Mood = "happy";
                        m.Timer = 35;
                    }
                }
            }

            AnimateLegs(m, d, moveSpd);
        }

        private const double ChuteOut = 0.4;          // Chute value at which the canopy is out and starts to fill
        private const double ChuteFallLeft = 130;     // a parachute needs about this much height to be any use

        private const double ChuteStay = 200;         // when it starts to pack the parachute away, about 3 seconds
        private const double ClothLength = 62;
        private const double SlipChance = 0.3;        // how often a short fall goes through the edge it lands on

        // True once it is dropping fast, not on its way to somewhere it aimed for, with a long way still to go
        private bool NeedsParachute(Monster m)
        {
            if (m.Vy < 5 || m.ToFloor || m.IsBounceHop) return false;
            if (!m.Trip && m.Target != null && m.Y < m.Target.Y + 30) return false;

            return FarToFall(m.X, m.Y - 10, ChuteFallLeft + 10);
        }

        // True when nothing at x would catch a caterpillar within this distance below y
        private bool FarToFall(double x, double y, double distance)
        {
            if (_screenH - 4 - y < distance) return false;
            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform p = _platforms[i];
                if (p.Y > y && p.Y - y < distance && x >= p.Left && x <= p.Right) return false;
            }
            return true;
        }

        // How full of air the canopy is, 0 to 1
        private static double ChuteFill(Monster m)
        {
            double t = Clamp((m.Chute - ChuteOut) / (1 - ChuteOut), 0, 1);
            return t * t * (3 - 2 * t);
        }

        // While it still has a parachute to drag or pack it does not hop about, trip off edges or go after food
        private static bool DragsChute(Monster m)
        {
            return m.ChuteDown > 0 && m.ChuteLoose >= 1 && (m.State == "walk" || m.State == "idle");
        }

        private static double Ease(double t)
        {
            t = Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        // After touchdown the canopy loses its air and drops behind the caterpillar as a heap of cloth. The caterpillar
        // drags it along, then turns round and walks back over the cloth, gathering it up until it is gone. If it
        // jumps, eats or is picked up first, the cords come loose and the cloth fades. Either way it is gone within
        // ChuteStay + 330 of touchdown.
        private void UpdateLandedChute(Monster m, double d)
        {
            double size = 1.08 * m.SizeScale;
            bool tied = m.State == "walk" || m.State == "idle";
            if (m.ChuteDown <= 0)
            {
                double wide, tall;
                ChuteShape(m, out wide, out tall);
                double cords = (ChuteTie.Y - ChuteHemY) * size * tall;
                m.ChuteEndX = m.X;
                m.ChuteEndY = m.Y + ChuteTie.Y * size * m.Sy;
                m.ChuteX = m.ChuteEndX + cords * Math.Sin(m.ChuteRot);
                m.ChuteY = m.ChuteEndY - cords * Math.Cos(m.ChuteRot);
                m.ChuteWide = wide;
                m.ChuteGround = tied ? m.Y : _screenH - 4;
                m.ChuteTip = 0;
                m.ChuteFetch = 0;
                m.ChuteRipple = 0;
                m.ChuteSink = Clamp(m.Vy, 0, 3);
                m.ChuteSide = -m.Dir;
                m.ChuteLoose = 1;
            }
            m.ChuteDown += d;
            if (!tied || (m.ChuteFetch != 0 && m.FearT > 0)) m.ChuteLoose = Math.Min(m.ChuteLoose, 0.999);
            if (m.ChuteLoose < 1)
            {
                m.ChuteLoose -= 0.018 * d;
                if (m.ChuteLoose <= 0) { m.Chute = 0; m.ChuteDown = 0; return; }
                m.ChuteEndY = Math.Min(m.ChuteGround - 1, m.ChuteEndY + 2.5 * d);
            }
            else
            {
                m.ChuteEndX = m.X;
                m.ChuteEndY = m.Y + ChuteTie.Y * size * m.Sy;
                m.ChuteY += m.Y - m.ChuteGround;        // the window under it moved
                m.ChuteGround = m.Y;

                if (m.ChuteFetch == 0 && m.ChuteDown > ChuteStay) StartCollecting(m, size);
            }
            if (m.ChuteFetch != 0) return;

            double length = ClothLength * size;
            m.ChuteSink += (2.4 - m.ChuteSink) * Math.Min(1.0, 0.07 * d);
            m.ChuteY = Math.Min(m.ChuteGround, m.ChuteY + m.ChuteSink * d);
            if (m.ChuteTip < 1)
            {
                // Lose air: drift back, lean and crumple on the way down
                m.ChuteTip = Math.Min(1, m.ChuteTip + 0.024 * d);
                m.ChuteX += m.ChuteSide * 2.2 * Math.Sin(Math.PI * m.ChuteTip) * d;
                m.ChuteRot += (m.ChuteSide * 0.5 * Ease(2 * m.ChuteTip) - m.ChuteRot) * Math.Min(1.0, 0.15 * d);
                m.ChuteHeadX = m.ChuteX - 0.45 * m.ChuteSide * length;
                m.ChuteTailX = m.ChuteX + 0.45 * m.ChuteSide * length;
            }

            // The cords pull the head along, and the head pulls the tail. Turning back just rumples the cloth.
            if (m.ChuteLoose >= 1)
            {
                double reach = 64 * size;
                double head = m.ChuteEndX + Clamp(m.ChuteHeadX - m.ChuteEndX, -reach, reach);
                double slide = (head - m.ChuteHeadX) * Math.Min(1.0, 0.35 * d);
                m.ChuteHeadX += slide;
                m.ChuteTailX = m.ChuteHeadX + Clamp(m.ChuteTailX - m.ChuteHeadX, -length, length);
                m.ChuteRipple += 0.09 * slide;
                if (m.ChuteTip >= 1) m.ChuteX = 0.5 * (m.ChuteHeadX + m.ChuteTailX);

                // It bunches up rather than hang over the edge, so all of it can be collected again
                double lo = m.Plat != null ? m.Plat.Left : ScreenPad - 20;
                double hi = m.Plat != null ? m.Plat.Right : _screenW - ScreenPad + 20;
                if (hi > lo)
                {
                    m.ChuteHeadX = Clamp(m.ChuteHeadX, lo, hi);
                    m.ChuteTailX = Clamp(m.ChuteTailX, lo, hi);
                }
            }
        }

        // Where the cloth is drawn on the ground: its left end, its width and how it is stretched
        private static void ClothPlace(Monster m, double size, out double left, out double width, out double pull)
        {
            double full = ClothLength * size;
            pull = Clamp((m.ChuteTailX - m.ChuteHeadX) / full, -1, 1);
            width = full * Math.Max(0.35, Math.Abs(pull));
            left = 0.5 * (m.ChuteHeadX + m.ChuteTailX) - 0.5 * width;
        }

        // Turns the caterpillar round to walk over the cloth. From here the head of the cloth is the end nearest to it.
        private void StartCollecting(Monster m, double size)
        {
            double left, width, pull;
            ClothPlace(m, size, out left, out width, out pull);
            m.ChuteFetch = left + 0.5 * width < m.X ? -1 : 1;
            m.ChuteHeadX = m.ChuteFetch > 0 ? left : left + width;
            m.ChuteTailX = m.ChuteFetch > 0 ? left + width : left;
            m.ChuteSpan = width;
            m.ChutePull = pull;
            m.ChuteFetchT = 0;
            m.State = "walk";
            m.Dir = m.ChuteFetch;
            m.Mood = "pleased";
            m.LookDown = false;
        }

        // How much of the cloth has been collected, 0 to 1
        private static double ClothTaken(Monster m)
        {
            if (m.ChuteFetch == 0) return 0;
            return Clamp(1 - m.ChuteFetch * (m.ChuteTailX - m.ChuteHeadX) / Math.Max(1, m.ChuteSpan), 0, 1);
        }

        // Walks over the cloth and picks it up from the near end to the far end. Returns the walking speed.
        private double CollectChute(Monster m, double d)
        {
            double speed = 1.5 * GetWalkMultiplier(m, false);
            m.State = "walk";
            m.Dir = m.ChuteFetch;
            m.Rot = 0;
            m.X = Clamp(m.X + m.Dir * speed * d, ScreenPad, _screenW - ScreenPad);
            if (m.Plat != null) m.X = Clamp(m.X, m.Plat.Left, m.Plat.Right);
            m.Y = m.Plat != null ? m.Plat.Y : _screenH - 4;

            // Whatever its front has reached is taken up, quickly but not all in one go
            double front = m.X + m.Dir * 30 * 1.08 * m.SizeScale;
            double behind = m.Dir * (front - m.ChuteHeadX);
            if (behind > 0) m.ChuteHeadX += m.Dir * Math.Min(behind, (speed + 2.5) * d);

            m.ChuteFetchT += d;
            if (m.Dir * (m.ChuteTailX - m.ChuteHeadX) <= 1)
            {
                m.Chute = 0;                    // all collected; carry on this way
                m.ChuteDown = 0;
                m.Speed = 1.5;
                m.Timer = 90;
            }
            else if (m.ChuteFetchT > 260) m.ChuteLoose = Math.Min(m.ChuteLoose, 0.999);
            return speed;
        }

        // Width and length of the canopy in the air, where 1 is fully open
        private static void ChuteShape(Monster m, out double wide, out double tall)
        {
            double wobble = 0.16 * Math.Exp(-m.ChuteT / 14) * Math.Sin(0.3 * m.ChuteT);    // it overfills, then settles
            wide = (0.1 + 0.9 * ChuteFill(m)) * (1 + wobble);
            tall = (0.15 + 0.85 * Math.Min(1, m.Chute / ChuteOut)) * (1 - 0.6 * wobble);
        }

        // Under a parachute: the canopy streams out, fills and brakes the fall with a tug, then the caterpillar
        // swings slowly down to a landing that never hurts.
        private void UpdateFloating(Monster m, double d, FoodItem food)
        {
            double prevY = m.Y;
            double was = m.Chute;
            m.Chute = Math.Min(1, m.Chute + 0.05 * d);
            double fill = ChuteFill(m);
            if (was < 0.7 && m.Chute >= 0.7) m.Sy = 1.14;      // the cords pull tight

            // Air resistance grows with the square of the speed and with the size of the canopy
            double speed = Hypot(m.Vx, m.Vy);
            double brake = 1 + 0.095 * (0.02 + 0.98 * fill * fill) * speed * d;
            m.Vx /= brake;
            m.Vy = (m.Vy + (m.JumpGrav > 0 ? m.JumpGrav : 0.42) * d) / brake;

            // The caterpillar swings below the canopy, widely at first
            double before = ChuteSway(m.ChuteT);
            m.ChuteT += fill * d;
            double sway = ChuteSway(m.ChuteT);
            m.X += m.Vx * d + (sway - before) * m.SizeScale;
            m.Y += m.Vy * d;

            double trail = Clamp(0.7 * Math.Atan2(-m.Vx, Math.Max(m.Vy, 1)) - sway / 100, -0.9, 0.9);
            m.ChuteRot += (trail - m.ChuteRot) * Math.Min(1.0, 0.2 * d);
            m.Rot += (Clamp(trail, -0.35, 0.35) - m.Rot) * Math.Min(1.0, (0.05 + 0.2 * fill) * d);
            m.Mood = fill > 0.5 ? "happy" : "meh";
            m.LookDown = fill <= 0.5;

            if (m.X < ScreenPad) { m.X = ScreenPad; m.Vx = 0.6 * Math.Abs(m.Vx); }
            if (m.X > _screenW - ScreenPad) { m.X = _screenW - ScreenPad; m.Vx = -0.6 * Math.Abs(m.Vx); }

            if (m.Vy > 0)
            {
                Platform hit = null;
                for (int i = 0; i < _platforms.Count; i++)
                {
                    Platform p = _platforms[i];
                    if (hit != null && p.Y >= hit.Y) continue;
                    if (m.X >= p.Left && m.X <= p.Right && prevY <= p.Y + 10 && m.Y >= p.Y - 2) hit = p;
                }
                if (hit != null)
                {
                    LandOnPlatform(m, hit, false, food);
                    if (m.State == "idle") m.State = "walk";
                    if (m.State == "walk") m.Timer = 240;      // time to drag the canopy along
                    return;
                }
            }

            if (m.Y > _screenH - 4)
            {
                m.Y = _screenH - 4;
                m.Vx = 0;
                m.Vy = 0;
                m.Rot = 0;
                m.Sy = 0.86;
                m.State = "walk";
                m.Mood = "pleased";
                m.Timer = 240;
            }
        }

        private static double ChuteSway(double t) { return (10 + 10 * Math.Exp(-t / 90)) * Math.Sin(0.045 * t); }

        private void SpawnTear(Monster m)
        {
            m.TearCd = m.Has(TraitFlags.Crybaby) ? (2.5 + _rng.Next(3)) : (5 + _rng.Next(5));
            double sc = m.SizeScale;
            double tx = m.X + (m.Dir == -1 ? -30 : 30) * sc + (10 * _rng.NextDouble() - 5);
            _particles.Add(new Particle
            {
                Kind = 0,
                X = tx,
                Y = m.Y - 33 * sc,
                Gy = m.Y - 1,
                Vx = (m.Dir == -1 ? -1 : 1) * (0.7 + 1.3 * _rng.NextDouble()) + (_rng.NextDouble() - 0.5),
                Vy = -1.3 - 1.4 * _rng.NextDouble(),
                Life = 45,
                MaxLife = 45
            });
        }

        private static void AnimateLegs(Monster m, double d, double moveSpd)
        {
            double legCadence = m.Has(TraitFlags.Child) ? 1.25 : 1.0;
            for (int i = 0; i < 11; i++)
            {
                LegState leg = m.Legs[i];
                if (m.State == "drag")
                {
                    leg.Ph += 0.24 * d * leg.Sp;
                    leg.Ph -= Math.Floor(leg.Ph);
                    leg.Dx = 3.8 * Math.Sin(6.283 * leg.Ph);
                    leg.Lift = 3.2 * Math.Abs(Math.Cos(6.283 * leg.Ph));
                }
                else if (m.State == "walk" || ((m.State == "eat" || m.State == "drink") && moveSpd > 0))
                {
                    leg.Ph += 0.045 * d * moveSpd * leg.Sp * legCadence;
                    leg.Ph -= Math.Floor(leg.Ph);
                    if (leg.Ph < 0.62)
                    {
                        double t = leg.Ph / 0.62;
                        leg.Dx = 1.8 - 3.6 * t;
                        leg.Lift = 0;
                    }
                    else
                    {
                        double t = (leg.Ph - 0.62) / 0.38;
                        leg.Dx = 3.6 * t - 1.8;
                        leg.Lift = 3.2 * Math.Sin(Math.PI * t);
                    }
                }
                else if (m.State == "float")
                {
                    leg.Ph += 0.016 * d * leg.Sp;
                    leg.Ph -= Math.Floor(leg.Ph);
                    leg.Dx = 1.7 * Math.Sin(6.283 * leg.Ph);
                    leg.Lift *= Math.Pow(0.78, d);
                }
                else if (m.State == "jump")
                {
                    double rate = m.Trip ? 0.12 : (m.JumpGrav < 0.3 ? 0.018 : 0.03);
                    leg.Ph += d * rate * leg.Sp;
                    leg.Ph -= Math.Floor(leg.Ph);
                    leg.Dx = Math.Sin(6.283 * leg.Ph) * (m.Trip ? 2.8 : 0.9);
                    leg.Lift = m.Trip ? (1.6 * Math.Cos(6.283 * leg.Ph) + 1.6) : 1.1;
                }
                else
                {
                    leg.Dx *= Math.Pow(0.82, d);
                    leg.Lift *= Math.Pow(0.78, d);
                }
            }
        }

        private void StartNap(Monster m)
        {
            if (TouchesRamp(m))
            {
                m.Timer = 40;      // not here; try again further along
                return;
            }
            m.State = "sleep";
            m.Mood = "sleep";
            m.LookDown = false;
            m.Timer = m.Has(TraitFlags.Zoomy) ? (140 + _rng.Next(120)) : (240 + _rng.Next(260));
            m.ZTimer = 18;
        }

        private void WalkNormally(Monster m, Platform plat, double d, double mult, out double moveSpd)
        {
            if (!DragsChute(m) && !m.Has(TraitFlags.CursorBuddy) && !m.Has(TraitFlags.Social))
            {
                for (int i = 0; i < _monsterList.Count; i++)
                {
                    Monster o = _monsterList[i];
                    if (o == m || o.State == "drag" || o.State == "jump" || o.State == "float") continue;
                    if (Math.Abs(o.Y - m.Y) < 20)
                    {
                        double dx = o.X - m.X;
                        if (Math.Abs(dx) < 78 && dx * m.Dir > 0)
                        {
                            if (_rng.NextDouble() < 0.35 && TryRandomJump(m, m.Y > 0.72 * _screenH, false))
                            {
                                moveSpd = 0;
                                return;
                            }
                            m.Dir = -m.Dir;
                            break;
                        }
                    }
                }
            }

            if (plat != null)
            {
                double pad = Math.Min(22, 0.32 * plat.Width);
                bool atScreenEdge = (m.Dir == -1 && plat.Left <= 12) || (m.Dir == 1 && plat.Right >= _screenW - 12);
                double distToEdge = m.Dir == -1 ? (m.X - plat.Left - pad) : (plat.Right - m.X - pad);
                double distFromBack = m.Dir == -1 ? (plat.Right - m.X - pad) : (m.X - plat.Left - pad);
                double warnZone = Math.Min(44, Math.Max(16, 0.35 * (plat.Width - 2 * pad)));
                Platform adj = distToEdge < warnZone ? FindAdjacentPlatform(plat, m.Dir) : null;
                bool highEnoughToTrip = m.Y < 0.76 * _screenH && !atScreenEdge && !DragsChute(m);
                bool fearless = m.Has(TraitFlags.Fearless) || m.Has(TraitFlags.CloudHopper);

                if (!fearless && distToEdge < warnZone && adj == null && !atScreenEdge)
                {
                    m.Mood = "meh";
                    m.LookDown = true;
                    moveSpd = 0.56 * m.Speed * mult;
                }
                else
                {
                    m.LookDown = false;
                    if ((m.Mood == "meh" || m.Mood == "sad" || m.Mood == "eat" || m.Mood == "sleep") && (distFromBack >= 4 || atScreenEdge || fearless))
                        m.Mood = _rng.NextDouble() < 0.35 ? "pleased" : "happy";
                    moveSpd = m.Speed * mult;
                }

                m.X += m.Dir * moveSpd * d;
                m.Y = plat.Y;
                m.Timer -= d;

                if (m.Has(TraitFlags.Clumsy) && highEnoughToTrip && _rng.NextDouble() < 0.0025 * d)
                {
                    TripOffLedge(m);
                    return;
                }

                double postEdge = m.Dir == -1 ? (m.X - plat.Left - pad) : (plat.Right - m.X - pad);
                bool hitWall = atScreenEdge && ((m.Dir == -1 && m.X <= ScreenPad) || (m.Dir == 1 && m.X >= _screenW - ScreenPad));

                if (adj != null)
                {
                    if ((m.Dir == -1 && m.X <= plat.Left) || (m.Dir == 1 && m.X >= plat.Right))
                    {
                        m.Plat = adj;
                        m.X = Clamp(m.X, adj.Left + 4, adj.Right - 4);
                        m.Y = adj.Y;
                        RememberPlatform(m, adj.Id);
                        m.Turns = 0;
                    }
                }
                else if (postEdge <= 0 || hitWall)
                {
                    double r = _rng.NextDouble();
                    bool canTrip = highEnoughToTrip && (!m.Has(TraitFlags.CloudHopper) || m.Has(TraitFlags.Clumsy));
                    double tripChance = m.Has(TraitFlags.Clumsy) ? 0.42 : 0.14;
                    if (atScreenEdge)
                    {
                        if (!((r < 0.35 || m.Turns >= 2) && TryRandomJump(m, m.Y >= 0.76 * _screenH, false)))
                        {
                            m.Dir = -m.Dir;
                            m.Turns++;
                            m.Speed = 0.95 + 1.35 * _rng.NextDouble();
                            m.X = Clamp(m.X, Math.Max(plat.Left + pad + 1, ScreenPad + 1), Math.Min(plat.Right - pad - 1, _screenW - ScreenPad - 1));
                        }
                    }
                    else if (canTrip && r < tripChance)
                    {
                        TripOffLedge(m);
                    }
                    else if (!((r < 0.85 || m.Turns >= 1) && TryRandomJump(m, !highEnoughToTrip, false)))
                    {
                        m.Dir = -m.Dir;
                        m.Turns++;
                        m.Speed = 0.95 + 1.35 * _rng.NextDouble();
                        m.X = Clamp(m.X, plat.Left + pad + 1, plat.Right - pad - 1);
                    }
                }
                else if (m.Timer <= 0)
                {
                    if (m.Has(TraitFlags.Sleepy) && m.SleepCd <= 0 && _rng.NextDouble() < 0.45)
                    {
                        StartNap(m);
                    }
                    else
                    {
                        double r = _rng.NextDouble();
                        double jumpChance = (m.Has(TraitFlags.Zoomy) || m.Has(TraitFlags.Bouncy)) ? 0.76 : (m.Has(TraitFlags.Climber) ? 0.68 : 0.58);
                        double idleChance = m.Has(TraitFlags.Zoomy) ? 0.82 : 0.85;
                        bool canTrip = highEnoughToTrip && (!m.Has(TraitFlags.CloudHopper) || m.Has(TraitFlags.Clumsy));
                        if (r < jumpChance && TryRandomJump(m, !highEnoughToTrip, false))
                        {
                        }
                        else if (canTrip && r < jumpChance + (m.Has(TraitFlags.Clumsy) ? 0.16 : 0.08))
                        {
                            TripOffLedge(m);
                        }
                        else if (r < idleChance)
                        {
                            m.State = "idle";
                            m.Timer = m.Has(TraitFlags.Zoomy) ? (12 + _rng.Next(14)) : (26 + _rng.Next(36));
                        }
                        else
                        {
                            m.Dir = -m.Dir;
                            m.Turns++;
                            m.Speed = 0.95 + 1.35 * _rng.NextDouble();
                            m.Timer = 35 + _rng.Next(65);
                        }
                    }
                }
            }
            else
            {
                if (_platforms.Count > 0 && TryRandomJump(m, true, false))
                {
                    moveSpd = 0;
                    return;
                }

                m.LookDown = false;
                if (m.Mood == "meh" || m.Mood == "sad" || m.Mood == "sleep") m.Mood = "happy";
                moveSpd = m.Speed * mult;
                m.X += m.Dir * moveSpd * d;
                m.Y = _screenH - 4;
                m.Timer -= d;
                if (m.X < ScreenPad) { m.X = ScreenPad; m.Dir = 1; }
                if (m.X > _screenW - ScreenPad) { m.X = _screenW - ScreenPad; m.Dir = -1; }
                if (m.Timer <= 0)
                {
                    if (m.Has(TraitFlags.Sleepy) && m.SleepCd <= 0 && _rng.NextDouble() < 0.35)
                    {
                        StartNap(m);
                    }
                    else
                    {
                        m.Timer = 35;
                        TryRandomJump(m, true, false);
                    }
                }
            }
        }

        private void LandOnPlatform(Monster m, Platform p, bool hardFall, FoodItem food)
        {
            m.X = Clamp(m.X, p.Left, p.Right);
            m.Y = p.Y;
            m.Plat = p;
            m.Target = null;
            m.RouteHop = null;
            RememberPlatform(m, p.Id);
            m.Turns = 0;
            m.Vx = 0;
            m.Vy = 0;
            m.Rot = 0;
            m.Sy = 0.78;
            m.LookDown = false;
            m.IsBounceHop = false;

            bool shouldCry = hardFall && !(_parachutes && m.Dropped) && (!m.Has(TraitFlags.CloudHopper) || (m.Has(TraitFlags.Crybaby) && m.Trip));
            bool busy = food != null || (m.Has(TraitFlags.FleesMouse) && m.FearT > 0);
            m.Dropped = false;

            if (shouldCry)
            {
                m.State = "cry";
                m.Mood = "sad";
                m.Timer = m.Has(TraitFlags.Crybaby) ? (160 + _rng.Next(65)) : (105 + _rng.Next(60));
                m.Trip = false;
                m.BouncesLeft = 0;
            }
            else if (m.Has(TraitFlags.Bouncy) && m.BouncesLeft > 0 && !busy)
            {
                m.BouncesLeft--;
                m.Trip = false;
                m.IsBounceHop = true;
                m.Plat = null;
                m.FromPlatId = 0;
                m.Target = p;
                m.ToFloor = false;
                m.TargetX = Clamp(m.X + m.Dir * (14 + 14 * _rng.NextDouble()), p.Left + 8, p.Right - 8);
                m.JumpGrav = GetJumpGravity(m, false);
                m.Vy = -Math.Sqrt(2 * m.JumpGrav * (26 + 18 * _rng.NextDouble()));
                double tFlight = -2.0 * m.Vy / m.JumpGrav;
                m.Vx = (m.TargetX - m.X) / Math.Max(10.0, tFlight);
                m.State = "jump";
                m.Mood = "pleased";
                m.Sy = 1.20;
                m.FallStartY = m.Y;
                m.AirT = 0;
            }
            else
            {
                m.Trip = false;
                bool skipIdle = busy || m.Has(TraitFlags.Zoomy);
                m.State = (!skipIdle && _rng.NextDouble() < 0.2) ? "idle" : "walk";
                m.Speed = 0.95 + 1.35 * _rng.NextDouble();
                m.Mood = _rng.NextDouble() < 0.5 ? "pleased" : "happy";
                m.Timer = m.Has(TraitFlags.Zoomy) ? (24 + _rng.Next(36)) : (38 + _rng.Next(75));
            }
        }

        private void TripOffLedge(Monster m)
        {
            m.FromPlatId = m.Plat != null ? m.Plat.Id : 0;
            m.Target = null;
            m.ToFloor = false;
            m.IsBounceHop = false;
            m.State = "jump";
            m.JumpGrav = m.Has(TraitFlags.CloudHopper) ? 0.20 : 0.42;
            m.Mood = "meh";
            m.Plat = null;
            m.Trip = true;
            m.Dropped = false;
            m.BouncesLeft = 0;
            m.Vx = m.Dir * (2.0 + 2.0 * _rng.NextDouble());
            m.Vy = -3.1;
            m.FallStartY = m.Y;
            m.AirT = 0;
            m.LookDown = true;
        }

        private Platform MakeFloorPlatform()
        {
            return new Platform { Id = -1, Left = 20, Right = _screenW - 20, Y = _screenH - 4, IsFloor = true };
        }

        private Platform FindAdjacentPlatform(Platform cur, int dir)
        {
            double edgeX = dir == -1 ? cur.Left : cur.Right;
            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform n = _platforms[i];
                if (n.Id == cur.Id) continue;
                if (Math.Abs(n.Y - cur.Y) <= 10)
                {
                    if (dir == -1 && n.Right <= edgeX + 12 && n.Right >= edgeX - 20 && n.Left < edgeX - 28) return n;
                    if (dir == 1 && n.Left >= edgeX - 12 && n.Left <= edgeX + 20 && n.Right > edgeX + 28) return n;
                }
            }
            return null;
        }

        private Platform FindPlatformNearPoint(double px, double py)
        {
            Platform best = null;
            double bestDist = 1e9;
            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform p = _platforms[i];
                double cx = Clamp(px, p.Left, p.Right);
                double dist = Hypot(cx - px, p.Y - py);
                if (dist < bestDist) { bestDist = dist; best = p; }
            }
            return best;
        }

        private Platform ComputeNextHopToPoint(Monster m, double gx, double gy, Platform goalPlat)
        {
            Platform cur = m.Plat;
            Platform target = goalPlat ?? MakeFloorPlatform();
            if (SamePlatform(cur, target)) return target;

            double directDist = Hypot(gx - m.X, gy - m.Y);
            if (directDist < 250 || m.FoodT > 600) return target;

            List<Platform> nodes = new List<Platform>();
            nodes.Add(target);
            for (int i = 0; i < _platforms.Count && nodes.Count < 120; i++)
            {
                Platform p = _platforms[i];
                if (!SamePlatform(p, target) && !SamePlatform(p, cur)) nodes.Add(p);
            }

            int n = nodes.Count;
            double[] dist = new double[n];
            int[] prev = new int[n];
            bool[] vis = new bool[n];
            for (int i = 0; i < n; i++) { dist[i] = 1e9; prev[i] = -1; }

            double sl = cur != null ? cur.Left : m.X;
            double sr = cur != null ? cur.Right : m.X;
            double sy = cur != null ? cur.Y : m.Y;

            for (int i = 0; i < n; i++)
            {
                Platform p = nodes[i];
                double dx = Math.Max(0, Math.Max(sl - p.Right, p.Left - sr));
                double dy = p.Y - sy;
                double cost = 1e9;
                if (dx <= 260 && dy >= -230 && dy <= 280) cost = Hypot(dx, dy) + 65;
                else if (dx <= 450 && dy >= -360 && dy <= 400) cost = 1.55 * Hypot(dx, dy) + 210;
                if (cost < dist[i]) { dist[i] = cost; prev[i] = -2; }
            }

            for (int iter = 0; iter < n; iter++)
            {
                int u = -1;
                double best = 1e9;
                for (int i = 0; i < n; i++)
                {
                    if (!vis[i] && dist[i] < best) { best = dist[i]; u = i; }
                }
                if (u < 0 || u == 0) break;
                vis[u] = true;

                Platform pu = nodes[u];
                for (int v = 0; v < n; v++)
                {
                    if (vis[v]) continue;
                    Platform pv = nodes[v];
                    double dx = Math.Max(0, Math.Max(pu.Left - pv.Right, pv.Left - pu.Right));
                    double dy = pv.Y - pu.Y;
                    if (dx > 450 || dy < -360 || dy > 400) continue;
                    double edge = (dx <= 260 && dy >= -230 && dy <= 280)
                        ? Hypot(dx, dy) + 65
                        : 1.55 * Hypot(dx, dy) + 210;
                    if (dist[u] + edge < dist[v])
                    {
                        dist[v] = dist[u] + edge;
                        prev[v] = u;
                    }
                }
            }

            if (dist[0] < 1e8)
            {
                int h = 0;
                for (int step = 0; step < n; step++)
                {
                    if (prev[h] == -2) return nodes[h];
                    if (prev[h] < 0) break;
                    h = prev[h];
                }
            }

            Platform fallback = target;
            double bestD = directDist;
            for (int i = 1; i < n; i++)
            {
                if (dist[i] < 1e8)
                {
                    double dd = Hypot(nodes[i].CenterX - gx, nodes[i].Y - gy);
                    if (dd < bestD - 40) { bestD = dd; fallback = nodes[i]; }
                }
            }
            return fallback;
        }

        private bool JumpToPlatform(Monster m, Platform t, FoodItem food)
        {
            if (t == null) return false;
            double ax, ay;
            if (t.IsFloor)
            {
                int dummy;
                ax = food != null ? GetEatStandX(m, food, 0, out dummy) : 0.5 * _screenW;
                ay = _screenH - 4;
            }
            else
            {
                if (food != null && SamePlatform(t, food.Plat))
                {
                    int dummy;
                    ax = GetEatStandX(m, food, 0, out dummy);
                }
                else
                {
                    ax = PickDispersedXOnPlatform(t, m);
                }
                ay = t.Y;
            }

            LaunchJump(m, t, ax, ay, m.Has(TraitFlags.Bouncy) && food == null);
            return true;
        }

        private void LaunchJump(Monster m, Platform t, double ax, double ay, bool bounce)
        {
            ax = Clamp(ax, ScreenPad + 2, _screenW - ScreenPad - 2);
            double dx = ax - m.X;
            double gr = GetJumpGravity(m, false);
            double arcExtra = m.Has(TraitFlags.CloudHopper) ? (70 + 40 * _rng.NextDouble()) : (36 + 36 * _rng.NextDouble());
            double peakY = Math.Max(24, Math.Min(m.Y, ay) - arcExtra);
            double rise = Math.Max(28, m.Y - peakY);
            double fall = Math.Max(28, ay - peakY);
            double vy0 = -Math.Sqrt(2 * gr * rise);
            double totalT = -vy0 / gr + Math.Sqrt(2 * fall / gr);

            m.JumpGrav = gr;
            m.BouncesLeft = bounce ? (1 + _rng.Next(2)) : 0;
            m.FromPlatId = m.Plat != null ? m.Plat.Id : 0;
            m.Target = t.IsFloor ? null : t;
            m.ToFloor = t.IsFloor;
            m.IsBounceHop = false;
            m.TargetX = ax;
            m.Vx = dx / Math.Max(14.0, totalT);
            m.Vy = vy0;
            m.Dir = m.Vx >= 0 ? 1 : -1;
            m.State = "jump";
            m.Mood = "pleased";
            m.Plat = null;
            m.Trip = false;
            m.FallStartY = m.Y;
            m.Sy = 1.14;
            m.AirT = 0;
            m.LookDown = false;
            m.FetchCd = 22;
            m.RouteHop = null;
        }

        private bool TryRandomJump(Monster m, bool preferUp, bool fleeing)
        {
            if (!fleeing && DragsChute(m)) return false;
            FoodItem food = GetActiveFood(m);
            if (!fleeing && food != null && m.FetchCd <= 0)
            {
                if (JumpToPlatform(m, ComputeNextHopToPoint(m, food.X, food.Y, food.Plat), food))
                    return true;
            }

            if (_platforms.Count == 0) return false;

            long curId = m.Plat != null ? m.Plat.Id : 0;
            if (preferUp || m.Plat == null || m.Y > 0.78 * _screenH || (m.Has(TraitFlags.Climber) && m.Y > 0.16 * _screenH))
                m.VDir = -1;
            else if (m.Y < 0.20 * _screenH)
                m.VDir = 1;

            List<Platform> all = new List<Platform>();
            List<Platform> up = new List<Platform>();
            List<Platform> down = new List<Platform>();

            for (int i = 0; i < _platforms.Count; i++)
            {
                Platform p = _platforms[i];
                if (p.Id == curId) continue;
                all.Add(p);
                double dy = p.Y - m.Y;
                if (dy < -24) up.Add(p);
                else if (dy > 24 && p.Y < 0.88 * _screenH) down.Add(p);
            }
            if (fleeing && all.Count == 0) return false;

            List<Platform> dirPool = m.VDir == -1 ? up : down;
            if (dirPool.Count == 0)
            {
                m.VDir = -m.VDir;
                dirPool = m.VDir == -1 ? up : down;
            }
            List<Platform> pool = fleeing ? all : (dirPool.Count > 0 ? dirPool : all);
            if (pool.Count == 0) return false;

            if (!fleeing)
            {
                List<Platform> fresh = new List<Platform>();
                for (int i = 0; i < pool.Count; i++)
                {
                    if (!m.RecentIds.Contains(pool[i].Id)) fresh.Add(pool[i]);
                }
                if (fresh.Count > 0) pool = fresh;
            }

            List<ScoredPlat> scored = new List<ScoredPlat>(pool.Count);
            for (int i = 0; i < pool.Count; i++)
            {
                Platform p = pool[i];
                double cx = p.CenterX;
                double dx = Math.Abs(cx - m.X);
                double dy = Math.Abs(p.Y - m.Y);

                double score = dy + 0.30 * dx + 0.18 * Math.Abs(p.Y - 0.50 * _screenH);

                if (p.Y >= 0.08 * _screenH && p.Y <= 0.90 * _screenH && cx >= 0.03 * _screenW && cx <= 0.97 * _screenW)
                    score -= 120;
                if (preferUp || m.Plat == null)
                {
                    if (dy >= 40 && dy <= 420) score -= 180;
                }
                else if (dy >= 35 && dy <= 320)
                {
                    score -= 140;
                }

                if (m.Has(TraitFlags.Social))
                {
                    double nearest = MinDistToOtherMonsters(cx, p.Y, m);
                    if (nearest < 420) score -= (420 - nearest) * 0.65;
                }
                else if (!m.Has(TraitFlags.CursorBuddy))
                {
                    for (int oi = 0; oi < _monsterList.Count; oi++)
                    {
                        Monster other = _monsterList[oi];
                        if (other == m) continue;
                        if (SamePlatform(p, other.Plat) || SamePlatform(p, other.Target))
                        {
                            score += 460;
                        }
                        double dOther = Hypot(cx - other.X, p.Y - other.Y);
                        if (dOther < 280)
                        {
                            score += (280 - dOther) * 1.45;
                        }
                    }
                }

                if (m.Has(TraitFlags.Climber))
                {
                    score += p.Y * 0.95;
                    if (p.IsWindowTop) score -= 110;
                }
                if (m.Has(TraitFlags.Fearless) && dx > 220 && dx < 580) score -= 110;
                if (m.Has(TraitFlags.CloudHopper) && dx > 180) score -= 90;

                if (fleeing)
                {
                    score -= 1.35 * Hypot(cx - _mouseX, p.Y - _mouseY);
                    if ((cx - m.X) * (m.X - _mouseX) > 0) score -= 120;
                }

                score += _rng.NextDouble() * 85;
                scored.Add(new ScoredPlat { P = p, S = score });
            }

            scored.Sort(delegate(ScoredPlat a, ScoredPlat b) { return a.S.CompareTo(b.S); });
            int topK = Math.Min(scored.Count, fleeing ? 2 : 5);
            Platform chosen = scored[_rng.Next(topK)].P;

            double tx = m.Has(TraitFlags.Social)
                ? Clamp(chosen.Left + chosen.Width * (0.25 + 0.5 * _rng.NextDouble()), ScreenPad + 2, _screenW - ScreenPad - 2)
                : PickDispersedXOnPlatform(chosen, m);
            double ty = chosen.Y;
            double jdx = tx - m.X;
            double gr = GetJumpGravity(m, fleeing);
            if (fleeing) gr *= GetFleeJumpBoost(m);
            double arcExtra = m.Has(TraitFlags.CloudHopper) ? (78 + 44 * _rng.NextDouble()) : (38 + 46 * _rng.NextDouble());
            double peakY = Math.Max(24, Math.Min(m.Y, ty) - arcExtra);
            double rise = Math.Max(28, m.Y - peakY);
            double fall = Math.Max(28, ty - peakY);
            double vy0 = -Math.Sqrt(2 * gr * rise);
            double totalT = -vy0 / gr + Math.Sqrt(2 * fall / gr);

            m.JumpGrav = gr;
            m.BouncesLeft = (m.Has(TraitFlags.Bouncy) && !fleeing) ? (1 + _rng.Next(2)) : 0;
            m.FromPlatId = curId;
            m.Target = chosen;
            m.ToFloor = false;
            m.IsBounceHop = false;
            m.TargetX = tx;
            m.Vx = jdx / Math.Max(14.0, totalT);
            m.Vy = vy0;
            m.Dir = m.Vx >= 0 ? 1 : -1;
            m.State = "jump";
            m.Mood = fleeing ? "meh" : (_rng.NextDouble() < 0.7 ? "pleased" : "happy");
            m.Plat = null;
            m.Trip = false;
            m.FallStartY = m.Y;
            m.Sy = 1.14;
            m.AirT = 0;
            m.LookDown = false;
            return true;
        }

        private class ScoredPlat { public Platform P; public double S; }

        private double GetEatStandX(Monster m, FoodItem food, int forcedSide)
        {
            int dummy;
            return GetEatStandX(m, food, forcedSide, out dummy);
        }

        private double GetEatStandX(Monster m, FoodItem food, int forcedSide, out int side)
        {
            Platform p = food.Plat;
            double l = p != null ? p.Left : 20;
            double r = p != null ? p.Right : _screenW - 20;
            int sd = forcedSide;
            if (sd == 0) sd = ChooseEatSide(m, food, l, r);
            side = sd;
            double off;
            if (food.IsSub)
            {
                int sideBites = sd > 0 ? food.Bites : food.BitesL;
                off = (sideBites < SubEatOffset.Length ? SubEatOffset[sideBites] : 0) + 28;
                // two caterpillars at opposite ends keep a little room between them
                if (EaterOnSide(food, -sd, m) != null && off < 52) off = 52;
            }
            else
            {
                off = 30;
            }
            double pad = p != null ? Math.Min(16, 0.2 * (r - l)) : 34;
            return Clamp(food.X + sd * off, l + pad, r - pad);
        }

        private void RememberPlatform(Monster m, long id)
        {
            if (id == 0) return;
            m.RecentIds.Remove(id);
            m.RecentIds.Add(id);
            if (m.RecentIds.Count > 5) m.RecentIds.RemoveAt(0);
        }

        private void SpawnCrumbs(double x, double y, int count, Color[] pal)
        {
            for (int i = 0; i < count; i++)
            {
                _particles.Add(new Particle
                {
                    Kind = 1,
                    X = x + (12 * _rng.NextDouble() - 6),
                    Y = y - 10 + (8 * _rng.NextDouble() - 4),
                    Vx = 3.8 * (_rng.NextDouble() - 0.5),
                    Vy = -1.5 - 2.5 * _rng.NextDouble(),
                    Color = pal[_rng.Next(pal.Length)],
                    Life = 26 + _rng.Next(18),
                    MaxLife = 44
                });
            }
        }

        private void UpdateParticles(double d)
        {
            for (int i = _particles.Count - 1; i >= 0; i--)
            {
                Particle pt = _particles[i];
                if (pt.Kind == 0)
                {
                    pt.Vy += 0.21 * d;
                    pt.X += pt.Vx * d;
                    pt.Y += pt.Vy * d;
                    pt.Life -= d;
                    if (pt.Y >= pt.Gy || pt.Life <= 0) _particles.RemoveAt(i);
                }
                else if (pt.Kind == 1)
                {
                    pt.Vy += 0.22 * d;
                    pt.X += pt.Vx * d;
                    pt.Y += pt.Vy * d;
                    pt.Life -= d;
                    if (pt.Life <= 0 || pt.Y > _screenH) _particles.RemoveAt(i);
                }
                else if (pt.Kind == 2)
                {
                    pt.X += (pt.Vx + 0.22 * Math.Sin(0.08 * _tickCount + pt.Phase)) * d;
                    pt.Y += pt.Vy * d;
                    pt.Life -= d;
                    if (pt.Life <= 0) _particles.RemoveAt(i);
                }
                else
                {
                    pt.X += pt.Vx * d;
                    pt.Y += pt.Vy * d;
                    pt.Rot += pt.RotSpd * d;
                    pt.Life -= d;
                    if (pt.Life <= 0) _particles.RemoveAt(i);
                }
            }
        }

        // ==================== VECTOR RENDERING ====================

        private void RenderFrame()
        {
            _canvas.BeginFrame();
            if (_enabled) DrawEverything();
            _canvas.EndFrame();
        }

        private void DrawEverything()
        {
            if (_apple != null) DrawApple(_apple);
            for (int i = 0; i < _subs.Count; i++) DrawSub(_subs[i]);

            if (_drink != null)
            {
                DrawDrinkScene(_drink);
            }
            else
            {
                for (int i = 0; i < _monsterList.Count; i++)
                {
                    using (DrawingContext dc = _canvas.NextLayer(_monsterList[i])) DrawMonster(dc, _monsterList[i]);
                }
            }

            for (int i = 0; i < _particles.Count; i++)
            {
                using (DrawingContext dc = _canvas.NextLayer(_particles[i])) DrawParticle(dc, _particles[i]);
            }
        }

        // Builds a frozen shape. Shapes that never change are kept in static fields and reused every frame.
        private static StreamGeometry Shape(Action<StreamGeometryContext> draw)
        {
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open()) draw(ctx);
            g.Freeze();
            return g;
        }

        private static Transform Place(double x, double y, double sx, double sy)
        {
            MatrixTransform t = new MatrixTransform(sx, 0, 0, sy, x, y);
            t.Freeze();
            return t;
        }

        // Frozen brushes by colour, for particles
        private readonly Dictionary<Color, SolidColorBrush> _brushes = new Dictionary<Color, SolidColorBrush>();

        private SolidColorBrush BrushFor(Color c)
        {
            SolidColorBrush b;
            if (!_brushes.TryGetValue(c, out b))
            {
                b = new SolidColorBrush(c);
                b.Freeze();
                _brushes[c] = b;
            }
            return b;
        }

        internal static readonly StreamGeometry BodyShape = Shape(delegate(StreamGeometryContext ctx)
        {
            ctx.BeginFigure(new Point(-32, -40), true, true);
            ctx.LineTo(new Point(-27, -40), true, false);
            ctx.BezierTo(new Point(-20, -39), new Point(-16, -26), new Point(-11, -25), true, false);
            ctx.LineTo(new Point(31, -22), true, false);
            ctx.QuadraticBezierTo(new Point(36.5, -21), new Point(38, -15.5), true, false);
            ctx.QuadraticBezierTo(new Point(37.5, -10), new Point(30, -5.5), true, false);
            ctx.LineTo(new Point(-21, -9), true, false);
            ctx.BezierTo(new Point(-30, -11), new Point(-36, -18), new Point(-37.5, -25.5), true, false);
            ctx.BezierTo(new Point(-37.5, -34), new Point(-36, -40), new Point(-32, -40), true, false);
        });

        private static readonly StreamGeometry HappyMouth = Shape(delegate(StreamGeometryContext ctx)
        {
            ctx.BeginFigure(new Point(-34.2, -24.2), false, false);
            ctx.QuadraticBezierTo(new Point(-28.8, -20.5), new Point(-24, -27.2), true, false);
        });

        private static readonly StreamGeometry MehMouth = Shape(delegate(StreamGeometryContext ctx)
        {
            ctx.BeginFigure(new Point(-33.5, -23.8), false, false);
            ctx.LineTo(new Point(-31.8, -25.4), true, false);
            ctx.LineTo(new Point(-30.5, -24.3), true, false);
            ctx.LineTo(new Point(-28.9, -26.4), true, false);
            ctx.LineTo(new Point(-27.2, -25.3), true, false);
            ctx.LineTo(new Point(-25.5, -27.1), true, false);
            ctx.LineTo(new Point(-23.8, -26.2), true, false);
            ctx.LineTo(new Point(-21.8, -27.9), true, false);
        });

        private static readonly StreamGeometry PleasedMouth = Shape(delegate(StreamGeometryContext ctx)
        {
            ctx.BeginFigure(new Point(-34, -24.5), true, true);
            ctx.LineTo(new Point(-24.2, -28.2), true, false);
            ctx.BezierTo(new Point(-23.8, -20.8), new Point(-31.5, -20), new Point(-34, -24.5), true, false);
        });

        private static readonly StreamGeometry SadMouth = Shape(delegate(StreamGeometryContext ctx)
        {
            ctx.BeginFigure(new Point(-32.8, -21.8), false, false);
            ctx.BezierTo(new Point(-33, -27.5), new Point(-24.2, -27.5), new Point(-24.2, -21.5), true, false);
        });

        private static readonly StreamGeometry SipMouth = Shape(delegate(StreamGeometryContext ctx)
        {
            ctx.BeginFigure(new Point(-32.4, -21.2), false, false);
            ctx.BezierTo(new Point(-29.4, -20.6), new Point(-25.2, -21.6), new Point(-24.2, -27), true, false);
        });

        private static readonly StreamGeometry ClosedEyes = Shape(delegate(StreamGeometryContext ctx)
        {
            ctx.BeginFigure(new Point(-35.6, -28.4), false, false);
            ctx.QuadraticBezierTo(new Point(-33.4, -25.8), new Point(-31.2, -28.2), true, false);
            ctx.BeginFigure(new Point(-30.1, -32.6), false, false);
            ctx.QuadraticBezierTo(new Point(-26, -28.6), new Point(-21.9, -32.4), true, false);
        });

        private static readonly StreamGeometry TearEye1 = MakeArcChord(-33.4, -28.1, 2.35, 2.35, 0.45, 2.7);
        private static readonly StreamGeometry TearEye2 = MakeArcChord(-26.0, -32.3, 4.45, 4.45, 0.25, 2.9);
        private static readonly Transform TongueTilt = MakeTongueTilt();

        private static Transform MakeTongueTilt()
        {
            RotateTransform t = new RotateTransform(-12.6, -28.8, -23.2);
            t.Freeze();
            return t;
        }

        // Antennae only move while eating and sleeping; the other moods share one shape each
        private readonly Dictionary<string, StreamGeometry> _antennae = new Dictionary<string, StreamGeometry>();

        // ---------------------------------------------------------------- parachute, tied on at the middle of the back

        private static readonly Point ChuteTie = new Point(0, -24.3);
        private const double ChuteHemY = -57;
        private static readonly SolidColorBrush ChuteBrush = MakeBrush("#d0eef4");
        private static readonly Pen ChuteRimPen = MakePen("#c3c3c3", 2);
        private static readonly Pen ChuteClothPen = MakePen("#c3c3c3", 1.8);
        private static readonly Pen ChuteRibPen = MakePen("#c3c3c3", 1.2);
        private static readonly Pen ChuteCordPen = MakePen("#bdb985", 1.3);

        // The corners of the hem, where the cords are tied
        private static readonly Point[] ChuteHem = new Point[]
        {
            new Point(-34, -57), new Point(-24, -60.5), new Point(-12.5, -63.5), new Point(0, -64.5),
            new Point(12.5, -63.5), new Point(24, -60.5), new Point(34, -57)
        };

        private static readonly StreamGeometry ChuteCanopy = Shape(delegate(StreamGeometryContext ctx)
        {
            ctx.BeginFigure(ChuteHem[0], true, true);
            ctx.BezierTo(new Point(-39, -76), new Point(-22, -89.5), new Point(0, -89.5), true, false);
            ctx.BezierTo(new Point(22, -89.5), new Point(39, -76), ChuteHem[6], true, false);
            for (int i = 5; i >= 0; i--)
            {
                Point a = ChuteHem[i + 1], b = ChuteHem[i];
                ctx.QuadraticBezierTo(new Point(0.5 * (a.X + b.X), Math.Min(a.Y, b.Y) - 5), b, true, false);
            }
        });

        private static readonly StreamGeometry ChuteRibs = Shape(delegate(StreamGeometryContext ctx)
        {
            for (int i = 1; i <= 5; i++)
            {
                Point p = ChuteHem[i];
                ctx.BeginFigure(new Point(0, -89.5), false, false);
                ctx.QuadraticBezierTo(new Point(1.12 * p.X, -82), p, true, false);
            }
        });

        // The canopy's outline as points, so that it can crumple: over the top from left to right, then back
        // along the hem
        private const int ChuteTopPoints = 28;
        private const int ChuteHemPoints = 24;
        private static readonly Point[] ChuteOutline = MakeChuteOutline();

        private static Point[] MakeChuteOutline()
        {
            Point[] pts = new Point[ChuteTopPoints + 1 + ChuteHemPoints];
            for (int i = 0; i <= ChuteTopPoints; i++)
            {
                double t = 2.0 * i / ChuteTopPoints;
                double side = t <= 1 ? -1 : 1;
                if (t > 1) t = 2 - t;
                double q = 1 - t;
                double b0 = q * q * q, b1 = 3 * q * q * t, b2 = 3 * q * t * t, b3 = t * t * t;
                pts[i] = new Point(side * (34 * b0 + 39 * b1 + 22 * b2), -57 * b0 - 76 * b1 - 89.5 * b2 - 89.5 * b3);
            }
            int per = ChuteHemPoints / 6;
            for (int i = 1; i <= ChuteHemPoints; i++)
            {
                int k = 6 - (i - 1) / per;
                double t = (double)((i - 1) % per + 1) / per;
                Point a = ChuteHem[k], b = ChuteHem[k - 1];
                double y = Math.Min(a.Y, b.Y) - 5;
                pts[ChuteTopPoints + i] = new Point(a.X + (b.X - a.X) * t,
                    (1 - t) * (1 - t) * a.Y + 2 * t * (1 - t) * y + t * t * b.Y);
            }
            return pts;
        }

        // Height of the heap of cloth, u from 0 at its left end to 1 at its right end. "pull" runs from -1 to 1: which
        // way it is stretched, with the head at the left when positive.
        private static double ClothTop(double u, double pull, double ripple)
        {
            double ends = Math.Pow(Math.Max(0, Math.Sin(Math.PI * u)), 0.55);
            // round billows with creases between them
            double folds = 4.2 + 5.0 * Math.Abs(Math.Sin(7.5 * u + 0.5 * ripple)) + 2.6 * Math.Abs(Math.Sin(12.5 * u - 0.8 * ripple + 1));
            return ends * folds * (1.45 - 0.45 * Math.Abs(pull)) * (1 - 0.35 * pull * (2 * u - 1));
        }

        private static Point Blend(Point a, Point b, double t) { return new Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t); }

        private static void DrawChute(DrawingContext dc, Monster m, Point tie, double size)
        {
            if (m.ChuteDown > 0) { DrawLandedChute(dc, m, size); return; }

            double wide, tall;
            ChuteShape(m, out wide, out tall);
            double cords = (ChuteTie.Y - ChuteHemY) * size * tall;
            Matrix unfold = CanopyPlace(m, size * wide, size * tall,
                tie.X + cords * Math.Sin(m.ChuteRot), tie.Y - cords * Math.Cos(m.ChuteRot));

            StreamGeometry lines = new StreamGeometry();
            using (StreamGeometryContext ctx = lines.Open())
            {
                for (int i = 0; i < ChuteHem.Length; i++)
                {
                    ctx.BeginFigure(tie, false, false);
                    ctx.LineTo(unfold.Transform(ChuteHem[i]), true, false);
                }
            }
            lines.Freeze();

            MatrixTransform t = new MatrixTransform(unfold);
            t.Freeze();
            dc.DrawGeometry(null, ChuteCordPen, lines);
            dc.PushTransform(t);
            dc.DrawGeometry(ChuteBrush, null, ChuteCanopy);
            dc.DrawGeometry(null, ChuteRibPen, ChuteRibs);
            dc.DrawGeometry(null, ChuteRimPen, ChuteCanopy);
            dc.Pop();
        }

        // Puts the canopy with the middle of its hem at x, y
        private static Matrix CanopyPlace(Monster m, double sx, double sy, double x, double y)
        {
            Matrix place = Matrix.Identity;
            place.Translate(0, -ChuteHemY);
            place.Scale(sx, sy);
            place.Rotate(m.ChuteRot * 180.0 / Math.PI);
            place.Translate(x, y);
            return place;
        }

        // Every point moves from its place on the canopy to its place in the heap of cloth, then into the pack
        private static void DrawLandedChute(DrawingContext dc, Monster m, double size)
        {
            double wide, tall;
            ChuteShape(m, out wide, out tall);
            Matrix canopy = CanopyPlace(m, size * m.ChuteWide, size * tall, m.ChuteX, m.ChuteY);

            double left, width, pull;
            ClothPlace(m, size, out left, out width, out pull);
            double taken = ClothTaken(m);
            double headward = pull;
            if (m.ChuteFetch != 0)
            {
                left = Math.Min(m.ChuteHeadX, m.ChuteTailX);
                width = Math.Abs(m.ChuteTailX - m.ChuteHeadX);
                pull = m.ChutePull;
                headward = m.ChuteFetch * (1 - taken);
            }
            double flat = size * (0.35 + 0.65 * Math.Min(1, 1.5 * m.ChuteLoose));      // settles once it is loose

            // The air leaves from the head end first
            Func<double, double> limp = delegate(double u)
            {
                double far = m.ChuteSide > 0 ? u : 1 - u;
                return Ease(1.7 * m.ChuteTip - 0.25 - 0.45 * far);
            };
            Func<double, double, Point> heap = delegate(double u, double h)
            {
                // the part that is left keeps its shape while the rest is taken up
                double v = m.ChuteFetch > 0 ? taken + (1 - taken) * u : (1 - taken) * u;
                return new Point(left + u * width, m.ChuteY - h * flat * ClothTop(v, pull, m.ChuteRipple));
            };

            StreamGeometry cloth = new StreamGeometry();
            using (StreamGeometryContext ctx = cloth.Open())
            {
                for (int i = 0; i < ChuteOutline.Length; i++)
                {
                    bool top = i <= ChuteTopPoints;
                    double u = top ? (double)i / ChuteTopPoints : 1 - (double)(i - ChuteTopPoints) / ChuteHemPoints;
                    Point down = top ? heap(u, 1) : heap(u, 0.1 + 0.1 * Math.Sin(38 * u + m.ChuteRipple));
                    Point p = Blend(canopy.Transform(ChuteOutline[i]), down, limp(u));
                    if (i == 0) ctx.BeginFigure(p, true, true);
                    else ctx.LineTo(p, true, true);
                }
            }
            cloth.Freeze();

            // The seams of the canopy turn into folds
            StreamGeometry folds = new StreamGeometry();
            using (StreamGeometryContext ctx = folds.Open())
            {
                for (int i = 1; i <= 5; i++)
                {
                    Point h = ChuteHem[i];
                    double u = i / 6.0;
                    double c = limp(u);
                    double bend = 0.07 * Math.Sin(2.3 * i + 0.7 * m.ChuteRipple);
                    ctx.BeginFigure(Blend(canopy.Transform(new Point(0, -89.5)), heap(u + bend, 0.92), limp(0.5)), false, false);
                    ctx.QuadraticBezierTo(Blend(canopy.Transform(new Point(1.12 * h.X, -82)), heap(u - bend, 0.6), c),
                        Blend(canopy.Transform(h), heap(u + 0.8 * bend, 0.25), c), true, false);
                }
            }
            folds.Freeze();

            // Slack cords, gathered at the head of the cloth and trailing on the ground
            StreamGeometry cords = new StreamGeometry();
            using (StreamGeometryContext ctx = cords.Open())
            {
                Point tie = new Point(m.ChuteEndX, m.ChuteEndY);
                double slack = Ease(1.6 * m.ChuteTip);
                for (int i = 0; i < ChuteHem.Length; i++)
                {
                    Point gathered = new Point(m.ChuteHeadX + headward * size * (1 + 3 * i), m.ChuteY - size * (0.8 + 0.8 * ((3 * i) % 7)));
                    Point p = Blend(canopy.Transform(ChuteHem[i]), gathered, limp(i / 6.0));
                    double low = Math.Max(tie.Y, p.Y) + 9 * size;
                    Point c1 = Blend(tie, p, 0.33), c2 = Blend(tie, p, 0.67);
                    double sway = 2.2 * Math.Sin(1.9 * i + m.ChuteRipple) * slack * size;
                    c1.Y = Math.Min(c1.Y + (low - c1.Y) * slack * (0.1 + 0.17 * i), m.ChuteGround - 1) + Math.Min(0, sway);
                    c2.Y = Math.Min(c2.Y + (low - c2.Y) * slack * (0.15 + 0.14 * ((3 * i) % 7)), m.ChuteGround - 1) - Math.Abs(sway);
                    ctx.BeginFigure(tie, false, false);
                    ctx.BezierTo(c1, c2, p, true, false);
                }
            }
            cords.Freeze();

            dc.PushOpacity(Clamp(2 * m.ChuteLoose, 0, 1));
            if (taken < 0.2) dc.DrawGeometry(null, ChuteCordPen, cords);
            if (taken < 0.97)
            {
                dc.DrawGeometry(ChuteBrush, ChuteClothPen, cloth);
                if (taken < 0.6) dc.DrawGeometry(null, ChuteRibPen, folds);
            }
            dc.Pop();
        }

        private void DrawMonster(DrawingContext dc, Monster m)
        {
            double shiver = m.State == "cry" ? 1.3 * Math.Sin(0.85 * _tickCount)
                          : (m.State == "drag" ? 0.9 * Math.Sin(1.1 * _tickCount) : 0);
            double breath = m.Mood == "eat" ? Math.Sin(0.36 * _tickCount)
                          : (m.Mood == "sleep" ? Math.Sin(0.07 * _tickCount) : 0);
            double scale = 1.08 * m.SizeScale;
            double sx = m.Dir == -1 ? scale : -scale;
            double sy = scale * m.Sy * (m.Mood == "eat" ? (1 + 0.025 * breath) : (m.Mood == "sleep" ? (1 + 0.035 * breath) : 1.0));

            Matrix place = Matrix.Identity;
            place.Scale(sx, sy);
            place.Rotate(m.Rot * 180.0 / Math.PI);
            place.Translate(m.X + shiver, m.Y);
            MatrixTransform placeTransform = new MatrixTransform(place);
            placeTransform.Freeze();
            dc.PushTransform(placeTransform);

            if (m.Glow != null) m.Glow.Draw(dc, _tickCount);
            if (m.Chute > 0)
            {
                // behind the body, but upright whichever way the body is turned
                dc.Pop();
                DrawChute(dc, m, place.Transform(ChuteTie), scale);
                dc.PushTransform(placeTransform);
            }
            dc.DrawGeometry(m.BodyBrush, m.BorderPen, BodyShape);

            // when it leans to push, each leg stretches or folds so that its foot stays on the floor
            double lean = m.FeetOnFloor && m.State == "drink" ? -Math.Tan(m.Rot) * sx / sy : 0;

            StreamGeometry legsGeom = new StreamGeometry();
            using (StreamGeometryContext ctx = legsGeom.Open())
            {
                for (int i = 0; i < 11; i++)
                {
                    LegState leg = m.Legs[i];
                    double r = leg.Lx + leg.Dx;
                    double l = -1.2 - leg.Lift + lean * r;
                    ctx.BeginFigure(new Point(leg.Lx, leg.Ty), false, false);
                    ctx.LineTo(new Point(r, l), true, false);
                    ctx.BezierTo(new Point(r - 4.2, l + 0.4), new Point(r - 4.2, l - 3.4), new Point(r - 0.1, l - 2.2), true, false);
                }
            }
            legsGeom.Freeze();
            dc.DrawGeometry(null, _legPen, legsGeom);

            DrawFace(dc, m, breath);

            dc.Pop();
        }

        private void DrawFace(DrawingContext dc, Monster m, double a)
        {
            double ax1 = -32.5, ay1 = -39.5, cx1 = -34, cy1 = -47, ex1 = -26.5, ey1 = -49.5;
            double ax2 = -37.5, ay2 = -31, cx2 = -43.5, cy2 = -35.5, ex2 = -46, ey2 = -28;

            if (m.Mood == "pleased")
            {
                ax1 = -34; ay1 = -40; cx1 = -31; cy1 = -46.5; ex1 = -25; ey1 = -42.5;
                ax2 = -38; ay2 = -35; cx2 = -43; cy2 = -36; ex2 = -45.5; ey2 = -28;
            }
            else if (m.Mood == "meh" || m.Mood == "sip")
            {
                ax1 = -33; ay1 = -40; cx1 = -28; cy1 = -47.5; ex1 = -19.5; ey1 = -40;
                ax2 = -38; ay2 = -32.5; cx2 = -45; cy2 = -34.5; ex2 = -44; ey2 = -22;
            }
            else if (m.Mood == "sad")
            {
                ax1 = -32.5; ay1 = -39; cx1 = -22; cy1 = -49.5; ex1 = -15.5; ey1 = -37;
                ax2 = -36.5; ay2 = -31; cx2 = -45; cy2 = -35; ex2 = -41; ey2 = -17.5;
            }
            else if (m.Mood == "eat")
            {
                ax1 = -32.5; ay1 = -39.5; cx1 = -25.5; cy1 = 0.5 * a - 49.5; ex1 = -18; ey1 = 0.6 * a - 39.5;
                ax2 = -37.5; ay2 = -31.5; cx2 = -44.5; cy2 = -38 - 0.4 * a; ex2 = -47; ey2 = -32 - 0.5 * a;
            }
            else if (m.Mood == "sleep")
            {
                ax1 = -32.5; ay1 = -39; cx1 = -23; cy1 = -47 + 0.5 * a; ex1 = -16.5; ey1 = -38 + 0.6 * a;
                ax2 = -36.5; ay2 = -31; cx2 = -44.5; cy2 = -34 + 0.4 * a; ex2 = -42; ey2 = -20 + 0.6 * a;
            }

            Pen antPen = m.Mood == "eat" ? _eatAntPen : _blackPen19;
            Brush antBrush = m.Mood == "eat" ? _eatAntBrush : Brushes.Black;

            bool moving = m.Mood == "eat" || m.Mood == "sleep";
            StreamGeometry antGeom = null;
            if (moving || !_antennae.TryGetValue(m.Mood, out antGeom))
            {
                antGeom = new StreamGeometry();
                using (StreamGeometryContext ctx = antGeom.Open())
                {
                    ctx.BeginFigure(new Point(ax1, ay1), false, false);
                    ctx.QuadraticBezierTo(new Point(cx1, cy1), new Point(ex1, ey1), true, false);
                    ctx.BeginFigure(new Point(ax2, ay2), false, false);
                    ctx.QuadraticBezierTo(new Point(cx2, cy2), new Point(ex2, ey2), true, false);
                }
                antGeom.Freeze();
                if (!moving) _antennae[m.Mood] = antGeom;
            }
            dc.DrawGeometry(null, antPen, antGeom);
            dc.DrawEllipse(antBrush, null, new Point(ex1, ey1), 1.8, 1.8);
            dc.DrawEllipse(antBrush, null, new Point(ex2, ey2), 1.8, 1.8);

            if (m.Mood == "sleep")
            {
                dc.DrawGeometry(null, _blackPen19, ClosedEyes);
                double mr = 1.55 + 0.45 * a;
                dc.DrawEllipse(_mouthDark, _sleepMouthPen, new Point(-28.4, -24.4), mr, mr);
                return;
            }

            dc.DrawEllipse(Brushes.White, null, new Point(-33.4, -28.1), 2.4, 2.4);
            dc.DrawEllipse(Brushes.White, null, new Point(-26.0, -32.3), 4.5, 4.5);

            if (m.Mood == "sad")
            {
                dc.DrawGeometry(_tearBrush, null, TearEye1);
                dc.DrawGeometry(_tearBrush, null, TearEye2);
            }

            double pyOff = m.Mood == "sad" ? -0.8 : (m.LookDown ? 0.65 : 0);
            dc.DrawEllipse(Brushes.Black, null, new Point(-32.9, -27.9 + pyOff), 0.95, 0.95);
            dc.DrawEllipse(Brushes.Black, null, new Point(-26.0, -32.2 + pyOff), 1.35, 1.35);

            if (m.Mood == "happy")
            {
                dc.DrawGeometry(null, _blackPen2, HappyMouth);
            }
            else if (m.Mood == "meh")
            {
                dc.DrawGeometry(null, _blackPen2, MehMouth);
            }
            else if (m.Mood == "sip")
            {
                dc.DrawGeometry(null, _blackPen2, SipMouth);
                dc.DrawEllipse(_mouthDark, _sleepMouthPen, new Point(-SipMouthX, -SipMouthY), 1.9, 1.9);
            }
            else if (m.Mood == "pleased")
            {
                dc.DrawGeometry(_mouthDark, null, PleasedMouth);

                dc.PushTransform(TongueTilt);
                dc.DrawEllipse(_tongueBrush, null, new Point(-28.8, -23.2), 3.4, 1.4);
                dc.Pop();

                dc.DrawLine(_tongueLinePen, new Point(-29, -24.4), new Point(-28.5, -21.9));
                dc.DrawGeometry(null, _blackPen2, PleasedMouth);
            }
            else if (m.Mood == "eat")
            {
                StreamGeometry g = new StreamGeometry();
                using (StreamGeometryContext ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(-34.2, -24.2), false, false);
                    ctx.QuadraticBezierTo(new Point(-28.8, 0.5 * a - 22.2), new Point(-25.2, 0.4 * a - 26.4), true, false);
                    ctx.QuadraticBezierTo(new Point(-24.8, 0.3 * a - 27.8), new Point(-24.4, 0.3 * a - 28.3), true, false);
                    ctx.BeginFigure(new Point(-25.4, 0.4 * a - 26.3), false, false);
                    ctx.QuadraticBezierTo(new Point(-23.8, 1.0 * a - 23.4), new Point(-21.4, 0.6 * a - 25.6), true, false);
                }
                g.Freeze();
                dc.DrawGeometry(null, _blackPen2, g);
            }
            else
            {
                dc.DrawGeometry(null, _blackPen2, SadMouth);
            }
        }

        // Apple artwork, built once: whole and bitten
        private static readonly DrawingGroup[] _appleArt = new DrawingGroup[2];

        private static DrawingGroup GetAppleArt(bool bitten)
        {
            int index = bitten ? 1 : 0;
            if (_appleArt[index] != null) return _appleArt[index];

            DrawingGroup group = new DrawingGroup();
            using (DrawingContext dc = group.Open())
            {
                StreamGeometry stem = new StreamGeometry();
                using (StreamGeometryContext ctx = stem.Open())
                {
                    ctx.BeginFigure(new Point(-0.5, -17.5), false, false);
                    ctx.QuadraticBezierTo(new Point(-2, -23.5), new Point(-6.8, -24.5), true, false);
                }
                stem.Freeze();
                dc.DrawGeometry(null, MakePen("#a87650", 2.6), stem);

                Brush red = MakeBrush("#ee1f25");
                Pen rim = MakePen("#df6b84", 2.4);

                if (!bitten)
                {
                    StreamGeometry body = new StreamGeometry();
                    using (StreamGeometryContext ctx = body.Open())
                    {
                        ctx.BeginFigure(new Point(0, -17.5), true, true);
                        ctx.BezierTo(new Point(6.5, -22), new Point(12.5, -18), new Point(12, -10), true, false);
                        ctx.BezierTo(new Point(11.5, -2.5), new Point(6.5, 0), new Point(0, -0.5), true, false);
                        ctx.BezierTo(new Point(-6.5, 0), new Point(-11.5, -2.5), new Point(-12, -10), true, false);
                        ctx.BezierTo(new Point(-12.5, -18), new Point(-6.5, -22), new Point(0, -17.5), true, false);
                    }
                    body.Freeze();
                    dc.DrawGeometry(red, rim, body);
                }
                else
                {
                    StreamGeometry body = new StreamGeometry();
                    using (StreamGeometryContext ctx = body.Open())
                    {
                        ctx.BeginFigure(new Point(0, -17.5), true, true);
                        ctx.BezierTo(new Point(4, -20.5), new Point(8.2, -19.5), new Point(9.8, -17.2), true, false);
                        ctx.QuadraticBezierTo(new Point(2.2, -11), new Point(9.2, -4.2), true, false);
                        ctx.BezierTo(new Point(7.2, -1.2), new Point(4, 0), new Point(0, -0.5), true, false);
                        ctx.BezierTo(new Point(-6.5, 0), new Point(-11.8, -2.5), new Point(-12, -10), true, false);
                        ctx.BezierTo(new Point(-12.2, -17.5), new Point(-7, -21), new Point(-5, -19.8), true, false);
                        ctx.QuadraticBezierTo(new Point(-2.5, -18.5), new Point(0, -17.5), true, false);
                    }
                    body.Freeze();
                    dc.DrawGeometry(red, rim, body);

                    StreamGeometry flesh = new StreamGeometry();
                    using (StreamGeometryContext ctx = flesh.Open())
                    {
                        ctx.BeginFigure(new Point(9.4, -16.8), true, true);
                        ctx.QuadraticBezierTo(new Point(2.4, -11), new Point(9, -4.5), true, false);
                        ctx.QuadraticBezierTo(new Point(6.2, -10.8), new Point(9.4, -16.8), true, false);
                    }
                    flesh.Freeze();
                    dc.DrawGeometry(MakeBrush("#ffef08"), MakePen("#f6e9b2", 2.0), flesh);
                }
            }
            group.Freeze();
            _appleArt[index] = group;
            return group;
        }

        private void DrawApple(FoodItem f)
        {
            double sc = f.Sc * (f.Bites == 2 ? 0.74 : 0.92);
            using (DrawingContext dc = _canvas.NextLayer(f, f.X, f.Y, f.Flip, sc, f.Bites))
            {
                if (dc == null) return;
                dc.PushTransform(Place(f.X, f.Y, f.Flip * sc, sc));
                dc.DrawDrawing(GetAppleArt(f.Bites != 0));
                dc.Pop();
            }
        }

        // ---------------------------------------------------------------- drink and ramp art

        private const int DrinkLevels = 48;            // liquid heights drawn; the steps are too small to see
        private static readonly DrawingGroup[] _drinkArt = new DrawingGroup[DrinkLevels + 1];
        private static readonly Pen RampPen = MakePen("#880015", 2.7);
        private static readonly SolidColorBrush RampBrush = MakeBrush("#dfbd94");
        private StreamGeometry _rampShape;
        private double _rampShapeH;

        private static double GlassHalfWidth(double height) { return 8.2 + 5.0 * (height - 6) / 52.0; }
        private static double LiquidTop(int level) { return 7 + 41 * level / (double)DrinkLevels; }
        private static int LiquidLevel(DrinkScene s) { return (int)Math.Ceiling(s.Level * DrinkLevels); }

        // The glass at a given liquid level, straw bending to the right. Each level is built once.
        private static DrawingGroup GetDrinkArt(int level)
        {
            if (_drinkArt[level] != null) return _drinkArt[level];

            Pen glassPen = MakePen("#c3c3c3", 2.7);
            Pen strawPen = MakePen("#ffcde0", 3.5);
            Point strawRim = new Point(6.4, -58.3);    // on the straight line from the bottom of the glass to the bend
            DrawingGroup group = new DrawingGroup();
            using (DrawingContext dc = group.Open())
            {
                dc.DrawEllipse(MakeBrush("#d2e8e7"), glassPen, new Point(0, -2.9), 12.6, 2.6);
                dc.DrawGeometry(MakeBrush("#82dff6f6"), null, Shape(delegate(StreamGeometryContext ctx)
                {
                    ctx.BeginFigure(new Point(-GlassHalfWidth(58), -58), true, true);
                    ctx.LineTo(new Point(GlassHalfWidth(58), -58), true, false);
                    ctx.LineTo(new Point(GlassHalfWidth(6), -6), true, false);
                    ctx.LineTo(new Point(-GlassHalfWidth(6), -6), true, false);
                }));
                Point strawFoot = new Point(-4.8, -9.6);
                double top = LiquidTop(level);
                if (level == 0 || top < 11)
                {
                    dc.DrawLine(strawPen, strawRim, strawFoot);
                }
                else
                {
                    // Seen through the juice the straw looks wider and further from the middle, so it "breaks" at the surface
                    dc.PushClip(new RectangleGeometry(new Rect(-20, -64, 40, 64 - top)));
                    dc.DrawLine(strawPen, strawRim, strawFoot);
                    dc.Pop();
                    dc.PushClip(new RectangleGeometry(new Rect(-20, -top, 40, top)));
                    dc.DrawLine(MakePen("#ffcde0", 3.5 * 1.33), new Point(strawRim.X * 1.33, strawRim.Y), new Point(strawFoot.X * 1.2, strawFoot.Y));
                    dc.Pop();
                }

                if (level > 0)
                {
                    double w = GlassHalfWidth(top);
                    SolidColorBrush juice = new SolidColorBrush(Color.FromArgb(155, 246, 168, 50));
                    dc.DrawGeometry(juice, null, Shape(delegate(StreamGeometryContext ctx)
                    {
                        ctx.BeginFigure(new Point(-w, -top), true, true);
                        ctx.QuadraticBezierTo(new Point(-0.5 * w, -top - 2.2), new Point(0, -top), true, false);
                        ctx.QuadraticBezierTo(new Point(0.5 * w, -top + 2.2), new Point(w, -top), true, false);
                        ctx.LineTo(new Point(GlassHalfWidth(7), -7), true, false);
                        ctx.LineTo(new Point(-GlassHalfWidth(7), -7), true, false);
                    }));
                    dc.DrawGeometry(null, MakePen("#efba66", 2.0), Shape(delegate(StreamGeometryContext ctx)
                    {
                        ctx.BeginFigure(new Point(1 - w, -top), false, false);
                        ctx.QuadraticBezierTo(new Point(-0.5 * w, -top - 2.2), new Point(0, -top), true, false);
                        ctx.QuadraticBezierTo(new Point(0.5 * w, -top + 2.2), new Point(w - 1, -top), true, false);
                    }));
                }

                for (int side = -1; side <= 1; side += 2)
                {
                    dc.DrawLine(glassPen, new Point(side * GlassHalfWidth(58), -58), new Point(side * GlassHalfWidth(6), -6));
                }
                dc.DrawEllipse(MakeBrush("#d2e8e7"), glassPen, new Point(0, -58.4), GlassHalfWidth(58), 2.9);

                dc.DrawGeometry(null, strawPen, Shape(delegate(StreamGeometryContext ctx)
                {
                    ctx.BeginFigure(strawRim, false, false);
                    ctx.LineTo(new Point(8.4, -67), true, true);
                    ctx.LineTo(new Point(StrawTipX, -StrawTipY), true, true);
                }));
                dc.DrawEllipse(MakeBrush("#b3909c"), null, new Point(StrawTipX, -StrawTipY), 1.8, 1.8);
            }
            group.Freeze();
            _drinkArt[level] = group;
            return group;
        }

        private static void DrawDrink(DrawingContext dc, DrinkScene s)
        {
            dc.PushTransform(Place(s.X, s.Y, s.Side * DrinkScale, DrinkScale * s.Sy));
            dc.DrawDrawing(GetDrinkArt(LiquidLevel(s)));
            dc.Pop();
        }

        private static bool IsBehindGlass(Monster m, DrinkScene s)
        {
            double reach = 60 * m.SizeScale * (1 + 0.8 * m.Chute);
            return Math.Abs(m.X - s.X) < reach + 15 && m.Y > s.Y - 64 * DrinkScale - reach && m.Y < s.Y + 2 * reach;
        }

        // Draws the ramp, the caterpillars and the glass. Whatever is behind the glass is drawn once around it, and
        // again, bent, inside it.
        private void DrawDrinkScene(DrinkScene s)
        {
            double y0 = s.Y - 58 * DrinkScale * s.Sy;
            double y1 = s.Y - 6 * DrinkScale * s.Sy;
            Geometry glass = GlassStrip(s.X, y0, y1, -1, 1, GlassHalfWidth(58) * DrinkScale, GlassHalfWidth(6) * DrinkScale, 0);

            DrawingGroup behind = new DrawingGroup();
            using (DrawingContext seen = behind.Open())
            {
                if (s.RampOut)
                {
                    DrawRamp(seen, s);
                    using (DrawingContext dc = _canvas.NextLayer(RampBrush, s.RampX, s.GroundY, s.RampH, s.Side))
                    {
                        if (dc != null) DrawRamp(dc, s);       // never touches the glass
                    }
                }
                for (int i = 0; i < _monsterList.Count; i++)
                {
                    Monster m = _monsterList[i];
                    using (DrawingContext dc = _canvas.NextLayer(m))
                    {
                        if (!IsBehindGlass(m, s)) { DrawMonster(dc, m); continue; }

                        DrawingGroup art = new DrawingGroup();
                        using (DrawingContext inner = art.Open()) DrawMonster(inner, m);
                        art.Freeze();
                        seen.DrawDrawing(art);
                        Rect box = art.Bounds;
                        bool cut = box.IntersectsWith(glass.Bounds);
                        if (cut) dc.PushClip(AllBut(glass, box));
                        dc.DrawDrawing(art);
                        if (cut) dc.Pop();
                    }
                }
            }
            behind.Freeze();

            Rect inView = behind.Bounds;
            if (inView.IsEmpty || !inView.IntersectsWith(glass.Bounds))
            {
                using (DrawingContext dc = _canvas.NextLayer(s, s.X, s.Y, s.Sy, s.Side, LiquidLevel(s)))
                {
                    if (dc != null) DrawDrink(dc, s);
                }
                return;
            }

            using (DrawingContext dc = _canvas.NextLayer(s))
            {
                int level = LiquidLevel(s);
                double surface = level > 0 ? LiquidTop(level) : 6;
                DrawBent(dc, behind, inView, s, 58, surface, EmptyBend);
                if (level > 0) DrawBent(dc, behind, inView, s, surface, 6, JuiceBend);
                DrawDrink(dc, s);                          // in front, so the straw reaches the mouth
            }
        }

        // The area to draw something with these bounds in, leaving out the glass
        private static Geometry AllBut(Geometry glass, Rect bounds)
        {
            bounds.Union(glass.Bounds);
            bounds.Inflate(4, 4);
            GeometryGroup g = new GeometryGroup();       // even-odd: overlapping parts cancel out
            g.Children.Add(new RectangleGeometry(bounds));
            g.Children.Add(glass);
            g.Freeze();
            return g;
        }

        private const int BendSlices = 24;
        private const double BehindDistance = 0.8;             // how far back things are, in glass radiuses
        private static readonly double[] EmptyBend = MakeBend(false);
        private static readonly double[] JuiceBend = MakeBend(true);

        // Slice edges across the glass, -1 to 1, closer together at the sides where the bending is strongest
        private static double SliceEdge(int i) { return Math.Sin(Math.PI * ((double)i / BendSlices - 0.5)); }

        // Follows a ray of light through a round glass (Snell's law) to find which point behind it is seen at each
        // slice edge. Juice makes the glass a strong lens: everything looks wider and the sides hide. An empty
        // glass only bends light in its thin wall, so just the sides are squeezed.
        private static double[] MakeBend(bool juice)
        {
            const double Water = 1.33, Wall = 1.5, Inner = 0.93;
            double[] from = new double[BendSlices + 1];
            for (int i = 0; i <= BendSlices; i++)
            {
                double u = SliceEdge(i) * 0.995;
                double turn;
                if (juice)
                {
                    turn = 2 * (Math.Asin(u) - Math.Asin(u / Water));
                }
                else
                {
                    double v = Math.Max(-0.995, Math.Min(0.995, u / Inner));
                    turn = 2 * (Math.Asin(u) - Math.Asin(u / Wall) + Math.Asin(v / Wall) - Math.Asin(v));
                }
                double x = (u - BehindDistance * Math.Sin(turn)) / Math.Cos(turn);
                from[i] = Math.Max(-2.0, Math.Min(2.0, x));
            }
            return from;
        }

        // Draws what is behind one part of the glass (heights in glass units) in upright slices that lean with its sides
        private static void DrawBent(DrawingContext dc, DrawingGroup behind, Rect inView, DrinkScene s, double high, double low, double[] from)
        {
            double y0 = s.Y - high * DrinkScale * s.Sy;
            double y1 = s.Y - low * DrinkScale * s.Sy;
            if (y1 - y0 < 0.5) return;
            double w0 = GlassHalfWidth(high) * DrinkScale;
            double w1 = GlassHalfWidth(low) * DrinkScale;
            double lean = (w1 - w0) / (y1 - y0);
            if (inView.Bottom < y0 || inView.Top > y1) return;

            for (int i = 0; i < BendSlices; i++)
            {
                double u0 = SliceEdge(i), u1 = SliceEdge(i + 1);
                double span = from[i + 1] - from[i];
                if (Math.Abs(span) < 0.002) span = span < 0 ? -0.002 : 0.002;
                double stretch = (u1 - u0) / span;

                // most slices show an empty spot, so there is nothing to draw in them
                double a = Math.Min(from[i], from[i + 1]), b = Math.Max(from[i], from[i + 1]);
                double spare = 1 + 0.4 / Math.Abs(stretch);
                if (s.X + Math.Max(b * w0, b * w1) + spare < inView.Left || s.X + Math.Min(a * w0, a * w1) - spare > inView.Right) continue;

                double shift = u0 - stretch * from[i];         // seen = stretch * real + shift, in half widths
                MatrixTransform warp = new MatrixTransform(stretch, 0, shift * lean, 1,
                    s.X * (1 - stretch) + shift * (w0 - lean * y0), 0);
                warp.Freeze();
                dc.PushClip(GlassStrip(s.X, y0, y1, u0, u1, w0, w1, i < BendSlices - 1 ? 0.4 : 0));   // overlap hides the joins
                dc.PushTransform(warp);
                dc.DrawDrawing(behind);
                dc.Pop();
                dc.Pop();
            }
        }

        private static StreamGeometry GlassStrip(double x, double y0, double y1, double u0, double u1, double w0, double w1, double extra)
        {
            return Shape(delegate(StreamGeometryContext ctx)
            {
                ctx.BeginFigure(new Point(x + u0 * w0, y0), true, true);
                ctx.LineTo(new Point(x + u1 * w0 + extra, y0), true, false);
                ctx.LineTo(new Point(x + u1 * w1 + extra, y1), true, false);
                ctx.LineTo(new Point(x + u0 * w1, y1), true, false);
            });
        }

        private void DrawRamp(DrawingContext dc, DrinkScene s)
        {
            if (_rampShape == null || Math.Abs(_rampShapeH - s.RampH) > 0.05)
            {
                double h = s.RampH;
                _rampShapeH = h;
                _rampShape = Shape(delegate(StreamGeometryContext ctx)
                {
                    ctx.BeginFigure(new Point(1.4, -1.2), true, true);
                    ctx.LineTo(new Point(2.0, -0.5 * h), true, true);
                    for (int i = 0; i < RampTopX.Length - 1; i++)
                        ctx.LineTo(new Point(RampTopX[i], -h * RampTopY[i]), true, true);
                    ctx.LineTo(new Point(RampLen, -0.4), true, true);
                    ctx.LineTo(new Point(118, -1.0), true, true);
                    ctx.LineTo(new Point(62, -0.6), true, true);
                    ctx.LineTo(new Point(26, -1.6), true, true);
                });
            }
            dc.PushTransform(Place(s.RampX, s.GroundY, s.Side * DrinkScale, DrinkScale));
            dc.DrawGeometry(RampBrush, RampPen, _rampShape);
            dc.Pop();
        }

        // The sandwich artwork never changes, so it is built once and reused every frame
        private static DrawingGroup _subArt;
        private static readonly StreamGeometry[,] _subClips = new StreamGeometry[5, 5];

        private static DrawingGroup GetSubArt()
        {
            if (_subArt != null) return _subArt;

            DrawingGroup group = new DrawingGroup();
            using (DrawingContext dc = group.Open())
            {
                StreamGeometry bot = new StreamGeometry();
                using (StreamGeometryContext ctx = bot.Open())
                {
                    ctx.BeginFigure(new Point(-82, -11), true, true);
                    ctx.LineTo(new Point(79, -12), true, false);
                    ctx.QuadraticBezierTo(new Point(84, -6), new Point(74, -2.5), true, false);
                    ctx.QuadraticBezierTo(new Point(0, 1), new Point(-74, -2.5), true, false);
                    ctx.QuadraticBezierTo(new Point(-85, -4.5), new Point(-82, -11), true, false);
                }
                bot.Freeze();
                dc.DrawGeometry(MakeBrush("#fde0bc"), MakePen("#f2c297", 3.4), bot);

                StreamGeometry let = new StreamGeometry();
                using (StreamGeometryContext ctx = let.Open())
                {
                    ctx.BeginFigure(new Point(-83, -14.5), true, true);
                    ctx.BezierTo(new Point(-80, -6), new Point(-72, -3.5), new Point(-66, -9.5), true, false);
                    ctx.BezierTo(new Point(-60, -4.5), new Point(-51, -8.5), new Point(-46, -12), true, false);
                    ctx.BezierTo(new Point(-39, -6.5), new Point(-29, -7), new Point(-22, -11), true, false);
                    ctx.BezierTo(new Point(-14, -6.5), new Point(-2, -7.5), new Point(6, -11), true, false);
                    ctx.BezierTo(new Point(15, -6), new Point(27, -7), new Point(35, -11.5), true, false);
                    ctx.BezierTo(new Point(44, -6), new Point(55, -8), new Point(64, -12), true, false);
                    ctx.BezierTo(new Point(73, -11.5), new Point(82, -4.5), new Point(91, -7.5), true, false);
                    ctx.QuadraticBezierTo(new Point(96, -11), new Point(87, -16), true, false);
                    ctx.LineTo(new Point(-83, -15.5), true, false);
                }
                let.Freeze();
                dc.DrawGeometry(MakeBrush("#82e224"), MakePen("#14a828", 2.6), let);

                Brush tomFill = MakeBrush("#ec1c30");
                Pen tomPen = MakePen("#c91426", 1.8);
                for (int i = 0; i < TomatoXs.Length; i++)
                {
                    dc.DrawGeometry(tomFill, tomPen, MakeArcChord(TomatoXs[i], -14, 9, 4.5, 0, Math.PI));
                }

                Brush chFill = MakeBrush("#ffec1c");
                Pen chPen = MakePen("#e6c814", 1.8);
                for (int i = 0; i < CheeseQuads.Length; i++)
                {
                    double[] q = CheeseQuads[i];
                    StreamGeometry cg = new StreamGeometry();
                    using (StreamGeometryContext ctx = cg.Open())
                    {
                        ctx.BeginFigure(new Point(q[0], q[1]), true, true);
                        ctx.LineTo(new Point(q[2], q[3]), true, false);
                        ctx.LineTo(new Point(q[4], q[5]), true, false);
                        ctx.LineTo(new Point(q[6], q[7]), true, false);
                    }
                    cg.Freeze();
                    dc.DrawGeometry(chFill, chPen, cg);
                }

                StreamGeometry top = new StreamGeometry();
                using (StreamGeometryContext ctx = top.Open())
                {
                    ctx.BeginFigure(new Point(-84, -15.5), true, true);
                    ctx.BezierTo(new Point(-85, -29), new Point(-74, -36.5), new Point(-52, -36.5), true, false);
                    ctx.LineTo(new Point(-37, -36.5), true, false);
                    ctx.QuadraticBezierTo(new Point(-32, -39), new Point(-27, -36.5), true, false);
                    ctx.BezierTo(new Point(4, -37.5), new Point(38, -36.5), new Point(60, -34.5), true, false);
                    ctx.BezierTo(new Point(77, -32.5), new Point(84, -25.5), new Point(83, -16), true, false);
                    ctx.LineTo(new Point(-84, -15.5), true, false);
                }
                top.Freeze();
                dc.DrawGeometry(MakeBrush("#fce39e"), MakePen("#dec07c", 3.2), top);

                Brush scFill = MakeBrush("#fff7d9");
                Pen scPen = MakePen("#d8b770", 2.1);
                for (int i = 0; i < BunSlices.Length; i++)
                {
                    double x = BunSlices[i];
                    StreamGeometry sg = new StreamGeometry();
                    using (StreamGeometryContext ctx = sg.Open())
                    {
                        ctx.BeginFigure(new Point(x, -35.5), true, true);
                        ctx.QuadraticBezierTo(new Point(x + 7.5, -31), new Point(x + 10.5, -22.5), true, false);
                        ctx.QuadraticBezierTo(new Point(x + 3.5, -23.5), new Point(x - 2.5, -33.5), true, false);
                    }
                    sg.Freeze();
                    dc.DrawGeometry(scFill, scPen, sg);
                }
            }
            group.Freeze();
            _subArt = group;
            return group;
        }

        // Outline of what is left of a sandwich once bites have been taken from its left and/or right end
        private static StreamGeometry GetSubClip(int bitesL, int bitesR)
        {
            if (bitesL < 0) bitesL = 0;
            if (bitesL > 4) bitesL = 4;
            if (bitesR < 0) bitesR = 0;
            if (bitesR > 4) bitesR = 4;

            StreamGeometry g = _subClips[bitesL, bitesR];
            if (g != null) return g;

            bool hasL = bitesL > 0;
            bool hasR = bitesR > 0;
            double a = hasL ? -SubBiteCutX[bitesL - 1] : 0;
            double c = hasR ? SubBiteCutX[bitesR - 1] : 0;

            g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open())
            {
                // top-left corner, then across the top to the right-hand side
                ctx.BeginFigure(new Point(hasL ? a - 6 : -104, -50), true, true);
                ctx.LineTo(new Point(hasR ? c + 6 : 104, -50), true, false);

                // down the right-hand side (bitten edge, or straight)
                if (hasR)
                {
                    ctx.LineTo(new Point(c + 4, -35), true, false);
                    ctx.QuadraticBezierTo(new Point(c - 14, -22), new Point(c + 2, -10), true, false);
                    ctx.QuadraticBezierTo(new Point(c + 10, -5), new Point(c + 18, -2), true, false);
                    ctx.LineTo(new Point(c + 20, 6), true, false);
                }
                else
                {
                    ctx.LineTo(new Point(104, 6), true, false);
                }

                // along the bottom, then up the left-hand side (bitten edge, or straight)
                ctx.LineTo(new Point(hasL ? a - 20 : -104, 6), true, false);
                if (hasL)
                {
                    ctx.LineTo(new Point(a - 18, -2), true, false);
                    ctx.QuadraticBezierTo(new Point(a - 10, -5), new Point(a - 2, -10), true, false);
                    ctx.QuadraticBezierTo(new Point(a + 14, -22), new Point(a - 4, -35), true, false);
                }
            }
            g.Freeze();
            _subClips[bitesL, bitesR] = g;
            return g;
        }

        private void DrawSub(FoodItem f)
        {
            using (DrawingContext dc = _canvas.NextLayer(f, f.X, f.Y, f.Sy, f.Bites, f.BitesL))
            {
                if (dc == null) return;
                dc.PushTransform(Place(f.X, f.Y, 1.12, 1.12 * f.Sy));

                bool clipped = f.Bites > 0 || f.BitesL > 0;
                if (clipped) dc.PushClip(GetSubClip(f.BitesL, f.Bites));
                dc.DrawDrawing(GetSubArt());
                if (clipped) dc.Pop();

                dc.Pop();
            }
        }

        private void DrawParticle(DrawingContext dc, Particle p)
        {
            if (p.Kind == 0)
            {
                dc.DrawEllipse(_tearBrush, null, new Point(p.X, p.Y), 2.5, 2.5);
            }
            else if (p.Kind == 1)
            {
                dc.DrawEllipse(BrushFor(p.Color), null, new Point(p.X, p.Y), 2.2, 2.2);
            }
            else if (p.Kind == 2)
            {
                double prog = 1.0 - p.Life / p.MaxLife;
                double alpha = prog < 0.2 ? prog / 0.2 : (prog > 0.7 ? (1.0 - prog) / 0.3 : 1.0);
                double sz = p.Size * (0.7 + 0.5 * prog);
                dc.PushOpacity(Clamp(alpha, 0, 1));
                FormattedText ft = new FormattedText("z", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _zTypeface, sz, _zBrush);
                dc.DrawText(ft, new Point(p.X - ft.Width * 0.5, p.Y - ft.Height * 0.5));
                dc.Pop();
            }
            else
            {
                double prog = 1.0 - p.Life / p.MaxLife;
                double twinkle = 0.72 + 0.28 * Math.Sin(0.32 * _tickCount + p.Phase);
                double alpha = (prog < 0.18 ? prog / 0.18 : (1.0 - prog) / 0.82) * twinkle;
                double r = p.Size * (0.55 + 0.7 * Math.Sin(prog * Math.PI));

                dc.PushOpacity(Clamp(alpha, 0, 1));
                double cos = Math.Cos(p.Rot), sin = Math.Sin(p.Rot);
                MatrixTransform place = new MatrixTransform(cos, sin, -sin, cos, p.X, p.Y);
                place.Freeze();
                dc.PushTransform(place);

                if (p.SubKind == 0)
                {
                    dc.DrawEllipse(_sparkleHaloBrush, null, new Point(0, 0), r * 1.15, r * 1.15);
                    double inner = r * 0.26;
                    StreamGeometry star = new StreamGeometry();
                    using (StreamGeometryContext ctx = star.Open())
                    {
                        ctx.BeginFigure(new Point(0, -r), true, true);
                        ctx.LineTo(new Point(inner, -inner), true, false);
                        ctx.LineTo(new Point(r, 0), true, false);
                        ctx.LineTo(new Point(inner, inner), true, false);
                        ctx.LineTo(new Point(0, r), true, false);
                        ctx.LineTo(new Point(-inner, inner), true, false);
                        ctx.LineTo(new Point(-r, 0), true, false);
                        ctx.LineTo(new Point(-inner, -inner), true, false);
                    }
                    star.Freeze();
                    dc.DrawGeometry(BrushFor(p.Color), _sparklePen, star);
                }
                else
                {
                    StreamGeometry dia = new StreamGeometry();
                    using (StreamGeometryContext ctx = dia.Open())
                    {
                        ctx.BeginFigure(new Point(0, -r), true, true);
                        ctx.LineTo(new Point(r * 0.65, 0), true, false);
                        ctx.LineTo(new Point(0, r), true, false);
                        ctx.LineTo(new Point(-r * 0.65, 0), true, false);
                    }
                    dia.Freeze();
                    dc.DrawGeometry(BrushFor(p.Color), _sparklePen, dia);
                }

                dc.Pop();
                dc.Pop();
            }
        }

        private static StreamGeometry MakeArcChord(double cx, double cy, double rx, double ry, double a0, double a1)
        {
            Point p0 = new Point(cx + rx * Math.Cos(a0), cy + ry * Math.Sin(a0));
            Point p1 = new Point(cx + rx * Math.Cos(a1), cy + ry * Math.Sin(a1));
            bool large = (a1 - a0) > Math.PI;
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open())
            {
                ctx.BeginFigure(p0, true, true);
                ctx.ArcTo(p1, new Size(rx, ry), 0, large, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }

        private static double Hypot(double x, double y) { return Math.Sqrt(x * x + y * y); }
        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }

    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // RunCaterpillars.bat asks for the icon file this way while it builds
            if (args.Length == 2 && args[0] == "/writeicon")
            {
                try { System.IO.File.WriteAllBytes(args[1], Convert.FromBase64String(ExeIcon.Data)); }
                catch (Exception) { Environment.ExitCode = 1; }
                return;
            }

            NativeMethods.EnableDpiAwareness();
            Application app = new Application();
            app.Run(new MainWindow());
        }
    }

    // ==================== ICON OF THE .EXE ====================
    // An .ico file (16 to 256 pixels) as base64. The compiler only takes an icon from a file, so
    // RunCaterpillars.bat builds once, has the program write this out, and builds again with it.
    public static class ExeIcon
    {
        public const string Data = @"
AAABAAwAEBAAAAEAIABoBAAAxgAAABQUAAABACAAuAYAAC4FAAAYGAAAAQAgAIgJAADmCwAAICAAAAEAIACoEAAAbhUAACgoAAABACAA5wkAABYmAAAwMAAAAQAgAC0NAAD9LwAAPDwAAAEAIABZEwAAKj0AAEBA
AAABACAABBUAAINQAABISAAAAQAgAEsZAACHZQAAYGAAAAEAIABtJgAA0n4AAICAAAABACAAKTkAAD+lAAAAAAAAAQAgADCSAABo3gAAKAAAABAAAAAgAAAAAQAgAAAAAABABAAAAAAAAAAAAAAAAAAAAAAAAP//
///////////////////////////////////////////////////////////////////////////////////+////4fX7/6zj9P//////+v3+//7+/v/9/f3//f39//39/f/9/f3//f39//39/f/9/f3//f39////
/////////////6vk9f9azO7//v39/////////////////////////////////////////////////////////////////7bo9/9o2Pb/euP8/2zT8f+h2u3/3dve/9TR1P/FwcX/xsPG/8XCxf/Fw8X/yMXI/83M
zf/CwML/9PT0///////K7vn/dNn1/2/b+P+T4vj/r9Hc/7GqsP+7s7z/qp6q/6SWpP+qnKr/taW0/7qouv/FssT/uaG4/+/p7v///////////7no9v9hze3////9//jc7f/vz+7/+tf4///b////2////9z////d
////3f///97////g///42Pf/+vX6//3+///q9/z/xur3//3e+P//2v///9v////b////2v7//9r+///Z/v/+2P3//9j9///X/f/+1/3/+9H5//bp9v////////////HY6v/FpMT/2LfX//3b/P/71fn/+dX3//nW
9//51/f//dn4//za9//32/b/9t32//fm9v/+/f7/ycnJ/9nZ2v/j0OT/7dns/9vI2v/50vf/9+j2//v3+//59/v/+/r8/77m9P/Q7ff//f7+//3//v////////////Py8//Oz87/7tbt//3i+//p3+j/+eL4//7/
/v/+/////P////////921fH/ld70///////6/f///f7///////////////////Lu8f/p0ej//+7+//z8/P/////////////////d8fj/atj2/3bZ9f/w9/r//////////////////v7+//39/f/w8fD/wMLA/+7w
7v/+/v7//f7+/8Pr9/+L2/P/ctn1/33l/v954vz/dtn1/5Hc8//R7/n//v/////////+/v7//////+Tj5P/c29z///////z+/v+x5fX/c9Xx/2za9/+A5v//fOT+/2vZ9v931fD/w+r3//7/////////////////
///////////////////////////////////M6/b/a9r4/3PZ9f/g8vj//////////////////////////////////v7+//7+/v////////////3+///9/////////3HU8f+P3fP///////v+///9/v//////////
/////////////////////////////////////////f7///7////J7fj/2PL6//7////9/v////////////8AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
AAAAAAAAKAAAABQAAAAoAAAAAQAgAAAAAACQBgAAAAAAAAAAAAAAAAAAAAAAAP//////////////////////////////////////////////////////////////////////////////////////////////////
/////////f7///7////J7fj/6vj8//7////+///////////////////////////////////////////////////////////////////////////////+/////////1nI6v+v5fX///////n9///+/v7//f39//39
/f/9/f3//fz9//39/f/9/f3//f39//39/f/9/f3//f39//39/f/////////////////K6/b/WNHy/3vW8f/z+vz/////////////////////////////////////////////////////////////////////////
////////wez4/1jQ8v+D5///c9/6/1vP8P97zun/z9fe/9DJzf/EwMX/t7G3/7izuP++ub7/sq2y/766vv+4tLj/xsPG/7SwtP/LyMv///////7+/v/T8fr/btPx/3ji/P9t2fb/h9z2/5/Q3/+ytLj/qaOo/7y4
vf+Yjpj/lIqU/6KZov+ek57/saax/6yerP++sL7/rJqs/8K0wf///////v3+///////p9vr/UMvv/4nZ8f//////+Ont/9nC1//ozuj/8NDu//fV9f/10/T/9tT0//rX+P/81/v//9n9///a/v//3v///tf8//Tl
8////////P7///////9uzuz/vuz3//3r9//x0PT//9n////a////2v///9r////b////2v///9r+///a/v//2v3//9r9///Z/P//2///+NH2//jw9//9/v7//v7+/+j5/P/v5vb/+M/z///g////2v7//tj8///a
/f//2f7//9n+///Z/v//2f7//tj9///Y/v//1/3//9f9//3V/P/20/T/+vX6//////////////r9/9Oy0P+8obz/waO///nY+P//2f3/+dP3//fU9v/41Pb/99X2//bW9f/+2vb/99j1//Xa9P/03fT/9eH0//nx
+P//////ysnK/9PV0//27/f/3Mnb//ng+P/Zwtj/887x//jX9//27vb/+vb6//v3+//6+fv//fz8/6jf8f/t+Pv//v/+//7////////////////////p6en/uLm4/7+8v//01vP/9uj2/9rf2v/93Pz/9ef0////
///////////////////z/P7/R8Tq/8Ts+P/+/v///P3////+/////v///////////////////v7+//Xa9P/51vj/9Nzz//Tk9P/+/v7//v7///z+/v/7/f///////7/p9v9U0vT/kd3z///////9/////P7///7/
/////////v7+//39/f//////1dTV/+XZ5f//9////v/////////////////////////i9Pr/ddPv/3nl/v9n0/L/zez2///+/v///////////////////////v7+//7+/v/i4uL/t7q3/+rs6v/+/f7//v/+//b8
/v+s4/T/fdfx/2rW9P9z3/v/g+j//3rj/f9o1/X/dtby/5jd8v/l9vz//v///////////////v7+///////X19f/xsXG///////+/v7/8vv9/47Z8P9hz+//Zdj2/3vk/v+C5///gOb//2rb+f9h0fH/dtHt/9vz
+v/+/////////////////////v7+//////////////////////////////////r9/v/I6/b/bNHv/3/n//9m1PP/sePz/+/4/P///////////////////////////////////////v7+//39/f//////////////
///8/v///v////////+y5fX/Wtb3/4fa8v////////////z+///+///////////////////////////////////////////////////////////////9/////f7//+z4/P9FxOr/vOn3//3+///7/v//////////
/////////////////////////////////////////////////////////////////////////////8Xr9//y+/3///////////////////////////8AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACgAAAAYAAAAMAAAAAEAIAAAAAAAYAkAAAAAAAAAAAAAAAAAAAAAAAD/////////////////////////////////////////////
//////////////////////////////////////////////////////////////////////////////////////////////r9/v/j9vv///////7/////////////////////////////////////////////////
///////////////////////////////////////////////////9/v///f7//8/v+f9Vxuj//P7///3+////////////////////////////////////////////////////////////////////////////////
///////////////////9/v///////5zf8/89w+v/1/H5///////7/v///f7+//39/f/9/f3//f39//39/f/9/P3//f39//39/f/9/f3//f39//39/f/9/f3//f39//39/f/+/v7////////////7/v7/zez3/2LO
7v9r3fr/d9Ht/+Dz+v/////////////////////////////////////////////////////////////////////////////////////////////////S8fr/Us7x/3nj/P+E6P//bt35/1DL7v9bxeb/t9Pf/8rA
xP/HxMn/rKWs/66nrv+noKf/s62z/6afpv+qo6r/saux/6mjqf+9ub3/rqmu/6Wgpf/p5+n///////7+/v/f9fv/bNLw/2rZ9/+C5///YtPy/3jW8v+X1Oj/qbO7/6mipv+2s7f/r6uv/5SNlP+Hfof/oJmg/5KL
kv+jm6P/q6Kr/6OZo/+7sLr/qpyp/6KSov/j4eP///////79/v//////9/v9/3LS7/9Z1PX/mtvw/////////fr/xrfB/9rL2v/dyNz/4Mff/+7R7f/ixuH/6Mvn/+nL6P/x0O//8c/w//XS9P/51Pf//dj8//3W
+//y1/H/+/n7///////7/v///////67k9f84vuf/6vr9//v4+v/s1u//887y//3W+///2P7//9r////Z////3P///9v////b////2////9v////b////2v///9r+///b///80/r/8djw//39/f/+/////v///+D0
+/+B1u///vf6//TV8//91fz//9v////a/f//2f3//tj8//7Y/P/92Pv//tj8//7Y/P/+2Pz//tj8//7Z/P//2f3//9n9///Z/f//3f//9tD0//jz+P/+/v7//f39///////+/P3/7tDt//DK7///3v///9v////Y
/f//2v3//9r////a////2v///9r+///Z/v//2f7//tj+///Y/v//1/3//tb8//3V+//4z/f/8tzx//7+/v////////////z8/P/v3O//u5u6/7aitf+pj6j/8dDv//7c/f/91vv/99L1//bS9P/20/T/9tP0//XU
8//21fP//dn0//PW8//z2vL/8tzy//Th8//16fX//fz9///////Y2Nj/vLy8///////x2fH/283a///n///dxNz/373d//7c/v/w2O//+PL3//r1+v/69/r/+vj7//z7/P/u9/r/p+Dy//7+/f/+////////////
///////////////////p6en/pKSk/7q7uv/It8f/9+H3//Tl8//P09D//+v///PN8f/7+vv//////////////////f/////////D7Pj/O77m/+/6/f///////v7////+/////v//////////////////9/b3/93d
3f/y5fL//tL8//7p/v/j3eP/9dn0//Xo9P////////7/////////////+/3///////+M2vH/Sszx/7Tl9f/9/v//+/3////////////////////////+/v7////////////+/f7/4s3h//HO8P/42/f/9uz2////
/////v///v////z+///+//////////b7/f9hz+//c+L9/3fS7v////////////3////8/v///////////////////v/+//z8/P//////tba1//Xz9f/////////////////////////////////+/v7/1O/4/4XV
7v9k1vX/iev//1zQ8P+h3vH/4vT6//////////////////////////////////39/f/+/v7/0tHS/6+wr//m5ub//f39//3+/v/+////5/f8/5fc8f9v0u//YtPz/2vc+f+B5v//gOb//37l/v9l2Pf/Y9Py/3bT
7/+o4vP/9vz+//7////////////////////+/v7//////8vLy/+rqqv///////z9/f/+////2/P6/23O7P9Vy+3/Y9j2/3rk/v+D5///f+X//4Po//904fz/XtX0/1TJ7P+D1e7/8fr9//7/////////////////
/////////v7+///////////////////////////////////////r9/z/sOPz/2zO7P9r2/j/iOv//2HU8/9/1O7/wen2//f8/f////////////////////////////////////////////39/f/9/f3/////////
/////////v////3+/////////////+n2+/9cz/D/e+X+/2zP7f/////////////////8/v/////////////////////////////////////////////////////////////////////////////+////+/7/////
//+B1/H/UtH0/6bh8//+////+f3///7//////////////////////////////////////////////////////////////////////////////////////////P7///////+66Pb/PL/n/+X2+////////f//////
///////////////////////////////////////////////////////////////////////////////////////////////////3/P7/1fH5//////////////////////////////////////8AAAAAAAAAAAAA
AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAoAAAAIAAAAEAAAAABACAAAAAAAIAQAAAAAAAAAAAAAAAA
AAAAAAAA////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
//////////////////////////////////////////////////////////////////////////////3////+/////////////////////v7+///+/////////f39//7+/v///////v7+//7+/v/+/f7//v7+//7+
/v////////////////////////////////////////////////////////////////////////////r9////////m97y/67k9f/+////+v3/////////////////////////////////////////////////////
//////////////////////////////////////////////////////////////////////////////////////////////3+/v9cy+z/cNHu/////////////////9jV2P91anX/4N3g/5+Xn//Au8D/npae/4yC
jP+Xj5f/jYSN/42Djf+hmaH/iH6I/4d9h/+imqH/kIaQ/4uCi/+wqrD/lo6W/5yUnP+DeoP/3Nnc///////9/f3///////z+//+35/b/dtTv/27b+P9s2fb/ftbw/7fn9f/5/f7/4d/h/350fv/SztL/jYSN/6Wf
pf/f3d//h3+H/5KMkv+Gfob/joiO/6ijqP+Kgor/mJKY/7u3u/+Zkpn/rKas/7Gssv+vqa//nZOd/5eNl//a2dr///////39/f//////+v7+/4jX7/9Pyez/euL8/3Tf+v9Syez/iNfv//L5+///////vbu+/9za
3P/Kxsr/wbnB/+nh6f+zpbP/59fm/7yrvP/FtMT/08PT/8azxf/SvdL/4Mff/861zv/lyeT/3cDc/+7Q7f/ox+b/5sPk/+3a7f///////////////////////////+P2+/9bze7/aNDv/+/6/P////////////z8
/P/Gt8b/2r/Z/9/B3v/qx+j/883x//TO8v/70/n/+9T5//zU+v/71Pn//tf8///Z////2P7//9z////a////3P///9r////c////3v//9s/1/+3Y7P/+/v7///7////////6/f///////3/U7/+W3PL///////v/
///48vj/7NDr//vU+v//2v///93////c////2////9v////a/v//2v7//9r+///a/v//2f3//tn8///Z/f/+2Pz//tj8//7Y/P/+2fz//tj8//7Y/P//3P//88vx//Li8f////////////7////+////6vj8/+75
/f//////9O70/+vK6v/81vv//9v+///Z/f/+2Pz//tj8///Z/f/+2fz//9n9///Z/f//2f3//9n9///Z/f//2f3//9n9///Z/f//2f3//9n9///Z/f//2f3//tn9//3Z/P//2v//7tDt//39/f//////////////
//////////////bu9v/30/b//+L////e///+1/v//9n9///Z/f//2f3//9n9///Z/f//2f3//9n9///Z/f//2f3//9n9///Z/f//2f3//9n9///Z/f//2v3//9v+///b/v//2/7//9z///jQ9v/w3vD/////////
///8/Pz//v7+//7+///7+vz/7c/s/9W01P/Psc7/7Mrq///f////2P3//9n9///Z/f//2////9v////b////2v///9r////a////2f7//9n+///Y/f//2P3//9f9//3V+//50vj/+dH3//DS9v/Sz/P/79Ls//v8
/f///////////////////////v/+//Tj9P++nr3/rJOr/7emt/+MeIv/zbHM//7h/v/92Pv//9n+//bQ9f/yz/H/8s/x//LQ8f/y0PH/8dDw//HS7//x0u//8NPv//DU7//w1e//8Nnv//Hf8P//5vP/utrv/03C
5v/////////////////8/Pz/pKSk//T09P//////+976/+rX6f/m0OX//+3//+zK6v+mjKX//+P///3X+//vzu7/8uXy//jz+P/59Pj/+vb6//r2+v/7+fv//Pz8//z8/f/9/v3//v7+//7//v//////9v///8fw
+v+R3vL/ltzy/5zg8//c8/r//f////39/f9ubm7/5OPk//j5+P/Jtsj/7+Pv/+HR4f/86fv/9O/0//jk9///2///9M7y//Tr9P///////////////////////////////////////////////////////f7///7+
///V8Pn/UMTo/5rc8f/w+v3/W8jp/4DV7//8/v///////+Tk5P+Yl5j/lpeW/7yxu//92Pz//9////v3+/+Sl5P/+/r7//3W/P/t1O3////////+/////////////////////////v/////////0/P7/g9Xu//X8
/v///////v/////////8/v//mN7y/2HK6v/L7/n///////7///////////////////////////3//+/L7f//2v///+v///75/v/64/n/7c7s//r3+v////////////////////////////3////5/v///////8vu
+f85wOj/ze/5///////5/v//+/7////////Z8/r/dtHt///////9/v/////////////+/v7//v/+///////9/v3/8OPw/+vG6f/40ff/887y/+7V7f/7+fv////////////////////////////+////+v7///P8
///9////kNzy/1nV9v+T3fL//v////P8///6/v///f/////////8/v///v///////////////////////////////v7+///////j5eP/saqx//Xq9f/z6/L//////////////////////////////////v////n+
///5/////////+77/f9k0PD/fuf//2XQ7//x/P7///////n////5/v///v/////////////////////////////////////////+/v7//////+fm5/+cnpz//////////////////////////////////v////3+
//////////////D6/f/A6vb/etTu/2jZ9/+J6///aNj2/3zU7v/B6vb/8Pr9/////////////v/////////////////////////////////////////9/f3//////6mpqf+jo6P/4eHh//7+/v/+/v7/////////
/////////////+H1+/+B1e//Y9Dv/2XY9v914fz/guf//3/m//+C5///deH8/2XX9v9j0O//gtXv/+P2+//+/v///f7////////////////////////////////////////+/v7//////7Ozs/9qamr///////7+
/v/+/////v///+r4/P/W8fr/5fb8/4zZ8P9q0vD/Zdb1/3Lf+/+C5///f+b//4Ln//9x3/v/Zdb1/2vS8P+O2fD/5vf8///////////////////////////////////////////////////////+/v7/////////
//////////////r9////////pOH0/2LL6/////////////T8/v/K7ff/gdXv/2fY9v+J6///Ztf1/4PW7//K7ff/9fz+////////////8vv9//n9/v/9/v//////////////////////////////////////////
///9/f3//////////////////////+T2/P951vD/atTw/7/q9///////+//////////x/P7/ZdDv/33m//9m0O//9P3+///////4/v//+v7///////9x0e3/tuj2///////9/v//////////////////////////
///////////////////+/////v////r9/v+F1u//TMbp/5rs+v+y9/7/Xs/u/1/J6v/c9Pv/9/3///7///+T3fL/V9P1/5be8//+////8/z///r+///w+v3/uur3/3rG7v+I0vD/1/P6//3+////////////////
/////////////////////////////////////////f7//9by+v+d4PP/gd3z/43l9/+I2fH/xez3//T8/v/6/v///////87w+f85v+j/0PD6///////3/f///////5/g8v9Fvuf/29P7/5rI8/9gy+r/+f3+////
//////////////////////////////////////////////////////////////////+L2vH/VMjq//n9//////////////7/////////9f3+/43Z8P/2/f7///////7//////////////9r2+/9jxOv/idXw//P8
/v/9/v/////////////////////////////////////////////////////////////8/v///f7//8zu+f+f3/L///////r9///////////////////////////////////////////////////9/v///////4/b
8f/I7fj///////3+///////////////////////////////////////////////////////////////////////////////////+///////////////////////////////+////////////////////////////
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";
    }
}