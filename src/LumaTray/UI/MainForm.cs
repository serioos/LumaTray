using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using LumaTray.Models;
using LumaTray.Services;

namespace LumaTray.UI;

public sealed partial class MainForm : Form
{
    private const int CollapsedWidth = 440;
    private const int ExpandedWidth = 864;
    private const int WindowHeight = 706;
    private const int DisplayApplyMinIntervalMs = 16;

    private const int HotkeyIdToggleEffect = 9001;
    private const int HotkeyIdCyclePreset = 9002;
    private const int HotkeyIdBrightnessUp = 9003;
    private const int HotkeyIdBrightnessDown = 9004;
    private const int HotkeyIdTempWarmer = 9005;
    private const int HotkeyIdTempCooler = 9006;

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly DisplayColorService _displayService;
    private readonly StorageService _storageService;
    private readonly HardwareBrightnessService _hardwareBrightnessService;
    private readonly TrayWheelHookService _trayWheelHook;
    private readonly ForegroundWindowWatcher _foregroundWatcher;
    private readonly IReadOnlyList<ColorPreset> _builtInPresets;
    private readonly List<ColorPreset> _customPresets;
    private readonly AppConfig _config;
    private readonly Icon _appIcon;
    private readonly ToolTip _toolTip;

    private readonly Font _fontRegular;
    private readonly Font _fontTitle;
    private readonly Font _fontSubtitle;
    private readonly Font _fontSection;
    private readonly Font _fontBold9;
    private readonly Font _fontSmall;

    private readonly System.Windows.Forms.Timer _saveDebounceTimer;
    private readonly System.Windows.Forms.Timer _applyDebounceTimer;
    private readonly System.Windows.Forms.Timer _fadeTimer;
    private readonly System.Windows.Forms.Timer _hwBrightnessDebounceTimer;
    private readonly System.Windows.Forms.Timer _autoProfileTimer;
    private readonly System.Windows.Forms.Timer _scheduleTimer;
    private readonly System.Windows.Forms.Timer _displayChangeDebounceTimer;
    private readonly System.Windows.Forms.Timer _powerResumeTimer;
    private readonly System.Windows.Forms.Timer _sessionUnlockTimer;

    private bool _hasPendingConfigSave;
    private bool _hasPendingDisplayApply;
    private long _lastDisplayApplyTick;

    // Smooth fade transition state
    private ColorSettings? _fadeFromSettings;
    private ColorSettings? _fadeToSettings;
    private ColorSettings _currentDisplayedSettings = ColorSettings.Neutral();
    private bool _fadeTargetEnabled;
    private long _fadeStartTick;
    private int _fadeDurationMs;

    // Hold-to-Compare A/B state
    private bool _isComparingRaw;
    private bool _compareKeyHeld;

    // Display list cache
    private List<DisplayInfo> _activeDisplays = [];

    // Per-App Auto-Profile runtime state
    private string? _lastForegroundExe;
    private AppProfileRule? _activeAutoRule;
    private ColorSettings? _preAutoProfileSettings;
    private string? _preAutoProfilePreset;
    private string? _preAutoProfileDisplayId;
    private bool _preAutoProfileEnabled;

    // Schedule runtime state
    private double _lastScheduleNightWeight = -1.0;

    // Tray icon & menus
    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _trayMenu;
    private readonly ToolStripMenuItem _trayPresetsMenu;
    private readonly ToolStripMenuItem _trayDisplayMenu;
    private readonly ToolStripMenuItem _trayToggleEffectItem;
    private readonly ToolStripMenuItem _trayWheelItem;
    private readonly ToolStripMenuItem _trayStartWindowsItem;
    private readonly ToolStripMenuItem _trayStartMinimizedItem;

    // Header & Display target controls
    private readonly Button _compareButton;
    private readonly Button _toggleEffectButton;
    private readonly ComboBox _displayCombo;
    private readonly Button _syncDisplaysButton;

    // Preset controls
    private readonly Label _unsavedBadgeLabel;
    private readonly ComboBox _presetCombo;
    private readonly Button _starPresetButton;
    private readonly Label _presetDescriptionLabel;
    private readonly Button _savePresetButton;
    private readonly Button _deletePresetButton;

    // Core 6 SliderRows
    private readonly SliderRow _brightnessRow;
    private readonly SliderRow _contrastRow;
    private readonly SliderRow _saturationRow;
    private readonly SliderRow _hueRow;
    private readonly SliderRow _gammaRow;
    private readonly SliderRow _tempRow;

    // Drawer toggle & Footer controls
    private readonly Button _advancedToggleButton;
    private readonly CheckBox _startWithWindowsCheck;
    private readonly CheckBox _startMinimizedCheck;
    private readonly Label _statusLabel;

    private string? _editableCustomPresetName;
    private bool _allowVisible;
    private bool _isExiting;
    private int _suppressUiEventsCount;

    private bool IsSuppressingUiEvents => _suppressUiEventsCount > 0;

    private IDisposable SuppressUiEvents()
    {
        _suppressUiEventsCount++;
        return new SuppressScope(this);
    }

    private sealed class SuppressScope(MainForm owner) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                owner._suppressUiEventsCount = Math.Max(0, owner._suppressUiEventsCount - 1);
            }
        }
    }

    public MainForm(
        DisplayColorService displayService,
        StorageService storageService,
        bool startMinimizedArg)
    {
        _displayService = displayService;
        _storageService = storageService;
        _hardwareBrightnessService = new HardwareBrightnessService();
        _trayWheelHook = new TrayWheelHookService();
        _foregroundWatcher = new ForegroundWindowWatcher();
        _foregroundWatcher.ForegroundWindowChanged += () => SafeInvokeOnUiThread(PollForegroundAppAutoProfile);

        _builtInPresets = ColorPreset.CreateBuiltInPresets();
        _customPresets = _storageService.LoadCustomPresets();
        _config = _storageService.LoadConfig();
        ApplyStarredBuiltInsFromConfig();

        _appIcon = TrayIconHelper.LoadAppIcon();
        _toolTip = new ToolTip();

        _fontRegular = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        _fontTitle = new Font("Segoe UI", 13.5f, FontStyle.Bold);
        _fontSubtitle = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        _fontSection = new Font("Segoe UI", 8f, FontStyle.Bold);
        _fontBold9 = new Font("Segoe UI", 9f, FontStyle.Bold);
        _fontSmall = new Font("Segoe UI", 8.2f, FontStyle.Regular);

        _saveDebounceTimer = new System.Windows.Forms.Timer { Interval = 400 };
        _saveDebounceTimer.Tick += (_, _) => FlushPendingConfigSave();

        _applyDebounceTimer = new System.Windows.Forms.Timer { Interval = DisplayApplyMinIntervalMs };
        _applyDebounceTimer.Tick += (_, _) => FlushPendingDisplayApply();

        _fadeTimer = new System.Windows.Forms.Timer { Interval = 16 };
        _fadeTimer.Tick += OnFadeTimerTick;

        _hwBrightnessDebounceTimer = new System.Windows.Forms.Timer { Interval = 80 };
        _hwBrightnessDebounceTimer.Tick += (_, _) => ApplyHardwareBrightnessAsync();

        _autoProfileTimer = new System.Windows.Forms.Timer { Interval = 750 };
        _autoProfileTimer.Tick += (_, _) => PollForegroundAppAutoProfile();

        _scheduleTimer = new System.Windows.Forms.Timer { Interval = 15000 };
        _scheduleTimer.Tick += (_, _) => EvaluateScheduleTick();

        _displayChangeDebounceTimer = new System.Windows.Forms.Timer { Interval = 350 };
        _displayChangeDebounceTimer.Tick += (_, _) =>
        {
            _displayChangeDebounceTimer.Stop();
            if (IsDisposed || Disposing) return;
            _hardwareBrightnessService.InvalidateCache();
            _displayService.OnDisplayTopologyChanged();
            RefreshDisplaySelector();
            RefreshHardwareBrightnessAsync();
            UpdateStatusAndTrayText();
        };

        _powerResumeTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _powerResumeTimer.Tick += (_, _) =>
        {
            _powerResumeTimer.Stop();
            if (IsDisposed || Disposing) return;
            _displayService.ReapplyCurrentState(includeGamma: true);
            UpdateStatusAndTrayText();
        };

        _sessionUnlockTimer = new System.Windows.Forms.Timer { Interval = 500 };
        _sessionUnlockTimer.Tick += (_, _) =>
        {
            _sessionUnlockTimer.Stop();
            if (IsDisposed || Disposing) return;
            _displayService.ReapplyCurrentState(includeGamma: true);
            UpdateStatusAndTrayText();
        };

        bool startHidden = startMinimizedArg || _config.StartMinimized;
        _allowVisible = !startHidden;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = _fontRegular;
        Text = "LumaTray";
        Icon = _appIcon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        ShowInTaskbar = !startHidden;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        ClientSize = new Size(_config.AdvancedDrawerExpanded ? ExpandedWidth : CollapsedWidth, WindowHeight);
        BackColor = ThemeColors.BgWindow;
        ForeColor = ThemeColors.TextPrimary;
        DoubleBuffered = true;

        // Header bar
        var titleLabel = new Label
        {
            Text = "LumaTray",
            Font = _fontTitle,
            ForeColor = ThemeColors.TextPrimary,
            Location = new Point(18, 12),
            AutoSize = true
        };

        var subtitleLabel = new Label
        {
            Text = "Portable Display Color Control",
            Font = _fontSubtitle,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(19, 38),
            AutoSize = true
        };

        _compareButton = CreateFlatButton("Hold A/B", new Point(234, 16), new Size(76, 32), ThemeColors.BgInput);
        _compareButton.Font = _fontBold9;
        _compareButton.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) BeginRawCompare(); };
        _compareButton.MouseUp += (_, _) => EndRawCompare();
        _compareButton.MouseLeave += (_, _) => EndRawCompare();
        _compareButton.LostFocus += (_, _) => EndRawCompare();
        _toolTip.SetToolTip(_compareButton, "Hold to temporarily preview raw display (or hold Space while adjusting sliders)");

        _toggleEffectButton = CreateFlatButton("Effect: ON", new Point(316, 16), new Size(106, 32), ThemeColors.AccentGreen);
        _toggleEffectButton.Font = _fontBold9;
        _toggleEffectButton.Click += (_, _) => ToggleEffectEnabled();

        // Display Target Bar
        var displayLabel = new Label
        {
            Text = "DISPLAY",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(18, 68),
            AutoSize = true
        };

        _displayCombo = new ComboBox
        {
            Location = new Point(78, 63),
            Size = new Size(266, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        _displayCombo.SelectedIndexChanged += OnDisplayTargetChanged;

        _syncDisplaysButton = CreateFlatButton("Sync All", new Point(350, 63), new Size(72, 25), ThemeColors.BgInput);
        _syncDisplaysButton.Font = _fontSmall;
        _syncDisplaysButton.Click += (_, _) => SyncCurrentToAllDisplays();
        _toolTip.SetToolTip(_syncDisplaysButton, "Link all monitors together using the current adjustments");

        // Presets Card
        var presetsCard = CreateCardPanel(new Point(16, 98), new Size(408, 120));

        var presetsHeader = new Label
        {
            Text = "COLOR PRESET",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, 10),
            AutoSize = true
        };

        _unsavedBadgeLabel = new Label
        {
            Text = string.Empty,
            Font = _fontSection,
            ForeColor = ThemeColors.AccentAmber,
            Location = new Point(122, 10),
            Size = new Size(272, 16),
            TextAlign = ContentAlignment.MiddleRight,
            AutoEllipsis = true
        };

        _presetCombo = new ComboBox
        {
            Location = new Point(14, 30),
            Size = new Size(344, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        _presetCombo.SelectedIndexChanged += OnPresetComboChanged;

        _starPresetButton = CreateFlatButton("★", new Point(364, 30), new Size(30, 25), ThemeColors.BgInput);
        _starPresetButton.Font = _fontBold9;
        _starPresetButton.Click += (_, _) => ToggleStarSelectedPreset();
        _toolTip.SetToolTip(_starPresetButton, "Star/unstar preset for Global Hotkey cycling");

        _presetDescriptionLabel = new Label
        {
            Text = string.Empty,
            Font = _fontSmall,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, 61),
            Size = new Size(380, 18),
            AutoEllipsis = true
        };

        _savePresetButton = CreateFlatButton("Save", new Point(14, 84), new Size(58, 26), ThemeColors.AccentMuted);
        _savePresetButton.Click += (_, _) => SaveCurrentPreset();

        var saveAsPresetBtn = CreateFlatButton("Save As...", new Point(78, 84), new Size(82, 26), ThemeColors.AccentBlue);
        saveAsPresetBtn.Click += (_, _) => SaveCurrentAsPreset();

        _deletePresetButton = CreateFlatButton("Delete", new Point(166, 84), new Size(66, 26), ThemeColors.DangerRed);
        _deletePresetButton.Click += (_, _) => DeleteSelectedCustomPreset();

        var importBtn = CreateFlatButton("Import...", new Point(242, 84), new Size(73, 26), ThemeColors.BgInput);
        importBtn.Click += (_, _) => ImportPresets();

        var exportBtn = CreateFlatButton("Export...", new Point(321, 84), new Size(73, 26), ThemeColors.BgInput);
        exportBtn.Click += (_, _) => ExportPresets();

        presetsCard.Controls.AddRange([
            presetsHeader, _unsavedBadgeLabel, _presetCombo, _starPresetButton, _presetDescriptionLabel,
            _savePresetButton, saveAsPresetBtn, _deletePresetButton, importBtn, exportBtn
        ]);

        // Core Adjustments Card
        var slidersCard = CreateCardPanel(new Point(16, 226), new Size(408, 300));

        var slidersHeader = new Label
        {
            Text = "DISPLAY ADJUSTMENTS  (click value to type  •  2× click name to reset)",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, 10),
            AutoSize = true
        };
        slidersCard.Controls.Add(slidersHeader);

        int y = 34;
        int rowStep = 43;

        _brightnessRow = new SliderRow(
            slidersCard, "Brightness", y,
            ColorSettings.MinBrightness, ColorSettings.MaxBrightness, ColorSettings.DefaultBrightness, 10,
            _fontBold9, SliderRow.FormatSignedPercent, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.Brightness), OnSliderValueChanged, toolTip: _toolTip);
        y += rowStep;

        _contrastRow = new SliderRow(
            slidersCard, "Contrast", y,
            ColorSettings.MinContrast, ColorSettings.MaxContrast, ColorSettings.DefaultContrast, 10,
            _fontBold9, SliderRow.FormatPercent, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.Contrast), OnSliderValueChanged, toolTip: _toolTip);
        y += rowStep;

        _saturationRow = new SliderRow(
            slidersCard, "Saturation", y,
            ColorSettings.MinSaturation, ColorSettings.MaxSaturation, ColorSettings.DefaultSaturation, 20,
            _fontBold9, SliderRow.FormatPercent, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.Saturation), OnSliderValueChanged, toolTip: _toolTip);
        y += rowStep;

        _hueRow = new SliderRow(
            slidersCard, "Hue", y,
            ColorSettings.MinHue, ColorSettings.MaxHue, ColorSettings.DefaultHue, 30,
            _fontBold9, SliderRow.FormatSignedDegrees, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.Hue), OnSliderValueChanged, toolTip: _toolTip);
        y += rowStep;

        _gammaRow = new SliderRow(
            slidersCard, "Gamma", y,
            50, 250, 100, 25,
            _fontBold9, SliderRow.FormatGamma, SliderRow.ParseGammaScaledInput,
            () => ResetSingleSlider(SliderKind.Gamma), OnSliderValueChanged, toolTip: _toolTip);
        y += rowStep;

        _tempRow = new SliderRow(
            slidersCard, "Color Temp", y,
            ColorSettings.MinTemperature, ColorSettings.MaxTemperature, ColorSettings.DefaultTemperature, 500,
            _fontBold9, SliderRow.FormatKelvin, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.Temperature), OnSliderValueChanged, toolTip: _toolTip);

        // Collapsible Advanced Drawer Toggle Button
        _advancedToggleButton = CreateFlatButton(
            "▸ Advanced & Automation  (Color+, RGB, DDC/CI, Auto-Apps, Schedule, Hotkeys)",
            new Point(16, 534),
            new Size(408, 28),
            ThemeColors.BgCard);
        _advancedToggleButton.Font = _fontSmall;
        _advancedToggleButton.ForeColor = ThemeColors.AccentBlue;
        _advancedToggleButton.TextAlign = ContentAlignment.MiddleLeft;
        _advancedToggleButton.Padding = new Padding(10, 0, 0, 0);
        _advancedToggleButton.Click += (_, _) => ToggleAdvancedDrawer();

        // Startup & Behavior Card
        var optionsCard = CreateCardPanel(new Point(16, 570), new Size(408, 74));

        _startWithWindowsCheck = new CheckBox
        {
            Text = "Start with Windows",
            Location = new Point(14, 10),
            AutoSize = true,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        _startWithWindowsCheck.CheckedChanged += OnStartWithWindowsChanged;

        _startMinimizedCheck = new CheckBox
        {
            Text = "Start minimized to tray",
            Location = new Point(206, 10),
            AutoSize = true,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        _startMinimizedCheck.CheckedChanged += OnStartMinimizedChanged;

        var resetAllBtn = CreateFlatButton("Reset Neutral", new Point(14, 40), new Size(116, 24), ThemeColors.BgInput);
        resetAllBtn.Font = _fontSmall;
        resetAllBtn.Click += (_, _) => ResetAllToNeutral();

        var hideBtn = CreateFlatButton("Hide to Tray", new Point(216, 40), new Size(96, 24), ThemeColors.BgInput);
        hideBtn.Font = _fontSmall;
        hideBtn.Click += (_, _) => HideToTray();

        var exitBtn = CreateFlatButton("Exit", new Point(320, 40), new Size(74, 24), ThemeColors.DangerRed);
        exitBtn.Font = _fontSmall;
        exitBtn.Click += (_, _) => ExitApplication();

        optionsCard.Controls.AddRange([
            _startWithWindowsCheck, _startMinimizedCheck,
            resetAllBtn, hideBtn, exitBtn
        ]);

        // Status bar label
        _statusLabel = new Label
        {
            Text = "Initializing...",
            Font = _fontSmall,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(18, 652),
            Size = new Size(404, 44),
            AutoEllipsis = true
        };

        Controls.AddRange([
            titleLabel, subtitleLabel, _compareButton, _toggleEffectButton,
            displayLabel, _displayCombo, _syncDisplaysButton,
            presetsCard, slidersCard, _advancedToggleButton, optionsCard, _statusLabel
        ]);

        // Build Right-Side Collapsible Advanced Drawer (MainForm.AdvancedDrawer.cs)
        BuildAdvancedDrawer();
        ApplyDrawerExpansionState(reposition: false);
        ResumeLayout(false);
        PerformLayout();

        // System Tray Menu & Icon
        _trayMenu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ForeColor = ThemeColors.TextPrimary,
            BackColor = ThemeColors.BgCard,
            ShowImageMargin = true
        };

        var openItem = new ToolStripMenuItem("Open LumaTray")
        {
            Font = _fontBold9,
            ForeColor = ThemeColors.TextPrimary
        };
        openItem.Click += (_, _) => ShowFromTray(nearCursor: true);

        _trayToggleEffectItem = new ToolStripMenuItem("Effect Enabled")
        {
            CheckOnClick = false,
            ForeColor = ThemeColors.TextPrimary
        };
        _trayToggleEffectItem.Click += (_, _) => ToggleEffectEnabled();

        _trayPresetsMenu = new ToolStripMenuItem("Presets") { ForeColor = ThemeColors.TextPrimary };
        _trayDisplayMenu = new ToolStripMenuItem("Target Display") { ForeColor = ThemeColors.TextPrimary };

        var trayResetItem = new ToolStripMenuItem("Reset to Neutral") { ForeColor = ThemeColors.TextPrimary };
        trayResetItem.Click += (_, _) => ResetAllToNeutral();

        _trayWheelItem = new ToolStripMenuItem("Tray Wheel Adjusts Brightness") { ForeColor = ThemeColors.TextPrimary };
        _trayWheelItem.Click += (_, _) =>
        {
            _config.TrayWheelBrightnessEnabled = !_config.TrayWheelBrightnessEnabled;
            SyncTrayWheelState();
            ScheduleConfigSave();
        };

        _trayStartWindowsItem = new ToolStripMenuItem("Start with Windows") { ForeColor = ThemeColors.TextPrimary };
        _trayStartWindowsItem.Click += (_, _) => _startWithWindowsCheck.Checked = !_startWithWindowsCheck.Checked;

        _trayStartMinimizedItem = new ToolStripMenuItem("Start Minimized") { ForeColor = ThemeColors.TextPrimary };
        _trayStartMinimizedItem.Click += (_, _) => _startMinimizedCheck.Checked = !_startMinimizedCheck.Checked;

        var trayExitItem = new ToolStripMenuItem("Exit") { ForeColor = ThemeColors.TextPrimary };
        trayExitItem.Click += (_, _) => ExitApplication();

        _trayMenu.Items.AddRange([
            openItem,
            new ToolStripSeparator(),
            _trayToggleEffectItem,
            _trayPresetsMenu,
            _trayDisplayMenu,
            trayResetItem,
            new ToolStripSeparator(),
            _trayWheelItem,
            _trayStartWindowsItem,
            _trayStartMinimizedItem,
            new ToolStripSeparator(),
            trayExitItem
        ]);

        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "LumaTray — Display Color Control",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.MouseMove += (_, _) => _trayWheelHook.RecordTrayHover(Cursor.Position, DeviceDpi / 96f);
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                if (Visible && WindowState != FormWindowState.Minimized)
                {
                    HideToTray();
                }
                else
                {
                    ShowFromTray(nearCursor: true);
                }
            }
        };

        // Always post asynchronously from WH_MOUSE_LL so we never block the low-level mouse hook
        _trayWheelHook.TrayWheelScrolled += deltaSteps =>
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (!IsDisposed && !Disposing)
                    {
                        NudgeBrightness(deltaSteps * 2);
                    }
                });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        };

        // Load saved state into UI and apply to display
        using (SuppressUiEvents())
        {
            _startWithWindowsCheck.Checked = StartupService.IsStartWithWindowsEnabled();
            _startMinimizedCheck.Checked = _config.StartMinimized;

            RefreshDisplaySelector();
            ColorSettings initialSettings = GetActiveTargetSettings();
            LoadSettingsIntoSliders(initialSettings);

            ColorPreset? savedCustomTarget = FindCustomPreset(_config.ActivePresetName);
            _editableCustomPresetName = savedCustomTarget?.Name;

            RefreshPresetLists(_config.ActivePresetName);
            if (_presetCombo.SelectedItem is PresetListItem startupItem &&
                !startupItem.Preset.Settings.ValueEquals(initialSettings))
            {
                _presetCombo.SelectedIndex = -1;
                _config.ActivePresetName = null;
                UpdatePresetSelectionMetadata();
                UpdateTrayPresetCheckmarks();
            }
            else if (_presetCombo.SelectedIndex == -1)
            {
                _config.ActivePresetName = null;
            }

            LoadAdvancedDrawerStateFromConfig();
            UpdatePerDisplayControlAvailability();
            UpdateToggleVisuals();
            SyncTrayWheelState();
        }

        PositionNearTray(nearCursor: false);
        ApplyCurrentSettings();
        RefreshHardwareBrightnessAsync();

        if (_config.AutoProfilesEnabled)
        {
            StartAutoProfileMonitoring();
        }
        if (_config.Schedule.Enabled)
        {
            EvaluateScheduleTick();
            _scheduleTimer.Start();
        }

        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, Marshal.SizeOf<int>());
        int round = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, Marshal.SizeOf<int>());

        if (Program.ShowWindowMessage != 0)
        {
            NativeMethods.ChangeWindowMessageFilterEx(Handle, Program.ShowWindowMessage, NativeMethods.MSGFLT_ALLOW, IntPtr.Zero);
        }

        RegisterGlobalHotkeys();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterGlobalHotkeys();
        base.OnHandleDestroyed(e);
    }

    protected override void SetVisibleCore(bool value)
    {
        if (_allowVisible)
        {
            base.SetVisibleCore(value);
        }
        else
        {
            if (!IsHandleCreated)
            {
                CreateHandle();
            }
            base.SetVisibleCore(false);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!_compareKeyHeld &&
            e.KeyCode == Keys.Space &&
            ActiveControl is not TextBox and not ComboBox and not NumericUpDown and not ButtonBase)
        {
            _compareKeyHeld = true;
            BeginRawCompare();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (_compareKeyHeld && e.KeyCode == Keys.Space)
        {
            _compareKeyHeld = false;
            EndRawCompare();
        }
        base.OnKeyUp(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        _compareKeyHeld = false;
        EndRawCompare();
        base.OnDeactivate(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (Program.ShowWindowMessage != 0 && m.Msg == unchecked((int)Program.ShowWindowMessage))
        {
            ShowFromTray(nearCursor: false);
            return;
        }

        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            HandleGlobalHotkey(m.WParam.ToInt32());
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_isExiting && !Program.IsCrashExiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        CancelAllInlineSliderEdits();
        if (!Program.IsCrashExiting)
        {
            FlushPendingDisplayApply();
        }
        FlushPendingConfigSave();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.SessionEnding -= OnSessionEnding;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;

            UnregisterGlobalHotkeys();
            _trayWheelHook.Dispose();
            _foregroundWatcher.Dispose();

            _saveDebounceTimer.Stop();
            _saveDebounceTimer.Dispose();

            _applyDebounceTimer.Stop();
            _applyDebounceTimer.Dispose();

            _fadeTimer.Stop();
            _fadeTimer.Dispose();

            _hwBrightnessDebounceTimer.Stop();
            _hwBrightnessDebounceTimer.Dispose();

            _autoProfileTimer.Stop();
            _autoProfileTimer.Dispose();

            _scheduleTimer.Stop();
            _scheduleTimer.Dispose();

            _displayChangeDebounceTimer.Stop();
            _displayChangeDebounceTimer.Dispose();

            _powerResumeTimer.Stop();
            _powerResumeTimer.Dispose();

            _sessionUnlockTimer.Stop();
            _sessionUnlockTimer.Dispose();

            _toolTip.Dispose();

            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayMenu.Dispose();
            _appIcon.Dispose();

            _fontRegular.Dispose();
            _fontTitle.Dispose();
            _fontSubtitle.Dispose();
            _fontSection.Dispose();
            _fontBold9.Dispose();
            _fontSmall.Dispose();
        }

        base.Dispose(disposing);
    }

    // -------------------------------------------------------------------------
    // Hold-to-Compare A/B Preview
    // -------------------------------------------------------------------------
    private void BeginRawCompare()
    {
        if (_isComparingRaw)
        {
            return;
        }

        _isComparingRaw = true;
        _fadeTimer.Stop();
        _compareButton.BackColor = ThemeColors.AccentAmber;
        _compareButton.ForeColor = Color.Black;
        _compareButton.Text = "Raw A/B";
        ApplySettingsToDisplayService(GetActiveTargetSettings(), enabled: false, forceReapply: true);
        UpdateStatusAndTrayText("Comparing raw native display (release to restore)");
    }

    private void EndRawCompare()
    {
        if (!_isComparingRaw)
        {
            return;
        }

        _isComparingRaw = false;
        _compareButton.BackColor = ThemeColors.BgInput;
        _compareButton.ForeColor = ThemeColors.TextPrimary;
        _compareButton.Text = "Hold A/B";
        ApplyCurrentSettings(forceReapply: true);
    }

    // -------------------------------------------------------------------------
    // Smooth Transitions (~150ms)
    // -------------------------------------------------------------------------
    private void StartSmoothTransition(ColorSettings from, ColorSettings to, bool targetEnabled)
    {
        bool wasFading = _fadeTimer.Enabled;
        _fadeTimer.Stop();
        ColorSettings effectiveFrom = wasFading ? _currentDisplayedSettings.Clamped() : from.Clamped();

        if (!_config.SmoothFadeEnabled || _isComparingRaw)
        {
            ApplySettingsToDisplayService(to, targetEnabled, forceReapply: false);
            UpdateStatusAndTrayText();
            return;
        }

        _fadeFromSettings = effectiveFrom;
        _fadeToSettings = to.Clamped();
        _fadeTargetEnabled = targetEnabled;
        _fadeDurationMs = Math.Clamp(_config.SmoothFadeMs, 50, 1000);
        _fadeStartTick = Environment.TickCount64;
        _fadeTimer.Start();
    }

    private void OnFadeTimerTick(object? sender, EventArgs e)
    {
        if (_fadeFromSettings is null || _fadeToSettings is null || _isComparingRaw)
        {
            _fadeTimer.Stop();
            return;
        }

        long elapsed = Environment.TickCount64 - _fadeStartTick;
        double progress = Math.Clamp(elapsed / (double)_fadeDurationMs, 0.0, 1.0);
        double eased = progress * progress * (3.0 - 2.0 * progress);

        if (progress >= 1.0)
        {
            _fadeTimer.Stop();
            ApplySettingsToDisplayService(_fadeToSettings, _fadeTargetEnabled, forceReapply: false);
            UpdateStatusAndTrayText();
            return;
        }

        ColorSettings blended = ColorSettings.Lerp(_fadeFromSettings, _fadeToSettings, eased);
        ApplySettingsToDisplayService(blended, enabled: true, forceReapply: false);
    }

    // -------------------------------------------------------------------------
    // Per-Display Targeting & Sync
    // -------------------------------------------------------------------------
    private bool IsPerDisplayMode =>
        !string.Equals(_config.SelectedDisplayId, AppConfig.AllDisplaysTarget, StringComparison.OrdinalIgnoreCase);

    private ColorSettings GetActiveTargetSettings()
    {
        if (!IsPerDisplayMode)
        {
            return _config.CurrentSettings;
        }

        if (!_config.PerDisplaySettings.TryGetValue(_config.SelectedDisplayId, out ColorSettings? devSettings))
        {
            devSettings = _config.CurrentSettings.Clone();
            _config.PerDisplaySettings[_config.SelectedDisplayId] = devSettings;
        }

        return devSettings;
    }

    private void SetActiveTargetSettings(ColorSettings settings)
    {
        ColorSettings clamped = settings.Clamped();
        if (!IsPerDisplayMode)
        {
            _config.CurrentSettings = clamped;
        }
        else
        {
            _config.PerDisplaySettings[_config.SelectedDisplayId] = clamped;
        }
    }

    private void UpdatePerDisplayControlAvailability()
    {
        bool matrixAvailable = !IsPerDisplayMode;
        const string reason = "Only available in 'All Displays (Synced)' mode (per-monitor LUTs support Gamma, Temp, Tint, RGB Gain, Contrast, Black Level, and Brightness)";

        _saturationRow.SetEnabled(matrixAvailable, reason);
        _hueRow.SetEnabled(matrixAvailable, reason);
        _vibranceRow.SetEnabled(matrixAvailable, reason);
        _grayscaleRow.SetEnabled(matrixAvailable, reason);

        _colorVisionCombo.Enabled = matrixAvailable;
        _cvdLabel.ForeColor = matrixAvailable ? ThemeColors.TextPrimary : ThemeColors.TextSecondary;
        _toolTip.SetToolTip(_colorVisionCombo, matrixAvailable ? string.Empty : reason);
        _toolTip.SetToolTip(_cvdLabel, matrixAvailable ? string.Empty : reason);
    }

    private void RefreshDisplaySelector()
    {
        using (SuppressUiEvents())
        {
            _activeDisplays = _displayService.GetActiveDisplays(refresh: true).ToList();

            _displayCombo.BeginUpdate();
            try
            {
                _displayCombo.Items.Clear();
                _displayCombo.Items.Add(new DisplayTargetItem(AppConfig.AllDisplaysTarget, "All Displays (Synced)"));

                foreach (DisplayInfo d in _activeDisplays)
                {
                    _displayCombo.Items.Add(new DisplayTargetItem(d.DeviceName, d.FriendlyName));
                }

                int matchIndex = 0;
                for (int i = 0; i < _displayCombo.Items.Count; i++)
                {
                    if (_displayCombo.Items[i] is DisplayTargetItem item &&
                        string.Equals(item.DisplayId, _config.SelectedDisplayId, StringComparison.OrdinalIgnoreCase))
                    {
                        matchIndex = i;
                        break;
                    }
                }

                _displayCombo.SelectedIndex = matchIndex;
                if (_displayCombo.SelectedItem is DisplayTargetItem selected)
                {
                    _config.SelectedDisplayId = selected.DisplayId;
                }
            }
            finally
            {
                _displayCombo.EndUpdate();
            }

            // Rebuild tray display submenu with Tag = displayId
            foreach (ToolStripItem old in _trayDisplayMenu.DropDownItems.Cast<ToolStripItem>().ToArray())
            {
                old.Dispose();
            }
            _trayDisplayMenu.DropDownItems.Clear();

            foreach (object obj in _displayCombo.Items)
            {
                if (obj is DisplayTargetItem target)
                {
                    string id = target.DisplayId;
                    var item = new ToolStripMenuItem(target.Label.Replace("&", "&&"))
                    {
                        Tag = id,
                        Checked = string.Equals(id, _config.SelectedDisplayId, StringComparison.OrdinalIgnoreCase),
                        ForeColor = ThemeColors.TextPrimary
                    };
                    item.Click += (_, _) => SelectDisplayTarget(id);
                    _trayDisplayMenu.DropDownItems.Add(item);
                }
            }

            _syncDisplaysButton.Enabled = IsPerDisplayMode;
            _syncDisplaysButton.BackColor = IsPerDisplayMode ? ThemeColors.AccentBlue : ThemeColors.BgInput;
            UpdatePerDisplayControlAvailability();
        }
    }

    private void UpdateTrayDisplayCheckmarks()
    {
        foreach (ToolStripItem item in _trayDisplayMenu.DropDownItems)
        {
            if (item is ToolStripMenuItem mi && mi.Tag is string id)
            {
                bool shouldCheck = string.Equals(id, _config.SelectedDisplayId, StringComparison.OrdinalIgnoreCase);
                if (mi.Checked != shouldCheck)
                {
                    mi.Checked = shouldCheck;
                }
            }
        }
    }

    private void SelectDisplayTarget(string displayId)
    {
        for (int i = 0; i < _displayCombo.Items.Count; i++)
        {
            if (_displayCombo.Items[i] is DisplayTargetItem item &&
                string.Equals(item.DisplayId, displayId, StringComparison.OrdinalIgnoreCase))
            {
                _displayCombo.SelectedIndex = i;
                break;
            }
        }
    }

    private void OnDisplayTargetChanged(object? sender, EventArgs e)
    {
        if (IsSuppressingUiEvents || _displayCombo.SelectedItem is not DisplayTargetItem selected)
        {
            return;
        }

        _config.SelectedDisplayId = selected.DisplayId;
        _syncDisplaysButton.Enabled = IsPerDisplayMode;
        _syncDisplaysButton.BackColor = IsPerDisplayMode ? ThemeColors.AccentBlue : ThemeColors.BgInput;
        UpdatePerDisplayControlAvailability();

        using (SuppressUiEvents())
        {
            LoadSettingsIntoSliders(GetActiveTargetSettings());
            SyncPresetSelectionToCurrentSettings();
        }

        UpdateTrayDisplayCheckmarks();
        ApplyCurrentSettings(forceReapply: true);
        RefreshHardwareBrightnessAsync();
        ScheduleConfigSave();
    }

    private void SyncCurrentToAllDisplays()
    {
        ColorSettings source = ReadSettingsFromSliders();
        _config.CurrentSettings = source.Clone();
        foreach (DisplayInfo d in _activeDisplays)
        {
            _config.PerDisplaySettings[d.DeviceName] = source.Clone();
        }
        _config.SelectedDisplayId = AppConfig.AllDisplaysTarget;

        using (SuppressUiEvents())
        {
            _displayCombo.SelectedIndex = 0;
            _syncDisplaysButton.Enabled = false;
            _syncDisplaysButton.BackColor = ThemeColors.BgInput;
            UpdatePerDisplayControlAvailability();
        }

        UpdateTrayDisplayCheckmarks();
        ApplyCurrentSettings(forceReapply: true);
        RefreshHardwareBrightnessAsync();
        FlushPendingConfigSave(forceSave: true);
        UpdateStatusAndTrayText("Synced all displays to current settings");
    }

    // -------------------------------------------------------------------------
    // Global Hotkeys
    // -------------------------------------------------------------------------
    private void RegisterGlobalHotkeys()
    {
        UnregisterGlobalHotkeys();
        if (!IsHandleCreated || !_config.Hotkeys.Enabled)
        {
            UpdateHotkeyStatusLabel("Global hotkeys disabled");
            return;
        }

        int registered = 0;
        var failed = new List<string>();

        void TryReg(int id, HotkeyBinding b, string name)
        {
            if (!b.IsValid) return;
            if (NativeMethods.RegisterHotKey(Handle, id, b.ToWin32Modifiers(), b.ToWin32VirtualKey()))
            {
                registered++;
            }
            else
            {
                failed.Add(name);
            }
        }

        HotkeyConfig hk = _config.Hotkeys;
        TryReg(HotkeyIdToggleEffect, hk.ToggleEffect, "Toggle Effect");
        TryReg(HotkeyIdCyclePreset, hk.CycleStarredPreset, "Cycle Preset");
        TryReg(HotkeyIdBrightnessUp, hk.BrightnessUp, "Brightness+");
        TryReg(HotkeyIdBrightnessDown, hk.BrightnessDown, "Brightness-");
        TryReg(HotkeyIdTempWarmer, hk.TempWarmer, "Warmer");
        TryReg(HotkeyIdTempCooler, hk.TempCooler, "Cooler");

        string note = failed.Count == 0
            ? $"Active ({registered} shortcut(s) registered)"
            : $"Conflict on: {string.Join(", ", failed)}";
        UpdateHotkeyStatusLabel(note);
    }

    private void UnregisterGlobalHotkeys()
    {
        if (!IsHandleCreated) return;
        NativeMethods.UnregisterHotKey(Handle, HotkeyIdToggleEffect);
        NativeMethods.UnregisterHotKey(Handle, HotkeyIdCyclePreset);
        NativeMethods.UnregisterHotKey(Handle, HotkeyIdBrightnessUp);
        NativeMethods.UnregisterHotKey(Handle, HotkeyIdBrightnessDown);
        NativeMethods.UnregisterHotKey(Handle, HotkeyIdTempWarmer);
        NativeMethods.UnregisterHotKey(Handle, HotkeyIdTempCooler);
    }

    private void HandleGlobalHotkey(int id)
    {
        switch (id)
        {
            case HotkeyIdToggleEffect:
                ToggleEffectEnabled();
                break;
            case HotkeyIdCyclePreset:
                CycleStarredPresets();
                break;
            case HotkeyIdBrightnessUp:
                NudgeBrightness(+5);
                break;
            case HotkeyIdBrightnessDown:
                NudgeBrightness(-5);
                break;
            case HotkeyIdTempWarmer:
                NudgeColorTemperature(-300);
                break;
            case HotkeyIdTempCooler:
                NudgeColorTemperature(+300);
                break;
        }
    }

    private void CycleStarredPresets()
    {
        List<ColorPreset> starred = GetAllPresets().Where(IsPresetStarred).ToList();
        if (starred.Count == 0)
        {
            starred = GetAllPresets().ToList();
        }
        if (starred.Count == 0)
        {
            return;
        }

        int currentIdx = starred.FindIndex(p => string.Equals(p.Name, _config.ActivePresetName, StringComparison.OrdinalIgnoreCase));
        int nextIdx = (currentIdx + 1) % starred.Count;
        SelectPresetByName(starred[nextIdx].Name);
    }

    private void NudgeBrightness(int delta)
    {
        int next = Math.Clamp(_brightnessRow.Value + delta, ColorSettings.MinBrightness, ColorSettings.MaxBrightness);
        _brightnessRow.Value = next;
    }

    private void NudgeColorTemperature(int deltaKelvin)
    {
        int next = Math.Clamp(_tempRow.Value + deltaKelvin, ColorSettings.MinTemperature, ColorSettings.MaxTemperature);
        _tempRow.Value = next;
    }

    // -------------------------------------------------------------------------
    // Per-App Auto-Profiles (Event-Driven WinEventHook with Timer Fallback)
    // -------------------------------------------------------------------------
    private void StartAutoProfileMonitoring()
    {
        _lastForegroundExe = null;
        if (_foregroundWatcher.Start())
        {
            _autoProfileTimer.Stop();
            PollForegroundAppAutoProfile();
        }
        else
        {
            _autoProfileTimer.Start();
        }
    }

    private void StopAutoProfileMonitoring(bool restorePrevious)
    {
        _foregroundWatcher.Stop();
        _autoProfileTimer.Stop();
        _lastForegroundExe = null;
        if (restorePrevious)
        {
            RestorePreAutoProfileIfActive();
        }
        else
        {
            _activeAutoRule = null;
        }
    }

    private void RestorePreAutoProfileIfActive()
    {
        if (_activeAutoRule is null)
        {
            return;
        }

        _activeAutoRule = null;
        if (_preAutoProfileSettings is null)
        {
            return;
        }

        ColorSettings from = _config.EffectEnabled ? _currentDisplayedSettings.Clone() : ColorSettings.Neutral();
        using (SuppressUiEvents())
        {
            if (!string.IsNullOrWhiteSpace(_preAutoProfileDisplayId) &&
                string.Equals(_preAutoProfileDisplayId, _config.SelectedDisplayId, StringComparison.OrdinalIgnoreCase))
            {
                SetActiveTargetSettings(_preAutoProfileSettings);
            }
            else if (!string.IsNullOrWhiteSpace(_preAutoProfileDisplayId))
            {
                if (string.Equals(_preAutoProfileDisplayId, AppConfig.AllDisplaysTarget, StringComparison.OrdinalIgnoreCase))
                {
                    _config.CurrentSettings = _preAutoProfileSettings.Clamped();
                }
                else
                {
                    _config.PerDisplaySettings[_preAutoProfileDisplayId] = _preAutoProfileSettings.Clamped();
                }
            }

            _config.ActivePresetName = _preAutoProfilePreset;
            _config.EffectEnabled = _preAutoProfileEnabled;
            LoadSettingsIntoSliders(GetActiveTargetSettings());
            SyncPresetSelectionToCurrentSettings();
            UpdateToggleVisuals();
        }

        _preAutoProfileSettings = null;
        _preAutoProfilePreset = null;
        _preAutoProfileDisplayId = null;

        StartSmoothTransition(from, _config.EffectEnabled ? GetActiveTargetSettings() : ColorSettings.Neutral(), _config.EffectEnabled);
    }

    private void PollForegroundAppAutoProfile()
    {
        if (!_config.AutoProfilesEnabled || _isComparingRaw || IsDisposed || Disposing)
        {
            return;
        }

        (uint pid, string? exe) = ForegroundAppService.GetForegroundProcessInfo();
        if (pid == 0 || string.IsNullOrWhiteSpace(exe))
        {
            return;
        }

        // Ignore LumaTray itself by PID (works even if portable .exe is renamed)
        if (pid == (uint)Environment.ProcessId)
        {
            return;
        }

        if (string.Equals(exe, _lastForegroundExe, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        _lastForegroundExe = exe;

        AppProfileRule? matched = _config.AppProfiles.FirstOrDefault(r =>
            r.Enabled && string.Equals(r.ProcessName, exe, StringComparison.OrdinalIgnoreCase));

        UpdateAutoProfileLiveLabel(exe, matched);

        if (matched is not null)
        {
            if (_activeAutoRule is null)
            {
                _preAutoProfileSettings = GetActiveTargetSettings().Clone();
                _preAutoProfilePreset = _config.ActivePresetName;
                _preAutoProfileDisplayId = _config.SelectedDisplayId;
                _preAutoProfileEnabled = _config.EffectEnabled;
            }

            _activeAutoRule = matched;
            if (matched.Action == AppProfileAction.BypassEffect)
            {
                ColorSettings prev = _currentDisplayedSettings.Clone();
                _config.EffectEnabled = false;
                UpdateToggleVisuals();
                StartSmoothTransition(prev, ColorSettings.Neutral(), targetEnabled: false);
                UpdateStatusAndTrayText($"Auto-Profile: Bypassed for {exe}");
            }
            else if (!string.IsNullOrWhiteSpace(matched.PresetName))
            {
                if (SelectPresetByName(matched.PresetName, saveConfig: false))
                {
                    UpdateStatusAndTrayText($"Auto-Profile: {matched.PresetName} ({exe})");
                }
                else
                {
                    UpdateStatusAndTrayText($"Auto-Profile preset \"{matched.PresetName}\" not found ({exe})");
                }
            }
        }
        else if (_activeAutoRule is not null)
        {
            RestorePreAutoProfileIfActive();
        }
    }

    // -------------------------------------------------------------------------
    // Time / Sunrise-Sunset Schedule
    // -------------------------------------------------------------------------
    private void EvaluateScheduleTick()
    {
        if (!_config.Schedule.Enabled || _activeAutoRule is not null || _isComparingRaw)
        {
            return;
        }

        SolarCalculator.ScheduleEvaluation eval = SolarCalculator.Evaluate(_config.Schedule, DateTime.Now);
        if (!_config.EffectEnabled)
        {
            UpdateScheduleLiveLabel($"{eval.Summary} (Paused: Effect OFF)");
            return;
        }

        UpdateScheduleLiveLabel(eval.Summary);

        // Increase tick precision during active fade transitions
        int desiredInterval = eval.IsInTransition ? 2000 : 15000;
        if (_scheduleTimer.Interval != desiredInterval)
        {
            _scheduleTimer.Interval = desiredInterval;
        }

        if (Math.Abs(eval.NightWeight - _lastScheduleNightWeight) < 0.005)
        {
            return;
        }
        _lastScheduleNightWeight = eval.NightWeight;

        ColorPreset? dayPreset = GetAllPresets().FirstOrDefault(p =>
            string.Equals(p.Name, _config.Schedule.DayPresetName, StringComparison.OrdinalIgnoreCase));
        ColorPreset? nightPreset = GetAllPresets().FirstOrDefault(p =>
            string.Equals(p.Name, _config.Schedule.NightPresetName, StringComparison.OrdinalIgnoreCase));

        ColorSettings daySettings = dayPreset?.Settings ?? ColorSettings.Neutral();
        ColorSettings nightSettings = nightPreset?.Settings ?? ColorSettings.Neutral();

        ColorSettings blended = ColorSettings.Lerp(daySettings, nightSettings, eval.NightWeight);

        using (SuppressUiEvents())
        {
            SetActiveTargetSettings(blended);
            _config.ActivePresetName = eval.IsInTransition
                ? null
                : (eval.NightWeight >= 0.5 ? nightPreset?.Name : dayPreset?.Name);
            LoadSettingsIntoSliders(blended);
            SyncPresetSelectionToCurrentSettings();
            UpdateToggleVisuals();
        }

        ApplyCurrentSettings();
    }

    // -------------------------------------------------------------------------
    // System Events
    // -------------------------------------------------------------------------
    private void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        void HandleShutdown()
        {
            FlushPendingConfigSave(forceSave: true);
            _displayService.ResetToSystemDefaults();
        }

        if (IsHandleCreated && InvokeRequired)
        {
            try
            {
                Invoke(HandleShutdown);
                return;
            }
            catch
            {
                // Fall through if UI loop is already tearing down
            }
        }

        HandleShutdown();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing) return;
        SafeInvokeOnUiThread(() =>
        {
            if (IsDisposed || Disposing) return;
            _displayChangeDebounceTimer.Stop();
            _displayChangeDebounceTimer.Start();
        });
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume || IsDisposed || Disposing) return;
        SafeInvokeOnUiThread(() =>
        {
            if (IsDisposed || Disposing) return;
            _powerResumeTimer.Stop();
            _powerResumeTimer.Start();
        });
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason != SessionSwitchReason.SessionUnlock || IsDisposed || Disposing) return;
        SafeInvokeOnUiThread(() =>
        {
            if (IsDisposed || Disposing) return;
            _sessionUnlockTimer.Stop();
            _sessionUnlockTimer.Start();
        });
    }

    private void SafeInvokeOnUiThread(Action action)
    {
        if (IsDisposed || Disposing) return;
        try
        {
            if (IsHandleCreated && InvokeRequired)
            {
                BeginInvoke(action);
            }
            else if (!InvokeRequired)
            {
                action();
            }
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    // -------------------------------------------------------------------------
    // Window Show/Hide & Persistence
    // -------------------------------------------------------------------------
    private void ShowFromTray(bool nearCursor = false)
    {
        _allowVisible = true;
        ShowInTaskbar = true;
        PositionNearTray(nearCursor);
        Show();
        WindowState = FormWindowState.Normal;
        BringToFront();
        Activate();
    }

    private void HideToTray()
    {
        CancelAllInlineSliderEdits();
        FlushPendingDisplayApply();
        FlushPendingConfigSave();
        Hide();
        ShowInTaskbar = false;
    }

    private void PositionNearTray(bool nearCursor)
    {
        Screen? targetScreen = nearCursor
            ? Screen.FromPoint(Cursor.Position)
            : Screen.PrimaryScreen;
        Rectangle workArea = targetScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        int x = Math.Max(workArea.Left + 12, workArea.Right - Width - 14);
        int y = Math.Max(workArea.Top + 12, workArea.Bottom - Height - 14);
        Location = new Point(x, y);
    }

    private void ExitApplication()
    {
        _isExiting = true;
        FlushPendingDisplayApply();
        FlushPendingConfigSave(forceSave: true);
        Close();
    }

    private void ScheduleDisplayApply()
    {
        _fadeTimer.Stop();
        long now = Environment.TickCount64;
        if (!_applyDebounceTimer.Enabled && (now - _lastDisplayApplyTick) >= DisplayApplyMinIntervalMs)
        {
            FlushPendingDisplayApply(forceNow: true);
            return;
        }

        _hasPendingDisplayApply = true;
        if (!_applyDebounceTimer.Enabled)
        {
            _applyDebounceTimer.Start();
        }
    }

    private void FlushPendingDisplayApply(bool forceNow = false)
    {
        _applyDebounceTimer.Stop();
        if (forceNow || _hasPendingDisplayApply)
        {
            _hasPendingDisplayApply = false;
            _lastDisplayApplyTick = Environment.TickCount64;
            ApplyCurrentSettings();
        }
    }

    private void ScheduleConfigSave()
    {
        _hasPendingConfigSave = true;
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    private void FlushPendingConfigSave(bool forceSave = false)
    {
        _saveDebounceTimer.Stop();
        if (forceSave || _hasPendingConfigSave)
        {
            AppConfig toSave = BuildConfigSnapshotForPersistence();
            if (_storageService.SaveConfig(toSave))
            {
                _hasPendingConfigSave = false;
            }
        }
    }

    /// <summary>
    /// Ensures temporary Per-App Auto-Profile overrides are never persisted over the user's real baseline settings.
    /// </summary>
    private AppConfig BuildConfigSnapshotForPersistence()
    {
        if (_activeAutoRule is null || _preAutoProfileSettings is null)
        {
            return _config;
        }

        var perDisplayCopy = new Dictionary<string, ColorSettings>(_config.PerDisplaySettings.Count, StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, ColorSettings> kvp in _config.PerDisplaySettings)
        {
            perDisplayCopy[kvp.Key] = kvp.Value.Clone();
        }

        ColorSettings currentCopy = _config.CurrentSettings.Clone();
        if (string.IsNullOrWhiteSpace(_preAutoProfileDisplayId) ||
            string.Equals(_preAutoProfileDisplayId, AppConfig.AllDisplaysTarget, StringComparison.OrdinalIgnoreCase))
        {
            currentCopy = _preAutoProfileSettings.Clone();
        }
        else
        {
            perDisplayCopy[_preAutoProfileDisplayId] = _preAutoProfileSettings.Clone();
        }

        return new AppConfig
        {
            EffectEnabled = _preAutoProfileEnabled,
            StartMinimized = _config.StartMinimized,
            ActivePresetName = _preAutoProfilePreset,
            CurrentSettings = currentCopy,
            SelectedDisplayId = _config.SelectedDisplayId,
            PerDisplaySettings = perDisplayCopy,
            SmoothFadeEnabled = _config.SmoothFadeEnabled,
            SmoothFadeMs = _config.SmoothFadeMs,
            TrayWheelBrightnessEnabled = _config.TrayWheelBrightnessEnabled,
            AdvancedDrawerExpanded = _config.AdvancedDrawerExpanded,
            StarredBuiltInPresets = _config.StarredBuiltInPresets,
            AutoProfilesEnabled = _config.AutoProfilesEnabled,
            AppProfiles = _config.AppProfiles,
            Schedule = _config.Schedule,
            Hotkeys = _config.Hotkeys
        };
    }

    // -------------------------------------------------------------------------
    // Presets & Starring
    // -------------------------------------------------------------------------
    private IEnumerable<ColorPreset> GetAllPresets() => _builtInPresets.Concat(_customPresets);

    private void ApplyStarredBuiltInsFromConfig()
    {
        var set = new HashSet<string>(_config.StarredBuiltInPresets, StringComparer.OrdinalIgnoreCase);
        foreach (ColorPreset p in _builtInPresets)
        {
            p.IsStarred = set.Contains(p.Name);
        }
    }

    private bool IsPresetStarred(ColorPreset preset) => preset.IsStarred;

    private void ToggleStarSelectedPreset()
    {
        ColorPreset? target = (_presetCombo.SelectedItem as PresetListItem)?.Preset
            ?? FindCustomPreset(_editableCustomPresetName);
        if (target is null)
        {
            return;
        }

        target.IsStarred = !target.IsStarred;
        if (target.IsBuiltIn)
        {
            _config.StarredBuiltInPresets = _builtInPresets
                .Where(p => p.IsStarred)
                .Select(p => p.Name)
                .ToList();
            FlushPendingConfigSave(forceSave: true);
        }
        else
        {
            try
            {
                List<ColorPreset> saved = _storageService.SaveCustomPresets(_customPresets);
                ReplaceCustomPresetsList(saved);
            }
            catch
            {
                // Ignore IO error
            }
        }

        RefreshPresetLists(_config.ActivePresetName);
    }

    private ColorPreset? FindCustomPreset(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return _customPresets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private void ReplaceCustomPresetsList(List<ColorPreset> updated)
    {
        _customPresets.Clear();
        _customPresets.AddRange(updated);
    }

    private void RefreshPresetLists(string? selectName)
    {
        using (SuppressUiEvents())
        {
            _presetCombo.BeginUpdate();
            try
            {
                _presetCombo.Items.Clear();

                foreach (ToolStripItem oldItem in _trayPresetsMenu.DropDownItems.Cast<ToolStripItem>().ToArray())
                {
                    oldItem.Dispose();
                }
                _trayPresetsMenu.DropDownItems.Clear();

                foreach (ColorPreset preset in _builtInPresets)
                {
                    _presetCombo.Items.Add(new PresetListItem(preset));
                    AddTrayPresetItem(preset);
                }

                if (_customPresets.Count > 0)
                {
                    _trayPresetsMenu.DropDownItems.Add(new ToolStripSeparator());
                    foreach (ColorPreset preset in _customPresets)
                    {
                        _presetCombo.Items.Add(new PresetListItem(preset));
                        AddTrayPresetItem(preset);
                    }
                }

                int selectedIndex = -1;
                if (!string.IsNullOrWhiteSpace(selectName))
                {
                    for (int i = 0; i < _presetCombo.Items.Count; i++)
                    {
                        if (_presetCombo.Items[i] is PresetListItem item &&
                            string.Equals(item.Preset.Name, selectName, StringComparison.OrdinalIgnoreCase))
                        {
                            selectedIndex = i;
                            break;
                        }
                    }
                }

                _presetCombo.SelectedIndex = selectedIndex;
            }
            finally
            {
                _presetCombo.EndUpdate();
            }

            RefreshSchedulePresetDropdowns();
            UpdatePresetSelectionMetadata();
            UpdateTrayPresetCheckmarks();
        }
    }

    private void AddTrayPresetItem(ColorPreset preset)
    {
        string label = (preset.IsStarred ? $"★ {preset.Name}" : preset.Name).Replace("&", "&&");
        string presetName = preset.Name;
        var item = new ToolStripMenuItem(label)
        {
            Tag = presetName,
            ForeColor = ThemeColors.TextPrimary
        };
        item.Click += (_, _) => SelectPresetByName(presetName);
        _trayPresetsMenu.DropDownItems.Add(item);
    }

    private void UpdateTrayPresetCheckmarks()
    {
        foreach (ToolStripItem item in _trayPresetsMenu.DropDownItems)
        {
            if (item is ToolStripMenuItem menuItem && menuItem.Tag is string name)
            {
                bool shouldCheck = string.Equals(name, _config.ActivePresetName, StringComparison.OrdinalIgnoreCase);
                if (menuItem.Checked != shouldCheck)
                {
                    menuItem.Checked = shouldCheck;
                }
            }
        }
    }

    private bool SelectPresetByName(string presetName, bool saveConfig = true)
    {
        ColorPreset? preset = GetAllPresets()
            .FirstOrDefault(p => string.Equals(p.Name, presetName, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
        {
            return false;
        }

        ColorSettings previous = _config.EffectEnabled ? _currentDisplayedSettings.Clone() : ColorSettings.Neutral();
        ColorSettings next = preset.Settings.Clamped();

        using (SuppressUiEvents())
        {
            _config.ActivePresetName = preset.Name;
            SetActiveTargetSettings(next);
            _config.EffectEnabled = true;
            _editableCustomPresetName = preset.IsBuiltIn ? null : preset.Name;

            for (int i = 0; i < _presetCombo.Items.Count; i++)
            {
                if (_presetCombo.Items[i] is PresetListItem item &&
                    string.Equals(item.Preset.Name, preset.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (_presetCombo.SelectedIndex != i)
                    {
                        _presetCombo.SelectedIndex = i;
                    }
                    break;
                }
            }

            LoadSettingsIntoSliders(next);
            UpdatePresetSelectionMetadata();
            UpdateToggleVisuals();
            UpdateTrayPresetCheckmarks();
        }

        StartSmoothTransition(previous, next, targetEnabled: true);
        if (saveConfig)
        {
            FlushPendingConfigSave(forceSave: true);
        }

        return true;
    }

    private void OnPresetComboChanged(object? sender, EventArgs e)
    {
        if (IsSuppressingUiEvents) return;
        if (_presetCombo.SelectedItem is PresetListItem selected)
        {
            SelectPresetByName(selected.Preset.Name);
        }
    }

    private void SyncPresetSelectionToCurrentSettings()
    {
        ColorSettings active = GetActiveTargetSettings();
        ColorPreset? matching = null;

        // Preserve current preset selection if its settings still match (avoids jumping to a built-in with identical values)
        if (!string.IsNullOrWhiteSpace(_config.ActivePresetName))
        {
            ColorPreset? current = GetAllPresets().FirstOrDefault(p =>
                string.Equals(p.Name, _config.ActivePresetName, StringComparison.OrdinalIgnoreCase));
            if (current is not null && current.Settings.ValueEquals(active))
            {
                matching = current;
            }
        }

        matching ??= GetAllPresets().FirstOrDefault(p => p.Settings.ValueEquals(active));
        _config.ActivePresetName = matching?.Name;

        if (matching is not null)
        {
            _editableCustomPresetName = matching.IsBuiltIn ? null : matching.Name;
        }

        if (matching is null)
        {
            if (_presetCombo.SelectedIndex != -1)
            {
                _presetCombo.SelectedIndex = -1;
            }
        }
        else
        {
            for (int i = 0; i < _presetCombo.Items.Count; i++)
            {
                if (_presetCombo.Items[i] is PresetListItem item &&
                    string.Equals(item.Preset.Name, matching.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (_presetCombo.SelectedIndex != i)
                    {
                        _presetCombo.SelectedIndex = i;
                    }
                    break;
                }
            }
        }

        UpdatePresetSelectionMetadata();
        UpdateTrayPresetCheckmarks();
    }

    private void UpdatePresetSelectionMetadata()
    {
        ColorSettings activeSettings = GetActiveTargetSettings();
        ColorPreset? editableTarget = FindCustomPreset(_editableCustomPresetName);
        string descriptionText;
        string unsavedBadge = string.Empty;
        bool canDelete;
        bool isStarred = false;
        bool canStar = false;

        if (_presetCombo.SelectedItem is PresetListItem selected)
        {
            descriptionText = string.IsNullOrWhiteSpace(selected.Preset.Description)
                ? (selected.Preset.IsBuiltIn ? "Built-in preset" : "Custom preset")
                : selected.Preset.Description;
            canDelete = !selected.Preset.IsBuiltIn;
            isStarred = selected.Preset.IsStarred;
            canStar = true;
        }
        else if (editableTarget is not null)
        {
            string starPrefix = editableTarget.IsStarred ? "★ " : string.Empty;
            unsavedBadge = $"{starPrefix}{editableTarget.Name} *  (Modified)";
            descriptionText = $"Unsaved changes to \"{editableTarget.Name}\" — click 'Save' to overwrite.";
            canDelete = false;
            isStarred = editableTarget.IsStarred;
            canStar = true;
        }
        else
        {
            unsavedBadge = "Custom *";
            descriptionText = "Custom unsaved adjustment — click 'Save As...' to store it.";
            canDelete = false;
        }

        if (_unsavedBadgeLabel.Text != unsavedBadge)
        {
            _unsavedBadgeLabel.Text = unsavedBadge;
        }

        if (_presetDescriptionLabel.Text != descriptionText)
        {
            _presetDescriptionLabel.Text = descriptionText;
        }

        _starPresetButton.Enabled = canStar;
        _starPresetButton.Text = isStarred ? "★" : "☆";
        _starPresetButton.ForeColor = isStarred ? ThemeColors.AccentAmber : ThemeColors.TextSecondary;

        if (_deletePresetButton.Enabled != canDelete)
        {
            _deletePresetButton.Enabled = canDelete;
        }
        Color deleteColor = canDelete ? ThemeColors.DangerRed : ThemeColors.AccentMuted;
        if (_deletePresetButton.BackColor != deleteColor)
        {
            _deletePresetButton.BackColor = deleteColor;
        }

        bool isBuiltInSelected = _presetCombo.SelectedItem is PresetListItem sel && sel.Preset.IsBuiltIn;
        bool canQuickSave = !isBuiltInSelected &&
                            editableTarget is not null &&
                            !editableTarget.Settings.ValueEquals(activeSettings);

        if (_savePresetButton.Enabled != canQuickSave)
        {
            _savePresetButton.Enabled = canQuickSave;
        }
        Color saveColor = canQuickSave ? ThemeColors.AccentGreen : ThemeColors.AccentMuted;
        if (_savePresetButton.BackColor != saveColor)
        {
            _savePresetButton.BackColor = saveColor;
        }

        string saveTip = canQuickSave && editableTarget is not null
            ? $"Save changes to \"{editableTarget.Name}\""
            : (editableTarget is not null && !isBuiltInSelected
                ? $"No unsaved changes to \"{editableTarget.Name}\""
                : "Select a custom preset and adjust sliders to enable quick Save");
        if (_toolTip.GetToolTip(_savePresetButton) != saveTip)
        {
            _toolTip.SetToolTip(_savePresetButton, saveTip);
        }
    }

    private void SaveCurrentPreset()
    {
        FlushPendingDisplayApply();

        ColorPreset? target = FindCustomPreset(_editableCustomPresetName);
        if (target is null) return;

        ColorSettings updatedSettings = ReadSettingsFromSliders();
        List<ColorPreset> backup = _customPresets.Select(p => p.Clone()).ToList();

        target.Settings = updatedSettings;

        try
        {
            List<ColorPreset> saved = _storageService.SaveCustomPresets(_customPresets);
            ReplaceCustomPresetsList(saved);
        }
        catch (Exception ex)
        {
            ReplaceCustomPresetsList(backup);
            MessageBox.Show(this, $"Failed to save preset \"{target.Name}\":\n{ex.Message}", "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        SetActiveTargetSettings(updatedSettings);
        _config.ActivePresetName = target.Name;
        _editableCustomPresetName = target.Name;
        FlushPendingConfigSave(forceSave: true);
        RefreshPresetLists(target.Name);
        UpdateStatusAndTrayText($"Saved changes to \"{target.Name}\"");
    }

    private void SaveCurrentAsPreset()
    {
        FlushPendingDisplayApply();

        string initialName = string.Empty;
        string initialDesc = string.Empty;
        if (_presetCombo.SelectedItem is PresetListItem selected && !selected.Preset.IsBuiltIn)
        {
            initialName = selected.Preset.Name;
            initialDesc = selected.Preset.Description;
        }
        else if (FindCustomPreset(_editableCustomPresetName) is ColorPreset editableTarget)
        {
            initialName = editableTarget.Name;
            initialDesc = editableTarget.Description;
        }

        using var dialog = new PresetNameDialog(initialName, initialDesc);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        string name = dialog.PresetName;
        if (_builtInPresets.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, $"\"{name}\" is a built-in preset name. Please choose a different name.", "LumaTray", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        ColorPreset? existing = _customPresets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        List<ColorPreset> backup = _customPresets.Select(p => p.Clone()).ToList();

        if (existing is not null)
        {
            if (MessageBox.Show(this, $"A custom preset named \"{name}\" already exists. Overwrite it?", "Overwrite Preset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            existing.Name = name;
            existing.Description = dialog.PresetDescription;
            existing.Settings = ReadSettingsFromSliders();
        }
        else
        {
            _customPresets.Add(new ColorPreset
            {
                Name = name,
                Description = dialog.PresetDescription,
                IsStarred = true,
                IsBuiltIn = false,
                Settings = ReadSettingsFromSliders()
            });
        }

        try
        {
            List<ColorPreset> saved = _storageService.SaveCustomPresets(_customPresets);
            ReplaceCustomPresetsList(saved);
        }
        catch (Exception ex)
        {
            ReplaceCustomPresetsList(backup);
            MessageBox.Show(this, $"Failed to save custom preset:\n{ex.Message}", "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _config.ActivePresetName = name;
        _editableCustomPresetName = name;
        FlushPendingConfigSave(forceSave: true);
        RefreshPresetLists(name);
        UpdateStatusAndTrayText($"Saved preset \"{name}\"");
    }

    private void DeleteSelectedCustomPreset()
    {
        if (_presetCombo.SelectedItem is not PresetListItem selected || selected.Preset.IsBuiltIn) return;

        string deletedName = selected.Preset.Name;
        int affectedRules = _config.AppProfiles.Count(r =>
            r.Action == AppProfileAction.ApplyPreset &&
            string.Equals(r.PresetName, deletedName, StringComparison.OrdinalIgnoreCase));
        bool usedInSchedule = string.Equals(_config.Schedule.DayPresetName, deletedName, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(_config.Schedule.NightPresetName, deletedName, StringComparison.OrdinalIgnoreCase);

        string extraNote = (affectedRules > 0 || usedInSchedule)
            ? "\n\nNote: Any Auto-Profile rules or Schedule slots referencing this preset will be updated/disabled."
            : string.Empty;

        if (MessageBox.Show(this, $"Delete custom preset \"{deletedName}\"?{extraNote}", "Delete Preset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        List<ColorPreset> backup = _customPresets.Select(p => p.Clone()).ToList();
        _customPresets.RemoveAll(p => string.Equals(p.Name, deletedName, StringComparison.OrdinalIgnoreCase));

        try
        {
            List<ColorPreset> saved = _storageService.SaveCustomPresets(_customPresets);
            ReplaceCustomPresetsList(saved);
        }
        catch (Exception ex)
        {
            ReplaceCustomPresetsList(backup);
            MessageBox.Show(this, $"Failed to delete custom preset:\n{ex.Message}", "Delete Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        // Clean up dangling references in Auto-Profiles and Schedule
        if (affectedRules > 0)
        {
            foreach (AppProfileRule rule in _config.AppProfiles)
            {
                if (rule.Action == AppProfileAction.ApplyPreset &&
                    string.Equals(rule.PresetName, deletedName, StringComparison.OrdinalIgnoreCase))
                {
                    rule.Enabled = false;
                    rule.PresetName = "Balanced Desktop";
                }
            }
            RefreshAppRulesList();
        }

        if (string.Equals(_config.Schedule.DayPresetName, deletedName, StringComparison.OrdinalIgnoreCase))
        {
            _config.Schedule.DayPresetName = "Balanced Desktop";
        }
        if (string.Equals(_config.Schedule.NightPresetName, deletedName, StringComparison.OrdinalIgnoreCase))
        {
            _config.Schedule.NightPresetName = "Night Warm";
        }

        _config.ActivePresetName = null;
        _editableCustomPresetName = null;
        FlushPendingConfigSave(forceSave: true);
        RefreshPresetLists(null);
        UpdateStatusAndTrayText();
    }

    private static string BuildBoundedName(string baseName, string suffix)
    {
        int maxBase = Math.Max(1, StorageService.MaxPresetNameLength - suffix.Length);
        string trimmedBase = baseName.Length > maxBase ? baseName[..maxBase].TrimEnd() : baseName;
        return trimmedBase + suffix;
    }

    private void ImportPresets()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Import Color Presets",
            Filter = "LumaTray Preset Files (*.json)|*.json|All Files (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        List<ColorPreset> backup = _customPresets.Select(p => p.Clone()).ToList();
        try
        {
            List<ColorPreset> imported = _storageService.ImportPresetsFromFile(dialog.FileName);
            if (imported.Count == 0)
            {
                MessageBox.Show(this, "No valid presets were found in the selected file.", "Import Presets", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var resolved = new List<(string Name, ColorPreset Source)>();
            var batchNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ColorPreset preset in imported)
            {
                string targetName = preset.Name;
                if (_builtInPresets.Any(b => string.Equals(b.Name, targetName, StringComparison.OrdinalIgnoreCase)))
                {
                    targetName = BuildBoundedName(targetName, " (Imported)");
                }

                string uniqueName = targetName;
                int suffix = 2;
                while (!batchNames.Add(uniqueName))
                {
                    uniqueName = BuildBoundedName(targetName, $" ({suffix++})");
                }

                resolved.Add((uniqueName, preset));
            }

            int overwriteCount = resolved.Count(r =>
                _customPresets.Any(c => string.Equals(c.Name, r.Name, StringComparison.OrdinalIgnoreCase)));

            bool allowOverwrite = true;
            if (overwriteCount > 0)
            {
                DialogResult overwriteChoice = MessageBox.Show(
                    this,
                    $"{overwriteCount} imported preset(s) match existing custom preset names.\nClick YES to overwrite existing presets, or NO to skip duplicates.",
                    "Import Presets",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question);

                if (overwriteChoice == DialogResult.Cancel) return;
                allowOverwrite = overwriteChoice == DialogResult.Yes;
            }

            int addedOrUpdated = 0;
            string? lastImportedName = null;
            bool activePresetUpdated = false;

            foreach ((string targetName, ColorPreset preset) in resolved)
            {
                ColorPreset? existing = _customPresets.FirstOrDefault(
                    c => string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase));

                if (existing is not null)
                {
                    if (!allowOverwrite) continue;
                    existing.Name = targetName;
                    existing.Description = preset.Description;
                    existing.IsStarred = preset.IsStarred;
                    existing.Settings = preset.Settings.Clamped();
                    if (string.Equals(_config.ActivePresetName, targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        activePresetUpdated = true;
                    }
                }
                else
                {
                    _customPresets.Add(new ColorPreset
                    {
                        Name = targetName,
                        Description = preset.Description,
                        IsStarred = preset.IsStarred,
                        IsBuiltIn = false,
                        Settings = preset.Settings.Clamped()
                    });
                }

                lastImportedName = targetName;
                addedOrUpdated++;
            }

            if (addedOrUpdated == 0)
            {
                MessageBox.Show(this, "No presets were imported.", "Import Presets", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<ColorPreset> saved = _storageService.SaveCustomPresets(_customPresets);
            ReplaceCustomPresetsList(saved);
            RefreshPresetLists(_config.ActivePresetName);

            if (addedOrUpdated == 1 && lastImportedName is not null)
            {
                SelectPresetByName(lastImportedName);
            }
            else if (activePresetUpdated && _config.ActivePresetName is not null)
            {
                SelectPresetByName(_config.ActivePresetName);
            }
            else
            {
                UpdateStatusAndTrayText();
            }

            MessageBox.Show(this, $"Imported {addedOrUpdated} preset(s) successfully.", "Import Presets", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            ReplaceCustomPresetsList(backup);
            RefreshPresetLists(_config.ActivePresetName);
            MessageBox.Show(this, $"Failed to import presets:\n{ex.Message}", "Import Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ExportPresets()
    {
        List<ColorPreset> toExport;
        string defaultFileName;

        if (_customPresets.Count > 0)
        {
            DialogResult choice = MessageBox.Show(
                this,
                "Click YES to export all custom presets as a pack.\nClick NO to export only the current settings as a single preset.",
                "Export Presets",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);

            if (choice == DialogResult.Cancel) return;

            if (choice == DialogResult.Yes)
            {
                toExport = _customPresets.Select(p => p.Clone()).ToList();
                defaultFileName = "lumatray-presets.json";
            }
            else
            {
                toExport = [BuildCurrentPresetSnapshot()];
                defaultFileName = $"{SanitizeFileName(toExport[0].Name)}.json";
            }
        }
        else
        {
            toExport = [BuildCurrentPresetSnapshot()];
            defaultFileName = $"{SanitizeFileName(toExport[0].Name)}.json";
        }

        using var dialog = new SaveFileDialog
        {
            Title = "Export Color Presets",
            Filter = "LumaTray Preset Files (*.json)|*.json",
            FileName = defaultFileName,
            DefaultExt = "json"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            _storageService.ExportPresetsToFile(dialog.FileName, toExport);
            MessageBox.Show(this, $"Exported {toExport.Count} preset(s) to:\n{dialog.FileName}", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to export presets:\n{ex.Message}", "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private ColorPreset BuildCurrentPresetSnapshot()
    {
        string name = !string.IsNullOrWhiteSpace(_config.ActivePresetName)
            ? _config.ActivePresetName
            : (!string.IsNullOrWhiteSpace(_editableCustomPresetName) ? _editableCustomPresetName : "Custom Preset");

        string desc = _presetCombo.SelectedItem is PresetListItem item
            ? item.Preset.Description
            : (FindCustomPreset(_editableCustomPresetName)?.Description ?? "Exported from LumaTray");

        return new ColorPreset
        {
            Name = name,
            Description = desc,
            IsStarred = true,
            IsBuiltIn = false,
            Settings = ReadSettingsFromSliders()
        };
    }

    private static string SanitizeFileName(string name)
    {
        char[] invalid = System.IO.Path.GetInvalidFileNameChars();
        string cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray())
            .Trim()
            .TrimEnd('.');

        if (string.IsNullOrWhiteSpace(cleaned)) return "lumatray-preset";

        string normalized = cleaned.ToLowerInvariant().Replace(' ', '-');
        return ReservedWindowsNames.Contains(normalized) ? $"preset-{normalized}" : normalized;
    }

    // -------------------------------------------------------------------------
    // Sliders & Display Application
    // -------------------------------------------------------------------------
    private void ToggleEffectEnabled()
    {
        ColorSettings current = GetActiveTargetSettings().Clone();
        bool wasEnabled = _config.EffectEnabled;
        _config.EffectEnabled = !wasEnabled;
        UpdateToggleVisuals();

        if (_config.EffectEnabled)
        {
            StartSmoothTransition(ColorSettings.Neutral(), current, targetEnabled: true);
        }
        else
        {
            StartSmoothTransition(current, ColorSettings.Neutral(), targetEnabled: false);
        }

        FlushPendingConfigSave(forceSave: true);
    }

    private void UpdateToggleVisuals()
    {
        string text = _config.EffectEnabled ? "Effect: ON" : "Effect: OFF";
        Color backColor = _config.EffectEnabled ? ThemeColors.AccentGreen : ThemeColors.AccentMuted;

        if (_toggleEffectButton.Text != text) _toggleEffectButton.Text = text;
        if (_toggleEffectButton.BackColor != backColor) _toggleEffectButton.BackColor = backColor;
        if (_trayToggleEffectItem.Checked != _config.EffectEnabled) _trayToggleEffectItem.Checked = _config.EffectEnabled;
    }

    private void ResetAllToNeutral()
    {
        SelectPresetByName("Neutral (Default)");
    }

    private void ResetSingleSlider(SliderKind kind)
    {
        switch (kind)
        {
            case SliderKind.Brightness: _brightnessRow.Value = ColorSettings.DefaultBrightness; break;
            case SliderKind.Contrast: _contrastRow.Value = ColorSettings.DefaultContrast; break;
            case SliderKind.Saturation: _saturationRow.Value = ColorSettings.DefaultSaturation; break;
            case SliderKind.Hue: _hueRow.Value = ColorSettings.DefaultHue; break;
            case SliderKind.Gamma: _gammaRow.Value = (int)Math.Round(ColorSettings.DefaultGamma * 100.0); break;
            case SliderKind.Temperature: _tempRow.Value = ColorSettings.DefaultTemperature; break;
            case SliderKind.Tint: _tintRow.Value = ColorSettings.DefaultTint; break;
            case SliderKind.BlackLevel: _blackLevelRow.Value = ColorSettings.DefaultBlackLevel; break;
            case SliderKind.Vibrance: _vibranceRow.Value = ColorSettings.DefaultVibrance; break;
            case SliderKind.RedGain: _redGainRow.Value = ColorSettings.DefaultRgbGain; break;
            case SliderKind.GreenGain: _greenGainRow.Value = ColorSettings.DefaultRgbGain; break;
            case SliderKind.BlueGain: _blueGainRow.Value = ColorSettings.DefaultRgbGain; break;
            case SliderKind.Grayscale: _grayscaleRow.Value = ColorSettings.DefaultGrayscale; break;
        }
    }

    private void CancelAllInlineSliderEdits()
    {
        _brightnessRow.CancelInlineEdit();
        _contrastRow.CancelInlineEdit();
        _saturationRow.CancelInlineEdit();
        _hueRow.CancelInlineEdit();
        _gammaRow.CancelInlineEdit();
        _tempRow.CancelInlineEdit();
        _tintRow?.CancelInlineEdit();
        _blackLevelRow?.CancelInlineEdit();
        _vibranceRow?.CancelInlineEdit();
        _redGainRow?.CancelInlineEdit();
        _greenGainRow?.CancelInlineEdit();
        _blueGainRow?.CancelInlineEdit();
        _grayscaleRow?.CancelInlineEdit();
        _hwBrightnessRow?.CancelInlineEdit();
    }

    private void OnSliderValueChanged(object? sender, EventArgs e)
    {
        if (IsSuppressingUiEvents)
        {
            return;
        }

        ColorSettings updated = ReadSettingsFromSliders();
        SetActiveTargetSettings(updated);
        _config.EffectEnabled = true;

        using (SuppressUiEvents())
        {
            SyncPresetSelectionToCurrentSettings();
            UpdateToggleVisuals();
        }

        ScheduleDisplayApply();
        ScheduleConfigSave();
    }

    private void LoadSettingsIntoSliders(ColorSettings settings)
    {
        ColorSettings s = settings.Clamped();
        _brightnessRow.Value = s.Brightness;
        _contrastRow.Value = s.Contrast;
        _saturationRow.Value = s.Saturation;
        _hueRow.Value = s.Hue;
        _gammaRow.Value = Math.Clamp((int)Math.Round(s.Gamma * 100.0), 50, 250);
        _tempRow.Value = s.ColorTemperature;

        _tintRow.Value = s.Tint;
        _blackLevelRow.Value = s.BlackLevel;
        _vibranceRow.Value = s.Vibrance;
        _redGainRow.Value = s.RedGain;
        _greenGainRow.Value = s.GreenGain;
        _blueGainRow.Value = s.BlueGain;
        _grayscaleRow.Value = s.Grayscale;
        SetColorVisionComboValue(s.ColorVisionMode);
    }

    private ColorSettings ReadSettingsFromSliders() => new()
    {
        Brightness = _brightnessRow.Value,
        Contrast = _contrastRow.Value,
        Saturation = _saturationRow.Value,
        Hue = _hueRow.Value,
        Gamma = Math.Round(_gammaRow.Value / 100.0, 2),
        ColorTemperature = _tempRow.Value,
        Tint = _tintRow.Value,
        BlackLevel = _blackLevelRow.Value,
        Vibrance = _vibranceRow.Value,
        RedGain = _redGainRow.Value,
        GreenGain = _greenGainRow.Value,
        BlueGain = _blueGainRow.Value,
        Grayscale = _grayscaleRow.Value,
        ColorVisionMode = GetColorVisionComboValue()
    };

    private void ApplyCurrentSettings(bool forceReapply = false)
    {
        if (_isComparingRaw) return;
        ApplySettingsToDisplayService(GetActiveTargetSettings(), _config.EffectEnabled, forceReapply);
        UpdateStatusAndTrayText();
    }

    private void ApplySettingsToDisplayService(ColorSettings settings, bool enabled, bool forceReapply)
    {
        ColorSettings clamped = settings.Clamped();
        _currentDisplayedSettings = enabled ? clamped : ColorSettings.Neutral();

        if (!IsPerDisplayMode)
        {
            _displayService.Apply(clamped, enabled, forceReapply);
        }
        else
        {
            _config.PerDisplaySettings[_config.SelectedDisplayId] = clamped;
            _displayService.ApplyPerDisplay(_config.PerDisplaySettings, enabled, forceReapply);
        }
    }

    private void UpdateStatusAndTrayText(string? statusOverride = null)
    {
        string activeLabel = _config.ActivePresetName
            ?? (!string.IsNullOrWhiteSpace(_editableCustomPresetName)
                ? $"{_editableCustomPresetName}*"
                : "Custom");

        string statusLead = string.IsNullOrWhiteSpace(statusOverride)
            ? _displayService.LastStatusNote
            : statusOverride;

        string statusText = $"{statusLead}  •  Profile: {activeLabel}\nPortable data: {_storageService.DataDirectory}";
        if (_statusLabel.Text != statusText)
        {
            _statusLabel.Text = statusText;
        }

        string trayTip = _config.EffectEnabled
            ? $"LumaTray — {activeLabel}"
            : "LumaTray — Bypassed";
        string trimmedTip = trayTip.Length > 63 ? trayTip[..63] : trayTip;
        if (_trayIcon.Text != trimmedTip)
        {
            _trayIcon.Text = trimmedTip;
        }
    }

    private void SyncTrayWheelState()
    {
        bool ok = _trayWheelHook.SetEnabled(_config.TrayWheelBrightnessEnabled);
        if (_config.TrayWheelBrightnessEnabled && !ok)
        {
            _config.TrayWheelBrightnessEnabled = false;
        }

        _trayWheelItem.Checked = _config.TrayWheelBrightnessEnabled;
        if (_trayWheelCheck is not null && _trayWheelCheck.Checked != _config.TrayWheelBrightnessEnabled)
        {
            using (SuppressUiEvents())
            {
                _trayWheelCheck.Checked = _config.TrayWheelBrightnessEnabled;
            }
        }
    }

    private void OnStartWithWindowsChanged(object? sender, EventArgs e)
    {
        _trayStartWindowsItem.Checked = _startWithWindowsCheck.Checked;
        if (IsSuppressingUiEvents) return;

        bool desired = _startWithWindowsCheck.Checked;
        bool ok = StartupService.SetStartWithWindows(desired, _startMinimizedCheck.Checked);
        if (!ok)
        {
            using (SuppressUiEvents())
            {
                _startWithWindowsCheck.Checked = !desired;
                _trayStartWindowsItem.Checked = !desired;
            }
            MessageBox.Show(this, "Could not update the Windows startup registry entry.", "LumaTray", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OnStartMinimizedChanged(object? sender, EventArgs e)
    {
        _trayStartMinimizedItem.Checked = _startMinimizedCheck.Checked;
        if (IsSuppressingUiEvents) return;

        _config.StartMinimized = _startMinimizedCheck.Checked;
        FlushPendingConfigSave(forceSave: true);

        if (_startWithWindowsCheck.Checked)
        {
            if (!StartupService.SetStartWithWindows(true, _config.StartMinimized))
            {
                MessageBox.Show(this, "Saved minimized preference, but could not update the Windows startup registry entry.", "LumaTray", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    // -------------------------------------------------------------------------
    // UI Helpers & Nested Types
    // -------------------------------------------------------------------------
    private static Panel CreateCardPanel(Point location, Size size) => new BufferedPanel
    {
        Location = location,
        Size = size,
        BackColor = ThemeColors.BgCard
    };

    private static Button CreateFlatButton(string text, Point location, Size size, Color backColor)
    {
        var btn = new Button
        {
            Text = text,
            Location = location,
            Size = size,
            FlatStyle = FlatStyle.Flat,
            BackColor = backColor,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private sealed class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
        }
    }

    private enum SliderKind
    {
        Brightness,
        Contrast,
        Saturation,
        Hue,
        Gamma,
        Temperature,
        Tint,
        BlackLevel,
        Vibrance,
        RedGain,
        GreenGain,
        BlueGain,
        Grayscale
    }

    private sealed class DisplayTargetItem(string displayId, string label)
    {
        public string DisplayId { get; } = displayId;
        public string Label { get; } = label;
        public override string ToString() => Label;
    }

    private sealed class PresetListItem(ColorPreset preset)
    {
        public ColorPreset Preset { get; } = preset;

        public override string ToString() => Preset.IsStarred
            ? $"★ {Preset.Name}"
            : Preset.Name;
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        private static readonly SolidBrush CheckBgBrush = new(ThemeColors.AccentBlue);
        private static readonly Pen CheckMarkPen = new(Color.White, 1.8f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        public DarkMenuRenderer() : base(new DarkMenuColorTable())
        {
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle rect = e.ImageRectangle;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillRectangle(CheckBgBrush, rect);

            PointF p1 = new(rect.Left + rect.Width * 0.24f, rect.Top + rect.Height * 0.52f);
            PointF p2 = new(rect.Left + rect.Width * 0.44f, rect.Top + rect.Height * 0.72f);
            PointF p3 = new(rect.Left + rect.Width * 0.78f, rect.Top + rect.Height * 0.30f);
            e.Graphics.DrawLines(CheckMarkPen, [p1, p2, p3]);
        }
    }

    private sealed class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => Color.FromArgb(56, 62, 76);
        public override Color MenuItemBorder => ThemeColors.AccentBlue;
        public override Color MenuItemSelected => Color.FromArgb(46, 52, 66);
        public override Color MenuStripGradientBegin => ThemeColors.BgCard;
        public override Color MenuStripGradientEnd => ThemeColors.BgCard;
        public override Color ToolStripDropDownBackground => ThemeColors.BgCard;
        public override Color ImageMarginGradientBegin => ThemeColors.BgCard;
        public override Color ImageMarginGradientMiddle => ThemeColors.BgCard;
        public override Color ImageMarginGradientEnd => ThemeColors.BgCard;
        public override Color SeparatorDark => Color.FromArgb(54, 60, 74);
        public override Color SeparatorLight => Color.FromArgb(54, 60, 74);
        public override Color CheckBackground => Color.FromArgb(52, 92, 168);
        public override Color CheckSelectedBackground => ThemeColors.AccentBlue;
    }
}
