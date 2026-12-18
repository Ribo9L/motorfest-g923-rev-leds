using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G923LedPlugin;

// Offline test for the Motorfest gauge reader.
//
//   GaugeTest.exe [<image> <expect>]... [--raw <image> <cx> <cy> <r> <expect>]...
//
// expect = none | idle | high | <min>-<max> (fraction of the redline)
//
// <image> <expect>: a full game screenshot. It is tested as-is, scaled to 1440p, and cropped
//   to its central 16:9 area (what a 16:9 screen shows, since the HUD lives in a centered
//   16:9 frame; a screenshot narrower than 16:9 loses its top and bottom instead), each with
//   small deliberate misalignments of the gauge center.
// --raw: an image where you give the gauge center and radius in pixels yourself, for example
//   one of the plugin's own debug captures.
// The built-in checks (capture rectangle, settings file, LED steps) always run, also with no
// arguments. An image that can't be read, or a missing or unknown expect, counts as a failure.
static class GaugeTest
{
    static int fails = 0, total = 0;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static void Check(string name, bool ok, string detail)
    {
        total++; if (!ok) fails++;
        Console.WriteLine("{0,-58} {1}{2}", name, ok ? "OK" : "FAIL", ok ? "" : "  " + detail);
    }

    static bool Near(double a, double b) { return Math.Abs(a - b) < 0.75; }

    static void PlanTests()
    {
        var cfg = new GaugeConfig();

        // 3440x1440 borderless on the primary monitor (the setup tested in-game)
        var p = CapturePlan.Create(cfg, 0, 0, 3440, 1440, 0, 0, 3440, 1440);
        Check("plan: 3440x1440 fullscreen", p.Valid && Near(p.X + p.Cx, 721.85) && Near(p.Y + p.Cy, 1156.3) && Near(p.R, 205.3)
            && p.X >= 0 && p.Y >= 0 && p.X + p.W <= 3440 && p.Y + p.H <= 1440, Describe(p));

        // 1920x1080 fullscreen
        p = CapturePlan.Create(cfg, 0, 0, 1920, 1080, 0, 0, 1920, 1080);
        Check("plan: 1920x1080 fullscreen", p.Valid && Near(p.X + p.Cx, 211.4) && Near(p.Y + p.Cy, 867.2) && Near(p.R, 154.0), Describe(p));

        // 1920x1080 window at (500,200) on a 3440x1440 screen: gauge moves with the window
        p = CapturePlan.Create(cfg, 500, 200, 1920, 1080, 0, 0, 3440, 1440);
        Check("plan: 1920x1080 window at 500,200", p.Valid && Near(p.X + p.Cx, 711.4) && Near(p.Y + p.Cy, 1067.2), Describe(p));

        // game on a second monitor to the LEFT of the primary one (negative coordinates)
        p = CapturePlan.Create(cfg, -1920, 0, 1920, 1080, -1920, 0, 1920 + 3440, 1440);
        Check("plan: monitor left of primary (negative x)", p.Valid && Near(p.X + p.Cx, -1708.6) && p.X < 0 && p.X >= -1920, Describe(p));

        // window dragged so the gauge is cut off at the bottom of the screen: clipped, still inside the screen
        p = CapturePlan.Create(cfg, 0, 500, 1920, 1080, 0, 0, 3440, 1440);
        Check("plan: gauge partly below the screen is clipped", !p.Valid || (p.Y + p.H <= 1440 && p.H > 0), Describe(p));

        // window mostly off-screen: nothing to capture
        p = CapturePlan.Create(cfg, -1800, 900, 1920, 1080, 0, 0, 3440, 1440);
        Check("plan: gauge off-screen is skipped", !p.Valid, Describe(p));

        // splash screen / dialog / minimized
        Check("plan: tiny window is skipped", !CapturePlan.Create(cfg, 100, 100, 400, 200, 0, 0, 3440, 1440).Valid, "");
        Check("plan: zero-size window is skipped", !CapturePlan.Create(cfg, 0, 0, 0, 0, 0, 0, 3440, 1440).Valid, "");
    }

    static string Describe(CapturePlan p)
    {
        return string.Format(Inv, "valid={0} rect={1},{2} {3}x{4} c=({5:F1},{6:F1}) r={7:F1}", p.Valid, p.X, p.Y, p.W, p.H, p.Cx, p.Cy, p.R);
    }

    static GaugeConfig LoadLines(string file, params string[] lines)
    {
        File.WriteAllLines(file, lines);
        return GaugeConfig.Load(file);
    }

    static string Warnings(GaugeConfig c) { return "warnings: " + string.Join(" | ", c.Warnings.ToArray()); }

    static void ConfigTests()
    {
        string f = Path.Combine(Path.GetTempPath(), "gaugetest_" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            var def = new GaugeConfig();
            Check("config: debug is off by default", !def.Debug, "");
            var c = GaugeConfig.Load(f + ".missing");
            Check("config: missing file gives defaults, no warnings", !c.FromFile && c.Describe() == def.Describe() && c.Warnings.Count == 0, Warnings(c));

            // the settings file in the repo (test\bin\GaugeTest.exe -> ..\..\motorfest_gauge.ini)
            string shipped = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "motorfest_gauge.ini"));
            if (File.Exists(shipped))
            {
                c = GaugeConfig.Load(shipped);
                Check("config: the repo's motorfest_gauge.ini = the defaults", c.Warnings.Count == 0 && c.Describe() == def.Describe(), c.Describe() + " " + Warnings(c));
            }

            c = LoadLines(f, "# comment", "GaugeX = 0,25   ; decimal comma + inline comment", "Debug = 1 # on");
            Check("config: decimal comma and inline comments", c.FromFile && c.GaugeX == 0.25 && c.Debug && c.Warnings.Count == 0,
                "x=" + c.GaugeX + " dbg=" + c.Debug + " " + Warnings(c));

            c = LoadLines(f, "GaugeRadius = 0", "GaugeY = NaN", "HudAspect = -3", "CaptureHz = abc");
            Check("config: impossible values -> defaults, one warning each",
                c.GaugeRadius == def.GaugeRadius && c.GaugeY == def.GaugeY && c.HudAspect == def.HudAspect && c.CaptureHz == def.CaptureHz
                && c.Warnings.Count == 4, Warnings(c));

            c = LoadLines(f, "StartAngle = 1e16", "RedlineAngle = 1.00000000000001e16", "EndAngle = 1.00000000000002e16");
            Check("config: huge angles -> defaults",
                c.StartAngle == def.StartAngle && c.RedlineAngle == def.RedlineAngle && c.EndAngle == def.EndAngle && c.Warnings.Count == 3, Warnings(c));
            // these used to make reading the gauge loop forever
            var huge = c;
            var blank = new byte[100 * 100 * 4];
            var t = new Thread(() => GaugeAnalyzer.Analyze(blank, 400, 4, 100, 100, 50, 50, 40, huge)) { IsBackground = true };
            t.Start();
            Check("config: reading the gauge finishes after huge angles", t.Join(5000), "still running after 5 s");

            c = LoadLines(f, "StartAngle = -140", "EndAngle = 30");
            Check("config: a bad EndAngle only resets EndAngle",
                c.StartAngle == -140 && c.RedlineAngle == def.RedlineAngle && c.EndAngle == def.EndAngle && c.Warnings.Count == 1, Warnings(c));

            c = LoadLines(f, "StartAngle = 100", "RedlineAngle = 50");
            Check("config: angles in the wrong order: StartAngle reset",
                c.StartAngle == def.StartAngle && c.RedlineAngle == 50 && c.EndAngle == def.EndAngle && c.Warnings.Count == 1, Warnings(c));

            c = LoadLines(f, "StartAngle = 0", "RedlineAngle = 0", "EndAngle = 0");
            Check("config: angles beyond repair: all three reset",
                c.StartAngle == def.StartAngle && c.RedlineAngle == def.RedlineAngle && c.EndAngle == def.EndAngle && c.Warnings.Count == 1, Warnings(c));

            Check("config: CaptureHz is clamped to 5..60",
                LoadLines(f, "CaptureHz = 2000").CaptureHz == 60 && LoadLines(f, "CaptureHz = 500").CaptureHz == 60
                && LoadLines(f, "CaptureHz = 1").CaptureHz == 5 && LoadLines(f, "CaptureHz = 0.5").CaptureHz == 5
                && LoadLines(f, "CaptureHz = 45").Warnings.Count == 0, "");

            Check("config: Debug takes 1/0, true/false, yes/no, on/off",
                LoadLines(f, "Debug = yes").Debug && LoadLines(f, "Debug = On").Debug && LoadLines(f, "Debug = TRUE").Debug
                && !LoadLines(f, "Debug = off").Debug && !LoadLines(f, "Debug = 0").Debug, "");
            c = LoadLines(f, "Debug = maybe");
            Check("config: unclear Debug value stays off, with a warning", !c.Debug && c.Warnings.Count == 1, Warnings(c));

            c = LoadLines(f, "GuageX = 0.3", "GaugeY 0.8");
            Check("config: misspelled name, missing '=' are reported",
                c.GaugeX == def.GaugeX && c.GaugeY == def.GaugeY && c.Warnings.Count == 2, Warnings(c));
        }
        finally { try { File.Delete(f); } catch { } }
    }

    static void LedTests()
    {
        Check("leds: NaN and negative give no LEDs", RevLeds.ToBitmask(double.NaN) == 0 && RevLeds.ToBitmask(-1) == 0, "");
        Check("leds: 64% none, 66% one, 88% four, 90% all five",
            RevLeds.ToBitmask(0.64) == 0 && RevLeds.ToBitmask(0.66) == 0x01 && RevLeds.ToBitmask(0.88) == 0x0F
            && RevLeds.ToBitmask(0.90) == 0x1F, "");
        Check("leds: blink point and above stay all five", RevLeds.ToBitmask(RevLeds.BlinkPct) == 0x1F && RevLeds.ToBitmask(5.0) == 0x1F
            && RevLeds.ToBitmask(double.PositiveInfinity) == 0x1F, "");
    }

    static byte[] LoadBgr32(BitmapSource src, out int w, out int h)
    {
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0);
        w = conv.PixelWidth; h = conv.PixelHeight;
        var px = new byte[w * 4 * h];
        conv.CopyPixels(px, w * 4, 0);
        return px;
    }

    static BitmapSource LoadImage(string path)
    {
        using (var fs = File.OpenRead(path))
            return BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
    }

    /// <summary>The central 16:9 part: the sides of a wider picture, or the top and bottom of a narrower one.</summary>
    static BitmapSource CropTo16x9(BitmapSource src)
    {
        int w = src.PixelWidth, h = src.PixelHeight;
        int fw = (int)Math.Round(h * 16.0 / 9.0);
        if (fw <= w) return new CroppedBitmap(src, new Int32Rect((w - fw) / 2, 0, fw, h));
        int fh = (int)Math.Round(w * 9.0 / 16.0);
        return new CroppedBitmap(src, new Int32Rect(0, (h - fh) / 2, w, fh));
    }

    static BitmapSource ScaleToHeight(BitmapSource src, int height)
    {
        double k = (double)height / src.PixelHeight;
        return new TransformedBitmap(src, new ScaleTransform(k, k));
    }

    /// <summary>Reads "&lt;min&gt;-&lt;max&gt;", for example 0.9-1.1.</summary>
    static bool TryRange(string expect, out double lo, out double hi)
    {
        lo = hi = 0;
        int dash = expect.Length > 1 ? expect.IndexOf('-', 1) : -1;
        return dash > 0
            && double.TryParse(expect.Substring(0, dash), NumberStyles.Float, Inv, out lo)
            && double.TryParse(expect.Substring(dash + 1), NumberStyles.Float, Inv, out hi)
            && lo <= hi;
    }

    static bool ValidExpect(string expect)
    {
        double lo, hi;
        return expect == "none" || expect == "idle" || expect == "high" || TryRange(expect, out lo, out hi);
    }

    static string BadExpect(string expect)
    {
        return "unknown expect '" + expect + "' (use none, idle, high or <min>-<max>, for example 0.9-1.1)";
    }

    static bool Matches(GaugeResult res, string expect)
    {
        if (expect == "none") return !res.Visible;
        if (expect == "idle") return res.Visible && res.Pct < RevLeds.StartPct;
        if (expect == "high") return res.Visible && res.Pct >= RevLeds.BlinkPct;
        double lo, hi;
        return TryRange(expect, out lo, out hi) && res.Visible && res.Pct >= lo && res.Pct <= hi;
    }

    static void Report(string name, string variant, int w, int h, GaugeResult res, string expect)
    {
        bool ok = Matches(res, expect);
        total++; if (!ok) fails++;
        string leds = res.Pct >= RevLeds.BlinkPct ? "blink" : "0x" + RevLeds.ToBitmask(res.Pct).ToString("X2");
        Console.WriteLine(string.Format(Inv,
            "{0,-28} {1,-10} {2,4}x{3,-4} vis={4,-5} red={5,2}/{6,-2} fill={7,7:F1} pct={8:F3} leds={9,-5} expect={10,-9} {11}",
            name, variant, w, h, res.Visible, res.RedHits, res.RedSamples, res.FillAngle, res.Pct, leds, expect, ok ? "OK" : "FAIL"));
    }

    static void RawTest(string path, string sx, string sy, string sr, string expect)
    {
        string name = Path.GetFileNameWithoutExtension(path) + " (raw)";
        double cx, cy, r;
        if (!ValidExpect(expect)) { Check(name, false, BadExpect(expect)); return; }
        if (!double.TryParse(sx, NumberStyles.Float, Inv, out cx) || !double.TryParse(sy, NumberStyles.Float, Inv, out cy)
            || !double.TryParse(sr, NumberStyles.Float, Inv, out r))
        {
            Check(name, false, "cx, cy and r must be numbers: " + sx + " " + sy + " " + sr);
            return;
        }
        int w, h;
        byte[] px;
        try { px = LoadBgr32(LoadImage(path), out w, out h); }
        catch (Exception ex) { Check(name, false, "can't read the image: " + ex.Message); return; }
        var res = GaugeAnalyzer.Analyze(px, w * 4, 4, w, h, cx, cy, r, new GaugeConfig());
        Report(Path.GetFileNameWithoutExtension(path), "raw", w, h, res, expect);
    }

    static void ScreenshotTest(string path, string expect)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        if (!ValidExpect(expect)) { Check(name, false, BadExpect(expect)); return; }
        BitmapSource orig;
        try { orig = LoadImage(path); }
        catch (Exception ex) { Check(name, false, "can't read the image: " + ex.Message); return; }

        foreach (var v in new[] { "full", "full@1440", "16:9", "16:9@1080" })
        {
            BitmapSource src = orig;
            if (v.StartsWith("16:9")) src = CropTo16x9(src);
            if (v.EndsWith("@1440")) src = ScaleToHeight(src, 1440);
            if (v.EndsWith("@1080")) src = ScaleToHeight(src, 1080);
            int w, h;
            var px = LoadBgr32(src, out w, out h);

            foreach (var off in new[] { new[] { 0.0, 0.0 }, new[] { 0.004, 0.0 }, new[] { 0.0, -0.004 }, new[] { -0.004, 0.004 } })
            {
                var c = new GaugeConfig();
                c.GaugeX += off[0]; c.GaugeY += off[1];
                // same path as the plugin: the picture is the game window's client area at 0,0
                var plan = CapturePlan.Create(c, 0, 0, w, h, 0, 0, w, h);
                var res = new GaugeResult();
                if (plan.Valid)
                {
                    // crop exactly what the plugin would capture
                    var crop = new byte[plan.W * plan.H * 4];
                    for (int y = 0; y < plan.H; y++) Buffer.BlockCopy(px, ((plan.Y + y) * w + plan.X) * 4, crop, y * plan.W * 4, plan.W * 4);
                    res = GaugeAnalyzer.Analyze(crop, plan.W * 4, 4, plan.W, plan.H, plan.Cx, plan.Cy, plan.R, c);
                }
                Report(name, v + string.Format(Inv, " {0:+0.000;-0.000;0}/{1:+0.000;-0.000;0}", off[0], off[1]), w, h, res, expect);
            }
        }
    }

    static int Main(string[] args)
    {
        PlanTests();
        ConfigTests();
        LedTests();

        int i = 0;
        while (i < args.Length)
        {
            if (args[i] == "--raw")
            {
                if (i + 5 >= args.Length)
                {
                    Check("--raw " + string.Join(" ", args, i + 1, args.Length - i - 1), false, "needs: --raw <image> <cx> <cy> <r> <expect>");
                    break;
                }
                RawTest(args[i + 1], args[i + 2], args[i + 3], args[i + 4], args[i + 5]);
                i += 6;
                continue;
            }
            if (i + 1 >= args.Length)
            {
                Check(Path.GetFileName(args[i]), false, "no expect after the image (none, idle, high or <min>-<max>)");
                break;
            }
            ScreenshotTest(args[i], args[i + 1]);
            i += 2;
        }
        Console.WriteLine(fails == 0 ? "ALL " + total + " OK" : fails + " of " + total + " FAILED");
        return fails == 0 ? 0 : 1;
    }
}
