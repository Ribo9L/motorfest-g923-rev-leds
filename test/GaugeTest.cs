using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G923LedPlugin;

// Offline test for the Motorfest gauge reader.
// args: pairs of <image> <expect>, expect = none | idle | high | <min>-<max> (pct of redline)
// Each image is tested as-is (21:9), scaled to 1440p, and cropped to its central 16:9 area
// (what a 16:9 screen would show, since the HUD lives in a centered 16:9 frame),
// each with small deliberate misalignments of the gauge center.
static class GaugeTest
{
    static byte RpmToBitmask(double pct) // same as the plugin: 65% start, 95% full
    {
        if (pct < 0.65) return 0;
        int leds = Math.Max(0, Math.Min(5, (int)Math.Ceiling((pct - 0.65) / 0.30 * 5)));
        byte m = 0; for (int i = 0; i < leds; i++) m |= (byte)(1 << i); return m;
    }

    static int Main(string[] args)
    {
        int fails = 0, total = 0;
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            BitmapSource orig;
            using (var fs = File.OpenRead(args[i]))
                orig = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];

            var variants = new[] { "21:9", "21:9@1440", "16:9", "16:9@1080" };
            foreach (var v in variants)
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
                var conv = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
                var px = new byte[stride * h];
                conv.CopyPixels(px, stride, 0);

                foreach (var off in new[] { new[] { 0.0, 0.0 }, new[] { 0.004, 0.0 }, new[] { 0.0, -0.004 }, new[] { -0.004, 0.004 } })
                {
                    var c = new GaugeConfig();
                    c.GaugeX += off[0]; c.GaugeY += off[1];
                    double cx, cy, r;
                    c.Geometry(w, h, out cx, out cy, out r);
                    var res = GaugeAnalyzer.Analyze(px, stride, 4, w, h, cx, cy, r, c);
                    string expect = args[i + 1];
                    bool ok;
                    if (expect == "none") ok = !res.Visible;
                    else if (expect == "idle") ok = res.Visible && res.Pct < 0.65;
                    else if (expect == "high") ok = res.Visible && res.Pct >= 0.95;
                    else
                    {
                        var p = expect.Split('-');
                        ok = res.Visible && res.Pct >= double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture)
                                          && res.Pct <= double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
                    }
                    total++; if (!ok) fails++;
                    Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{0,-9} {1,-10} {2,4}x{3,-4} off=({4,6:F3},{5,6:F3}) vis={6,-5} red={7,2}/{8,-2} fill={9,7:F1} pct={10:F3} leds=0x{11:X2} expect={12,-9} {13}",
                        Path.GetFileNameWithoutExtension(args[i]), v, w, h, off[0], off[1], res.Visible, res.RedHits, res.RedSamples,
                        res.FillAngle, res.Pct, RpmToBitmask(res.Pct), expect, ok ? "OK" : "FAIL"));
                }
            }
        }
        Console.WriteLine(fails == 0 ? "ALL " + total + " OK" : fails + " of " + total + " FAILED");
        return fails == 0 ? 0 : 1;
    }
}
