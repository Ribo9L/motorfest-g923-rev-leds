// Fork of "Logitech G923 RPM LED controller" v1.3.3 by Grzegorz Ginalski (MIT License),
// https://github.com/grzesiug/Logitech-G923-RPM-LED-controller
//
// Changes in this fork (2026-12-12):
//  - Rewritten in C# 5 syntax so it builds with the .NET Framework's built-in csc.exe.
//  - PS/PC mode only (the Xbox/PC HID++ path was removed; supports G923 PS/PC, 046D:C266 / C24F).
//  - The Crew Motorfest support: when Motorfest is the foreground window and SimHub has no game
//    data, the RPM fraction comes from reading the on-screen rev gauge (see MotorfestGauge.cs).
//  The PS/PC HID protocol, thresholds (65% start, 95% blink) and blink timing are unchanged.
using System;
using System.Collections.Generic;
using System.IO;
using GameReaderCommon;
using HidSharp;
using SimHub.Plugins;
using log4net;

namespace G923LedPlugin
{
    [PluginDescription("Logitech G923 RPM LED controller (PS/PC) + The Crew Motorfest screen-gauge mode")]
    [PluginAuthor("Grzegorz Ginalski (Motorfest fork)")]
    [PluginName("G923 LED Plugin v1.3.3 + Motorfest")]
    public class G923LedPlugin : IPlugin, IDataPlugin
    {
        private const string PluginName = "G923 LED Plugin v1.3.3 + Motorfest";

        private const ushort VID_LOGITECH = 0x046D;
        private static readonly ushort[] SUPPORTED_PIDS_PS = { 0xC266, 0xC24F };

        private const double LED_START_PCT = 0.65;
        private const double LED_SHIFT_PCT = 0.95;

        private static readonly TimeSpan RECONNECT_COOLDOWN = TimeSpan.FromSeconds(3);
        private DateTime _lastReconnectAttempt = DateTime.MinValue;
        private volatile bool _isConnecting = false;

        private static readonly ILog Log = LogManager.GetLogger(typeof(G923LedPlugin));
        private readonly object _deviceLock = new object();

        private HidStream _psDevice;
        private byte _lastBitmask = 0xFF;
        private bool _isBlinking;
        private int _blinkCounter;

        private MotorfestGaugeReader _gauge;

        public PluginManager PluginManager { get; set; }

        public static string DataDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "G923LedPlugin-Motorfest");
            }
        }

        public void Init(PluginManager pluginManager)
        {
            Log.Info("[" + PluginName + "] Init - " + (Environment.Is64BitProcess ? "x64" : "x86"));
            TryConnect();
            try
            {
                var cfg = GaugeConfig.Load(Path.Combine(DataDir, "motorfest_gauge.ini"));
                _gauge = new MotorfestGaugeReader(cfg, Path.Combine(DataDir, "debug"), s => Log.Info("[" + PluginName + "] " + s));
                _gauge.Start();
                Log.Info("[" + PluginName + "] Motorfest gauge reader started (debug=" + cfg.Debug + ")");
            }
            catch (Exception ex) { Log.Error("[" + PluginName + "] gauge reader failed to start: " + ex.Message); }
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            bool needsReconnect;
            lock (_deviceLock) { needsReconnect = _psDevice == null || !_psDevice.CanWrite; }

            if (needsReconnect)
            {
                if (!_isConnecting && (DateTime.Now - _lastReconnectAttempt) > RECONNECT_COOLDOWN)
                {
                    _lastReconnectAttempt = DateTime.Now;
                    TryConnect();
                }
                return;
            }

            double pct;
            bool haveGameRpm = data.GameRunning && data.NewData != null && data.NewData.MaxRpm > 0;
            if (haveGameRpm)
            {
                pct = data.NewData.Rpms / data.NewData.MaxRpm;
            }
            else if (_gauge != null && _gauge.TryGetPct(out pct))
            {
                // pct = fraction of the redline read from Motorfest's on-screen gauge
            }
            else
            {
                TurnOffLeds();
                return;
            }

            lock (_deviceLock)
            {
                if (_psDevice == null) return;
                if (pct >= LED_SHIFT_PCT)
                {
                    _blinkCounter++;
                    if (_blinkCounter >= 5) { _blinkCounter = 0; _isBlinking = !_isBlinking; }
                    SendPsLedsUnsafe(_isBlinking ? (byte)0x1F : (byte)0x00);
                }
                else
                {
                    _blinkCounter = 0;
                    _isBlinking = false;
                    SendPsLedsUnsafe(RpmToBitmask(pct));
                }
            }
        }

        public void End(PluginManager pluginManager)
        {
            Log.Info("[" + PluginName + "] End - shutting down");
            try { if (_gauge != null) _gauge.Dispose(); } catch { }
            lock (_deviceLock) { ShutdownPsUnsafe(); }
        }

        private void TryConnect()
        {
            if (_isConnecting) return;
            _isConnecting = true;
            try
            {
                lock (_deviceLock)
                {
                    ShutdownPsUnsafe();
                    _blinkCounter = 0;
                    _isBlinking = false;
                }

                var psDevices = new List<HidDevice>();
                foreach (var pid in SUPPORTED_PIDS_PS) psDevices.AddRange(DeviceList.Local.GetHidDevices(VID_LOGITECH, pid));

                if (psDevices.Count > 0)
                {
                    var ps = TryInitPsMode(psDevices);
                    if (ps != null)
                    {
                        lock (_deviceLock) { _psDevice = ps; _lastBitmask = 0xFF; }
                        Log.Info("[" + PluginName + "] PS/PC mode active");
                        return;
                    }
                }
                Log.Error("[" + PluginName + "] No compatible G923 (PS/PC) found");
            }
            catch (Exception ex) { Log.Error("[" + PluginName + "] TryConnect: " + ex.Message); }
            finally { _isConnecting = false; }
        }

        private HidStream TryInitPsMode(List<HidDevice> devices)
        {
            foreach (var dev in devices)
            {
                try
                {
                    var s = dev.Open();
                    if (s == null) continue;
                    s.ReadTimeout = s.WriteTimeout = 250;
                    s.Write(new byte[] { 0x00, 0xF8, 0x12, 0x00, 0x00, 0x00, 0x00, 0x01 });
                    return s;
                }
                catch (Exception ex) { Log.Error("[" + PluginName + "] PS open: " + ex.Message); }
            }
            return null;
        }

        private void SendPsLedsUnsafe(byte bitmask)
        {
            if (_psDevice == null || bitmask == _lastBitmask) return;
            try
            {
                _psDevice.Write(new byte[] { 0x00, 0xF8, 0x12, bitmask, 0x00, 0x00, 0x00, 0x01 });
                _lastBitmask = bitmask;
            }
            catch (Exception ex) { Log.Error("[" + PluginName + "] PS write: " + ex.Message); _psDevice = null; }
        }

        public static byte RpmToBitmask(double pct)
        {
            if (pct < LED_START_PCT) return 0x00;
            double progress = (pct - LED_START_PCT) / (LED_SHIFT_PCT - LED_START_PCT);
            int leds = Math.Max(0, Math.Min(5, (int)Math.Ceiling(progress * 5)));
            byte mask = 0;
            for (int i = 0; i < leds; i++) mask |= (byte)(1 << i);
            return mask;
        }

        private void ShutdownPsUnsafe()
        {
            if (_psDevice == null) return;
            try { _psDevice.Write(new byte[] { 0x00, 0xF8, 0x12, 0x00, 0x00, 0x00, 0x00, 0x01 }); } catch { }
            try { _psDevice.Dispose(); } catch { }
            _psDevice = null; _lastBitmask = 0xFF;
        }

        private void TurnOffLeds()
        {
            lock (_deviceLock)
            {
                if (_psDevice == null) return;
                try
                {
                    _psDevice.Write(new byte[] { 0x00, 0xF8, 0x12, 0x00, 0x00, 0x00, 0x00, 0x01 });
                    _lastBitmask = 0x00;
                }
                catch { }
            }
        }
    }
}
