using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Runtime.InteropServices;
namespace RazerBatteryTaskbarCS;
public class BatteryTaskbarApp : ApplicationContext
{
    private NotifyIcon trayIcon;
    private AppConfig appConfig;
    private RazerUsbManager usbManager;
    private Dictionary<string, Icon> iconCache = new Dictionary<string, Icon>();
    private Font? _menuFont = null;
    private int? previousBatteryLevel = null;
    private BatteryState lastStatus = new BatteryState { Level = null, IsCharging = null, IsSleeping = null, IsWired = null };
    private bool lastDisconnectedState = false;
    private string? lastMenuState = null;
    private bool hasNotifiedLowBattery = false;
    private bool hasNotifiedFullBattery = false;
    private bool hasAppliedLighting = false;
    private System.Windows.Forms.Timer brightnessDebounceTimer;
    private int isApplyingLighting = 0;
    private int _lightingVersion = 0;
    private int _lightingAppliedVersion = 0;
    private PowerMessageWindow powerMessageWindow;
    private bool displayIsOff = false;
    private bool isLightingTemporarilyOff = false;
    private DateTime lastBatteryPollTime = DateTime.MinValue;
    private Point lastCursorPosition = Point.Empty;
    private DateTime lastMouseActivity = DateTime.Now;
    private int forcePoll = 0;
    private CancellationTokenSource _loopCts = new CancellationTokenSource();
    private Task? _batteryLoopTask;
    private System.Windows.Forms.Timer animationTimer;
    private int currentFrameIndex = 0;
    private int currentBatteryForAnimation = 0;
    private readonly int[] chargingFrames = { 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 };
    public BatteryTaskbarApp()
    {
        appConfig = AppConfig.Load();
        usbManager = new RazerUsbManager();
        trayIcon = new NotifyIcon()
        {
            Icon = GetIcon("reconnecting"),
            Text = "Searching...",
            Visible = true
        };
        powerMessageWindow = new PowerMessageWindow();
        powerMessageWindow.DisplayStateChanged += (isOff) => {
            displayIsOff = isOff;
        };
        powerMessageWindow.DeviceChanged += () =>
        {
            Interlocked.Exchange(ref forcePoll, 1);
            usbManager.InvalidateDeviceCache();
        };
        animationTimer = new System.Windows.Forms.Timer();
        animationTimer.Interval = 400;
        animationTimer.Tick += AnimationTimer_Tick;
        brightnessDebounceTimer = new System.Windows.Forms.Timer();
        brightnessDebounceTimer.Interval = 80;
        brightnessDebounceTimer.Tick += async (s, e) =>
        {
            brightnessDebounceTimer.Stop();
            appConfig.Save();
            await ApplyLightingSettings();
        };
        UpdateContextMenu(null, false, false);
        _batteryLoopTask = RunBatteryLoopWithWatchdog(_loopCts.Token);
    }
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
    private Icon GetIcon(string key)
    {
        if (iconCache.TryGetValue(key, out var icon)) return icon;
        string resourceName = $"RazerBatteryTaskbarCS.Assets.{key}.png";
        using (var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
        {
            if (stream == null) return SystemIcons.Application;
            using (var bmp = new Bitmap(stream))
            {
                IntPtr hIcon = bmp.GetHicon();
                Icon newIcon = Icon.FromHandle(hIcon);
                Icon managedIcon = (Icon)newIcon.Clone();
                newIcon.Dispose();
                DestroyIcon(hIcon);
                iconCache[key] = managedIcon;
                return managedIcon;
            }
        }
    }
    private Dictionary<string, Image> imageCache = new Dictionary<string, Image>();
    private Image GetFontIcon(string unicodeChar, bool isDark)
    {
        string key = unicodeChar + (isDark ? "D" : "L");
        if (imageCache.TryGetValue(key, out var img)) return img;
        var bmp = new Bitmap(36, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            Font? preferredFont = null;
            Font? fallbackFont = null;
            try
            {
                preferredFont = new Font("Segoe Fluent Icons", 11f, FontStyle.Bold);
                Font activeFont = preferredFont.Name == "Segoe Fluent Icons"
                    ? preferredFont
                    : (fallbackFont = new Font("Segoe MDL2 Assets", 11f, FontStyle.Bold));
                using (var brush = new SolidBrush(isDark ? Color.White : Color.Black))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(unicodeChar, activeFont, brush, new RectangleF(4, 0, 32, 32), format);
                }
            }
            finally
            {
                preferredFont?.Dispose();
                fallbackFont?.Dispose();
            }
        }
        imageCache[key] = bmp;
        return bmp;
    }
    private bool IsWindowsDarkMode()
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (key?.GetValue("AppsUseLightTheme") is int lightTheme)
                {
                    return lightTheme == 0;
                }
            }
        }
        catch { }
        return true;
    }
    private int PercentageToBrightness(int percentage)
    {
        if (percentage <= 5) return percentage;
        return (int)Math.Round(5 + (percentage - 5) * (250.0 / 95.0));
    }
    private int BrightnessToPercentage(int brightness)
    {
        if (brightness <= 5) return brightness;
        return (int)Math.Round(5 + (brightness - 5) * (95.0 / 250.0));
    }
    private void UpdateContextMenu(int? level, bool isCharging, bool isSleeping)
    {
        if (trayIcon.ContextMenuStrip != null && trayIcon.ContextMenuStrip.Visible) return;
        string menuKey = $"{level}|{isCharging}|{isSleeping}|{appConfig.NotificationsEnabled}|{appConfig.WarningPercentage}|{appConfig.FullBatteryNotification}|{lastStatus.IsWired}|{appConfig.LedBrightness}|{appConfig.LedEffect}|{appConfig.LedColor}|{appConfig.LightingOffWhenDisplayOff}|{appConfig.LightingIdleTimeoutSeconds}|{appConfig.DeviceSleepIdleTimeoutSeconds}|{appConfig.Dpi}";
        if (menuKey == lastMenuState) return;
        lastMenuState = menuKey;
        string statusText = "DeathAdder V2 Pro";
        if (isSleeping && level != null)
        {
            statusText = $"DeathAdder V2 Pro - %{level} (Uyku Modu)";
        }
        else if (level != null)
        {
            string connText = isCharging && (lastStatus.IsWired == true) ? " (Wired)" : isCharging ? " (Charging)" : "";
            statusText = $"DeathAdder V2 Pro - %{level}{connText}";
        }
        bool isDark = IsWindowsDarkMode();
        var menu = new ContextMenuStrip();
        menu.Renderer = new ModernMenuRenderer(isDark);
        menu.BackColor = isDark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
        _menuFont?.Dispose();
        Font newMenuFont;
        try { newMenuFont = new Font("Segoe UI Variable Text", 10.5f, FontStyle.Regular); }
        catch { newMenuFont = new Font("Segoe UI", 10.5f, FontStyle.Regular); }
        if (newMenuFont.Name != "Segoe UI Variable Text")
        {
            newMenuFont.Dispose();
            newMenuFont = new Font("Segoe UI", 10.5f, FontStyle.Regular);
        }
        _menuFont = newMenuFont;
        menu.Font = _menuFont;
        menu.Opacity = 0.96;
        menu.DropShadowEnabled = true;
        menu.ShowCheckMargin = false; 
        menu.ImageScalingSize = new Size(36, 16);
        menu.MinimumSize = new Size(270, 0);
        menu.MaximumSize = new Size(270, 0);
        menu.HandleCreated += (s, e) => {
            int preference = NativeMethods.DWMWCP_ROUNDSMALL;
            NativeMethods.DwmSetWindowAttribute(menu.Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
        };
        var statusItem = new ToolStripMenuItem(statusText) 
        { 
            Enabled = false,
            AutoSize = false,
            Size = new Size(268, 32),
            Image = GetFontIcon("\uE962", isDark)
        };
        CancellationTokenSource? menuOpeningCts = null;
        menu.Opening += async (s, e) =>
        {
            menuOpeningCts?.Cancel();
            menuOpeningCts?.Dispose();
            menuOpeningCts = new CancellationTokenSource();
            var currentToken = menuOpeningCts.Token;
            Interlocked.Exchange(ref forcePoll, 1);
            if (!statusItem.IsDisposed)
            {
                statusItem.Text = statusText + " \u21BB";
            }
            var data = await usbManager.GetBatteryAsync();
            if (currentToken.IsCancellationRequested || statusItem.IsDisposed) return;
            try { await Task.Delay(300, currentToken); }
            catch (OperationCanceledException) { return; }
            if (data != null && !statusItem.IsDisposed)
            {
                int newLevel = data.Level;
                bool newIsCharging = data.IsWired || data.IsHardwareCharging;
                string newConnText = newIsCharging && data.IsWired ? " (Wired)" : newIsCharging ? " (Charging)" : "";
                statusItem.Text = $"DeathAdder V2 Pro - %{newLevel}{newConnText}";
            }
            else if (data == null && !statusItem.IsDisposed)
            {
                statusItem.Text = statusText;
            }
        };
        menu.Closed += (s, e) => { menuOpeningCts?.Cancel(); };
        menu.Disposed += (s, e) => { menuOpeningCts?.Cancel(); menuOpeningCts?.Dispose(); };
        menu.Items.Add(statusItem);
        menu.Items.Add(new ToolStripSeparator());
        int currentPct = BrightnessToPercentage(appConfig.LedBrightness);
        if (currentPct < 0) currentPct = 0;
        if (currentPct > 100) currentPct = 100;
        var brightnessLabel = new ToolStripMenuItem($"Brightness: %{currentPct}") 
        { 
            Enabled = false,
            Image = GetFontIcon("\uE706", isDark)
        };
        menu.Items.Add(brightnessLabel);
        var trackBar = new TrackBar
        {
            Orientation = Orientation.Horizontal,
            Minimum = 0,
            Maximum = 100,
            Value = currentPct,
            TickStyle = TickStyle.None,
            Width = 160,
            Height = 24,
            AutoSize = false,
            BackColor = isDark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243)
        };
        trackBar.Scroll += (s, e) =>
        {
            brightnessLabel.Text = $"Brightness: %{trackBar.Value}";
            appConfig.LedBrightness = PercentageToBrightness(trackBar.Value);
            lastMenuState = null;
            brightnessDebounceTimer.Stop();
            brightnessDebounceTimer.Start();
        };
        var sliderHost = new ToolStripControlHost(trackBar);
        menu.Items.Add(sliderHost);
        var effects = new Dictionary<string, string>
        {
            { "Spectrum", "Color Cycle" },
            { "Static", "Static" },
            { "BreathingRandom", "Breathing (Rastgele)" },
            { "BreathingSingle", "Breathing (Tek Renk)" },
            { "Reactive", "Reactive" },
            { "None", "Off" }
        };
        string currentEffectName = effects.TryGetValue(appConfig.LedEffect, out var effName) ? effName : "Bilinmiyor";
        var effectMenu = new ToolStripMenuItem($"Lighting Effect ({currentEffectName})") { Image = GetFontIcon("\uE790", isDark) };
        var effectIcons = new Dictionary<string, string>
        {
            { "Spectrum", "\uE895" },
            { "Static", "\uE734" },
            { "BreathingRandom", "\uE8B1" },
            { "BreathingSingle", "\uE8B5" },
            { "Reactive", "\uE735" },
            { "None", "\uE894" }
        };
        foreach (var eff in effects)
        {
            var item = new ToolStripMenuItem(eff.Value) 
            { 
                Checked = appConfig.LedEffect == eff.Key,
                Image = GetFontIcon(effectIcons.ContainsKey(eff.Key) ? effectIcons[eff.Key] : "\uE790", isDark)
            };
            item.Click += async (s, e) => {
                appConfig.LedEffect = eff.Key;
                appConfig.Save();
                lastMenuState = null;
                RefreshMenu();
                await ApplyLightingSettings();
            };
            effectMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(effectMenu);
        bool colorSelectionEnabled = appConfig.LedEffect == "Static" || appConfig.LedEffect == "BreathingSingle" || appConfig.LedEffect == "Reactive";
        var colorSelectItem = new ToolStripMenuItem("Select Color...") { Enabled = colorSelectionEnabled };
        if (colorSelectionEnabled)
        {
            Color currentColor;
            try { currentColor = ColorTranslator.FromHtml(appConfig.LedColor); }
            catch { currentColor = Color.LimeGreen; }
            colorSelectItem.Image = CreateColorIcon(currentColor);
        }
        else
        {
            colorSelectItem.Image = CreateColorIcon(Color.Gray);
        }
        colorSelectItem.Click += async (s, e) => {
            using (var colorDialog = new ColorDialog())
            {
                try { colorDialog.Color = ColorTranslator.FromHtml(appConfig.LedColor); }
                catch { colorDialog.Color = Color.LimeGreen; }
                if (colorDialog.ShowDialog() == DialogResult.OK)
                {
                    appConfig.LedColor = $"#{colorDialog.Color.R:X2}{colorDialog.Color.G:X2}{colorDialog.Color.B:X2}";
                    appConfig.Save();
                    lastMenuState = null;
                    RefreshMenu();
                    await ApplyLightingSettings();
                }
            }
        };
        menu.Items.Add(colorSelectItem);
        menu.Items.Add(new ToolStripSeparator());
        var settingsMenu = new ToolStripMenuItem("Settings") { Image = GetFontIcon("\uE713", isDark) };
        var lowBatItem = new ToolStripMenuItem("Low Battery Notification") { 
            CheckOnClick = true, 
            Checked = appConfig.NotificationsEnabled,
            Image = GetFontIcon("\uEA39", isDark)
        };
        lowBatItem.Click += (s, e) => { 
            appConfig.NotificationsEnabled = lowBatItem.Checked; 
            appConfig.Save(); 
            lastMenuState = null;
            RefreshMenu();
        };
        settingsMenu.DropDownItems.Add(lowBatItem);
        var thresholdMenu = new ToolStripMenuItem("Warning Threshold") { 
            Enabled = appConfig.NotificationsEnabled,
            Image = GetFontIcon("\uE746", isDark)
        };
        int[] thresholds = { 10, 15, 20 };
        foreach (int t in thresholds)
        {
            var item = new ToolStripMenuItem($"Warn When Battery at {t}%") {
                Checked = appConfig.WarningPercentage == t,
                Image = GetFontIcon("\uE83F", isDark)
            };
            item.Click += (s, e) => { 
                appConfig.WarningPercentage = t; 
                appConfig.Save(); 
                lastMenuState = null; 
                RefreshMenu();
            };
            thresholdMenu.DropDownItems.Add(item);
        }
        settingsMenu.DropDownItems.Add(thresholdMenu);
        settingsMenu.DropDownItems.Add(new ToolStripSeparator());
        var fullBatItem = new ToolStripMenuItem("100% Charge Notification") { 
            CheckOnClick = true, 
            Checked = appConfig.FullBatteryNotification,
            Image = GetFontIcon("\uE83F", isDark)
        };
        fullBatItem.Click += (s, e) => { 
            appConfig.FullBatteryNotification = fullBatItem.Checked; 
            hasNotifiedFullBattery = false; 
            appConfig.Save(); 
            lastMenuState = null; 
            RefreshMenu();
        };
        settingsMenu.DropDownItems.Add(fullBatItem);
        settingsMenu.DropDownItems.Add(new ToolStripSeparator());
        var powerMenu = new ToolStripMenuItem("Tasarruf Modu") { Image = GetFontIcon("\uE8EA", isDark) };
        var dispOffItem = new ToolStripMenuItem("Turn Off Lights When Display is Off") { 
            CheckOnClick = true, 
            Checked = appConfig.LightingOffWhenDisplayOff,
            Image = GetFontIcon("\uE7F4", isDark)
        };
        dispOffItem.Click += (s, e) => {
            appConfig.LightingOffWhenDisplayOff = dispOffItem.Checked;
            appConfig.Save();
            lastMenuState = null;
            RefreshMenu();
        };
        powerMenu.DropDownItems.Add(dispOffItem);
        powerMenu.DropDownItems.Add(new ToolStripSeparator());
        var lightIdleMenu = new ToolStripMenuItem("Turn Off Light on Idle") { Image = GetFontIcon("\uE7E3", isDark) };
        int[] lightIdleOpts = { 0, 60, 120, 300, 600 };
        string[] lightIdleLabels = { "Off", "1 Minute", "2 Minutes", "5 Minutes", "10 Minutes" };
        for (int i = 0; i < lightIdleOpts.Length; i++)
        {
            int opt = lightIdleOpts[i];
            var item = new ToolStripMenuItem(lightIdleLabels[i]) { 
                Checked = appConfig.LightingIdleTimeoutSeconds == opt,
                Image = GetFontIcon("\uE916", isDark)
            };
            item.Click += (s, ev) => {
                appConfig.LightingIdleTimeoutSeconds = opt;
                appConfig.Save();
                lastMenuState = null;
                RefreshMenu();
            };
            lightIdleMenu.DropDownItems.Add(item);
        }
        powerMenu.DropDownItems.Add(lightIdleMenu);
        var sleepIdleMenu = new ToolStripMenuItem("Put Mouse to Sleep on Idle") { Image = GetFontIcon("\uE708", isDark) };
        int[] sleepIdleOpts = { 60, 120, 300, 600 };
        string[] sleepIdleLabels = { "1 Minute", "2 Minutes", "5 Minutes", "10 Minutes" };
        for (int i = 0; i < sleepIdleOpts.Length; i++)
        {
            int opt = sleepIdleOpts[i];
            var item = new ToolStripMenuItem(sleepIdleLabels[i]) { 
                Checked = appConfig.DeviceSleepIdleTimeoutSeconds == opt,
                Image = GetFontIcon("\uE916", isDark)
            };
            item.Click += async (s, ev) => {
                appConfig.DeviceSleepIdleTimeoutSeconds = opt;
                appConfig.Save();
                lastMenuState = null;
                RefreshMenu();
                await usbManager.SetDeviceIdleTimeAsync(opt);
            };
            sleepIdleMenu.DropDownItems.Add(item);
        }
        powerMenu.DropDownItems.Add(sleepIdleMenu);
        settingsMenu.DropDownItems.Add(powerMenu);
        settingsMenu.DropDownItems.Add(new ToolStripSeparator());
        var dpiMenu = new ToolStripMenuItem("DPI Setting") { Image = GetFontIcon("\uE962", isDark) };
        int[] dpiOpts = { 400, 800, 1200, 1600, 2400, 3200, 6400, 20000 };
        foreach (int opt in dpiOpts)
        {
            string label = $"{opt} DPI";
            var item = new ToolStripMenuItem(label) { 
                Checked = appConfig.Dpi == opt,
                Image = GetFontIcon("\uE81E", isDark)
            };
            item.Click += async (s, ev) => {
                appConfig.Dpi = opt;
                appConfig.Save();
                lastMenuState = null;
                RefreshMenu();
                await usbManager.SetDpiAsync(opt);
            };
            dpiMenu.DropDownItems.Add(item);
        }
        settingsMenu.DropDownItems.Add(dpiMenu);
        settingsMenu.DropDownItems.Add(new ToolStripSeparator());
        var startupItem = new ToolStripMenuItem("Start Automatically on Boot") { 
            CheckOnClick = true, 
            Checked = IsStartupEnabled(),
            Image = GetFontIcon("\uE7B5", isDark)
        };
        startupItem.Click += (s, e) => {
            SetStartup(startupItem.Checked);
            lastMenuState = null;
            RefreshMenu();
        };
        settingsMenu.DropDownItems.Add(startupItem);
        menu.Items.Add(settingsMenu);
        menu.Items.Add(new ToolStripSeparator());
        var quitItem = new ToolStripMenuItem("Exit") { Image = GetFontIcon("\uE7E8", isDark) };
        quitItem.Click += (s, e) => ExitThread();
        menu.Items.Add(quitItem);
        ApplyModernPadding(menu);
        var oldMenu = trayIcon.ContextMenuStrip;
        var oldRenderer = oldMenu?.Renderer as IDisposable;
        trayIcon.ContextMenuStrip = menu;
        if (oldMenu != null)
        {
            foreach (ToolStripItem item in oldMenu.Items)
            {
                if (item is ToolStripControlHost host)
                    host.Control?.Dispose();
            }
            oldMenu.Dispose();
        }
        oldRenderer?.Dispose();
    }
    private static void ApplyModernPadding(ToolStrip toolStrip)
    {
        foreach (ToolStripItem item in toolStrip.Items)
        {
            if (item is ToolStripMenuItem menuItem)
            {
                menuItem.AutoSize = false;
                menuItem.Size = new Size(269, 32);
            }
            else if (item is ToolStripSeparator sep)
            {
                sep.AutoSize = false;
                sep.Size = new Size(269, 6);
            }
            if (item is ToolStripDropDownItem dropDownItem && dropDownItem.HasDropDownItems)
            {
                dropDownItem.DropDown.MinimumSize = new Size(270, 0);
                dropDownItem.DropDown.MaximumSize = new Size(270, 0);
                ApplyModernPadding(dropDownItem.DropDown);
            }
        }
    }
    private void RefreshMenu()
    {
        UpdateContextMenu(lastStatus.Level, lastStatus.IsCharging ?? false, lastStatus.IsSleeping ?? false);
    }
    private void StartChargingAnimation(int level)
    {
        int newBase = (int)Math.Round(level / 10.0) * 10;
        if (animationTimer.Enabled)
        {
            if (newBase != currentBatteryForAnimation)
            {
                currentBatteryForAnimation = newBase;
            }
            return;
        }
        currentBatteryForAnimation = newBase;
        currentFrameIndex = Array.IndexOf(chargingFrames, currentBatteryForAnimation);
        if (currentFrameIndex == -1) currentFrameIndex = 0;
        animationTimer.Start();
    }
    private void StopChargingAnimation()
    {
        if (!animationTimer.Enabled) return;
        animationTimer.Stop();
        currentFrameIndex = 0;
        currentBatteryForAnimation = 0;
    }
    private void AnimationTimer_Tick(object? sender, EventArgs e)
    {
        int frame = chargingFrames[currentFrameIndex];
        trayIcon.Icon = GetIcon($"charging_{frame}");
        currentFrameIndex++;
        if (currentFrameIndex >= chargingFrames.Length)
        {
            currentFrameIndex = Array.IndexOf(chargingFrames, currentBatteryForAnimation);
            if (currentFrameIndex == -1) currentFrameIndex = 0;
        }
    }
    private void ProcessTrayUpdate(int level, bool isCharging, bool isSleeping, bool isWired)
    {
        if (isCharging && level < 100)
        {
            StartChargingAnimation(level);
            string connLabel = isWired ? "Wired" : "Wireless Charging";
            trayIcon.Text = $"{connLabel}: %{level}";
        }
        else
        {
            StopChargingAnimation();
            int rounded = (int)Math.Round(level / 10.0) * 10;
            string iconKey = isSleeping ? $"sleep_{rounded}" : $"battery_{rounded}";
            if (level == 100 && isCharging)
            {
                trayIcon.Icon = GetIcon("charging_100");
                trayIcon.Text = "Charge Complete: 100%";
            }
            else
            {
                trayIcon.Icon = GetIcon(iconKey);
                string connSuffix = !isSleeping && isWired ? " (Wired)" : isSleeping ? " (Uyku)" : "";
                trayIcon.Text = $"DeathAdder V2 Pro: %{level}{connSuffix}";
            }
        }
        UpdateContextMenu(level, isCharging, isSleeping);
    }
    private async Task RunBatteryLoopWithWatchdog(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await BatteryLoop(ct);
                break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                try { await Task.Delay(2000, ct); } catch { break; }
            }
        }
    }
    private async Task BatteryLoop(CancellationToken ct)
    {
        lastCursorPosition = Cursor.Position;
        lastMouseActivity = DateTime.Now;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (!ct.IsCancellationRequested)
        {
            Point currentCursorPosition = Cursor.Position;
            bool mouseMoved = false;
            if (currentCursorPosition != lastCursorPosition)
            {
                lastCursorPosition = currentCursorPosition;
                lastMouseActivity = DateTime.Now;
                mouseMoved = true;
            }
            double mouseIdleSeconds = (DateTime.Now - lastMouseActivity).TotalSeconds;
            double secondsSinceLastPoll = (DateTime.Now - lastBatteryPollTime).TotalSeconds;
            bool shouldPoll = false;
            if (lastStatus.Level == null)
            {
                if (secondsSinceLastPoll >= 5) shouldPoll = true;
            }
            else if (lastStatus.IsCharging == true)
            {
                if (secondsSinceLastPoll >= 5) shouldPoll = true;
            }
            else if (lastStatus.IsSleeping == true)
            {
                if (mouseMoved) 
                {
                    lastStatus.IsSleeping = false;
                    hasAppliedLighting = false;
                    ProcessTrayUpdate(lastStatus.Level ?? 0, lastStatus.IsCharging ?? false, false, lastStatus.IsWired ?? false);
                    shouldPoll = true;
                }
            }
            else
            {
                if (mouseIdleSeconds >= appConfig.DeviceSleepIdleTimeoutSeconds)
                {
                    if (lastStatus.IsSleeping == false)
                    {
                        lastStatus.IsSleeping = true;
                        ProcessTrayUpdate(lastStatus.Level ?? 0, lastStatus.IsCharging ?? false, true, lastStatus.IsWired ?? false);
                    }
                }
                else
                {
                    if (secondsSinceLastPoll >= 120) shouldPoll = true;
                }
            }
            bool isForced = false;
            if (lastBatteryPollTime == DateTime.MinValue || Interlocked.CompareExchange(ref forcePoll, 0, 1) == 1)
            {
                shouldPoll = true;
                isForced = true;
            }
            if (shouldPoll && !isForced && mouseIdleSeconds < 2.0)
            {
                shouldPoll = false;
            }
            if (shouldPoll)
            {
                lastBatteryPollTime = DateTime.Now;
                await UpdateTray();
            }
            bool shouldTurnOff =
                (appConfig.LightingOffWhenDisplayOff && displayIsOff) ||
                (appConfig.LightingIdleTimeoutSeconds > 0 && mouseIdleSeconds >= appConfig.LightingIdleTimeoutSeconds);
            if (shouldTurnOff && !isLightingTemporarilyOff)
            {
                bool success = await usbManager.SetLightingAsync(0x0F, 0x04, 0x03, new byte[] { 0x01, 0x04, 0x00 });
                if (success)
                {
                    isLightingTemporarilyOff = true;
                }
            }
            else if (!shouldTurnOff && isLightingTemporarilyOff)
            {
                byte brightnessValue = (byte)appConfig.LedBrightness;
                bool success = await usbManager.SetLightingAsync(0x0F, 0x04, 0x03, new byte[] { 0x01, 0x04, brightnessValue });
                if (success)
                {
                    isLightingTemporarilyOff = false;
                }
            }
            try 
            { 
                await timer.WaitForNextTickAsync(ct); 
            } 
            catch (OperationCanceledException) 
            { 
                break; 
            }
        }
    }
    private async Task UpdateTray()
    {
        try
        {
            var data = await usbManager.GetBatteryAsync();
            if (data == null && previousBatteryLevel != null)
            {
                await Task.Delay(1000);
                data = await usbManager.GetBatteryAsync();
            }
            if (data != null)
            {
                if (!data.DonglePresent)
                {
                    trayIcon.Icon = GetIcon("reconnecting");
                    trayIcon.Text = "Searching... (Receiver Not Found)";
                    UpdateContextMenu(null, false, false);
                    lastDisconnectedState = true;
                    previousBatteryLevel = null;
                    lastStatus = new BatteryState { Level = null, IsCharging = null, IsSleeping = null, IsWired = null };
                    return;
                }
                int level = data.Level;
                if (level <= 0)
                {
                    return;
                }
                bool isCharging = data.IsWired || data.IsHardwareCharging;
                bool isWired = data.IsWired;
                if (!hasAppliedLighting)
                {
                    hasAppliedLighting = true;
                    _ = ApplyLightingSettings();
                }
                bool stateChanged = level != lastStatus.Level
                    || isCharging != lastStatus.IsCharging
                    || isWired != lastStatus.IsWired
                    || lastStatus.IsSleeping == true;
                if (stateChanged)
                {
                    lastStatus = new BatteryState { Level = level, IsCharging = isCharging, IsSleeping = false, IsWired = isWired };
                    lastDisconnectedState = false;
                    if (level > appConfig.WarningPercentage + 2 || isCharging) hasNotifiedLowBattery = false;
                    if (!isCharging) hasNotifiedFullBattery = false;
                    if (appConfig.NotificationsEnabled)
                    {
                        if (level <= appConfig.WarningPercentage && !isCharging && !hasNotifiedLowBattery)
                        {
                            trayIcon.ShowBalloonTip(3000, "Low Battery", $"DeathAdder V2 Pro %{level} remaining.", ToolTipIcon.Warning);
                            hasNotifiedLowBattery = true;
                        }
                        if (appConfig.FullBatteryNotification && isCharging && level == 100 && !hasNotifiedFullBattery)
                        {
                            trayIcon.ShowBalloonTip(3000, "Charge Complete", "Battery has reached 100%.", ToolTipIcon.Info);
                            hasNotifiedFullBattery = true;
                        }
                    }
                    previousBatteryLevel = level;
                    ProcessTrayUpdate(level, isCharging, false, isWired);
                }
            }
            else
            {
                if (previousBatteryLevel == null && !lastDisconnectedState)
                {
                    trayIcon.Icon = GetIcon("reconnecting");
                    trayIcon.Text = "Searching...";
                    UpdateContextMenu(null, false, false);
                    lastDisconnectedState = true;
                    lastStatus = new BatteryState { Level = null, IsCharging = null, IsSleeping = null, IsWired = null };
                }
            }
        }
        catch { /* Transient error logging if needed */ }
    }
    private async Task ApplyLightingSettings()
    {
        int targetVersion = Interlocked.Increment(ref _lightingVersion);
        if (Interlocked.CompareExchange(ref isApplyingLighting, 1, 0) != 0)
        {
            return;
        }
        try
        {
            while (_lightingAppliedVersion < targetVersion)
            {
                int versionToApply = _lightingVersion;
                try
                {
                    byte[] effectArgs;
                    Color color;
                    try { color = ColorTranslator.FromHtml(appConfig.LedColor); }
                    catch { color = Color.LimeGreen; }
                    switch (appConfig.LedEffect)
                    {
                        case "Static":
                            effectArgs = new byte[] { 0x01, 0x04, 0x01, 0x00, 0x00, 0x01, color.R, color.G, color.B };
                            await usbManager.SetLightingAsync(0x0F, 0x02, 0x09, effectArgs);
                            break;
                        case "BreathingRandom":
                            effectArgs = new byte[] { 0x01, 0x04, 0x02, 0x00, 0x00, 0x00 };
                            await usbManager.SetLightingAsync(0x0F, 0x02, 0x06, effectArgs);
                            break;
                        case "BreathingSingle":
                            effectArgs = new byte[] { 0x01, 0x04, 0x02, 0x01, 0x00, 0x01, color.R, color.G, color.B };
                            await usbManager.SetLightingAsync(0x0F, 0x02, 0x09, effectArgs);
                            break;
                        case "Spectrum":
                            effectArgs = new byte[] { 0x01, 0x04, 0x03, 0x00, 0x00, 0x00 };
                            await usbManager.SetLightingAsync(0x0F, 0x02, 0x06, effectArgs);
                            break;
                        case "Reactive":
                            effectArgs = new byte[] { 0x01, 0x04, 0x05, 0x00, 0x03, 0x01, color.R, color.G, color.B };
                            await usbManager.SetLightingAsync(0x0F, 0x02, 0x09, effectArgs);
                            break;
                        case "None":
                        default:
                            effectArgs = new byte[] { 0x01, 0x04, 0x00, 0x00, 0x00, 0x00 };
                            await usbManager.SetLightingAsync(0x0F, 0x02, 0x06, effectArgs);
                            break;
                    }
                    await Task.Delay(50);
                    byte brightnessValue = isLightingTemporarilyOff ? (byte)0 : (byte)appConfig.LedBrightness;
                    await usbManager.SetLightingAsync(0x0F, 0x04, 0x03, new byte[] { 0x01, 0x04, brightnessValue });
                    await usbManager.SetDeviceIdleTimeAsync(appConfig.DeviceSleepIdleTimeoutSeconds);
                }
                catch
                {
                }
                _lightingAppliedVersion = versionToApply;
            }
        }
        finally
        {
            Interlocked.Exchange(ref isApplyingLighting, 0);
            if (_lightingAppliedVersion < _lightingVersion)
            {
                _ = ApplyLightingSettings();
            }
        }
    }
    private bool IsStartupEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", false);
        return key?.GetValue("RazerBatteryTaskbarCS") != null;
    }
    private void SetStartup(bool enable)
    {
        using RegistryKey key = Registry.CurrentUser.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", true)!;
        if (enable)
            key.SetValue("RazerBatteryTaskbarCS", Application.ExecutablePath);
        else
            key.DeleteValue("RazerBatteryTaskbarCS", false);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _loopCts.Cancel();
            try { _batteryLoopTask?.Wait(500); } catch { }
            powerMessageWindow.Dispose();
            animationTimer.Stop();
            animationTimer.Dispose();
            brightnessDebounceTimer?.Stop();
            brightnessDebounceTimer?.Dispose();
            if (trayIcon.ContextMenuStrip != null)
            {
                var finalMenu = trayIcon.ContextMenuStrip;
                var finalRenderer = finalMenu.Renderer as IDisposable;
                foreach (ToolStripItem item in finalMenu.Items)
                {
                    if (item is ToolStripControlHost host)
                        host.Control?.Dispose();
                }
                finalMenu.Dispose();
                finalRenderer?.Dispose();
            }
            trayIcon.Visible = false;
            trayIcon.Dispose();
            foreach (var icon in iconCache.Values)
            {
                icon.Dispose();
            }
            iconCache.Clear();
            foreach (var img in imageCache.Values)
            {
                img.Dispose();
            }
            imageCache.Clear();
            _loopCts.Dispose();
            var fontToDispose = _menuFont;
            _menuFont = null;
            fontToDispose?.Dispose();
        }
        base.Dispose(disposing);
    }
    private Image CreateColorIcon(Color color)
    {
        string key = $"color_{color.R:X2}{color.G:X2}{color.B:X2}";
        if (imageCache.TryGetValue(key, out var cached)) return cached;
        var bmp = new Bitmap(36, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(color))
            {
                g.FillEllipse(brush, 14, 2, 12, 12);
            }
        }
        imageCache[key] = bmp;
        return bmp;
    }
}

