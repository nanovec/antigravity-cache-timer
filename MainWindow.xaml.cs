using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfMenuItem = System.Windows.Controls.MenuItem;

namespace AntigravityCacheTimer;

public sealed class AppConfig
{
    public int TtlSeconds { get; set; } = 300;
    public int WarningSeconds { get; set; } = 60;
    public int CriticalSeconds { get; set; } = 20;
    public int PollIntervalMs { get; set; } = 1500;
    public bool AlwaysOnTop { get; set; } = true;
    public List<string> WatchPaths { get; set; } = new();
    public double? WindowX { get; set; }
    public double? WindowY { get; set; }
}

public partial class MainWindow : Window
{
    private const string NanoVecUrl = "https://nanovec.dev";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _configPath;
    private AppConfig _config = new();
    private List<string> _watchedPaths = new();

    private DateTime _expiresAtUtc = DateTime.MinValue;
    private DateTime _lastSeenUtc = DateTime.MinValue;
    private DateTime? _lastResetLocal;
    private string _lastTrigger = "Not started";

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _pollTimer;

    private Forms.NotifyIcon? _trayIcon;
    private Icon? _currentTrayIconHandle;
    private Bitmap? _baseBrandBitmap;
    private string _lastTrayStateKey = "";

    private bool _isHovering;
    private bool _isDragging;
    private bool _didDrag;
    private System.Windows.Point _dragStartScreen;
    private double _windowStartLeft;
    private double _windowStartTop;

    // Palette
    private static readonly SolidColorBrush BgIdle = Freeze(0xEB, 0x14, 0x18, 0x20);
    private static readonly SolidColorBrush BgActive = Freeze(0xF0, 0x14, 0x1A, 0x22);
    private static readonly SolidColorBrush BgWarn = Freeze(0xF2, 0x26, 0x1D, 0x0E);
    private static readonly SolidColorBrush BgCrit = Freeze(0xF4, 0x2B, 0x12, 0x16);

    private static readonly SolidColorBrush BorderIdle = Freeze(0x45, 0x64, 0x74, 0x8B);
    private static readonly SolidColorBrush BorderActive = Freeze(0x66, 0x3F, 0xB9, 0x50);
    private static readonly SolidColorBrush BorderWarn = Freeze(0xCC, 0xF0, 0xB4, 0x29);
    private static readonly SolidColorBrush BorderCrit = Freeze(0xE0, 0xF8, 0x51, 0x49);
    private static readonly SolidColorBrush BorderHover = Freeze(0xAA, 0xE6, 0xED, 0xF3);

    private static readonly SolidColorBrush LinkNormal = Freeze(0xFF, 0x79, 0xA8, 0xD0);
    private static readonly SolidColorBrush LinkHover = Freeze(0xFF, 0xA5, 0xD6, 0xFF);

    private static readonly MediaColor ColIdle = MediaColor.FromRgb(0x6E, 0x76, 0x81);
    private static readonly MediaColor ColActive = MediaColor.FromRgb(0x3F, 0xB9, 0x50);
    private static readonly MediaColor ColWarn = MediaColor.FromRgb(0xF0, 0xB4, 0x29);
    private static readonly MediaColor ColCrit = MediaColor.FromRgb(0xF8, 0x51, 0x49);

    public MainWindow()
    {
        InitializeComponent();

        var baseDir = AppContext.BaseDirectory;
        _configPath = Path.Combine(baseDir, "config.json");

        LoadBrandBitmap();
        LoadConfig();
        _watchedPaths = ResolveWatchTargets();
        Topmost = _config.AlwaysOnTop;

        SetupContextMenu();
        SetupTrayIcon();

        Loaded += (_, _) =>
        {
            PositionWindow();
            SyncInitialSessionState();
            UpdateVisuals();
        };

        Closing += (_, _) => CleanupTray();

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _uiTimer.Tick += (_, _) => UpdateVisuals();
        _uiTimer.Start();

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(500, _config.PollIntervalMs)) };
        _pollTimer.Tick += (_, _) => CheckSessionUpdates();
        _pollTimer.Start();
    }

    private static SolidColorBrush Freeze(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(MediaColor.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private void LoadBrandBitmap()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/nanovec.png"));
            if (res?.Stream is not null)
            {
                using var s = res.Stream;
                _baseBrandBitmap = new Bitmap(s);
            }
        }
        catch
        {
            _baseBrandBitmap = null;
        }
    }

    private static void OpenNanoVecSite()
    {
        try
        {
            Process.Start(new ProcessStartInfo(NanoVecUrl) { UseShellExecute = true });
        }
        catch
        {
            // Ignore browser launch errors
        }
    }

    private void LoadConfig()
    {
        if (File.Exists(_configPath))
        {
            try
            {
                var json = File.ReadAllText(_configPath);
                var parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (parsed is not null)
                {
                    parsed.TtlSeconds = Math.Max(10, parsed.TtlSeconds);
                    parsed.WarningSeconds = Math.Max(0, parsed.WarningSeconds);
                    parsed.CriticalSeconds = Math.Max(0, parsed.CriticalSeconds);
                    parsed.PollIntervalMs = Math.Max(500, parsed.PollIntervalMs);
                    parsed.WatchPaths ??= new List<string>();
                    _config = parsed;
                    return;
                }
            }
            catch
            {
                // Fall back to defaults on invalid JSON
            }
        }
        SaveConfig();
    }

    private void SaveConfig()
    {
        try
        {
            var json = JsonSerializer.Serialize(_config, JsonOptions);
            File.WriteAllText(_configPath, json);
        }
        catch
        {
            // Ignore write errors
        }
    }

    private void PositionWindow()
    {
        var wa = SystemParameters.WorkArea;
        if (_config.WindowX.HasValue && _config.WindowY.HasValue)
        {
            var x = _config.WindowX.Value;
            var y = _config.WindowY.Value;
            if (x >= SystemParameters.VirtualScreenLeft - 40 &&
                x <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 40 &&
                y >= SystemParameters.VirtualScreenTop - 20 &&
                y <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 20)
            {
                Left = x;
                Top = y;
                return;
            }
        }

        Left = wa.Right - ActualWidth - 8;
        Top = wa.Bottom - ActualHeight - 6;
    }

    private static string ExpandUserPath(string input)
    {
        var p = input.Trim();
        if (string.IsNullOrEmpty(p)) return "";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (p == "~") p = home;
        else if (p.StartsWith("~/") || p.StartsWith(@"~\")) p = Path.Combine(home, p[2..]);
        return Environment.ExpandEnvironmentVariables(p);
    }

    private List<string> ResolveWatchTargets()
    {
        var candidates = new List<string>();
        if (_config.WatchPaths.Count > 0)
        {
            foreach (var raw in _config.WatchPaths)
            {
                var expanded = ExpandUserPath(raw);
                if (!string.IsNullOrWhiteSpace(expanded)) candidates.Add(expanded);
            }
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            candidates.Add(Path.Combine(home, ".gemini", "antigravity", "conversations"));
            candidates.Add(Path.Combine(home, ".gemini", "antigravity-ide", "conversations"));
        }

        var existing = new List<string>();
        foreach (var c in candidates)
        {
            if (Directory.Exists(c) || File.Exists(c))
            {
                existing.Add(c);
            }
        }
        return existing;
    }

    /// <summary>
    /// Reads only file metadata (LastWriteTimeUtc). Never opens or reads any file contents.
    /// </summary>
    private static (DateTime LastWriteUtc, string FileName) GetLatestMtime(List<string> targets)
    {
        var latestUtc = DateTime.MinValue;
        var latestName = "";

        foreach (var target in targets)
        {
            try
            {
                if (File.Exists(target))
                {
                    var fi = new FileInfo(target);
                    if (fi.LastWriteTimeUtc > latestUtc)
                    {
                        latestUtc = fi.LastWriteTimeUtc;
                        latestName = fi.Name;
                    }
                }
                else if (Directory.Exists(target))
                {
                    var di = new DirectoryInfo(target);
                    foreach (var fi in di.EnumerateFiles())
                    {
                        try
                        {
                            if (fi.LastWriteTimeUtc > latestUtc)
                            {
                                latestUtc = fi.LastWriteTimeUtc;
                                latestName = fi.Name;
                            }
                        }
                        catch
                        {
                            // Ignore transient SQLite WAL/journal files
                        }
                    }
                }
            }
            catch
            {
                // Ignore inaccessible paths
            }
        }

        return (latestUtc, latestName);
    }

    private void SyncInitialSessionState()
    {
        if (_watchedPaths.Count == 0) return;
        var (latestUtc, fileName) = GetLatestMtime(_watchedPaths);
        if (latestUtc > DateTime.MinValue)
        {
            _lastSeenUtc = latestUtc;
            if ((DateTime.UtcNow - latestUtc).TotalSeconds < _config.TtlSeconds)
            {
                ResetTimer($"Auto: {fileName}", latestUtc);
            }
        }
    }

    private void CheckSessionUpdates()
    {
        if (_watchedPaths.Count == 0)
        {
            _watchedPaths = ResolveWatchTargets();
            if (_watchedPaths.Count == 0) return;
        }

        var (latestUtc, fileName) = GetLatestMtime(_watchedPaths);
        if (latestUtc > _lastSeenUtc)
        {
            _lastSeenUtc = latestUtc;
            ResetTimer($"Auto: {fileName}", latestUtc);
        }
    }

    private void ResetTimer(string reason, DateTime? baseUtc = null)
    {
        var origin = baseUtc ?? DateTime.UtcNow;
        _expiresAtUtc = origin.AddSeconds(_config.TtlSeconds);
        _lastTrigger = reason;
        _lastResetLocal = origin.ToLocalTime();
        UpdateVisuals();
    }

    private void ClearTimer()
    {
        _expiresAtUtc = DateTime.MinValue;
        _lastTrigger = "Cleared";
        _lastResetLocal = null;
        UpdateVisuals();
    }

    private static string FormatCountdown(double seconds)
    {
        var clamped = Math.Max(0, (int)Math.Ceiling(seconds));
        return $"{clamped / 60}:{clamped % 60:D2}";
    }

    private void UpdateVisuals()
    {
        string stateKey;
        string stateLabel;
        MediaColor accentColor;
        SolidColorBrush bgBrush;
        SolidColorBrush borderBrush;
        double ratio = 0.0;

        if (_expiresAtUtc == DateTime.MinValue)
        {
            stateKey = "idle";
            stateLabel = "Idle";
            accentColor = ColIdle;
            bgBrush = BgIdle;
            borderBrush = BorderIdle;
            StateTag.Text = "CACHE";
            StateTag.Foreground = Freeze(0xFF, 0x8B, 0x94, 0x9E);
            TimerText.Text = "--:--";
            ratio = 0.0;
        }
        else
        {
            var remaining = (_expiresAtUtc - DateTime.UtcNow).TotalSeconds;
            if (remaining <= 0)
            {
                stateKey = "expired";
                stateLabel = "Expired";
                accentColor = ColCrit;
                bgBrush = BgCrit;
                borderBrush = BorderCrit;
                StateTag.Text = "EXPIRED";
                StateTag.Foreground = Freeze(0xFF, 0xFF, 0xA1, 0x98);
                TimerText.Text = "0:00";
                ratio = 0.0;
            }
            else if (remaining <= _config.CriticalSeconds)
            {
                stateKey = "crit";
                stateLabel = "Critical";
                accentColor = ColCrit;
                bgBrush = BgCrit;
                borderBrush = BorderCrit;
                StateTag.Text = "CACHE";
                StateTag.Foreground = Freeze(0xFF, 0xFF, 0xA1, 0x98);
                TimerText.Text = FormatCountdown(remaining);
                ratio = Math.Clamp(remaining / _config.TtlSeconds, 0.0, 1.0);
            }
            else if (remaining <= _config.WarningSeconds)
            {
                stateKey = "warn";
                stateLabel = "Warning";
                accentColor = ColWarn;
                bgBrush = BgWarn;
                borderBrush = BorderWarn;
                StateTag.Text = "CACHE";
                StateTag.Foreground = Freeze(0xFF, 0xF2, 0xCC, 0x60);
                TimerText.Text = FormatCountdown(remaining);
                ratio = Math.Clamp(remaining / _config.TtlSeconds, 0.0, 1.0);
            }
            else
            {
                stateKey = "active";
                stateLabel = "Active";
                accentColor = ColActive;
                bgBrush = BgActive;
                borderBrush = BorderActive;
                StateTag.Text = "CACHE";
                StateTag.Foreground = Freeze(0xFF, 0x8B, 0x94, 0x9E);
                TimerText.Text = FormatCountdown(remaining);
                ratio = Math.Clamp(remaining / _config.TtlSeconds, 0.0, 1.0);
            }
        }

        PillBorder.Background = bgBrush;
        PillBorder.BorderBrush = _isHovering ? BorderHover : borderBrush;

        var accentBrush = new SolidColorBrush(accentColor);
        accentBrush.Freeze();
        StatusDot.Fill = accentBrush;
        DotGlow.Color = accentColor;
        ProgressFill.Background = accentBrush;

        var trackWidth = ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 162.0;
        ProgressFill.Width = Math.Max(0, trackWidth * ratio);

        var resetText = _lastResetLocal.HasValue ? _lastResetLocal.Value.ToString("HH:mm:ss") : "-";
        var watchedText = _watchedPaths.Count > 0
            ? string.Join("\n", _watchedPaths)
            : "(No Antigravity conversations folder detected — click to reset manually)";

        PillBorder.ToolTip =
            $"Antigravity Cache Timer by NanoVec ({stateLabel})\n" +
            $"Last reset: {resetText} ({_lastTrigger})\n" +
            $"Watching (mtime only):\n{watchedText}\n\n" +
            "Left-click: Reset  |  Drag: Move  |  Logo/Link: nanovec.dev  |  Right-click: Menu";

        UpdateTrayIcon(stateKey, accentColor, $"Antigravity Cache ({TimerText.Text}) — NanoVec");
    }

    private void SetupContextMenu()
    {
        var menu = new WpfContextMenu();

        var miReset = new WpfMenuItem { Header = "Reset Timer (5:00)" };
        miReset.Click += (_, _) => ResetTimer("Manual");

        var miClear = new WpfMenuItem { Header = "Clear / Idle (--:--)" };
        miClear.Click += (_, _) => ClearTimer();

        var miTopMost = new WpfMenuItem
        {
            Header = "Always on Top",
            IsCheckable = true,
            IsChecked = _config.AlwaysOnTop
        };
        miTopMost.Click += (_, _) =>
        {
            Topmost = miTopMost.IsChecked;
            _config.AlwaysOnTop = miTopMost.IsChecked;
            SaveConfig();
        };

        var miResetPos = new WpfMenuItem { Header = "Reset Position (Bottom-Right)" };
        miResetPos.Click += (_, _) =>
        {
            _config.WindowX = null;
            _config.WindowY = null;
            PositionWindow();
            SaveConfig();
        };

        var miOpenConfig = new WpfMenuItem { Header = "Open config.json" };
        miOpenConfig.Click += (_, _) =>
        {
            if (!File.Exists(_configPath)) SaveConfig();
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_configPath}\"") { UseShellExecute = true });
        };

        var miReload = new WpfMenuItem { Header = "Reload config.json" };
        miReload.Click += (_, _) =>
        {
            LoadConfig();
            _watchedPaths = ResolveWatchTargets();
            Topmost = _config.AlwaysOnTop;
            miTopMost.IsChecked = _config.AlwaysOnTop;
            _pollTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(500, _config.PollIntervalMs));
            UpdateVisuals();
        };

        var miNanoVec = new WpfMenuItem { Header = "Visit nanovec.dev" };
        miNanoVec.Click += (_, _) => OpenNanoVecSite();

        var miExit = new WpfMenuItem { Header = "Exit" };
        miExit.Click += (_, _) => Close();

        menu.Items.Add(miReset);
        menu.Items.Add(miClear);
        menu.Items.Add(new Separator());
        menu.Items.Add(miTopMost);
        menu.Items.Add(miResetPos);
        menu.Items.Add(miOpenConfig);
        menu.Items.Add(miReload);
        menu.Items.Add(new Separator());
        menu.Items.Add(miNanoVec);
        menu.Items.Add(new Separator());
        menu.Items.Add(miExit);

        PillBorder.ContextMenu = menu;
    }

    private void SetupTrayIcon()
    {
        var trayMenu = new Forms.ContextMenuStrip();
        trayMenu.Items.Add("Reset Timer (5:00)", null, (_, _) => Dispatcher.Invoke(() => ResetTimer("Manual")));
        trayMenu.Items.Add("Clear / Idle (--:--)", null, (_, _) => Dispatcher.Invoke(ClearTimer));
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("Reset Position", null, (_, _) => Dispatcher.Invoke(() =>
        {
            _config.WindowX = null;
            _config.WindowY = null;
            PositionWindow();
            SaveConfig();
        }));
        trayMenu.Items.Add("Open config.json", null, (_, _) =>
        {
            if (!File.Exists(_configPath)) SaveConfig();
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_configPath}\"") { UseShellExecute = true });
        });
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("Visit nanovec.dev", null, (_, _) => OpenNanoVecSite());
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("Exit", null, (_, _) => Dispatcher.Invoke(Close));

        _trayIcon = new Forms.NotifyIcon
        {
            Visible = true,
            Text = "Antigravity Cache Timer — NanoVec",
            ContextMenuStrip = trayMenu
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(() =>
        {
            Show();
            Activate();
        });
    }

    private void UpdateTrayIcon(string stateKey, MediaColor accentColor, string tooltip)
    {
        if (_trayIcon is null) return;
        _trayIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;

        if (_lastTrayStateKey == stateKey) return;
        _lastTrayStateKey = stateKey;

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(System.Drawing.Color.Transparent);

            if (_baseBrandBitmap is not null)
            {
                g.DrawImage(_baseBrandBitmap, 0, 0, 32, 32);
            }
            else
            {
                using var bgBrush = new SolidBrush(System.Drawing.Color.FromArgb(240, 20, 24, 32));
                g.FillEllipse(bgBrush, 1, 1, 29, 29);
            }

            // Crisp status indicator badge in bottom-right corner
            using var ringBrush = new SolidBrush(System.Drawing.Color.FromArgb(255, 20, 24, 32));
            g.FillEllipse(ringBrush, 18, 18, 14, 14);

            var c = System.Drawing.Color.FromArgb(255, accentColor.R, accentColor.G, accentColor.B);
            using var dotBrush = new SolidBrush(c);
            g.FillEllipse(dotBrush, 20, 20, 10, 10);
        }

        var hIcon = bmp.GetHicon();
        var newIcon = System.Drawing.Icon.FromHandle(hIcon);
        var cloned = (Icon)newIcon.Clone();
        DestroyIcon(hIcon);
        newIcon.Dispose();

        var prev = _currentTrayIconHandle;
        _trayIcon.Icon = cloned;
        _currentTrayIconHandle = cloned;
        prev?.Dispose();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private void CleanupTray()
    {
        _uiTimer.Stop();
        _pollTimer.Stop();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        _currentTrayIconHandle?.Dispose();
        _currentTrayIconHandle = null;
        _baseBrandBitmap?.Dispose();
        _baseBrandBitmap = null;
    }

    private void BrandLink_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenNanoVecSite();
    }

    private void SiteLink_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        SiteLink.Foreground = LinkHover;
        SiteLink.TextDecorations = TextDecorations.Underline;
    }

    private void SiteLink_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        SiteLink.Foreground = LinkNormal;
        SiteLink.TextDecorations = null;
    }

    private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isHovering = true;
        UpdateVisuals();
    }

    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isHovering = false;
        UpdateVisuals();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDragging = true;
        _didDrag = false;
        _dragStartScreen = PointToScreen(e.GetPosition(this));
        _windowStartLeft = Left;
        _windowStartTop = Top;
        CaptureMouse();
    }

    private void Window_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;
        var currentScreen = PointToScreen(e.GetPosition(this));
        var dpi = VisualTreeHelper.GetDpi(this);
        var dx = (currentScreen.X - _dragStartScreen.X) / dpi.DpiScaleX;
        var dy = (currentScreen.Y - _dragStartScreen.Y) / dpi.DpiScaleY;

        if (Math.Abs(dx) > 4 || Math.Abs(dy) > 4)
        {
            _didDrag = true;
            Left = _windowStartLeft + dx;
            Top = _windowStartTop + dy;
        }
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        ReleaseMouseCapture();

        if (_didDrag)
        {
            _config.WindowX = Left;
            _config.WindowY = Top;
            SaveConfig();
        }
        else
        {
            ResetTimer("Manual");
        }
    }
}
