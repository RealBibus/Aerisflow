using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Aerisflow.Native;
using Aerisflow.UI;
using Aerisflow.Updating;

namespace Aerisflow;

public partial class App : global::System.Windows.Application
{
    private TrayIcon? _tray;
    private TrayMenuWindow? _menu;
    private GpuSnowOverlay? _overlay;
    private HotKeyHost? _hotKeys;
    private readonly WindowShaker _shaker = new WindowShaker();
    private DispatcherTimer? _shakeTimer;
    private AppSettings? _settings;
    private readonly SnowEngine _engine = new SnowEngine();
    private Mutex? _instanceMutex;
    private static AudioPulse? _audio;

    public static SnowEngine? Engine { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(true, @"Local\Aerisflow.SingleInstance", out bool created);
        if (!created)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown();
            return;
        }

        Engine = _engine;
        var settings = AppSettings.Load();
        _settings = settings;
        _engine.Intensity = settings.Intensity;
        _engine.Opacity = settings.Opacity;
        _engine.Melt = settings.Melt;
        _engine.Wind = settings.Wind;
        _engine.WindSwing = settings.WindSwing;
        _engine.BassReaction = settings.BassReaction;
        _engine.MistEnabled = settings.Mist;
        _engine.SpeedMultiplier = settings.Speed;
        _engine.TargetFps = settings.TargetFps;
        _engine.MeltAfterSeconds = settings.MeltAfterSeconds;
        _engine.FullscreenMode = settings.FullscreenOn ? FullscreenOverlayMode.On : FullscreenOverlayMode.Off;
        _engine.FrostEnabled = settings.Frost;

        _engine.Wetness = settings.Wetness;
        _engine.SnowHue = settings.SnowHue;
        _engine.SnowSat = settings.SnowSat;
        _engine.RainHue = settings.SeparateRainColor ? settings.RainHue : settings.SnowHue;
        _engine.RainSat = settings.SeparateRainColor ? settings.RainSat : settings.SnowSat;
        _engine.MistHue = settings.MistHue;
        _engine.MistSat = settings.MistSat;

        _engine.ApplyMode(settings.ModeIndex);
        _engine.DriftHeightLimit = settings.DriftHeightLimit;
        // Storm is a separate, persisted toggle so it survives mode changes.
        _engine.Storm = settings.Storm;

        ApplyBass(settings.BassReaction, settings.BassSensitivity);

        _tray = new TrayIcon { OnOpenMenu = ToggleTrayMenu };
        _tray.Start(SnowIcon.Create());

        _hotKeys = new HotKeyHost();
        _hotKeys.HotkeyPressed += () => _engine.WarmCursorActive = !_engine.WarmCursorActive;
        _hotKeys.TrySet(settings.WarmCursorHotkey);

        // Lightning is simulated on the render thread; the actual window nudge is
        // driven from the UI thread so SetWindowPos never races the overlay.
        _engine.LightningStruck += OnLightningStruck;
        long lastShakeTick = Environment.TickCount64;
        _shakeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _shakeTimer.Tick += (_, _) =>
        {
            long now = Environment.TickCount64;
            _shaker.Tick((now - lastShakeTick) / 1000.0);
            lastShakeTick = now;
        };
        _shakeTimer.Start();

        _overlay = GpuSnowOverlay.TryCreate(_engine);

        UpdateManager.Attach(this);
        UpdateManager.StageCompleted += OnUpdateStaged;
        if (UpdateManager.IsStaged) NotifyStagedUpdate("downloaded earlier");
    }

    private void OnLightningStruck(LightningStrike strike)
    {
        // Lightning comes from the render thread; the window nudge belongs on the UI thread.
        if (Dispatcher.CheckAccess()) ApplyLightningShake(strike);
        else Dispatcher.BeginInvoke(new Action(() => ApplyLightningShake(strike)));
    }

    private void ApplyLightningShake(LightningStrike strike)
    {
        // Never move a window while a system menu is open.
        if (_engine.IsSystemPopupActive) return;
        _shaker.Strike(strike.Target, strike.Strength);
    }

    /// <summary>Changes the global warm-cursor hotkey from the tray UI.</summary>
    public static bool SetWarmCursorHotkey(string combo)
    {
        var app = Current as App;
        if (app?._hotKeys == null) return false;
        if (!app._hotKeys.TrySet(combo)) return false;
        if (app._settings != null)
        {
            app._settings.WarmCursorHotkey = combo;
            app._settings.Save();
        }
        return true;
    }

    private void OnUpdateStaged()
    {
        NotifyStagedUpdate(UpdateManager.LastCheckWasAutomatic
        ? "downloaded automatically"
        : "downloaded after your permission");
    }

    private void NotifyStagedUpdate(string how)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            string version = UpdateManager.Pending?.Manifest.Version ?? "new";
            _tray?.ShowNotification(
            "Aerisflow update ready",
            $"Version {version} was {how} and is waiting to install.");
        }));
    }

    public static void ApplyBass(double reaction, double sensitivity)
    {
        var engine = Engine;
        if (engine == null) return;
        engine.BassReaction = reaction;

        if (reaction <= 0.001)
        {
            _audio?.Stop();
            engine.Audio = null;
            return;
        }

        if (_audio == null) _audio = new AudioPulse();
        _audio.Sensitivity = sensitivity <= 0 ? 1.0 : sensitivity;
        engine.Audio = _audio;
        _audio.Start();
    }

    private void ToggleTrayMenu()
    {
        if (_menu != null)
        {
            _menu.Close();
            return;
        }
        var menu = new TrayMenuWindow(_engine, Shutdown);
        _menu = menu;
        menu.Closed += (s, e) =>
        {
            if (ReferenceEquals(_menu, menu)) _menu = null;
            Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => GC.Collect(2, GCCollectionMode.Optimized, false, false)));
        };
        menu.Show();
        menu.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }

        _menu?.Close();
        _menu = null;

        _overlay?.Dispose();
        _overlay = null;

        UpdateManager.StageCompleted -= OnUpdateStaged;

        _engine.LightningStruck -= OnLightningStruck;
        _shakeTimer?.Stop();
        _shakeTimer = null;
        _shaker.Dispose();

        _audio?.Dispose();
        _audio = null;

        _hotKeys?.Dispose();
        _hotKeys = null;

        _tray?.Shutdown();
        _tray?.Dispose();
        _tray = null;

        base.OnExit(e);
    }
}