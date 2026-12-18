// Rev-LED steps, shared by the plugin and the offline test so the test checks the plugin's own code.
// Same thresholds as the original plugin v1.3.3: the first LED lights above 65% of the redline,
// all 5 are lit from about 89%, and from 95% the plugin blinks all 5 instead.
using System;

namespace G923LedPlugin
{
    public static class RevLeds
    {
        public const double StartPct = 0.65;  // first LED
        public const double BlinkPct = 0.95;  // from here the plugin blinks all 5

        /// <summary>LED bitmask (bit 0 = first LED) for a fraction of the redline. NaN gives no LEDs.</summary>
        public static byte ToBitmask(double pct)
        {
            if (!(pct >= StartPct)) return 0x00; // also covers NaN
            double progress = (pct - StartPct) / (BlinkPct - StartPct);
            int leds = Math.Max(0, Math.Min(5, (int)Math.Ceiling(Math.Min(progress, 1.0) * 5)));
            byte mask = 0;
            for (int i = 0; i < leds; i++) mask |= (byte)(1 << i);
            return mask;
        }
    }
}
