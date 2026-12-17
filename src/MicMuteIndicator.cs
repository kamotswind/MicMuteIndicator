// =============================================================================
//  MicMuteIndicator - always-on-top, click-through mute badge for VoiceMeeter
//
//  Reads the real mute state of a mixer strip through the VoiceMeeter Remote
//  API (VoicemeeterRemote64.dll) and paints a per-pixel-alpha overlay window
//  that stays above other applications (including borderless-fullscreen games).
//
//  Build: build.cmd   (uses the C# compiler shipped with .NET Framework 4.x)
// =============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MicMuteIndicator
{
    internal static class Program
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

        private static readonly string LogPath =
            Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "MicMuteIndicator.log");

        /// <summary>
        /// Logging is opt-in: it stays off (and no file is touched) until the config says
        /// Log=1 or the tray menu switches it on. Config.Load applies the setting.
        /// </summary>
        internal static bool LogEnabled;

        [STAThread]
        private static void Main()
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } // PER_MONITOR_AWARE_V2
            catch (Exception) { }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "MicMuteIndicator.SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("MicMuteIndicator is already running." + Environment.NewLine +
                                    "Look for its icon in the notification area.",
                        "MicMuteIndicator", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                bool preview = false;
                foreach (string arg in Environment.GetCommandLineArgs())
                    if (string.Equals(arg, "--preview", StringComparison.OrdinalIgnoreCase)) preview = true;

                try
                {
                    Application.Run(new IndicatorApp(Config.LoadDefault(), preview));
                }
                catch (Exception ex)
                {
                    Log("FATAL: " + ex);
                    MessageBox.Show(ex.Message, "MicMuteIndicator - error",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        internal static void Log(string message)
        {
            if (!LogEnabled) return;
            Write(message);
        }

        /// <summary>
        /// Errors are always recorded, even when ordinary logging is off, so a
        /// configuration problem is never silently swallowed.
        /// </summary>
        internal static void LogError(string message)
        {
            Write("ERROR: " + message);
        }

        private static void Write(string message)
        {
            try
            {
                File.AppendAllText(LogPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " +
                    message + Environment.NewLine);
            }
            catch (Exception) { }
        }
    }

    // =========================================================================
    //  Configuration (MicMuteIndicator.ini next to the executable)
    // =========================================================================
    internal sealed class Config
    {
        public string FilePath;

        public int StripIndex = 0;
        public string Mode = "always";              // always | muted_only
        public string Anchor = "top-center";
        public int OffsetX = 0;
        public int OffsetY = 16;
        public string Monitor = "primary";
        public float Scale = 1.0f;
        public bool MatchDpi = true;
        public int PollMs = 40;
        public bool Pulse = true;
        public int UnmuteFlashMs = 1500;
        public bool ShowWhenOffline = false;
        public bool LogToFile = false;
        public string MutedText = "";
        public string LiveText = "";
        public string OfflineText = "";

        public static Config LoadDefault()
        {
            Config cfg = new Config();
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            cfg.FilePath = Path.Combine(dir, "MicMuteIndicator.ini");
            cfg.Load();
            return cfg;
        }

        public void Load()
        {
            Dictionary<string, string> ini = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (File.Exists(FilePath))
            {
                try
                {
                    foreach (string raw in File.ReadAllLines(FilePath))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Trim();
                        int semi = val.IndexOf(';');
                        if (semi >= 0) val = val.Substring(0, semi).Trim();
                        ini[key] = val;
                    }
                }
                catch (Exception ex) { Program.Log("Config read failed: " + ex.Message); }
            }

            StripIndex = GetInt(ini, "StripIndex", StripIndex);
            Mode = GetString(ini, "Mode", Mode).ToLowerInvariant();
            Anchor = GetString(ini, "Anchor", Anchor).ToLowerInvariant();
            OffsetX = GetInt(ini, "OffsetX", OffsetX);
            OffsetY = GetInt(ini, "OffsetY", OffsetY);
            Monitor = GetString(ini, "Monitor", Monitor);
            Scale = GetFloat(ini, "Scale", Scale);
            MatchDpi = GetBool(ini, "MatchDpi", MatchDpi);
            PollMs = GetInt(ini, "PollMs", PollMs);
            Pulse = GetBool(ini, "Pulse", Pulse);
            UnmuteFlashMs = GetInt(ini, "UnmuteFlashMs", UnmuteFlashMs);
            ShowWhenOffline = GetBool(ini, "ShowWhenOffline", ShowWhenOffline);
            LogToFile = GetBool(ini, "Log", LogToFile);
            MutedText = GetText(ini, "MutedText", MutedText);
            LiveText = GetText(ini, "LiveText", LiveText);
            OfflineText = GetText(ini, "OfflineText", OfflineText);

            if (Mode != "always" && Mode != "muted_only") Mode = "always";
            if (PollMs < 15) PollMs = 15;
            if (PollMs > 500) PollMs = 500;
            if (Scale < 0.4f) Scale = 0.4f;
            if (Scale > 4.0f) Scale = 4.0f;

            Program.LogEnabled = LogToFile;

            if (!File.Exists(FilePath)) Save();
        }

        public void Save()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; MicMuteIndicator settings. Restart, or use the tray icon -> Reload config.");
            sb.AppendLine();
            sb.AppendLine("; Mixer strip to watch. VoiceMeeter Potato: 0 = Stereo Input 1,");
            sb.AppendLine("; 1..4 = the other hardware inputs, 5 = VAIO, 6 = AUX, 7 = VAIO3.");
            sb.AppendLine("; VoiceMeeter standard: 0..1 = Stereo Input 1/2, 2 = VOICEMEETER VAIO.");
            sb.AppendLine("StripIndex=" + Num(StripIndex));
            sb.AppendLine();
            sb.AppendLine("; always     = badge always on screen (dim when the mic is live)");
            sb.AppendLine("; muted_only = badge only appears while the mic is muted");
            sb.AppendLine("Mode=" + Mode);
            sb.AppendLine();
            sb.AppendLine("; top-left | top-center | top-right | middle-left | center");
            sb.AppendLine("; middle-right | bottom-left | bottom-center | bottom-right");
            sb.AppendLine("Anchor=" + Anchor);
            sb.AppendLine("OffsetX=" + Num(OffsetX));
            sb.AppendLine("OffsetY=" + Num(OffsetY));
            sb.AppendLine();
            sb.AppendLine("; primary, or a zero-based index into Screen.AllScreens (0, 1, 2 ...)");
            sb.AppendLine("Monitor=" + Monitor);
            sb.AppendLine();
            sb.AppendLine("; Size multiplier, and whether to follow the monitor DPI scaling.");
            sb.AppendLine("Scale=" + Scale.ToString("0.##", CultureInfo.InvariantCulture));
            sb.AppendLine("MatchDpi=" + Flag(MatchDpi));
            sb.AppendLine();
            sb.AppendLine("; State polling interval in milliseconds (15 - 500).");
            sb.AppendLine("PollMs=" + Num(PollMs));
            sb.AppendLine();
            sb.AppendLine("; Breathing glow while muted; how long MIC ON stays on screen after");
            sb.AppendLine("; unmuting (muted_only mode), in milliseconds.");
            sb.AppendLine("Pulse=" + Flag(Pulse));
            sb.AppendLine("UnmuteFlashMs=" + Num(UnmuteFlashMs));
            sb.AppendLine();
            sb.AppendLine("; Show a badge while VoiceMeeter is not running.");
            sb.AppendLine("ShowWhenOffline=" + Flag(ShowWhenOffline));
            sb.AppendLine();
            sb.AppendLine("; Write a diagnostic log (MicMuteIndicator.log next to the executable).");
            sb.AppendLine("; 0 = off. 1 = also log mute-state changes. Errors are logged even when off.");
            sb.AppendLine("Log=" + Flag(LogToFile));
            sb.AppendLine();
            sb.AppendLine("; Caption text. Leave empty for an icon-only badge.");
            sb.AppendLine("MutedText=" + MutedText);
            sb.AppendLine("LiveText=" + LiveText);
            sb.AppendLine("OfflineText=" + OfflineText);

            try { File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false)); }
            catch (Exception ex) { Program.Log("Config write failed: " + ex.Message); }
        }

        private static string Num(int value) { return value.ToString(CultureInfo.InvariantCulture); }
        private static string Flag(bool value) { return value ? "1" : "0"; }

        private static string GetString(Dictionary<string, string> ini, string key, string fallback)
        {
            string v;
            return ini.TryGetValue(key, out v) && v.Length > 0 ? v : fallback;
        }

        /// <summary>Like GetString, but an explicitly empty value is meaningful (icon-only badge).</summary>
        private static string GetText(Dictionary<string, string> ini, string key, string fallback)
        {
            string v;
            return ini.TryGetValue(key, out v) ? v : fallback;
        }

        private static int GetInt(Dictionary<string, string> ini, string key, int fallback)
        {
            string v;
            int r;
            return ini.TryGetValue(key, out v)
                   && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : fallback;
        }

        private static float GetFloat(Dictionary<string, string> ini, string key, float fallback)
        {
            string v;
            float r;
            return ini.TryGetValue(key, out v)
                   && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : fallback;
        }

        private static bool GetBool(Dictionary<string, string> ini, string key, bool fallback)
        {
            string v;
            if (!ini.TryGetValue(key, out v)) return fallback;
            v = v.Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "yes" || v == "on";
        }
    }

    // =========================================================================
    //  VoiceMeeter Remote API (loaded dynamically: a missing install is not fatal)
    // =========================================================================
    internal sealed class VoicemeeterRemote
    {
        private const uint LOAD_LIBRARY_SEARCH_APPLICATION_DIR = 0x00000200;
        private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryExW(string path, IntPtr hFile, uint flags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int LoginDelegate();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int LogoutDelegate();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetParameterFloatDelegate([MarshalAs(UnmanagedType.LPStr)] string name, out float value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int IsParametersDirtyDelegate();

        private IntPtr _module;
        private LoginDelegate _login;
        private LogoutDelegate _logout;
        private GetParameterFloatDelegate _getFloat;
        private IsParametersDirtyDelegate _isDirty;

        public bool LoggedIn;
        public string LoadError;

        public static VoicemeeterRemote Create()
        {
            VoicemeeterRemote vm = new VoicemeeterRemote();
            return vm.TryLoad() ? vm : null;
        }

        private bool TryLoad()
        {
            string dllName = IntPtr.Size == 8 ? "VoicemeeterRemote64.dll" : "VoicemeeterRemote.dll";

            List<string> candidates = new List<string>();
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                        @"VB\Voicemeeter", dllName));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                        @"VB\Voicemeeter", dllName));
            candidates.Add(dllName); // app dir + System32 only, never CWD or PATH

            foreach (string candidate in candidates)
            {
                // Absolute paths load directly; a bare name is restricted to the
                // application directory and System32 (never CWD or PATH), so a stray
                // DLL cannot be substituted through the search order.
                _module = Path.IsPathRooted(candidate)
                    ? LoadLibraryExW(candidate, IntPtr.Zero, 0)
                    : LoadLibraryExW(candidate, IntPtr.Zero,
                                    LOAD_LIBRARY_SEARCH_APPLICATION_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
                if (_module != IntPtr.Zero) break;
            }

            if (_module == IntPtr.Zero)
            {
                LoadError = "Could not load " + dllName + " (is VoiceMeeter installed?)";
                Program.Log(LoadError);
                return false;
            }

            _login = (LoginDelegate)Bind("VBVMR_Login", typeof(LoginDelegate));
            _logout = (LogoutDelegate)Bind("VBVMR_Logout", typeof(LogoutDelegate));
            _getFloat = (GetParameterFloatDelegate)Bind("VBVMR_GetParameterFloat",
                                                       typeof(GetParameterFloatDelegate));
            _isDirty = (IsParametersDirtyDelegate)Bind("VBVMR_IsParametersDirty",
                                                      typeof(IsParametersDirtyDelegate));

            if (_login == null || _logout == null || _getFloat == null)
            {
                LoadError = "VoiceMeeterRemote DLL is missing expected exports";
                Program.Log(LoadError);
                return false;
            }
            return true;
        }

        private Delegate Bind(string name, Type delegateType)
        {
            IntPtr fn = GetProcAddress(_module, name);
            return fn == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(fn, delegateType);
        }

        /// <summary>0 = OK, 1 = OK but VoiceMeeter is not launched, negative = error.</summary>
        public int Login()
        {
            int rc = _login();
            LoggedIn = rc == 0 || rc == 1;
            return rc;
        }

        public void Logout()
        {
            if (!LoggedIn) return;
            _logout();
            LoggedIn = false;
        }

        /// <summary>
        /// Must be called regularly: this is what makes the API pull the current parameter
        /// values from VoiceMeeter. Without it the cached values never update.
        /// 0 = nothing new, 1 = new values, -2 = no server.
        /// </summary>
        public int PollDirty()
        {
            if (_isDirty == null) return -1;
            return _isDirty();
        }

        /// <summary>
        /// Reads e.g. "Strip[0].Mute". Returns 0 on success, -1 when the parameter
        /// name is invalid (e.g. a StripIndex the installed edition does not have),
        /// and -2 when no server is running.
        /// </summary>
        public int GetParameter(string name, out float value)
        {
            value = 0f;
            if (!LoggedIn) return -2;
            return _getFloat(name, out value);
        }
    }

    // =========================================================================
    //  Layered (per-pixel alpha) surface backed by a top-down DIB section
    // =========================================================================
    internal sealed class LayeredSurface : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x; public int y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE { public int cx; public int cy; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage,
                                                      out IntPtr bits, IntPtr section, uint offset);

        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT dst, ref SIZE size,
                                                       IntPtr hdcSrc, ref POINT src, uint colorKey,
                                                       ref BLENDFUNCTION blend, uint flags);

        private IntPtr _dc = IntPtr.Zero;
        private IntPtr _bitmap = IntPtr.Zero;
        private IntPtr _bits = IntPtr.Zero;

        public int Width { get; private set; }
        public int Height { get; private set; }
        public int Stride { get; private set; }

        /// <summary>
        /// Ensures the surface matches the requested size. Returns true when the
        /// surface was (re)created, i.e. its contents are now blank and the caller
        /// must repaint before pushing.
        /// </summary>
        public bool EnsureSize(int width, int height)
        {
            if (_bitmap != IntPtr.Zero && Width == width && Height == height) return false;
            Dispose();

            Width = width;
            Height = height;
            Stride = width * 4;

            IntPtr screen = GetDC(IntPtr.Zero);
            _dc = CreateCompatibleDC(screen);

            BITMAPINFOHEADER bmi = new BITMAPINFOHEADER();
            bmi.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.biWidth = width;
            bmi.biHeight = -height;   // top-down, matching the managed bitmap layout
            bmi.biPlanes = 1;
            bmi.biBitCount = 32;
            bmi.biCompression = 0;    // BI_RGB

            _bitmap = CreateDIBSection(screen, ref bmi, 0 /* DIB_RGB_COLORS */, out _bits, IntPtr.Zero, 0);
            ReleaseDC(IntPtr.Zero, screen);

            if (_bitmap == IntPtr.Zero)
            {
                Program.Log("CreateDIBSection failed");
                return true;
            }
            SelectObject(_dc, _bitmap);
            return true;
        }

        /// <summary>Copies a straight-alpha 32bpp ARGB bitmap into the surface, premultiplying as it goes.</summary>
        public void WritePremultiplied(Bitmap source)
        {
            if (_bitmap == IntPtr.Zero || _bits == IntPtr.Zero) return; // DIB creation failed

            int w = Width;
            int h = Height;
            BitmapData data = source.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly,
                                              PixelFormat.Format32bppArgb);
            try
            {
                int[] row = new int[w];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, w);
                    for (int x = 0; x < w; x++)
                    {
                        uint pixel = (uint)row[x];
                        uint a = pixel >> 24;
                        if (a == 0) { row[x] = 0; continue; }
                        if (a == 255) continue;

                        uint r = ((pixel >> 16) & 0xFF) * a / 255;
                        uint g = ((pixel >> 8) & 0xFF) * a / 255;
                        uint b = (pixel & 0xFF) * a / 255;
                        row[x] = unchecked((int)((a << 24) | (r << 16) | (g << 8) | b));
                    }
                    Marshal.Copy(row, 0, IntPtr.Add(_bits, y * Stride), w);
                }
            }
            finally
            {
                source.UnlockBits(data);
            }
        }

        public void Push(IntPtr hwnd, int x, int y, byte alpha)
        {
            if (_bitmap == IntPtr.Zero) return;

            IntPtr screen = GetDC(IntPtr.Zero);
            POINT dst = new POINT();
            dst.x = x;
            dst.y = y;
            SIZE size = new SIZE();
            size.cx = Width;
            size.cy = Height;
            POINT src = new POINT();

            BLENDFUNCTION blend = new BLENDFUNCTION();
            blend.BlendOp = 0;              // AC_SRC_OVER
            blend.BlendFlags = 0;
            blend.SourceConstantAlpha = alpha;
            blend.AlphaFormat = 1;          // AC_SRC_ALPHA

            UpdateLayeredWindow(hwnd, screen, ref dst, ref size, _dc, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
            ReleaseDC(IntPtr.Zero, screen);
        }

        public void Dispose()
        {
            if (_dc != IntPtr.Zero) { DeleteDC(_dc); _dc = IntPtr.Zero; }
            if (_bitmap != IntPtr.Zero) { DeleteObject(_bitmap); _bitmap = IntPtr.Zero; }
            _bits = IntPtr.Zero;
        }
    }

    // =========================================================================
    //  Overlay window: borderless, topmost, never activates, click-through
    // =========================================================================
    internal sealed class OverlayForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy,
                                                uint flags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int cmd);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const int SW_HIDE = 0;
        private const int SW_SHOWNOACTIVATE = 4;

        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Text = "MicMuteIndicator";
            SetStyle(ControlStyles.Opaque, true);
            Bounds = new Rectangle(0, 0, 1, 1);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000; // WS_EX_LAYERED
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW (no taskbar / Alt+Tab entry)
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT (always click-through)
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnPaintBackground(PaintEventArgs e) { /* painted via UpdateLayeredWindow */ }
        protected override void OnPaint(PaintEventArgs e) { }

        public void ShowLayer()
        {
            ShowWindow(Handle, SW_SHOWNOACTIVATE);
            ReassertTopMost();
        }

        public void HideLayer()
        {
            ShowWindow(Handle, SW_HIDE);
        }

        public void ReassertTopMost()
        {
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_MOUSEACTIVATE = 0x0021;
            const int MA_NOACTIVATE = 3;
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }
    }

    // =========================================================================
    //  Application
    // =========================================================================
    internal enum BadgeState { Hidden, Muted, Live, Offline }

    internal sealed class IndicatorApp : ApplicationContext
    {
        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT { public int X; public int Y; }

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "MicMuteIndicator";

        private readonly Config _cfg;
        private VoicemeeterRemote _vm;
        private OverlayForm _form;
        private LayeredSurface _surface;
        private NotifyIcon _tray;
        private Icon _iconMuted;
        private Icon _iconLive;
        private System.Windows.Forms.Timer _timer;

        private Graphics _measureGraphics;
        private Bitmap _measureBitmap;
        private Bitmap _paintBitmap;
        private Font _font;
        private float _fontScale = -1f;

        private bool _muted;
        private bool _connected;
        private string _paramError;
        private bool _hiddenByUser;
        private bool _preview;
        private readonly bool _forcePreview;
        private DateTime _previewUntil = DateTime.MinValue;
        private DateTime _unmuteAt = DateTime.MinValue;
        private DateTime _lastTick;
        private DateTime _lastLayoutCheck = DateTime.MinValue;
        private DateTime _lastTopMost = DateTime.MinValue;

        private float _alpha;
        private double _phase;
        private int _failures;
        private bool _layerVisible;
        private byte _pushedAlpha = 255;

        private int _x, _y, _w, _h;
        private float _dpiScale = 1f;
        private BadgeState _paintState = BadgeState.Hidden;
        private BadgeState _renderedState = BadgeState.Hidden;

        public IndicatorApp(Config cfg, bool forcePreview)
        {
            _cfg = cfg;
            _forcePreview = forcePreview;
            _vm = VoicemeeterRemote.Create();
            if (_vm != null) _vm.Login();

            _form = new OverlayForm();
            _form.Show();          // a layered window stays invisible until the first Push
            _form.HideLayer();

            _surface = new LayeredSurface();

            _iconMuted = MakeIcon(true);
            _iconLive = MakeIcon(false);
            BuildTray();

            _lastTick = DateTime.UtcNow;
            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = _cfg.PollMs;
            _timer.Tick += OnTick;
            _timer.Start();

            Program.Log("Started. StripIndex=" + _cfg.StripIndex + " Mode=" + _cfg.Mode +
                        " Anchor=" + _cfg.Anchor + " Dll=" + (_vm == null ? "MISSING" : "ok"));
        }

        // ------------------------------------------------------------------ loop
        private void OnTick(object sender, EventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            double dt = Math.Max(0.001, (now - _lastTick).TotalSeconds);
            _lastTick = now;

            PollVoiceMeeter();

            BadgeState state = DesiredState(now);
            if (state != BadgeState.Hidden) _paintState = state;

            // fade in / out
            float target = state == BadgeState.Hidden ? 0f : 1f;
            if (_alpha < target) _alpha = Math.Min(target, _alpha + (float)(dt * 6.0));
            else if (_alpha > target) _alpha = Math.Max(target, _alpha - (float)(dt * 6.0));

            if (_alpha <= 0.004f)
            {
                if (_layerVisible) { _form.HideLayer(); _layerVisible = false; }
                return;
            }

            if (!_layerVisible) { _form.ShowLayer(); _layerVisible = true; }

            bool layoutCheck = (now - _lastLayoutCheck).TotalMilliseconds > 1000;
            bool animate = _cfg.Pulse && _paintState == BadgeState.Muted;
            if (animate) _phase += dt * Math.PI * 2.0 / 1.6;

            // Re-measure/re-layout only on a state change or the 1 Hz check,
            // not on every pulse frame.
            bool resized = false;
            if (layoutCheck || _paintState != _renderedState)
            {
                _lastLayoutCheck = now;
                resized = UpdateLayout(_paintState);
            }

            // A recreated surface is blank: force a repaint so a DPI change or
            // monitor hotplug can never leave stale content on screen.
            bool needsPaint = _paintState != _renderedState || animate || resized;

            if (needsPaint) Paint(_paintState, animate);

            byte alpha = (byte)Math.Round(255 * _alpha);
            if (needsPaint || alpha != _pushedAlpha)
            {
                _surface.Push(_form.Handle, _x, _y, alpha);
                _pushedAlpha = alpha;
            }

            bool forceTopMost = (now - _lastTopMost).TotalMilliseconds > 1000;

            if (forceTopMost)
            {
                _lastTopMost = now;
                _form.ReassertTopMost();
            }

            if (_paintState != _renderedState)
            {
                _renderedState = _paintState;
                UpdateTrayIcon();
            }
        }

        private void PollVoiceMeeter()
        {
            if (_vm == null) { SetConnected(false); return; }

            if (!_vm.LoggedIn) _vm.Login();
            if (!_vm.LoggedIn) { SetConnected(false); return; }

            // VB-Audio's API only refreshes its parameter cache when this is polled,
            // so a client that just calls GetParameterFloat keeps reading stale values.
            int dirtiness = _vm.PollDirty();

            float value;
            int rc = _vm.GetParameter("Strip[" + _cfg.StripIndex + "].Mute", out value);
            if (dirtiness == -2) rc = -2;

            if (rc == 0)
            {
                _failures = 0;
                if (_paramError != null)
                {
                    _paramError = null;
                    UpdateTrayIcon();
                }
                SetConnected(true);
                bool nowMuted = value > 0.5f;
                if (nowMuted != _muted)
                {
                    _muted = nowMuted;
                    if (!nowMuted) _unmuteAt = DateTime.UtcNow;
                    Program.Log("Strip[" + _cfg.StripIndex + "].Mute -> " + (nowMuted ? "ON" : "OFF"));
                    UpdateTrayIcon();
                }
            }
            else if (rc == -2)
            {
                // No server: VoiceMeeter is not running (or its pipe is gone).
                SetConnected(false);
                _failures++;
                if (_failures % 50 == 0)
                {
                    // VoiceMeeter may have restarted: refresh the pipe.
                    _vm.Logout();
                    _vm.Login();
                }
            }
            else
            {
                // VoiceMeeter IS running but rejected the parameter (e.g. a typo'd
                // or out-of-range StripIndex). That is a configuration problem, not
                // an offline state: stay connected, log it (always, even when
                // logging is off), show it in the tray tooltip, and skip the
                // login/logout churn so the error is not retried forever.
                string message = "VoiceMeeter rejected parameter Strip[" + _cfg.StripIndex + "].Mute " +
                                 "(code " + rc + ") - check StripIndex in the config";
                if (_paramError != message)
                {
                    _paramError = message;
                    Program.LogError(message);
                    UpdateTrayIcon();
                }
            }
        }

        /// <summary>Update the connection state and refresh the tray icon when it changes.</summary>
        private void SetConnected(bool connected)
        {
            if (connected == _connected) return;
            _connected = connected;
            UpdateTrayIcon();
        }

        private BadgeState DesiredState(DateTime now)
        {
            if (_hiddenByUser) return BadgeState.Hidden;

            bool muted = _muted || _forcePreview;
            if (_preview && now < _previewUntil) muted = true;
            else _preview = false;

            if (!_connected) return _cfg.ShowWhenOffline ? BadgeState.Offline : BadgeState.Hidden;

            if (_cfg.Mode == "muted_only")
            {
                if (muted) return BadgeState.Muted;
                if ((now - _unmuteAt).TotalMilliseconds < _cfg.UnmuteFlashMs) return BadgeState.Live;
                return BadgeState.Hidden;
            }
            return muted ? BadgeState.Muted : BadgeState.Live;
        }

        // ---------------------------------------------------------------- layout
        /// <summary>Re-measures and repositions the badge. Returns whether the
        /// DIB surface was recreated (blank) and therefore needs a repaint.</summary>
        private bool UpdateLayout(BadgeState state)
        {
            Screen screen = PickScreen(_cfg.Monitor);
            _dpiScale = GetDpiScale(screen, _cfg.MatchDpi);

            BadgeStyle style = BadgeStyle.Create(_cfg, state, _dpiScale);
            if (style == null) return false;

            Size size = Measure(style);
            Rectangle area = screen.WorkingArea;
            Point origin = ComputePosition(_cfg.Anchor, area, size.Width, size.Height, _cfg.OffsetX, _cfg.OffsetY);

            _x = origin.X;
            _y = origin.Y;
            _w = size.Width;
            _h = size.Height;

            bool resized = _surface.EnsureSize(_w, _h);

            Rectangle bounds = new Rectangle(_x, _y, _w, _h);
            if (_form.Bounds != bounds) _form.Bounds = bounds;
            return resized;
        }

        private static float GetDpiScale(Screen screen, bool matchDpi)
        {
            if (!matchDpi) return 1f;
            try
            {
                POINT pt = new POINT();
                pt.X = screen.Bounds.Left + screen.Bounds.Width / 2;
                pt.Y = screen.Bounds.Top + screen.Bounds.Height / 2;
                uint dx, dy;
                IntPtr monitor = MonitorFromPoint(pt, 2 /* MONITOR_DEFAULTTONEAREST */);
                if (monitor != IntPtr.Zero &&
                    GetDpiForMonitor(monitor, 0 /* MDT_EFFECTIVE_DPI */, out dx, out dy) == 0 && dx > 0)
                    return dx / 96f;
            }
            catch (Exception) { }
            return 1f;
        }

        private static Screen PickScreen(string spec)
        {
            Screen[] all = Screen.AllScreens;
            if (!string.IsNullOrEmpty(spec))
            {
                string s = spec.Trim().ToLowerInvariant();
                if (s != "primary")
                {
                    int index;
                    if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out index)
                        && index >= 0 && index < all.Length)
                        return all[index];
                }
            }
            return Screen.PrimaryScreen;
        }

        private static Point ComputePosition(string anchor, Rectangle area, int w, int h, int ox, int oy)
        {
            string a = string.IsNullOrEmpty(anchor) ? "top-center" : anchor.Trim().ToLowerInvariant();

            int x;
            if (a.Contains("left")) x = area.Left;
            else if (a.Contains("right")) x = area.Right - w;
            else x = area.Left + (area.Width - w) / 2;

            int y;
            if (a.Contains("top")) y = area.Top;
            else if (a.Contains("bottom")) y = area.Bottom - h;
            else y = area.Top + (area.Height - h) / 2;

            return new Point(x + ox, y + oy);
        }

        // ---------------------------------------------------------------- drawing
        private Graphics MeasureGraphics
        {
            get
            {
                if (_measureGraphics == null)
                {
                    _measureBitmap = new Bitmap(1, 1);
                    _measureGraphics = Graphics.FromImage(_measureBitmap);
                    _measureGraphics.TextRenderingHint = TextRenderingHint.AntiAlias;
                }
                return _measureGraphics;
            }
        }

        private Font GetFont(float scale)
        {
            if (_font == null || Math.Abs(_fontScale - scale) > 0.0001f)
            {
                if (_font != null) _font.Dispose();
                _font = new Font("Segoe UI", 12.5f * scale, FontStyle.Bold, GraphicsUnit.Point);
                _fontScale = scale;
            }
            return _font;
        }

        private sealed class BadgeStyle
        {
            public float Scale;
            public string Text;
            public float IconSize;
            public float PadX;
            public float PadY;
            public float Gap;
            public Color Background;
            public Color Border;
            public Color Icon;
            public Color TextColor;
            public bool ShowSlash;

            public static BadgeStyle Create(Config cfg, BadgeState state, float dpiScale)
            {
                if (state == BadgeState.Hidden) return null;

                BadgeStyle s = new BadgeStyle();
                s.Scale = cfg.Scale * dpiScale;
                s.Gap = 8f * s.Scale;
                s.PadX = 15f * s.Scale;
                s.PadY = 8f * s.Scale;
                s.IconSize = 19f * s.Scale;

                if (state == BadgeState.Muted)
                {
                    s.Text = cfg.MutedText;
                    s.Background = Color.FromArgb(238, 205, 38, 46);
                    s.Border = Color.FromArgb(170, 255, 120, 120);
                    s.Icon = Color.FromArgb(255, 255, 255);
                    s.TextColor = Color.FromArgb(255, 255, 255);
                    s.ShowSlash = true;
                }
                else if (state == BadgeState.Offline)
                {
                    s.Text = cfg.OfflineText;
                    s.Background = Color.FromArgb(210, 40, 40, 44);
                    s.Border = Color.FromArgb(90, 255, 255, 255);
                    s.Icon = Color.FromArgb(200, 150, 150, 158);
                    s.TextColor = Color.FromArgb(230, 190, 190, 196);
                    s.ShowSlash = false;
                }
                else
                {
                    s.Text = cfg.LiveText;
                    s.Background = Color.FromArgb(190, 18, 18, 20);
                    s.Border = Color.FromArgb(80, 255, 255, 255);
                    s.Icon = Color.FromArgb(240, 120, 220, 132);
                    s.TextColor = Color.FromArgb(240, 232, 232, 236);
                    s.ShowSlash = false;
                }
                return s;
            }
        }

        private static StringFormat TypographicFormat()
        {
            StringFormat fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
            fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            return fmt;
        }

        private Size _measuredSize;
        private string _measureKey;

        private Size Measure(BadgeStyle style)
        {
            // Badge dimensions only depend on the caption and the scale, so cache the
            // measurement and skip GDI+ measuring while the pulse animation redraws.
            string key = style.Text + "\u0001" + style.Scale.ToString("R", CultureInfo.InvariantCulture);
            if (key == _measureKey) return _measuredSize;

            Size size;
            if (string.IsNullOrEmpty(style.Text))
            {
                // No caption: a round badge just big enough for the icon.
                int side = (int)Math.Ceiling(style.PadY * 2f + style.IconSize);
                size = new Size(Math.Max(8, side), Math.Max(8, side));
            }
            else
            {
                using (StringFormat fmt = TypographicFormat())
                {
                    SizeF text = MeasureGraphics.MeasureString(style.Text, GetFont(style.Scale), 4096, fmt);
                    float contentHeight = Math.Max(style.IconSize, text.Height);
                    int w = (int)Math.Ceiling(style.PadX * 2f + style.IconSize + style.Gap + text.Width);
                    int h = (int)Math.Ceiling(style.PadY * 2f + contentHeight);
                    size = new Size(Math.Max(8, w), Math.Max(8, h));
                }
            }

            _measureKey = key;
            _measuredSize = size;
            return size;
        }

        private void Paint(BadgeState state, bool animate)
        {
            BadgeStyle style = BadgeStyle.Create(_cfg, state, _dpiScale);
            if (style == null || _w <= 0 || _h <= 0) return;

            double pulse = animate ? (0.5 + 0.5 * Math.Sin(_phase)) : 0.0;

            // Reuse one bitmap across frames; only reallocate when the badge size changes.
            if (_paintBitmap == null || _paintBitmap.Width != _w || _paintBitmap.Height != _h)
            {
                if (_paintBitmap != null) _paintBitmap.Dispose();
                _paintBitmap = new Bitmap(_w, _h, PixelFormat.Format32bppArgb);
            }

            using (Graphics g = Graphics.FromImage(_paintBitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.Clear(Color.Transparent);

                RectangleF pill = new RectangleF(0.5f, 0.5f, _w - 1f, _h - 1f);
                using (GraphicsPath path = RoundedRect(pill, pill.Height / 2f))
                {
                    Color background = style.Background;
                    if (animate)
                    {
                        int boost = (int)Math.Round(17 * pulse);
                        int lift = (int)Math.Round(10 * pulse);
                        background = Color.FromArgb(
                            Math.Min(255, background.A + boost),
                            Math.Min(255, background.R + lift),
                            Math.Min(255, background.G + lift),
                            Math.Min(255, background.B + lift));
                    }

                    using (SolidBrush brush = new SolidBrush(background))
                        g.FillPath(brush, path);

                    if (animate)
                    {
                        int glowAlpha = (int)Math.Round(45 + 55 * pulse);
                        using (Pen glow = new Pen(Color.FromArgb(glowAlpha, 255, 90, 90), 2.2f * style.Scale))
                        {
                            RectangleF outer = RectangleF.Inflate(pill, 1.6f * style.Scale, 1.6f * style.Scale);
                            using (GraphicsPath glowPath = RoundedRect(outer, outer.Height / 2f))
                                g.DrawPath(glow, glowPath);
                        }
                    }

                    using (Pen border = new Pen(style.Border, Math.Max(1f, style.Scale)))
                        g.DrawPath(border, path);
                }

                bool hasText = !string.IsNullOrEmpty(style.Text);
                float iconLeft = hasText ? style.PadX : (_w - style.IconSize) / 2f;
                float iconTop = (_h - style.IconSize) / 2f;
                DrawMicIcon(g, new RectangleF(iconLeft, iconTop, style.IconSize, style.IconSize),
                            style.Icon, style.ShowSlash);

                if (hasText)
                {
                    using (StringFormat fmt = TypographicFormat())
                    {
                        Font font = GetFont(style.Scale);
                        SizeF text = g.MeasureString(style.Text, font, 4096, fmt);
                        float textX = iconLeft + style.IconSize + style.Gap;
                        float textY = (_h - text.Height) / 2f + text.Height * 0.055f;
                        using (SolidBrush brush = new SolidBrush(style.TextColor))
                            g.DrawString(style.Text, font, brush, textX, textY, fmt);
                    }
                }
            }

            _surface.EnsureSize(_w, _h);
            _surface.WritePremultiplied(_paintBitmap);
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float maxRadius = (Math.Min(r.Width, r.Height) - 2f) / 2f;
            if (radius > maxRadius) radius = maxRadius;
            float d = radius * 2f;
            if (d < 2f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.Left, r.Top, d, d, 180f, 90f);
            path.AddArc(r.Right - d, r.Top, d, d, 270f, 90f);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        private static void DrawMicIcon(Graphics g, RectangleF box, Color color, bool slash)
        {
            float s = box.Width;
            float cx = box.Left + s / 2f;
            float penWidth = Math.Max(1.4f, s * 0.085f);

            // capsule body
            float bodyW = s * 0.36f;
            float bodyH = s * 0.50f;
            using (GraphicsPath body = new GraphicsPath())
            {
                RectangleF bodyRect = new RectangleF(cx - bodyW / 2f, box.Top + s * 0.04f, bodyW, bodyH);
                body.AddArc(bodyRect.Left, bodyRect.Top, bodyW, bodyW, 180f, 180f);
                body.AddArc(bodyRect.Left, bodyRect.Bottom - bodyW, bodyW, bodyW, 0f, 180f);
                body.CloseFigure();
                using (SolidBrush fill = new SolidBrush(color))
                    g.FillPath(fill, body);
            }

            using (Pen pen = new Pen(color, penWidth))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                RectangleF cradle = new RectangleF(cx - s * 0.30f, box.Top + s * 0.20f, s * 0.60f, s * 0.56f);
                g.DrawArc(pen, cradle, 0f, 180f);

                g.DrawLine(pen, cx, box.Top + s * 0.76f, cx, box.Top + s * 0.92f);
                g.DrawLine(pen, cx - s * 0.20f, box.Top + s * 0.92f, cx + s * 0.20f, box.Top + s * 0.92f);
            }

            if (slash)
            {
                using (Pen strike = new Pen(Color.FromArgb(color.A, 255, 255, 255), penWidth * 1.2f))
                {
                    strike.StartCap = LineCap.Round;
                    strike.EndCap = LineCap.Round;
                    g.DrawLine(strike, box.Left + s * 0.16f, box.Top + s * 0.12f,
                                       box.Left + s * 0.84f, box.Top + s * 0.90f);
                }
            }
        }

        // ------------------------------------------------------------------ tray
        private void BuildTray()
        {
            _tray = new NotifyIcon();
            _tray.Icon = _iconLive;
            _tray.Text = "MicMuteIndicator";
            _tray.Visible = true;
            _tray.ContextMenuStrip = BuildMenu();
            _tray.DoubleClick += delegate
            {
                _hiddenByUser = !_hiddenByUser;
                RefreshMenu();
            };
        }

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;

            ToolStripMenuItem show = new ToolStripMenuItem("Show indicator", null, delegate
            {
                _hiddenByUser = !_hiddenByUser;
                RefreshMenu();
            });
            show.Checked = !_hiddenByUser;
            menu.Items.Add(show);

            ToolStripMenuItem mode = new ToolStripMenuItem("Display mode");
            mode.DropDownItems.Add(Radio("Always on screen", _cfg.Mode == "always", delegate
            {
                _cfg.Mode = "always";
                ApplySettings();
            }));
            mode.DropDownItems.Add(Radio("Only while muted", _cfg.Mode == "muted_only", delegate
            {
                _cfg.Mode = "muted_only";
                ApplySettings();
            }));
            menu.Items.Add(mode);

            ToolStripMenuItem position = new ToolStripMenuItem("Position");
            string[] anchors = { "top-left", "top-center", "top-right",
                                 "middle-left", "center", "middle-right",
                                 "bottom-left", "bottom-center", "bottom-right" };
            foreach (string anchor in anchors)
            {
                string captured = anchor;
                position.DropDownItems.Add(Radio(anchor, _cfg.Anchor == anchor, delegate
                {
                    _cfg.Anchor = captured;
                    ApplySettings();
                }));
            }
            menu.Items.Add(position);

            ToolStripMenuItem size = new ToolStripMenuItem("Size");
            float[] scales = { 0.75f, 1.0f, 1.25f, 1.5f, 2.0f };
            foreach (float value in scales)
            {
                float captured = value;
                string label = value.ToString("0.##", CultureInfo.InvariantCulture) + "x";
                size.DropDownItems.Add(Radio(label, Math.Abs(_cfg.Scale - value) < 0.001f, delegate
                {
                    _cfg.Scale = captured;
                    ApplySettings();
                }));
            }
            menu.Items.Add(size);

            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add(new ToolStripMenuItem("Preview muted look (3 s)", null, delegate
            {
                _preview = true;
                _previewUntil = DateTime.UtcNow.AddSeconds(3);
                _hiddenByUser = false;
                RefreshMenu();
            }));

            ToolStripMenuItem startup = new ToolStripMenuItem("Start with Windows", null, delegate
            {
                try { SetStartup(!IsStartupEnabled()); }
                catch (Exception ex) { Program.Log("Startup toggle failed: " + ex.Message); }
                RefreshMenu();
            });
            startup.Checked = IsStartupEnabled();
            menu.Items.Add(startup);

            ToolStripMenuItem logging = new ToolStripMenuItem("Write log file", null, delegate
            {
                _cfg.LogToFile = !_cfg.LogToFile;
                Program.LogEnabled = _cfg.LogToFile;
                Program.Log(_cfg.LogToFile ? "Logging enabled." : "Logging disabled.");
                _cfg.Save();
                RefreshMenu();
            });
            logging.Checked = _cfg.LogToFile;
            menu.Items.Add(logging);

            menu.Items.Add(new ToolStripMenuItem("Open config file", null, delegate { OpenConfig(); }));

            menu.Items.Add(new ToolStripMenuItem("Reload config", null, delegate
            {
                _cfg.Load();
                ApplySettings();
            }));

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Exit", null, delegate { ExitThread(); }));

            return menu;
        }

        private static ToolStripMenuItem Radio(string text, bool isChecked, EventHandler handler)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text, null, handler);
            item.Checked = isChecked;
            return item;
        }

        private void RefreshMenu()
        {
            if (_tray == null) return;
            ContextMenuStrip old = _tray.ContextMenuStrip;
            _tray.ContextMenuStrip = BuildMenu();
            if (old != null) old.Dispose();
        }

        private void ApplySettings()
        {
            _cfg.Save();
            _timer.Interval = _cfg.PollMs;
            _paintState = BadgeState.Hidden;
            _renderedState = BadgeState.Hidden;
            _lastLayoutCheck = DateTime.MinValue;
            RefreshMenu();
        }

        private void OpenConfig()
        {
            try { System.Diagnostics.Process.Start("notepad.exe", "\"" + _cfg.FilePath + "\""); }
            catch (Exception ex) { Program.Log("Open config failed: " + ex.Message); }
        }

        private static bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue(RunValue) != null;
            }
            catch (Exception) { return false; }
        }

        private static void SetStartup(bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (key == null) return;
                if (enabled) key.SetValue(RunValue, "\"" + Application.ExecutablePath + "\"");
                else key.DeleteValue(RunValue, false);
            }
        }

        private static Icon MakeIcon(bool muted)
        {
            IntPtr handle = IntPtr.Zero;
            try
            {
                using (Bitmap bmp = new Bitmap(32, 32))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.Clear(Color.Transparent);
                        Color background = muted ? Color.FromArgb(232, 205, 38, 46)
                                                 : Color.FromArgb(232, 32, 32, 36);
                        using (SolidBrush bg = new SolidBrush(background))
                            g.FillEllipse(bg, 1, 1, 30, 30);
                        DrawMicIcon(g, new RectangleF(8, 7, 16, 18), Color.White, muted);
                    }

                    handle = bmp.GetHicon();
                    return (Icon)Icon.FromHandle(handle).Clone();
                }
            }
            finally
            {
                if (handle != IntPtr.Zero) DestroyIcon(handle);
            }
        }

        private void UpdateTrayIcon()
        {
            if (_tray == null) return;
            try
            {
                _tray.Icon = (_muted || !_connected || _paramError != null) ? _iconMuted : _iconLive;
                _tray.Text = _paramError != null
                    ? "MicMuteIndicator: " + _paramError
                    : !_connected
                        ? "MicMuteIndicator (VoiceMeeter not running)"
                        : (_muted ? "Microphone is MUTED" : "Microphone is live");
            }
            catch (Exception) { }
        }

        protected override void ExitThreadCore()
        {
            try
            {
                if (_timer != null) { _timer.Stop(); _timer.Dispose(); }
                if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
                if (_surface != null) _surface.Dispose();
                if (_vm != null) _vm.Logout();
                if (_form != null) { _form.HideLayer(); _form.Dispose(); }
                if (_paintBitmap != null) { _paintBitmap.Dispose(); _paintBitmap = null; }
                if (_font != null) { _font.Dispose(); _font = null; }
                if (_measureGraphics != null) { _measureGraphics.Dispose(); _measureGraphics = null; }
                if (_measureBitmap != null) { _measureBitmap.Dispose(); _measureBitmap = null; }
                if (_iconMuted != null) _iconMuted.Dispose();
                if (_iconLive != null) _iconLive.Dispose();
                Program.Log("Stopped.");
            }
            catch (Exception ex) { Program.Log("Shutdown: " + ex.Message); }
            base.ExitThreadCore();
        }
    }
}
