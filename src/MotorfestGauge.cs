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
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace G923LedPlugin
{
    public sealed class GaugeConfig
    {
        public double HudAspect = 16.0 / 9.0; // HUD frame aspect, centered on screen
        public double GaugeX = 0.19573;    // fraction of HUD-frame HEIGHT, from the frame's left edge
        public double GaugeY = 0.80299;    // fraction of HUD-frame height, from the frame's top
        public double GaugeRadius = 0.14258; // fraction of HUD-frame height
        public double StartAngle = -136.0;
        public double RedlineAngle = 67.5;
        public double EndAngle = 135.0;
        public int CaptureHz = 30;
        public bool Debug = true;          // log values + save a capture PNG now and then

        public static GaugeConfig Load(string path)
        {
            var c = new GaugeConfig();
            try
            {
                if (!File.Exists(path)) return c;
                foreach (var raw in File.ReadAllLines(path))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    double d;
                    bool isNum = double.TryParse(v, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out d);
                    switch (k)
                    {
                        case "hudaspect": if (isNum && d > 0.5) c.HudAspect = d; break;
                        case "gaugex": if (isNum) c.GaugeX = d; break;
                        case "gaugey": if (isNum) c.GaugeY = d; break;
                        case "gaugeradius": if (isNum) c.GaugeRadius = d; break;
                        case "startangle": if (isNum) c.StartAngle = d; break;
                        case "redlineangle": if (isNum) c.RedlineAngle = d; break;
                        case "endangle": if (isNum) c.EndAngle = d; break;
                        case "capturehz": if (isNum) c.CaptureHz = Math.Max(5, Math.Min(60, (int)d)); break;
                        case "debug": c.Debug = v == "1" || v.ToLowerInvariant() == "true"; break;
                    }
                }
            }
            catch { }
            return c;
        }

        /// <summary>Gauge center and radius in screen pixels for a screen of sw x sh.</summary>
        public void Geometry(int sw, int sh, out double cx, out double cy, out double r)
        {
            double fw, fh, fx, fy;
            if ((double)sw / sh >= HudAspect) { fh = sh; fw = sh * HudAspect; fx = (sw - fw) / 2.0; fy = 0; }
            else { fw = sw; fh = sw / HudAspect; fx = 0; fy = (sh - fh) / 2.0; } // narrower than 16:9 (e.g. 16:10): assume letterboxed frame
            cx = fx + GaugeX * fh;
            cy = fy + GaugeY * fh;
            r = GaugeRadius * fh;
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
    /// region of the primary screen and publishes the latest GaugeResult.
    /// </summary>
    public sealed class MotorfestGaugeReader : IDisposable
    {
        public const string ProcessName = "TheCrewMotorfest";

        readonly GaugeConfig _cfg;
        readonly string _debugDir;
        readonly Action<string> _log;
        Thread _thread;
        volatile bool _running;

        readonly object _lock = new object();
        GaugeResult _last;
        long _lastTicks;
        bool _motorfestActive;

        int[] _pids = new int[0];
        DateTime _pidsRefreshed = DateTime.MinValue;
        DateTime _lastLog = DateTime.MinValue, _lastSnap = DateTime.MinValue;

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

        /// <summary>True while Motorfest is in front (even if the gauge is hidden).</summary>
        public bool MotorfestActive { get { lock (_lock) return _motorfestActive && Fresh(); } }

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

        bool Fresh() { return (DateTime.UtcNow.Ticks - _lastTicks) < TimeSpan.FromMilliseconds(400).Ticks; }

        void Loop()
        {
            try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { } // per-monitor v2: physical pixels
            int periodMs = 1000 / Math.Max(5, _cfg.CaptureHz);
            byte[] buf = null;
            while (_running)
            {
                var t0 = DateTime.UtcNow;
                bool active = false;
                try
                {
                    active = IsMotorfestForeground();
                    if (active)
                    {
                        int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1); // SM_CXSCREEN / SM_CYSCREEN
                        double cx, cy, r;
                        _cfg.Geometry(sw, sh, out cx, out cy, out r);
                        int half = (int)Math.Ceiling(r * 1.12);
                        int x0 = Math.Max(0, (int)(cx - half)), y0 = Math.Max(0, (int)(cy - half));
                        int w = Math.Min(sw - x0, half * 2), h = Math.Min(sh - y0, half * 2);
                        if (buf == null || buf.Length != w * h * 4) buf = new byte[w * h * 4];
                        if (CaptureRegion(x0, y0, w, h, buf))
                        {
                            var res = GaugeAnalyzer.Analyze(buf, w * 4, 4, w, h, cx - x0, cy - y0, r, _cfg);
                            lock (_lock) { _last = res; _lastTicks = DateTime.UtcNow.Ticks; _motorfestActive = true; }
                            if (_cfg.Debug) DebugOut(res, buf, w, h, sw, sh);
                        }
                    }
                    else
                    {
                        lock (_lock) { _motorfestActive = false; _last = new GaugeResult(); }
                    }
                }
                catch (Exception ex)
                {
                    if ((DateTime.UtcNow - _lastLog).TotalSeconds > 5) { _lastLog = DateTime.UtcNow; _log("[Motorfest] capture error: " + ex.Message); }
                }
                int sleep = active ? periodMs - (int)(DateTime.UtcNow - t0).TotalMilliseconds : 500;
                if (sleep > 0) Thread.Sleep(sleep);
            }
        }

        void DebugOut(GaugeResult res, byte[] buf, int w, int h, int sw, int sh)
        {
            var now = DateTime.UtcNow;
            if ((now - _lastLog).TotalSeconds >= 2)
            {
                _lastLog = now;
                _log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "[Motorfest] screen={0}x{1} visible={2} cap={3} red={4}/{5} fill={6:F1}deg pct={7:F3}",
                    sw, sh, res.Visible, res.CapFound, res.RedHits, res.RedSamples, res.FillAngle, res.Pct));
            }
            if ((now - _lastSnap).TotalSeconds >= 15)
            {
                _lastSnap = now;
                try
                {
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

        bool IsMotorfestForeground()
        {
            if ((DateTime.UtcNow - _pidsRefreshed).TotalSeconds > 2)
            {
                _pidsRefreshed = DateTime.UtcNow;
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
            foreach (var id in _pids) if (id == (int)pid) return true;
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
                var bi = new BITMAPINFO();
                bi.biSize = 40; // sizeof(BITMAPINFOHEADER)
                bi.biWidth = w; bi.biHeight = -h; bi.biPlanes = 1; bi.biBitCount = 32; bi.biCompression = 0;
                IntPtr bits;
                bmp = CreateDIBSection(screenDc, ref bi, 0, out bits, IntPtr.Zero, 0);
                if (bmp == IntPtr.Zero) return false;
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

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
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
