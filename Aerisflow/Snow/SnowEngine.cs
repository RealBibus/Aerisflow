using System;
using System.Collections.Generic;

namespace Aerisflow;

public enum FullscreenOverlayMode { On, Off }

/// <summary>A lightning strike on a tracked window, consumed by the host to shake it.</summary>
public readonly struct LightningStrike
{
    public IntPtr Target { get; }
    public double X { get; }
    public double Y { get; }
    public double Strength { get; }

    public LightningStrike(IntPtr target, double x, double y, double strength)
    {
        Target = target;
        X = x;
        Y = y;
        Strength = strength;
    }
}

public sealed class SnowEngine
{
    private const double MissingGrace = 0.05;
    private const double JumpDistance = 240.0;
    private const int MaxFlakes = 6000;
    private const double Shaking = 2.0;
    private const double FixedPiece = 10.0;
    private const double FrostGrowSeconds = 45.0;
    private const double FrostFadeSeconds = 8.0;
    private const double WetThreshold = 0.5;

    /// <summary>Radius, in engine DIPs, of the warm cursor's melt halo.</summary>
    public const double WarmCursorRadius = 95.0;

    public double MeltAfterSeconds { get; set; } = 0;

    private readonly List<Flake> _flakes = new List<Flake>();
    private readonly List<WindowRect> _windows = new List<WindowRect>();
    private readonly List<SnowDrift> _drifts = new List<SnowDrift>();
    private readonly List<SnowChunk> _chunks = new List<SnowChunk>();
    private readonly Random _rand = new Random();
    private static bool IsTaskbar(WindowRect w) =>
        string.Equals(w.ClassName, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)
        || string.Equals(w.ClassName, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase);

    private double EffectiveDepth(bool ground) =>
        Math.Min(ground ? SnowDrift.MaxHeight : SnowDrift.LedgeDepth, _driftHeightLimit);

    private static double VisibleWidth(IReadOnlyList<(double Left, double Right)> segments)
    {
        double total = 0;
        for (int i = 0; i < segments.Count; i++)
        total += Math.Max(0, segments[i].Right - segments[i].Left);
        return total;
    }

    private static readonly HashSet<string> UnshakeableClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "#32768", "tooltips_class32", "NotifyIconOverflowWindow",
        "Xaml_WindowedPopupClass", "XamlExplorerHostIslandWindow",
        "ApplicationManager_ImmersiveShellWindow", "MultitaskingViewFrame",
        "TaskListThumbnailWnd", "ForegroundStaging", "Shell_InputSwitchTopLevelWindow",
        "Windows.UI.Composition.DesktopWindowContentBridge", "Windows.Internal.Shell.TabProxyWindow",
        "DesktopWindowXamlSource", "CicMarshalWndClass", "MSCTFIME UI", "Default IME", "IME",
    };

    private HashSet<IntPtr> _seen = new HashSet<IntPtr>();
    private List<(double Left, double Right)> _segmentsA = new List<(double Left, double Right)>();
    private List<(double Left, double Right)> _segmentsB = new List<(double Left, double Right)>();
    private double _time;
    private double _strikeTimer = 5.0;
    private int _flashSeed;
    private double _spawnAcc;
    private double _windValue;
    private double _windTarget;
    private double _windTimer;
    private double _prevKick;
    private double _frameDt = 1.0 / 60.0;
    private double _width;
    private int _recycleIndex;
    private bool _mistEnabled = true;
    private SnowDrift? _ground;
    private double _groundLeft;
    private double _groundBottom;
    private double _groundRight;
    private bool _hasGround;
    private double _driftHeightLimit = 40.0;
    private volatile bool _replaceParticles;
    private volatile bool _pendingDriftDepth;
    private volatile bool _clearRequested;

    private double _wetness;
    private double _snowHue = 205;
    private double _snowSat = 0.12;
    private double _rainHue = 205;
    private double _rainSat = 0.3;
    private double _mistHue = 205;
    private double _mistSat = 0.1;

    public double Top { get; private set; }
    public double Bottom { get; private set; }
    public double ScreenHeight => Bottom - Top;
    public double RenderAlpha => 1.0;

    public double Width
    {
        get => _width;
        set
        {
            if (Math.Abs(_width - value) < 0.5) return;
            _width = value;
            ResetDrifts();
        }
    }

    public double Intensity { get; set; } = 0.6;
    public double Opacity { get; set; } = 1.0;
    public bool Melt { get; set; }
    public double Wind { get; set; } = 0;
    public double WindSwing { get; set; } = 0.35;
    public double WindNow { get; private set; }
    public double BassReaction { get; set; } = 0.6;
    public double BassLevel { get; private set; }
    public double BassKick { get; private set; }
    public AudioPulse? Audio { get; set; }
    public double SpeedMultiplier { get; set; } = 1.0;
    public double ModeIntensityBoost { get; set; } = 1.0;
    public double ModeSpeedBoost { get; set; } = 1.0;
    public bool Storm { get; set; }
    public FallingKind Falling { get; set; } = FallingKind.Snow;

    /// <summary>Upper bound, in DIPs, for every bank.</summary>
    public double DriftHeightLimit
    {
        get => _driftHeightLimit;
        set
        {
            double limit = Math.Clamp(value, 2.0, 40.0);
            if (Math.Abs(_driftHeightLimit - limit) < 0.01) return;
            _driftHeightLimit = limit;
            // The tray UI writes this while the render thread owns the drift list.
            // Apply the new cap on that thread instead of mutating it here.
            _pendingDriftDepth = true;
        }
    }

    /// <summary>Lightning state, read by both renderers. Flash decays to zero.</summary>
    public double Flash { get; private set; }
    public double FlashX { get; private set; }
    public double FlashY { get; private set; }
    public int FlashSeed { get; private set; }

    /// <summary>Set by the active overlay while a system menu/flyout is on screen.
    /// Snow stays above it; this flag only suppresses lightning window shakes.</summary>
    public bool IsSystemPopupActive { get; set; }

    /// <summary>Raised on the render thread when lightning hits a window.</summary>
    public event Action<LightningStrike>? LightningStruck;

    public int TargetFps { get; set; } = 60;
    public FullscreenOverlayMode FullscreenMode { get; set; } = FullscreenOverlayMode.On;
    public bool IsFullscreenAppActive { get; set; }

    /// <summary>
    /// Toggled by the configurable global hotkey. The render loop only reads these
    /// values, so volatile fields are enough and no lock is taken on the hot path.
    /// </summary>
    public volatile bool WarmCursorActive;
    public double WarmCursorX;
    public double WarmCursorY;

    public bool IsFullscreenHidden => IsFullscreenAppActive && FullscreenMode == FullscreenOverlayMode.On;
    public bool ShowDrifts => !(IsFullscreenAppActive && FullscreenMode == FullscreenOverlayMode.Off);

    public bool MistEnabled
    {
        get => _mistEnabled && ShowDrifts;
        set => _mistEnabled = value;
    }

    public bool FrostEnabled { get; set; } = true;
    public double FrostAmount { get; private set; }

    public int PaletteRevision { get; private set; }

    public double Wetness
    {
        get => _wetness;
        set { if (SetPal(ref _wetness, Math.Clamp(value, 0, 1))) PaletteRevision++; }
    }

    public double SnowHue
    {
        get => _snowHue;
        set { if (SetPal(ref _snowHue, value)) PaletteRevision++; }
    }

    public double SnowSat
    {
        get => _snowSat;
        set { if (SetPal(ref _snowSat, Math.Clamp(value, 0, 1))) PaletteRevision++; }
    }

    public double RainHue
    {
        get => _rainHue;
        set { if (SetPal(ref _rainHue, value)) PaletteRevision++; }
    }

    public double RainSat
    {
        get => _rainSat;
        set { if (SetPal(ref _rainSat, Math.Clamp(value, 0, 1))) PaletteRevision++; }
    }

    public double MistHue
    {
        get => _mistHue;
        set { if (SetPal(ref _mistHue, value)) PaletteRevision++; }
    }

    public double MistSat
    {
        get => _mistSat;
        set { if (SetPal(ref _mistSat, Math.Clamp(value, 0, 1))) PaletteRevision++; }
    }

    private static bool SetPal(ref double field, double value)
    {
        if (Math.Abs(field - value) < 0.0001) return false;
        field = value;
        return true;
    }

    public IReadOnlyList<Flake> Flakes => _flakes;
    public IReadOnlyList<SnowDrift> Drifts => _drifts;
    public bool IsEmpty => _flakes.Count == 0 && _drifts.TrueForAll(d => !d.HasSnow);

    /// <summary>Applies one of the five tray modes. Storm stays a separate toggle.</summary>
    public void ApplyMode(int index)
    {
        var previous = Falling;
        switch (index)
        {
            case 1:
            ModeIntensityBoost = 0.5;
            ModeSpeedBoost = 0.7;
            Wind = 0;
            Falling = FallingKind.Snow;
            break;
            case 2:
            ModeIntensityBoost = 2.0;
            ModeSpeedBoost = 2.0;
            Wind = 40;
            Falling = FallingKind.Snow;
            break;
            case 3:
            ModeIntensityBoost = 0.8;
            ModeSpeedBoost = 0.8;
            Wind = 0;
            Falling = FallingKind.Leaves;
            break;
            case 4:
            ModeIntensityBoost = 0.7;
            ModeSpeedBoost = 0.7;
            Wind = 0;
            Falling = FallingKind.Sakura;
            break;
            default:
            ModeIntensityBoost = 1.0;
            ModeSpeedBoost = 1.0;
            Wind = 0;
            Falling = FallingKind.Snow;
            break;
        }

        // A mode change replaces the particles in flight. Otherwise snowflakes
        // spawned before the switch keep falling beside the new leaves.
        if (previous != Falling) _replaceParticles = true;
    }

    public void Advance(double frameDt, IReadOnlyList<WindowRect> windows)
    {
        if (frameDt <= 0) return;
        if (frameDt > 0.05) frameDt = 0.05;
        _frameDt = frameDt;
        SyncWindows(windows, frameDt);
        Update(frameDt);
    }

    public void SetScreen(double top, double bottom)
    {
        if (Math.Abs(Top - top) < 0.01 && Math.Abs(Bottom - bottom) < 0.01) return;
        Top = top;
        Bottom = bottom;
        ResetDrifts();
    }

    public void SyncWindows(IReadOnlyList<WindowRect> windows, double dt)
    {
        if (dt <= 0) dt = 1.0 / 60.0;
        _windows.Clear();
        _seen.Clear();
        if (windows != null)
        {
            foreach (var w in windows)
            {
                if (w != null && w.Handle != IntPtr.Zero && w.Bottom > w.Top && w.Right > w.Left)
                _windows.Add(w);
            }
        }

        if (!ShowDrifts)
        {
            if (_drifts.Count > 0 || _ground != null)
            {
                _drifts.Clear();
                _ground = null;
            }
            _seen.Clear();
            return;
        }

        // Shell surfaces are no longer tracked as ledges, so the work-area
        // ground is the only floor bank and cannot overlap a taskbar bank.
        EnsureGround();

        var seen = _seen;
        for (int wi = 0; wi < _windows.Count; wi++)
        {
            var w = _windows[wi];
            seen.Add(w.Handle);
            var visible = VisibleSegments(wi);
            var drift = FindDrift(w.Handle);

            // A window covered by another one is still tracked, but its ledge is
            // gone. Drop the bank instead of silently clipping it away.
            if (VisibleWidth(visible) < 1.0)
            {
                if (drift != null)
                {
                    drift.CoveredFor += dt;
                    if (drift.CoveredFor >= 0.15)
                    {
                        Shed(drift, drift.Volume, 0.15, drift.LastVX, drift.LastVY, 0);
                        _drifts.Remove(drift);
                    }
                }
                continue;
            }

            if (drift != null) drift.CoveredFor = 0;

            if (drift == null)
            {
                drift = new SnowDrift(w.Handle, w.ClassName, w.Left, w.Top, w.Right, EffectiveDepth(false),
                _rand.NextDouble() * Math.PI * 2, _rand.NextDouble() * Math.PI * 2);
                drift.Born = _time;
                drift.SetVisible(visible);
                _drifts.Add(drift);
                continue;
            }

            drift.SetVisible(visible);
            double dx = w.Left - drift.Left;
            double dy = w.Top - drift.Top;
            double seconds = Math.Max(dt, 1.0 / 240.0);
            drift.LastSpeed = Math.Sqrt(dx * dx + dy * dy) / Math.Max(dt, 1.0 / 120.0);

            if (Math.Abs(dx) > JumpDistance || Math.Abs(dy) > JumpDistance)
            {
                if (drift.HasSnow)
                {
                    int bias = dx > 0 ? -1 : (dx < 0 ? 1 : 0);
                    Shed(drift, drift.Volume, 0, 0, 0, bias);
                }
                drift.ResetMotion(w.Left, w.Top, w.Right);
            }
            else
            {
                drift.MoveTo(w.Left, w.Top, w.Right);
            }
            drift.LastVX = dx / seconds;
            drift.LastVY = dy / seconds;
        }

        for (int i = _drifts.Count - 1; i >= 0; i--)
        {
            var drift = _drifts[i];
            if (drift.Owner == IntPtr.Zero) continue;
            if (seen.Contains(drift.Owner))
            {
                drift.MissingFor = 0;
                continue;
            }
            drift.MissingFor += dt;
            if (drift.MissingFor < MissingGrace) continue;
            Shed(drift, drift.Volume, 0.15, drift.LastVX, drift.LastVY, 0);
            _drifts.RemoveAt(i);
        }
    }

    public void Update(double dt)
    {
        if (dt <= 0) return;
        _time += dt;

        if (_clearRequested)
        {
            _clearRequested = false;
            _flakes.Clear();
            _recycleIndex = 0;
            for (int i = 0; i < _drifts.Count; i++)
            Shed(_drifts[i], _drifts[i].Volume, 0.15, _drifts[i].LastVX, _drifts[i].LastVY, 0, true);
            ResetDrifts();
        }
        if (_replaceParticles)
        {
            _replaceParticles = false;
            _flakes.Clear();
            _chunks.Clear();
            _spawnAcc = 0;
        }
        if (_pendingDriftDepth)
        {
            _pendingDriftDepth = false;
            ApplyDriftDepthLimit();
        }

        Audio?.Tick(dt);
        double level = Audio?.Level ?? 0;
        double pulse = Audio?.Pulse ?? 0;
        double flux = Audio?.Flux ?? 0;
        BassLevel = level;
        double kick = Math.Clamp(Math.Max(pulse, flux * 0.9) * Math.Clamp(BassReaction, 0, 1) * 3.5, 0, 1);
        double impact = Math.Max(0, kick - _prevKick);
        _prevKick = kick;
        BassKick = kick;

        if (FrostEnabled && ShowDrifts) FrostAmount = Math.Min(1.0, FrostAmount + dt / FrostGrowSeconds);
        else FrostAmount = Math.Max(0.0, FrostAmount - dt / FrostFadeSeconds);

        double intensity = Math.Clamp(Intensity * Math.Max(0.1, ModeIntensityBoost), 0.05, 6.0);
        _windTimer -= dt;
        if (_windTimer <= 0)
        {
            _windTimer = 7.0 + _rand.NextDouble() * 9.0;
            _windTarget = _rand.NextDouble() * 2.0 - 1.0;
        }
        _windValue += (_windTarget - _windValue) * (1.0 - Math.Exp(-dt / 5.0));
        double swing = Math.Clamp(WindSwing, 0, 1) * (7.0 + 11.0 * intensity);
        WindNow = Wind + _windValue * swing;

        double rate = 45.0 * Intensity * Math.Max(0.1, ModeIntensityBoost);
        if (Falling != FallingKind.Snow) rate *= 0.55;
        if (Storm) rate *= 1.55;
        _spawnAcc += dt * rate;
        if (_spawnAcc > 12) _spawnAcc = 12;
        int guard = 0;
        while (_spawnAcc >= 1.0 && guard < 64 && _flakes.Count < MaxFlakes)
        {
            _spawnAcc -= 1.0;
            Spawn();
            guard++;
        }

        UpdateStorm(dt);

        if (impact > 0.03)
        {
            for (int i = 0; i < _drifts.Count; i++)
            {
                var drift = _drifts[i];
                if (drift.HasSnow) BassBreak(drift, kick);
            }
        }

        double gust = (4.0 * Math.Sin(_time * 0.19) + 2.5 * Math.Sin(_time * 0.47 + 1.7)) * (0.6 + 0.4 * intensity);
        int write = 0;
        int count = _flakes.Count;
        for (int read = 0; read < count; read++)
        {
            var f = _flakes[read];
            if (UpdateFlake(ref f, dt, gust, kick, impact)) _flakes[write++] = f;
        }
        if (write < count) _flakes.RemoveRange(write, count - write);

        if (WarmCursorActive) WarmAt(WarmCursorX, WarmCursorY, dt);

        double relaxStrength = Math.Min(1.0, dt * 60.0);
        foreach (var drift in _drifts)
        {
            ApplyMelt(drift, dt);
            drift.Step(dt);
            if (drift.BrokeOff)
            {
                drift.BreakVelocity(out double vx, out double vy);
                Shed(drift, drift.Volume, 1.0, vx, vy, 0);
                drift.Shedding = false;
            }
            else
            {
                StepShedding(drift, dt);
                PeelShaken(drift, dt);
            }
            _chunks.Clear();
            drift.TakeChunks(_chunks);
            for (int i = 0; i < _chunks.Count; i++) ReleaseChunk(drift, _chunks[i]);
            drift.Relax(relaxStrength);
            drift.TakeSpill(out double spillLeft, out double spillRight);
            if (spillLeft > 1.5) ReleaseEdge(drift, true, spillLeft);
            if (spillRight > 1.5) ReleaseEdge(drift, false, spillRight);
        }
    }

    /// <summary>
    /// Storm mode: random lightning hits an ordinary window. The bank on its ledge
    /// jumps and sheds snow, a flash is exposed to the renderer, and the host is
    /// asked to nudge the real window. Shell windows and fullscreen frames are skipped.
    /// </summary>
    private void UpdateStorm(double dt)
    {
        if (Flash > 0) Flash = Math.Max(0, Flash - dt * 2.6);
        if (!Storm)
        {
            _strikeTimer = 4.0;
            return;
        }

        _strikeTimer -= dt;
        if (_strikeTimer > 0) return;
        _strikeTimer = 5.0 + _rand.NextDouble() * 7.0;
        if (_windows.Count == 0) return;

        WindowRect? target = null;
        for (int attempt = 0; attempt < 12 && target == null; attempt++)
        {
            var candidate = _windows[_rand.Next(_windows.Count)];
            if (UnshakeableClasses.Contains(candidate.ClassName)) continue;
            if (candidate.Width < 120 || candidate.Height < 80) continue;
            if (candidate.Left <= 2 && candidate.Top <= 2
            && candidate.Right >= _width - 2 && candidate.Bottom >= Bottom - 2) continue;
            target = candidate;
        }
        if (target == null) return;

        double strength = 0.55 + _rand.NextDouble() * 0.45;
        double x = Math.Clamp(target.Left + target.Width * (0.15 + _rand.NextDouble() * 0.7), 0, _width);
        double y = Math.Clamp(target.Top + target.Height * (0.10 + _rand.NextDouble() * 0.35), Top, Bottom);

        Flash = 1.0;
        FlashX = x;
        FlashY = y;
        FlashSeed = ++_flashSeed;

        for (int i = 0; i < _drifts.Count; i++)
        {
            var drift = _drifts[i];
            if (drift.Owner != target.Handle || !drift.HasSnow) continue;
            drift.Shake(4.0 + 4.0 * strength);
            BassBreak(drift, 0.7 + 0.3 * strength);
        }

        LightningStruck?.Invoke(new LightningStrike(target.Handle, x, y, strength));
    }

    /// <summary>
    /// Melt modes:
    /// 30/60/120/600 - a bank starts dissolving once it has existed for that long,
    /// and disappears at roughly that pace;
    /// Off (0) - no timer: banks only melt when a heap grows past a comfortable
    /// depth, so falling snow never stops and the screen cannot bury itself.
    /// </summary>
    private void ApplyMelt(SnowDrift drift, double dt)
    {
        if (!Melt) return;
        if (!drift.HasSnow) return;

        if (MeltAfterSeconds > 0)
        {
            if (_time - drift.Born < MeltAfterSeconds) return;
            // ~97% gone after the selected delay, regardless of heap size.
            drift.Melt(dt, 3.0 / MeltAfterSeconds);
            return;
        }

        double limit = Math.Max(2.0, drift.Depth * 0.55);
        double peak = drift.Peak;
        if (peak <= limit) return;
        double excess = Math.Clamp((peak - limit) / limit, 0, 3);
        drift.Melt(dt, 0.10 + 0.45 * excess);
    }

    /// <summary>Melts flakes and settled banks inside the warm cursor halo.</summary>
    private void WarmAt(double x, double y, double dt)
    {
        double radius = WarmCursorRadius;
        double radiusSq = radius * radius;

        int count = _flakes.Count;
        for (int i = 0; i < count; i++)
        {
            var f = _flakes[i];
            if (f.MoteLife > 0) continue;
            double dx = f.X - x;
            double dy = f.Y - y;
            double distSq = dx * dx + dy * dy;
            if (distSq >= radiusSq) continue;

            double falloff = 1.0 - Math.Sqrt(distSq) / radius;
            double mote = 0.10 + 0.14 * falloff;
            f.MoteLife = mote;
            f.VX = dx * 0.5 + (dx >= 0 ? 1 : -1) * (10 + 30 * falloff);
            f.VY = -30 - 70 * falloff;
            f.Alpha = Math.Min(f.Alpha, 0.45);
            f.Lump = false;
            f.Volume = 0;
            _flakes[i] = f;
        }

        for (int i = 0; i < _drifts.Count; i++)
            _drifts[i].MeltAt(x, y, radius, dt);
    }

    private double NextWet() => Math.Clamp(_wetness + (_rand.NextDouble() - 0.5) * 0.25, 0, 1);

    private void BassBreak(SnowDrift drift, double kick)
    {
        if (!drift.HasSnow) return;
        double fraction = Math.Clamp(0.5 + 0.4 * kick, 0, 0.9);
        double volume = drift.Volume * fraction;
        if (volume < 1.0) return;
        double lift = -(240.0 + 460.0 * kick);
        Shed(drift, volume, 1.0, (_rand.NextDouble() - 0.5) * 120.0, lift, 0);
    }

        private void Splash(double x, double y, double vx, double wet)
    {
        int n = 3 + _rand.Next(3);
        for (int i = 0; i < n; i++)
        {
            var m = NewFlake(ParticlePreset.Powder, x + (_rand.NextDouble() - 0.5) * 3.0, y, wet);
            m.R = 0.4 + _rand.NextDouble() * 0.8;
            m.Volume = 0;
            m.Alpha = 0.5 + _rand.NextDouble() * 0.25;
            m.MoteLife = 0.25 + _rand.NextDouble() * 0.35;
            double spread = (_rand.NextDouble() - 0.5) * 2.0;
            m.VX = vx * 0.25 + spread * 130;
            m.VY = -(80 + _rand.NextDouble() * 200);
            m.SwayAmp = 0;
            m.SwaySpeed = 0;
            AddFlake(m);
        }
    }

    private void PeelShaken(SnowDrift drift, double dt)
    {
        if (drift.Owner == IntPtr.Zero) return;
        if (drift.Agitation <= Shaking || !drift.HasSnow) return;
        double rate = Math.Min(1.2, 0.15 * (drift.Agitation - Shaking));
        int picks = (int)(drift.Heights.Length * rate * dt * 3.0 + _rand.NextDouble());
        if (picks <= 0) return;
        drift.BreakVelocity(out double cvx, out double cvy);
        double fixedR = Math.Clamp(Math.Sqrt(FixedPiece / Math.PI), 0.6, 2.2);
        for (int p = 0; p < picks; p++)
        {
            int col = _rand.Next(drift.Heights.Length);
            double h = drift.Heights[col];
            if (h <= 0.2) continue;
            double amount = Math.Min(h, FixedPiece / SnowDrift.ColumnWidth);
            drift.Heights[col] = h - amount;
            double x = drift.SurfaceLeft + (col + 0.5) * SnowDrift.ColumnWidth;
            double y = drift.SurfaceTop - h + amount;
            var f = NewFlake(ParticlePreset.Lump, x, y, 0);
            f.R = fixedR * (0.8 + _rand.NextDouble() * 0.4);
            f.Volume = FixedPiece;
            f.Alpha = 0.95;
            f.IgnoreOwner = drift.Owner;
            f.Lump = true;
            f.FallSpeed = 0;
            f.SwayAmp = 0;
            f.SwaySpeed = 0;
            double dirBoost = Math.Sign(cvx) * Math.Min(120, Math.Abs(cvx) * 0.4);
            f.VX = cvx + (_rand.NextDouble() - 0.5) * 160 + dirBoost;
            f.VY = cvy - (50 + _rand.NextDouble() * 150);
            AddFlake(f);
        }
    }

    private void StepShedding(SnowDrift drift, double dt)
    {
        if (drift.Owner == IntPtr.Zero) return;
        double vx = drift.TrackVX;
        double vy = drift.TrackVY;
        double speed = Math.Sqrt(vx * vx + vy * vy);
        if (drift.Shedding)
        {
            if (speed < 350) drift.Shedding = false;
        }
        else if (speed > 500)
        {
            drift.Shedding = true;
        }
        if (!drift.Shedding || !drift.HasSnow) return;
        double dV = drift.Volume * Math.Min(8.0, (speed - 500) * 0.006) * dt;
        if (dV < 0.3) return;
        int bias = vx > 0 ? -1 : (vx < 0 ? 1 : 0);
        Shed(drift, dV, 0.6, vx, vy, bias);
    }

    private void AddFlake(Flake f)
    {
        if (_flakes.Count < MaxFlakes)
        {
            _flakes.Add(f);
            return;
        }
        if (_recycleIndex >= _flakes.Count) _recycleIndex = 0;
        _flakes[_recycleIndex] = f;
        _recycleIndex++;
    }

    private Flake NewFlake(ParticlePreset preset, double x, double y, double wet)
    {
        var data = ParticlePresetData.Of(preset);
        return new Flake
        {
            X = x,
            Y = y,
            PrevX = x,
            PrevY = y,
            R = data.Radius(_rand),
            FallSpeed = data.Fall(_rand),
            Alpha = data.Alpha(_rand),
            Phase = _rand.NextDouble() * Math.PI * 2,
            SwayAmp = data.Sway(_rand),
            SwaySpeed = data.SwaySpeed(_rand),
            Preset = preset,
            Wet = wet,
            Spin = _rand.NextDouble() * Math.PI * 2,
            SpinSpeed = preset.IsLeaf() ? (_rand.NextDouble() * 2.0 - 1.0) * 1.8 : 0,
            NoLanding = false,
        };
    }

    private void Spawn()
    {
        if (_flakes.Count >= MaxFlakes) return;

        if (Falling != FallingKind.Snow)
        {
            var leafPreset = Falling == FallingKind.Sakura
            ? ParticlePreset.Sakura : ParticlePreset.Leaf;
            var leaf = NewFlake(leafPreset, _rand.NextDouble() * Math.Max(10, Width), 0, 0);
            leaf.FallSpeed *= Math.Max(0.1, SpeedMultiplier * ModeSpeedBoost);
            leaf.SwayAmp *= 1.15;
            leaf.Y = Top - leaf.R - _rand.NextDouble() * 40;
            leaf.PrevY = leaf.Y;
            leaf.VY = leaf.FallSpeed * 0.4;
            AddFlake(leaf);
            return;
        }

        double u = _rand.NextDouble();
        ParticlePreset preset;
        if (Storm)
        {
            preset = u < 0.72 ? ParticlePreset.Blizzard
            : u < 0.93 ? ParticlePreset.Far
            : ParticlePreset.Mid;
        }
        else
        {
            preset = u < 0.62 ? ParticlePreset.Far
            : u < 0.92 ? ParticlePreset.Mid
            : ParticlePreset.Near;
        }
        double wet = NextWet();
        var f = NewFlake(preset, _rand.NextDouble() * Math.Max(10, Width), 0, wet);
        double speedFactor = Math.Max(0.1, SpeedMultiplier * ModeSpeedBoost);
        f.FallSpeed *= speedFactor * (1.0 + wet * 2.8);
        f.SwayAmp *= (1.0 - wet * 0.9);
        f.SwaySpeed *= (1.0 + wet * 1.5);
        if (Storm)
        {
            f.Alpha *= 0.92;
            f.SwayAmp *= 1.6;
            f.SwaySpeed *= 1.35;
            f.VX = 6.0 + _rand.NextDouble() * 14.0;
        }
        f.Y = Top - f.R - _rand.NextDouble() * 40;
        f.VY = f.FallSpeed;
        f.PrevY = f.Y;
        AddFlake(f);
    }

    private bool UpdateFlake(ref Flake f, double dt, double gust, double kick, double impact)
    {
        if (f.IgnoreOwner != IntPtr.Zero && f.VY >= 0) f.IgnoreOwner = IntPtr.Zero;
        f.PrevX = f.X;
        f.PrevY = f.Y;

        if (f.Preset.IsLeaf())
        {
            f.Spin += f.SpinSpeed * dt;
            if (f.LeafFade > 0)
            {
                f.LeafFade -= dt * 0.40;
                f.Alpha = Math.Clamp(f.LeafFade, 0, 1) * f.LeafBaseAlpha;
                f.SpinSpeed *= Math.Exp(-dt * 2.5);
                f.X += WindNow * dt * 0.03;
                return f.LeafFade > 0 && f.Alpha > 0.01;
            }

            double leafPrevBottom = f.Y + f.R;
            double flutter = Math.Sin(_time * f.SwaySpeed * 1.3 + f.Phase) * f.SwayAmp;
            f.VX *= Math.Exp(-dt * 1.4);
            f.VY += (f.FallSpeed * 1.15 - f.VY) * (1.0 - Math.Exp(-dt * 3.0));
            f.X += (f.VX + flutter + WindNow * 0.7 + gust * 0.4) * dt;
            f.Y += f.VY * dt;

            double leafMargin = f.R + 6.0;
            if (f.X < -leafMargin)
            {
                f.X += Width + leafMargin * 2.0;
                f.PrevX = f.X;
            }
            else if (f.X > Width + leafMargin)
            {
                f.X -= Width + leafMargin * 2.0;
                f.PrevX = f.X;
            }

            double leafBottom = f.Y + f.R;
            SnowDrift? leafTarget = FindLanding(f, leafPrevBottom, leafBottom);
            if (leafTarget != null)
            {
                double surface = leafTarget.SurfaceTop - leafTarget.HeightAtWorld(f.X);
                f.Y = surface - f.R * 0.35;
                f.PrevY = f.Y;
                f.VX = 0;
                f.VY = 0;
                f.LeafFade = 1.0;
                f.LeafBaseAlpha = f.Alpha;
                return true;
            }
            if (f.Y > Bottom) return false;
            return true;
        }

        if (f.MoteLife > 0)
        {
            f.MoteLife -= dt;
            bool droplet = f.Wet >= WetThreshold;
            double damp = droplet ? 1.1 : 3.2;
            f.VX *= Math.Exp(-dt * damp);
            f.VY *= Math.Exp(-dt * damp);
            f.VY += (droplet ? 1150 : 30) * dt;
            f.VY -= impact * 220;
            f.X += (f.VX + WindNow * 0.4) * dt;
            f.Y += f.VY * dt;
            f.Alpha *= Math.Exp(-dt * 2.5);
            return f.MoteLife > 0 && f.Alpha > 0.02;
        }

        double prevBottom = f.Y + f.R;

        if (f.Lump)
        {
            f.VY += 2500 * dt;
            f.VY -= kick * 300 * dt;
            f.VY -= impact * 420;
            f.X += f.VX * dt;
            f.Y += f.VY * dt;
            f.VX *= Math.Exp(-dt * 1.2);
            double newBottom = f.Y + f.R;
            SnowDrift? target = FindLanding(f, prevBottom, newBottom);
            if (target != null)
            {
                double volume = f.Volume > 0 ? f.Volume : Math.PI * f.R * f.R;
                target.Add(f.X - target.SurfaceLeft, volume);
                double surface = target.SurfaceTop - target.HeightAtWorld(f.X);
                double hit = Math.Max(0, f.VY);
                if (hit > 500 && volume > 40)
                Puff(f.X, surface, f.VX * 0.3, -hit * 0.1, volume * 0.08);
                return false;
            }
            if (f.Y > Bottom)
            {
                if (!ShowDrifts || f.NoLanding) return false;
                var ground = _drifts.Count > 0 ? _drifts[0] : null;
                if (ground != null && ground.Owner == IntPtr.Zero)
                {
                    double volume = f.Volume > 0 ? f.Volume : Math.PI * f.R * f.R;
                    ground.Add(f.X - ground.SurfaceLeft, volume);
                }
                return false;
            }
            if (f.X < 0) { f.X = 0; f.VX = Math.Abs(f.VX) * 0.3; }
            if (f.X > Width) { f.X = Width; f.VX = -Math.Abs(f.VX) * 0.3; }
            return true;
        }

        double sway = Math.Sin(_time * f.SwaySpeed * 1.2 + f.Phase) * f.SwayAmp;
        f.VX *= Math.Exp(-dt * 2.0);
        f.VY += (f.FallSpeed * 1.5 - f.VY) * (1.0 - Math.Exp(-dt * 4.0));
        if (impact > 0.001 && f.Wet < WetThreshold)
        {
            f.VY -= impact * (320 + 520 * f.Alpha);
            f.VX += impact * Math.Sin(f.Phase * 7.3) * 300;
        }
        if (kick > 0.05 && f.Wet < WetThreshold) f.VY -= kick * 300 * dt;
        f.X += (f.VX + sway + WindNow + gust) * dt * 1.3;
        f.Y += f.VY * dt;

        double margin = f.R + 6.0;
        if (f.X < -margin)
        {
            f.X += Width + margin * 2.0;
            f.PrevX = f.X;
        }
        else if (f.X > Width + margin)
        {
            f.X -= Width + margin * 2.0;
            f.PrevX = f.X;
        }

        double newBottom2 = f.Y + f.R;
        SnowDrift? target2 = FindLanding(f, prevBottom, newBottom2);
        if (target2 != null)
        {
            double surface = target2.SurfaceTop - target2.HeightAtWorld(f.X);
            if (f.Wet >= WetThreshold)
            {
                Splash(f.X, surface, f.VX, f.Wet);
                return false;
            }
            double volume = f.Volume > 0 ? f.Volume : Math.PI * f.R * f.R;
            target2.Add(f.X - target2.SurfaceLeft, volume);
            return false;
        }
        if (f.Y > Bottom)
        {
            if (!ShowDrifts || f.NoLanding) return false;
            if (f.Wet >= WetThreshold)
            {
                Splash(f.X, Bottom, f.VX, f.Wet);
                return false;
            }
            var ground = _drifts.Count > 0 ? _drifts[0] : null;
            if (ground != null && ground.Owner == IntPtr.Zero)
            {
                double volume = f.Volume > 0 ? f.Volume : Math.PI * f.R * f.R;
                ground.Add(f.X - ground.SurfaceLeft, volume);
            }
            return false;
        }
        return true;
    }

    private List<(double Left, double Right)> VisibleSegments(int index)
    {
        var w = _windows[index];
        var segments = _segmentsA;
        segments.Clear();
        segments.Add((0, w.Width));
        // The taskbar is a shell surface, not a window ledge hidden by apps.
        if (IsTaskbar(w)) return segments;
        List<(double Left, double Right)> scratch = _segmentsB;
        for (int j = 0; j < index; j++)
        {
            var above = _windows[j];
            // Topmost HUDs/panels are painted under the snow; they do not really
            // cover the ledge and must not cut a hole in the middle of it.
            if (above.Topmost) continue;
            if (above.Bottom <= w.Top - EffectiveDepth(false) * 1.15) continue;
            if (above.Top >= w.Top) continue;
            double left = above.Left - w.Left;
            double right = above.Right - w.Left;
            if (right <= 0 || left >= w.Width) continue;
            // A frame only a few pixels inside the target is the same ledge after
            // restore/shake, not a real occluder.
            if (left > 0 && left < 10 && right > w.Width - 10 && right < w.Width) continue;
            scratch.Clear();
            var remaining = scratch;
            foreach (var (segLeft, segRight) in segments)
            {
                if (right <= segLeft || left >= segRight)
                {
                    remaining.Add((segLeft, segRight));
                    continue;
                }
                if (left > segLeft) remaining.Add((segLeft, left));
                if (right < segRight) remaining.Add((right, segRight));
            }
            segments = scratch;
            scratch = _segmentsA;
            if (segments.Count == 0) break;
        }
        return segments;
    }

    private SnowDrift? FindLanding(Flake f, double prevBottom, double newBottom)
    {
        if (!ShowDrifts || f.NoLanding) return null;
        SnowDrift? target = null;
        double highest = double.PositiveInfinity;
        foreach (var drift in _drifts)
        {
            if (f.Lump && f.IgnoreOwner != IntPtr.Zero && drift.Owner == f.IgnoreOwner)
            {
                if (f.VY < 0) continue;
            }
            if (f.X + f.R <= drift.SurfaceLeft || f.X - f.R >= drift.SurfaceRight) continue;
            if (!drift.IsVisibleAtWorld(f.X)) continue;
            double surface = drift.SurfaceTop - drift.HeightAtWorld(f.X);
            if (surface < 2) continue;
            if (surface + 0.5 < prevBottom) continue;
            if (surface > newBottom + 0.5) continue;
            if (surface < highest)
            {
                highest = surface;
                target = drift;
            }
        }
        return target;
    }

    private void ReleaseChunk(SnowDrift drift, SnowChunk chunk)
    {
        if (chunk.Volume < 0.4) return;
        double radius = Math.Clamp(Math.Sqrt(chunk.Volume / Math.PI), 0.6, 2.5);
        var lump = NewFlake(ParticlePreset.Lump, chunk.X, chunk.Y, 0);
        lump.R = radius;
        lump.Volume = chunk.Volume;
        lump.Alpha = 0.95;
        lump.IgnoreOwner = drift.Owner;
        lump.Lump = true;
        lump.FallSpeed = 0;
        lump.SwayAmp = 0;
        lump.SwaySpeed = 0;
        lump.VX = chunk.VX * 0.35;
        lump.VY = chunk.VY * 0.2;
        AddFlake(lump);
    }

    private void ReleaseEdge(SnowDrift drift, bool left, double volume)
    {
        if (volume < 0.5) return;
        int count = Math.Clamp((int)Math.Ceiling(volume / 8.0), 1, 4);
        double piece = volume / count;
        double r = Math.Clamp(Math.Sqrt(piece / Math.PI), 0.6, 2.0);
        double x = left ? drift.SurfaceLeft + 0.5 : drift.SurfaceRight - 0.5;
        double y = drift.SurfaceTop - 0.5;
        for (int i = 0; i < count; i++)
        {
            var f = NewFlake(ParticlePreset.Powder,
            x + (_rand.NextDouble() - 0.5) * 4,
            y - _rand.NextDouble() * 2, 0);
            f.R = r;
            f.Volume = piece;
            f.Alpha = 0.8;
            f.IgnoreOwner = drift.Owner;
            f.FallSpeed = 90 + _rand.NextDouble() * 60;
            f.VX = (left ? -1 : 1) * (6 + _rand.NextDouble() * 12) + drift.TrackVX * 0.2;
            f.VY = 8 + _rand.NextDouble() * 10;
            f.SwayAmp = 2 + _rand.NextDouble() * 6;
            f.SwaySpeed = 0.6 + _rand.NextDouble() * 1.2;
            AddFlake(f);
        }
    }

    private void Shed(SnowDrift drift, double volume, double inherit, double vx, double vy, int edgeBias,
    bool noLanding = false)
    {
        if (volume <= 0.2) return;
        double total = drift.Volume;
        if (total <= 0.2) return;
        if (volume > total) volume = total;
        vx = Math.Clamp(vx, -1200, 1200);
        vy = Math.Clamp(vy, -1200, 1200);
        int count = Math.Clamp((int)Math.Ceiling(volume / FixedPiece), 2, 600);
        var xs = new double[count];
        var ys = new double[count];
        for (int i = 0; i < count; i++)
        {
            double localX = edgeBias != 0 ? SampleColumnBias(drift, edgeBias) : SampleColumn(drift);
            double depth = drift.HeightAt(localX);
            xs[i] = drift.SurfaceLeft + localX;
            ys[i] = drift.SurfaceTop - depth * _rand.NextDouble();
        }
        double removed = drift.RemoveVolume(volume, edgeBias);
        if (removed <= 0.01) return;
        double baseRadius = Math.Clamp(Math.Sqrt(FixedPiece / Math.PI), 0.6, 2.2);
        for (int i = 0; i < count; i++)
        {
            double r = baseRadius * (0.7 + _rand.NextDouble() * 0.6);
            double inheritScale = 0.7 + _rand.NextDouble() * 0.3;
            var f = NewFlake(ParticlePreset.Lump, xs[i], ys[i] - r - 0.5, 0);
            f.R = r;
            f.Volume = FixedPiece;
            f.Alpha = 0.95;
            f.IgnoreOwner = drift.Owner;
            f.Lump = true;
            f.FallSpeed = 0;
            f.SwayAmp = 0;
            f.SwaySpeed = 0;
            f.VX = vx * inherit * inheritScale + (_rand.NextDouble() - 0.5) * 160;
            double rawVY = vy * inherit * inheritScale + (_rand.NextDouble() - 0.5) * 110;
            f.VY = vy < -80 ? rawVY : Math.Max(0, rawVY);
            f.NoLanding = noLanding;
            AddFlake(f);
        }
    }

    private double SampleColumnBias(SnowDrift drift, double bias)
    {
        int n = drift.Heights.Length;
        if (n == 0) return 0;
        double width = n * SnowDrift.ColumnWidth;
        double u = _rand.NextDouble();
        double localX = bias > 0 ? width * (0.7 + u * 0.3) : width * u * 0.3;
        return Math.Clamp(localX, 0, width - 0.001);
    }

    private void Puff(double x, double y, double vx, double vy, double volume)
    {
        if (volume <= 0.2) return;
        int count = Math.Clamp((int)Math.Ceiling(volume / 6.0), 1, 8);
        double baseRadius = Math.Clamp(Math.Sqrt(volume / count / Math.PI), 0.6, 3.0);
        for (int i = 0; i < count; i++)
        {
            var f = NewFlake(ParticlePreset.Powder,
            x + (_rand.NextDouble() - 0.5) * 18,
            y - _rand.NextDouble() * 6, 0);
            f.R = baseRadius * (0.7 + _rand.NextDouble() * 0.6);
            f.Volume = 0;
            f.Alpha = 0.18 + _rand.NextDouble() * 0.12;
            f.MoteLife = 0.45 + _rand.NextDouble() * 0.45;
            f.VX = vx * 0.12 + (_rand.NextDouble() - 0.5) * 30;
            f.VY = vy * 0.12 - 6 - _rand.NextDouble() * 22;
            f.SwayAmp = 0;
            f.SwaySpeed = 0;
            AddFlake(f);
        }
    }

    private double SampleColumn(SnowDrift drift)
    {
        int n = drift.Heights.Length;
        if (n == 0) return 0;
        double total = drift.Volume;
        if (total <= 0.001) return _rand.NextDouble() * n * SnowDrift.ColumnWidth;
        double pick = _rand.NextDouble() * total;
        double acc = 0;
        for (int i = 0; i < n; i++)
        {
            acc += drift.Heights[i] * SnowDrift.ColumnWidth;
            if (acc >= pick) return (i + 0.5) * SnowDrift.ColumnWidth;
        }
        return (n - 0.5) * SnowDrift.ColumnWidth;
    }

    private void ApplyDriftDepthLimit()
    {
        for (int i = 0; i < _drifts.Count; i++)
        {
            var drift = _drifts[i];
            double baseDepth = drift.Owner == IntPtr.Zero
            ? SnowDrift.MaxHeight : SnowDrift.LedgeDepth;
            drift.SetDepth(Math.Min(baseDepth, _driftHeightLimit));
        }
    }

    private void ResetDrifts()
    {
        _drifts.Clear();
        _ground = null;
        EnsureGround();
    }

    public void SetGround(double left, double bottom, double right)
    {
        if (right < left + SnowDrift.ColumnWidth) return;
        // The work area is re-read once a second. Skip the surface update when it
        // did not change: SetSurface resets a bank's motion and used to make the
        // ground twitch every second with an auto-hiding taskbar.
        if (_hasGround
        && Math.Abs(_groundLeft - left) < 0.01
        && Math.Abs(_groundBottom - bottom) < 0.01
        && Math.Abs(_groundRight - right) < 0.01) return;
        _groundLeft = left;
        _groundBottom = bottom;
        _groundRight = right;
        _hasGround = true;
        EnsureGround();
    }

    private void EnsureGround()
    {
        if (!ShowDrifts) return;
        if (_width <= 0 || Bottom <= Top) return;
        if (_ground == null)
        {
            _ground = new SnowDrift(IntPtr.Zero, string.Empty, _hasGround ? _groundLeft : 0,
            _hasGround ? _groundBottom : Bottom, _hasGround ? _groundRight : _width, EffectiveDepth(true),
            _rand.NextDouble() * Math.PI * 2, _rand.NextDouble() * Math.PI * 2);
            _ground.Born = _time;
            _drifts.Insert(0, _ground);
            return;
        }
        _ground.SetSurface(_hasGround ? _groundLeft : 0, _hasGround ? _groundBottom : Bottom,
        _hasGround ? _groundRight : _width);
    }

    private SnowDrift? FindDrift(IntPtr owner)
    {
        foreach (var drift in _drifts)
        {
            if (drift.Matches(owner)) return drift;
        }
        return null;
    }

    public void Spray(double x, double y, double vx, double vy)
    {
        double scale = Math.Clamp(_frameDt * 60.0, 0.25, 1.0);
        double speed = Math.Sqrt(vx * vx + vy * vy);
        double radius = 20.0 + Math.Min(30.0, speed * 0.015);
        SnowDrift? target = null;
        double targetSurface = double.MaxValue;
        double targetDistance = double.MaxValue;
        foreach (var drift in _drifts)
        {
            if (!drift.HasSnow) continue;
            if (x < drift.SurfaceLeft || x > drift.SurfaceRight) continue;
            double top = drift.SurfaceTop;
            double surface = top - drift.HeightAtWorld(x);
            if (y < surface - 15 || y > top + 20) continue;
            double distance = Math.Abs(y - surface);
            if (distance < targetDistance)
            {
                targetDistance = distance;
                targetSurface = surface;
                target = drift;
            }
        }

        if (target == null)
        {
            PushFlakes(x, y, vx, vy, radius, scale);
            return;
        }

        if (speed < 400)
        {
            target.Push(x, vx, _frameDt);
            PushFlakes(x, y, vx, vy, radius, scale);
        }
        else
        {
            double depth = (6.0 + Math.Min(10.0, speed * 0.005)) * scale;
            double removed = target.Shave(x, radius, depth);
            if (removed <= 0.1) return;
            int lumps = Math.Clamp((int)Math.Ceiling(removed / FixedPiece), 2, 24);
            double r = Math.Clamp(Math.Sqrt(FixedPiece / Math.PI), 0.6, 2.2);
            double launchVY = -Math.Min(550, speed * 0.35);
            double spreadX = Math.Sign(vx) * Math.Min(250, speed * 0.25);
            for (int i = 0; i < lumps; i++)
            {
                var lump = NewFlake(ParticlePreset.Lump,
                x + (_rand.NextDouble() - 0.5) * radius,
                targetSurface - r - 1.0, 0);
                lump.R = r * (0.8 + _rand.NextDouble() * 0.4);
                lump.Volume = FixedPiece;
                lump.Alpha = 0.95;
                lump.IgnoreOwner = target.Owner;
                lump.Lump = true;
                lump.FallSpeed = 0;
                lump.SwayAmp = 0;
                lump.SwaySpeed = 0;
                lump.VX = vx * 0.5 + spreadX + (_rand.NextDouble() - 0.5) * 120;
                lump.VY = launchVY + (_rand.NextDouble() - 0.5) * 80;
                AddFlake(lump);
            }
            int powderCount = Math.Clamp((int)(removed / 15), 2, 10);
            for (int i = 0; i < powderCount; i++)
            {
                var f = NewFlake(ParticlePreset.Powder,
                x + (_rand.NextDouble() - 0.5) * radius * 1.5,
                targetSurface - _rand.NextDouble() * 8, 0);
                f.R = 0.8 + _rand.NextDouble() * 1.2;
                f.Volume = 0;
                f.Alpha = 0.4 + _rand.NextDouble() * 0.2;
                f.MoteLife = 0;
                f.FallSpeed = 160 + _rand.NextDouble() * 140;
                f.VX = vx * 0.35 + spreadX * 0.4 + (_rand.NextDouble() - 0.5) * 60;
                f.VY = launchVY * 0.6 - 15 - _rand.NextDouble() * 30;
                f.SwayAmp = 2 + _rand.NextDouble() * 4;
                f.SwaySpeed = 0.5 + _rand.NextDouble() * 0.8;
                AddFlake(f);
            }
        }
    }

    private void PushFlakes(double x, double y, double vx, double vy, double radius, double scale)
    {
        double speed = Math.Sqrt(vx * vx + vy * vy);
        int count = _flakes.Count;
        for (int i = 0; i < count; i++)
        {
            var f = _flakes[i];
            if (f.MoteLife > 0) continue;
            double dx = f.X - x;
            double dy = f.Y - y;
            double distSq = dx * dx + dy * dy;
            double sumR = radius + f.R;
            if (distSq >= sumR * sumR) continue;
            double m = Math.Sqrt(distSq);
            if (m < 0.001) m = 0.001;
            double push = (15 + speed * 0.03) * scale;
            f.VX += (dx / m) * push + vx * 0.03 * scale;
            f.VY += (dy / m) * push * 0.4 - 4 * scale;
            _flakes[i] = f;
        }
    }

    public void Clear()
    {
        // The tray button runs on the UI thread; let the render thread turn the
        // banks into falling clumps instead of mutating the lists under it.
        _clearRequested = true;
    }
}