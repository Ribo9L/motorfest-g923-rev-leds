// Reads The Crew Motorfest's on-screen rev gauge (yellow fill arc) and turns it into a
// 0..1+ fraction of the redline. Screen capture only (GDI BitBlt of a small region);
// never touches the game process, its memory or its files.
//
// Gauge geometry (measured 2026-12-12 on two cars, F1 0-20k and Porsche 0-10k):
//   0 rpm cap at -136 deg, red zone starts at +67.5 deg, scale ends at +135 deg
//   (0 deg = straight up, clockwise positive). Redline is always 75% of the scale.
//   The HUD is laid out in a centered 16:9 frame (equal ~5% margins inside that frame on a
//   21:9 screen). Gauge position as fractions of that frame's height, measured on 3440x1440:
//   cx = 0.19573 Hf from the frame's left edge, cy = 0.80299 Hf from its top, r = 0.14258 Hf.
//   The frame is placed inside the game window's client area, so windowed mode and
//   secondary monitors work too.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace G923LedPlugin
{
    public sealed class GaugeConfig
    {
        public double HudAspect = 16.0 / 9.0; // HUD frame aspect, centered in the game window
        public double GaugeX = 0.19573;    // fraction of HUD-frame HEIGHT, from the frame's left edge
        public double GaugeY = 0.80299;    // fraction of HUD-frame height, from the frame's top
        public double GaugeRadius = 0.14258; // fraction of HUD-frame height
        public double StartAngle = -136.0;
        public double RedlineAngle = 67.5;
        public double EndAngle = 135.0;
        public int CaptureHz = 30;
        public bool Debug = false;         // log values + save a capture PNG now and then

        public const int MinCaptureHz = 5, MaxCaptureHz = 60;

        /// <summary>True if a settings file was found (false: built-in defaults).</summary>
        public bool FromFile;
        /// <summary>Settings that were ignored or corrected while loading, to show in the log.</summary>
        public readonly List<string> Warnings = new List<string>();

        public static GaugeConfig Load(string path)
        {
            var c = new GaugeConfig();
            try
            {
                if (!File.Exists(path)) return c;
                c.FromFile = true;
                int lineNo = 0;
                foreach (var raw in File.ReadAllLines(path))
                {
                    lineNo++;
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) { c.Warnings.Add("line " + lineNo + " ignored, it is not 'Name = value': " + line); continue; }
                    string name = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1);
                    int cmt = v.IndexOfAny(new[] { '#', ';' });   // inline comment
                    if (cmt >= 0) v = v.Substring(0, cmt);
                    v = v.Trim();
                    string at = "line " + lineNo + ", " + name + " = " + v + ": ";
                    double d;
                    // accept both 0.5 and 0,5 (many locales type a decimal comma)
                    bool isNum = double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                                 && !double.IsNaN(d);
                    switch (name.ToLowerInvariant())
                    {
                        case "hudaspect": c.SetNumber(ref c.HudAspect, isNum, d, at); break;
                        case "gaugex": c.SetNumber(ref c.GaugeX, isNum, d, at); break;
                        case "gaugey": c.SetNumber(ref c.GaugeY, isNum, d, at); break;
                        case "gaugeradius": c.SetNumber(ref c.GaugeRadius, isNum, d, at); break;
                        case "startangle": c.SetNumber(ref c.StartAngle, isNum, d, at); break;
                        case "redlineangle": c.SetNumber(ref c.RedlineAngle, isNum, d, at); break;
                        case "endangle": c.SetNumber(ref c.EndAngle, isNum, d, at); break;
                        case "capturehz":
                            if (!isNum) { c.Warnings.Add(at + "not a number, using " + c.CaptureHz); break; }
                            int hz = (int)Math.Round(Math.Max(MinCaptureHz, Math.Min(MaxCaptureHz, d)));
                            if (hz != d) c.Warnings.Add(at + "must be a whole number from " + MinCaptureHz + " to " + MaxCaptureHz + ", using " + hz);
                            c.CaptureHz = hz;
                            break;
                        case "debug":
                            switch (v.ToLowerInvariant())
                            {
                                case "1": case "true": case "yes": case "on": c.Debug = true; break;
                                case "0": case "false": case "no": case "off": c.Debug = false; break;
                                default: c.Warnings.Add(at + "use 1 (on) or 0 (off), keeping " + (c.Debug ? "1" : "0")); break;
                            }
                            break;
                        default:
                            c.Warnings.Add(at + "unknown setting, ignored");
                            break;
                    }
                }
            }
            catch (Exception ex) { c.Warnings.Add("could not read the settings file (" + ex.Message + "), using the defaults for the rest"); }
            c.Sanitize();
            return c;
        }

        void SetNumber(ref double field, bool isNum, double d, string at)
        {
            if (isNum) field = d;
            else Warnings.Add(at + "not a number, using " + Num(field));
        }

        /// <summary>
        /// Replaces values that cannot work (out of range, NaN, angles that don't fit together) with
        /// the defaults, and notes each change in Warnings.
        /// </summary>
        public void Sanitize()
        {
            var def = new GaugeConfig();
            HudAspect = InRange("HudAspect", HudAspect, 1.0, 4.0, def.HudAspect);
            GaugeX = InRange("GaugeX", GaugeX, 0.0, 4.0, def.GaugeX);
            GaugeY = InRange("GaugeY", GaugeY, 0.0, 1.0, def.GaugeY);
            GaugeRadius = InRange("GaugeRadius", GaugeRadius, 0.02, 0.5, def.GaugeRadius);
            // At most one turn either way. Also keeps the gauge-reading loops short: with huge
            // values, adding a fraction of a degree no longer changes the angle and they never end.
            StartAngle = InRange("StartAngle", StartAngle, -360.0, 360.0, def.StartAngle);
            RedlineAngle = InRange("RedlineAngle", RedlineAngle, -360.0, 360.0, def.RedlineAngle);
            EndAngle = InRange("EndAngle", EndAngle, -360.0, 360.0, def.EndAngle);
            if (AnglesFit(StartAngle, RedlineAngle, EndAngle)) return;

            string problem = "StartAngle " + Num(StartAngle) + ", RedlineAngle " + Num(RedlineAngle) + ", EndAngle " + Num(EndAngle)
                + " don't fit together (RedlineAngle must be at least 10 more than StartAngle, EndAngle at least 35 more than"
                + " RedlineAngle, and at most 360 more than StartAngle)";
            // If putting back one default makes them fit, the other two are fine: keep them.
            bool s = AnglesFit(def.StartAngle, RedlineAngle, EndAngle);
            bool r = AnglesFit(StartAngle, def.RedlineAngle, EndAngle);
            bool e = AnglesFit(StartAngle, RedlineAngle, def.EndAngle);
            if ((s ? 1 : 0) + (r ? 1 : 0) + (e ? 1 : 0) == 1)
            {
                if (s) { StartAngle = def.StartAngle; Warnings.Add(problem + ", using the default StartAngle " + Num(StartAngle)); }
                else if (r) { RedlineAngle = def.RedlineAngle; Warnings.Add(problem + ", using the default RedlineAngle " + Num(RedlineAngle)); }
                else { EndAngle = def.EndAngle; Warnings.Add(problem + ", using the default EndAngle " + Num(EndAngle)); }
            }
            else
            {
                StartAngle = def.StartAngle; RedlineAngle = def.RedlineAngle; EndAngle = def.EndAngle;
                Warnings.Add(problem + ", using the default angles");
            }
        }

        static bool AnglesFit(double start, double redline, double end)
        {
            return redline - start >= 10.0 && end - redline >= 35.0 && end - start <= 360.0;
        }

        double InRange(string name, double v, double lo, double hi, double def)
        {
            if (v >= lo && v <= hi) return v;   // false for NaN too
            Warnings.Add(name + " " + Num(v) + " is outside " + Num(lo) + " to " + Num(hi) + ", using the default " + Num(def));
            return def;
        }

        static string Num(double v) { return v.ToString("G6", CultureInfo.InvariantCulture); }

        /// <summary>The settings in use, for the log.</summary>
        public string Describe()
        {
            return "HudAspect " + Num(HudAspect) + ", GaugeX " + Num(GaugeX) + ", GaugeY " + Num(GaugeY)
                + ", GaugeRadius " + Num(GaugeRadius) + ", StartAngle " + Num(StartAngle) + ", RedlineAngle " + Num(RedlineAngle)
                + ", EndAngle " + Num(EndAngle) + ", CaptureHz " + CaptureHz + ", Debug " + (Debug ? "1" : "0");
        }

        /// <summary>Gauge center and radius in pixels inside a game picture of w x h.</summary>
        public void Geometry(int w, int h, out double cx, out double cy, out double r)
        {
            double fw, fh, fx, fy;
            if ((double)w / h >= HudAspect) { fh = h; fw = h * HudAspect; fx = (w - fw) / 2.0; fy = 0; }
            else { fw = w; fh = w / HudAspect; fx = 0; fy = (h - fh) / 2.0; } // narrower than 16:9 (e.g. 16:10): assume letterboxed frame
            cx = fx + GaugeX * fh;
            cy = fy + GaugeY * fh;
            r = GaugeRadius * fh;
        }
    }

    /// <summary>Which screen rectangle to capture, and where the gauge is inside it.</summary>
    public struct CapturePlan
    {
        public bool Valid;
        public int X, Y, W, H;       // capture rectangle in virtual-screen pixels
        public double Cx, Cy, R;     // gauge center (relative to X,Y) and radius

        /// <param name="clientX">Screen position of the game window's client area (may be negative on a monitor left of / above the primary one).</param>
        /// <param name="vx">Virtual screen (all monitors) left, top, width, height.</param>
        public static CapturePlan Create(GaugeConfig cfg, int clientX, int clientY, int clientW, int clientH,
            int vx, int vy, int vw, int vh)
        {
            var p = new CapturePlan();
            if (clientW < 480 || clientH < 270) return p;        // minimized, splash screen, dialog...
            double cx, cy, r;
            cfg.Geometry(clientW, clientH, out cx, out cy, out r);
            if (r < 30) return p;
            double scx = clientX + cx, scy = clientY + cy;
            int half = (int)Math.Ceiling(r * 1.12);
            int x0 = Math.Max(vx, (int)Math.Floor(scx - half)), y0 = Math.Max(vy, (int)Math.Floor(scy - half));
            int x1 = Math.Min(vx + vw, (int)Math.Ceiling(scx + half)), y1 = Math.Min(vy + vh, (int)Math.Ceiling(scy + half));
            if (x1 - x0 < half || y1 - y0 < half) return p;      // gauge (mostly) off-screen
            p.Valid = true;
            p.X = x0; p.Y = y0; p.W = x1 - x0; p.H = y1 - y0;
            p.Cx = scx - x0; p.Cy = scy - y0; p.R = r;
            return p;
        }
    }

    public struct GaugeResult
    {
        public bool Visible;      // gauge found on screen (0-cap present and red zone present)
        public double FillAngle;  // angle where the yellow fill ends
        public double Pct;        // 0 at 0 rpm, 1.0 at start of red zone
        public bool CapFound;
        public int RedHits, RedSamples;
    }

    public static class GaugeAnalyzer
    {
        static bool IsYellow(int r, int g, int b) { return r > 185 && g > 140 && b < 130 && r - b > 90; }
        static bool IsRed(int r, int g, int b) { return r > 165 && g < 95 && b < 105 && r - g > 100; }

        /// <summary>
        /// Analyze a 32bpp BGRA (or 24bpp BGR with bpp=3) pixel buffer. cx, cy, radius are in
        /// buffer pixel coordinates.
        /// </summary>
        public static GaugeResult Analyze(byte[] px, int stride, int bpp, int width, int height,
            double cx, double cy, double radius, GaugeConfig cfg)
        {
            var res = new GaugeResult();
            double rIn = radius * 0.91, rOut = radius * 1.08;     // fill band (wide: tolerates ~3% misalignment)
            double rRedIn = radius * 0.91, rRedOut = radius * 1.05; // red-zone line band
            double rStep = Math.Max(0.75, radius / 160.0);

            // 1) red zone present? (sample well inside the red zone)
            int redHits = 0, redSamples = 0;
            for (double a = cfg.RedlineAngle + 25; a <= cfg.EndAngle - 5; a += 1.0)
            {
                redSamples++;
                if (AnyOnRay(px, stride, bpp, width, height, cx, cy, a, rRedIn, rRedOut, rStep, false)) redHits++;
            }
            res.RedHits = redHits; res.RedSamples = redSamples;

            // 2) walk the fill from the 0-cap
            double step = 0.5;
            double lastFill = double.NaN;
            bool capFound = false;
            for (double a = cfg.StartAngle - 2.5; a <= cfg.EndAngle; a += step)
            {
                bool y = AnyOnRay(px, stride, bpp, width, height, cx, cy, a, rIn, rOut, rStep, true);
                if (a <= cfg.StartAngle + 3.0)
                {
                    if (y) { capFound = true; lastFill = a; }
                    continue;
                }
                if (!capFound) break;
                if (y) lastFill = a;
                else if (a - lastFill > 4.0) break; // gap too big -> end of fill
            }
            res.CapFound = capFound;
            bool redOk = redSamples > 0 && redHits * 2 >= redSamples;
            res.FillAngle = capFound ? lastFill : double.NaN;
            // fill far into the red zone may cover the red line, so accept that as visible too
            res.Visible = capFound && (redOk || res.FillAngle > cfg.RedlineAngle + 20);
            if (res.Visible)
            {
                res.Pct = (Math.Max(res.FillAngle, cfg.StartAngle) - cfg.StartAngle) / (cfg.RedlineAngle - cfg.StartAngle);
                if (res.Pct < 0) res.Pct = 0;
            }
            return res;
        }

        static bool AnyOnRay(byte[] px, int stride, int bpp, int w, int h, double cx, double cy,
            double angleDeg, double r0, double r1, double rStep, bool yellow)
        {
            double rad = angleDeg * Math.PI / 180.0;
            double sx = Math.Sin(rad), sy = -Math.Cos(rad);
            for (double r = r0; r <= r1; r += rStep)
            {
                int x = (int)Math.Round(cx + r * sx), y = (int)Math.Round(cy + r * sy);
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                int i = y * stride + x * bpp;
                int b = px[i], g = px[i + 1], rr = px[i + 2];
                if (yellow ? IsYellow(rr, g, b) : IsRed(rr, g, b)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Background thread: while TheCrewMotorfest is the foreground window, captures the gauge
    /// region of that window and publishes the latest GaugeResult.
    /// </summary>
    public sealed class MotorfestGaugeReader : IDisposable
    {
        public const string ProcessName = "TheCrewMotorfest";
        const int FreshMs = 400;        // a reading older than this is ignored
        const int IdlePollMs = 250;     // how often to look for the game while it is not in front

        readonly GaugeConfig _cfg;
        readonly string _debugDir;
        readonly Action<string> _log;
        readonly Stopwatch _clock = Stopwatch.StartNew(); // monotonic: immune to system clock changes
        Thread _thread;
        volatile bool _running;

        readonly object _lock = new object();
        GaugeResult _last;
        long _lastMs = long.MinValue / 2;
        bool _motorfestActive;

        int[] _pids = new int[0];
        long _pidsRefreshedMs = long.MinValue / 2;
        long _lastLogMs = long.MinValue / 2, _lastSnapMs = long.MinValue / 2, _lastErrMs = long.MinValue / 2;

        public MotorfestGaugeReader(GaugeConfig cfg, string debugDir, Action<string> log)
        {
            _cfg = cfg; _debugDir = debugDir; _log = log;
        }

        public void Start()
        {
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "MotorfestGaugeReader" };
            _thread.Start();
        }

        public void Dispose()
        {
            _running = false;
            try { if (_thread != null) _thread.Join(1000); } catch { }
            _thread = null;
        }

        /// <summary>Latest fraction of redline if the gauge is visible and the value is fresh.</summary>
        public bool TryGetPct(out double pct)
        {
            lock (_lock)
            {
                pct = 0;
                if (!_motorfestActive || !Fresh() || !_last.Visible) return false;
                pct = _last.Pct;
                return true;
            }
        }

        bool Fresh() { return _clock.ElapsedMilliseconds - _lastMs < FreshMs; }

        /// <summary>Makes the calling thread work in physical pixels whatever the display scaling is.</summary>
        public static void UsePhysicalPixels()
        {
            // per-monitor v2 (Windows 10 1703+), else per-monitor v1; older Windows: keep the process setting
            try { if (SetThreadDpiAwarenessContext(new IntPtr(-4)) == IntPtr.Zero) SetThreadDpiAwarenessContext(new IntPtr(-3)); } catch { }
        }

        /// <summary>
        /// Captures the gauge area of one window and analyzes it. Returns false when there was
        /// nothing to capture (window too small, gauge off-screen, capture failed); res is then
        /// "not visible". Only asks the window manager where the window is: no process access.
        /// </summary>
        public static bool ReadWindow(IntPtr hwnd, GaugeConfig cfg, ref byte[] buf, out CapturePlan plan, out GaugeResult res,
            out int clientW, out int clientH, out int clientX, out int clientY)
        {
            plan = new CapturePlan(); res = new GaugeResult();
            clientW = clientH = clientX = clientY = 0;
            RECT rc; var origin = new POINT();
            if (!GetClientRect(hwnd, out rc) || !ClientToScreen(hwnd, ref origin)) return false;
            clientW = rc.Right - rc.Left; clientH = rc.Bottom - rc.Top; clientX = origin.X; clientY = origin.Y;
            // SM_XVIRTUALSCREEN.. : bounds of all monitors together
            plan = CapturePlan.Create(cfg, clientX, clientY, clientW, clientH,
                GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
            if (!plan.Valid) return false;
            int need = plan.W * plan.H * 4;
            if (buf == null || buf.Length != need) buf = new byte[need];
            if (!CaptureRegion(plan.X, plan.Y, plan.W, plan.H, buf)) return false;
            res = GaugeAnalyzer.Analyze(buf, plan.W * 4, 4, plan.W, plan.H, plan.Cx, plan.Cy, plan.R, cfg);
            return true;
        }

        void Loop()
        {
            UsePhysicalPixels();
            int periodMs = 1000 / Math.Max(GaugeConfig.MinCaptureHz, Math.Min(GaugeConfig.MaxCaptureHz, _cfg.CaptureHz));
            byte[] buf = null;
            while (_running)
            {
                long t0 = _clock.ElapsedMilliseconds;
                bool active = false;
                try
                {
                    IntPtr hwnd;
                    active = IsMotorfestForeground(out hwnd);
                    if (active)
                    {
                        GaugeResult res; CapturePlan plan;
                        int cw, ch, cx, cy;
                        bool captured = ReadWindow(hwnd, _cfg, ref buf, out plan, out res, out cw, out ch, out cx, out cy);
                        // Publish even when nothing could be captured, so the LEDs never show a stale value.
                        lock (_lock) { _last = res; _lastMs = _clock.ElapsedMilliseconds; _motorfestActive = true; }
                        if (_cfg.Debug) DebugOut(res, captured ? buf : null, plan, cw, ch, cx, cy);
                    }
                    else
                    {
                        lock (_lock) { _motorfestActive = false; _last = new GaugeResult(); }
                    }
                }
                catch (Exception ex)
                {
                    long now = _clock.ElapsedMilliseconds;
                    if (now - _lastErrMs > 5000) { _lastErrMs = now; _log("[Motorfest] capture error: " + ex.Message); }
                }
                long elapsed = _clock.ElapsedMilliseconds - t0;
                int sleep = active ? (int)Math.Max(1, Math.Min(periodMs, periodMs - elapsed)) : IdlePollMs;
                Thread.Sleep(sleep);
            }
        }

        void DebugOut(GaugeResult res, byte[] buf, CapturePlan plan, int clientW, int clientH, int clientX, int clientY)
        {
            long now = _clock.ElapsedMilliseconds;
            if (now - _lastLogMs >= 2000)
            {
                _lastLogMs = now;
                _log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "[Motorfest] window={0}x{1}@{2},{3} capture={4} visible={5} cap={6} red={7}/{8} fill={9:F1}deg pct={10:F3}",
                    clientW, clientH, clientX, clientY, buf != null ? "ok" : (plan.Valid ? "failed" : "skipped"),
                    res.Visible, res.CapFound, res.RedHits, res.RedSamples, res.FillAngle, res.Pct));
            }
            if (buf != null && now - _lastSnapMs >= 15000)
            {
                _lastSnapMs = now;
                try
                {
                    int w = plan.W, h = plan.H;
                    Directory.CreateDirectory(_debugDir);
                    using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb))
                    {
                        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                        for (int y = 0; y < h; y++) Marshal.Copy(buf, y * w * 4, bd.Scan0 + y * bd.Stride, w * 4);
                        bmp.UnlockBits(bd);
                        string name = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "capture_{0:HHmmss}_{1}_{2:F2}.png", DateTime.Now, res.Visible ? "vis" : "novis", res.Pct);
                        bmp.Save(Path.Combine(_debugDir, name), ImageFormat.Png);
                    }
                    var files = new DirectoryInfo(_debugDir).GetFiles("capture_*.png");
                    Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                    for (int i = 10; i < files.Length; i++) { try { files[i].Delete(); } catch { } }
                }
                catch (Exception ex) { _log("[Motorfest] snapshot error: " + ex.Message); }
            }
        }

        bool IsMotorfestForeground(out IntPtr hwnd)
        {
            hwnd = IntPtr.Zero;
            long now = _clock.ElapsedMilliseconds;
            if (now - _pidsRefreshedMs > 2000)
            {
                _pidsRefreshedMs = now;
                var procs = Process.GetProcessesByName(ProcessName); // no handles opened for .Id
                var ids = new int[procs.Length];
                for (int i = 0; i < procs.Length; i++) { ids[i] = procs[i].Id; procs[i].Dispose(); }
                _pids = ids;
            }
            if (_pids.Length == 0) return false;
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            foreach (var id in _pids) if (id == (int)pid) { hwnd = fg; return true; }
            return false;
        }

        static bool CaptureRegion(int x, int y, int w, int h, byte[] dest)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;
            IntPtr memDc = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                memDc = CreateCompatibleDC(screenDc);
                if (memDc == IntPtr.Zero) return false;
                var bi = new BITMAPINFO();
                bi.biSize = 40; // sizeof(BITMAPINFOHEADER)
                bi.biWidth = w; bi.biHeight = -h; bi.biPlanes = 1; bi.biBitCount = 32; bi.biCompression = 0;
                IntPtr bits;
                bmp = CreateDIBSection(screenDc, ref bi, 0, out bits, IntPtr.Zero, 0);
                if (bmp == IntPtr.Zero || bits == IntPtr.Zero) return false;
                old = SelectObject(memDc, bmp);
                if (!BitBlt(memDc, 0, 0, w, h, screenDc, x, y, 0x00CC0020)) return false; // SRCCOPY
                GdiFlush();
                Marshal.Copy(bits, dest, 0, w * h * 4);
                return true;
            }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(memDc, old);
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                if (memDc != IntPtr.Zero) DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
            public int bmiColors;
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
    }
}
