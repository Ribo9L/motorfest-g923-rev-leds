using System;
using System.IO;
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
//   16:9 frame), each with small deliberate misalignments of the gauge center.
// --raw: an image where you give the gauge center and radius in pixels yourself, for example
//   one of the plugin's own debug captures.
// The built-in checks (capture rectangle, settings file) always run, also with no arguments.
static class GaugeTest
{
    static int fails = 0, total = 0;

    static byte RpmToBitmask(double pct) // same as the plugin: 65% start, 95% full
    {
        if (!(pct >= 0.65)) return 0;
        int leds = Math.Max(0, Math.Min(5, (int)Math.Ceiling(Math.Min((pct - 0.65) / 0.30, 1.0) * 5)));
        byte m = 0; for (int i = 0; i < leds; i++) m |= (byte)(1 << i); return m;
    }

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
        return string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "valid={0} rect={1},{2} {3}x{4} c=({5:F1},{6:F1}) r={7:F1}", p.Valid, p.X, p.Y, p.W, p.H, p.Cx, p.Cy, p.R);
    }

    static void ConfigTests()
    {
        string f = Path.Combine(Path.GetTempPath(), "gaugetest_" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            var def = new GaugeConfig();
            Check("config: debug is off by default", !def.Debug, "");
            Check("config: missing file gives defaults", GaugeConfig.Load(f + ".missing").GaugeRadius == def.GaugeRadius, "");

            File.WriteAllLines(f, new[] { "# comment", "GaugeX = 0,25   ; decimal comma + inline comment", "Debug = 1 # on", "CaptureHz = 500" });
            var c = GaugeConfig.Load(f);
            Check("config: decimal comma and inline comments", c.GaugeX == 0.25 && c.Debug && c.CaptureHz == 60, "x=" + c.GaugeX + " dbg=" + c.Debug + " hz=" + c.CaptureHz);

            File.WriteAllLines(f, new[] { "GaugeRadius = 0", "GaugeY = NaN", "HudAspect = -3", "StartAngle = 100", "RedlineAngle = 50", "CaptureHz = abc" });
            c = GaugeConfig.Load(f);
            Check("config: impossible values fall back to defaults",
                c.GaugeRadius == def.GaugeRadius && c.GaugeY == def.GaugeY && c.HudAspect == def.HudAspect
                && c.StartAngle == def.StartAngle && c.RedlineAngle == def.RedlineAngle && c.EndAngle == def.EndAngle && c.CaptureHz == def.CaptureHz,
                "r=" + c.GaugeRadius + " y=" + c.GaugeY + " a=" + c.HudAspect + " start=" + c.StartAngle);
        }
        finally { try { File.Delete(f); } catch { } }

        Check("leds: NaN and negative give no LEDs", RpmToBitmask(double.NaN) == 0 && RpmToBitmask(-1) == 0, "");
        Check("leds: 64% off, 66% one, 95%+ all five", RpmToBitmask(0.64) == 0 && RpmToBitmask(0.66) == 0x01 && RpmToBitmask(0.95) == 0x1F
            && RpmToBitmask(5.0) == 0x1F && RpmToBitmask(double.PositiveInfinity) == 0x1F, "");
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

    static bool Matches(GaugeResult res, string expect)
    {
        if (expect == "none") return !res.Visible;
        if (expect == "idle") return res.Visible && res.Pct < 0.65;
        if (expect == "high") return res.Visible && res.Pct >= 0.95;
        var p = expect.Split('-');
        return res.Visible && res.Pct >= double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture)
                           && res.Pct <= double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
    }

    static void Report(string name, string variant, int w, int h, GaugeResult res, string expect)
    {
        bool ok = Matches(res, expect);
        total++; if (!ok) fails++;
        Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{0,-28} {1,-10} {2,4}x{3,-4} vis={4,-5} red={5,2}/{6,-2} fill={7,7:F1} pct={8:F3} leds=0x{9:X2} expect={10,-9} {11}",
            name, variant, w, h, res.Visible, res.RedHits, res.RedSamples, res.FillAngle, res.Pct, RpmToBitmask(res.Pct), expect, ok ? "OK" : "FAIL"));
    }

    static int Main(string[] args)
    {
        PlanTests();
        ConfigTests();

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int i = 0;
        while (i < args.Length)
        {
            if (args[i] == "--raw" && i + 5 < args.Length)
            {
                int w, h;
                var px = LoadBgr32(LoadImage(args[i + 1]), out w, out h);
                double cx = double.Parse(args[i + 2], inv), cy = double.Parse(args[i + 3], inv), r = double.Parse(args[i + 4], inv);
                var res = GaugeAnalyzer.Analyze(px, w * 4, 4, w, h, cx, cy, r, new GaugeConfig());
                Report(Path.GetFileNameWithoutExtension(args[i + 1]), "raw", w, h, res, args[i + 5]);
                i += 6;
                continue;
            }
            if (i + 1 >= args.Length) break;

            BitmapSource orig = LoadImage(args[i]);
            foreach (var v in new[] { "21:9", "21:9@1440", "16:9", "16:9@1080" })
            {
                BitmapSource src = orig;
                if (v.StartsWith("16:9"))
                {
                    int fw = (int)Math.Round(orig.PixelHeight * 16.0 / 9.0);
                    int fx = (orig.PixelWidth - fw) / 2;
                    src = new CroppedBitmap(orig, new Int32Rect(fx, 0, fw, orig.PixelHeight));
                }
                if (v.EndsWith("@1440")) src = new TransformedBitmap(src, new ScaleTransform(1440.0 / src.PixelHeight, 1440.0 / src.PixelHeight));
                if (v.EndsWith("@1080")) src = new TransformedBitmap(src, new ScaleTransform(1080.0 / src.PixelHeight, 1080.0 / src.PixelHeight));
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
                    Report(Path.GetFileNameWithoutExtension(args[i]),
                        v + string.Format(inv, " {0:+0.000;-0.000;0}/{1:+0.000;-0.000;0}", off[0], off[1]), w, h, res, args[i + 1]);
                }
            }
            i += 2;
        }
        Console.WriteLine(fails == 0 ? "ALL " + total + " OK" : fails + " of " + total + " FAILED");
        return fails == 0 ? 0 : 1;
    }
}
