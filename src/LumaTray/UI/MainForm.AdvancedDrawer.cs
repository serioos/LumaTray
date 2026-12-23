using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LumaTray.Models;
using LumaTray.Services;

namespace LumaTray.UI;

public sealed partial class MainForm
{
    private Panel _drawerContainer = null!;
    private Button[] _drawerTabButtons = [];
    private Panel[] _drawerTabPanels = [];

    // Tab 1: Color+
    private SliderRow _tintRow = null!;
    private SliderRow _blackLevelRow = null!;
    private SliderRow _vibranceRow = null!;
    private SliderRow _redGainRow = null!;
    private SliderRow _greenGainRow = null!;
    private SliderRow _blueGainRow = null!;
    private SliderRow _grayscaleRow = null!;
    private Label _cvdLabel = null!;
    private ComboBox _colorVisionCombo = null!;

    // Tab 2: Hardware & UI Polish
    private SliderRow _hwBrightnessRow = null!;
    private Label _hwBrightnessStatusLabel = null!;
    private CheckBox _smoothFadeCheck = null!;
    private NumericUpDown _smoothFadeMsUpDown = null!;
    private CheckBox _trayWheelCheck = null!;
    private bool _suppressHwBrightnessEvent;
    private int _hwQueryVersion;
    private readonly object _hwWriteSync = new();
    private bool _hwWriteRunning;
    private bool _hwWritePending;
    private int _hwPendingPercent;
    private string _hwPendingTargetId = AppConfig.AllDisplaysTarget;

    // Tab 3: Auto-Apps
    private CheckBox _autoProfilesEnableCheck = null!;
    private ListBox _appRulesListBox = null!;
    private Label _autoProfileLiveLabel = null!;

    // Tab 4: Schedule
    private CheckBox _scheduleEnableCheck = null!;
    private ComboBox _scheduleDayPresetCombo = null!;
    private ComboBox _scheduleNightPresetCombo = null!;
    private RadioButton _scheduleFixedRadio = null!;
    private RadioButton _scheduleSolarRadio = null!;
    private TextBox _scheduleDayTimeBox = null!;
    private TextBox _scheduleNightTimeBox = null!;
    private TextBox _scheduleLatBox = null!;
    private TextBox _scheduleLonBox = null!;
    private NumericUpDown _scheduleFadeMinUpDown = null!;
    private Label _scheduleLiveLabel = null!;

    // Tab 5: Hotkeys
    private CheckBox _hotkeysEnableCheck = null!;
    private Label _hkToggleLabel = null!;
    private Label _hkCycleLabel = null!;
    private Label _hkBrightUpLabel = null!;
    private Label _hkBrightDownLabel = null!;
    private Label _hkTempWarmLabel = null!;
    private Label _hkTempCoolLabel = null!;
    private Label _hotkeyStatusLabel = null!;

    private void BuildAdvancedDrawer()
    {
        _drawerContainer = CreateCardPanel(new Point(438, 14), new Size(410, 678));
        _drawerContainer.Visible = _config.AdvancedDrawerExpanded;

        string[] tabTitles = ["Color+", "Hardware", "Auto-Apps", "Schedule", "Hotkeys"];
        _drawerTabButtons = new Button[tabTitles.Length];
        _drawerTabPanels = new Panel[tabTitles.Length];

        int tabWidth = 78;
        for (int i = 0; i < tabTitles.Length; i++)
        {
            int tabIndex = i;
            var btn = CreateFlatButton(
                tabTitles[i],
                new Point(8 + i * (tabWidth + 2), 10),
                new Size(tabWidth, 28),
                i == 0 ? ThemeColors.AccentBlue : ThemeColors.BgInput);
            btn.Font = _fontSmall;
            btn.Click += (_, _) => SwitchDrawerTab(tabIndex);
            _drawerTabButtons[i] = btn;
            _drawerContainer.Controls.Add(btn);

            var panel = new BufferedPanel
            {
                Location = new Point(6, 46),
                Size = new Size(398, 624),
                BackColor = ThemeColors.BgCard,
                Visible = i == 0
            };
            _drawerTabPanels[i] = panel;
            _drawerContainer.Controls.Add(panel);
        }

        BuildColorPlusTab(_drawerTabPanels[0]);
        BuildHardwareTab(_drawerTabPanels[1]);
        BuildAutoAppsTab(_drawerTabPanels[2]);
        BuildScheduleTab(_drawerTabPanels[3]);
        BuildHotkeysTab(_drawerTabPanels[4]);

        Controls.Add(_drawerContainer);
    }

    private void SwitchDrawerTab(int index)
    {
        CancelAllInlineSliderEdits();
        for (int i = 0; i < _drawerTabPanels.Length; i++)
        {
            bool active = i == index;
            _drawerTabPanels[i].Visible = active;
            _drawerTabButtons[i].BackColor = active ? ThemeColors.AccentBlue : ThemeColors.BgInput;
        }
    }

    private void ToggleAdvancedDrawer()
    {
        _config.AdvancedDrawerExpanded = !_config.AdvancedDrawerExpanded;
        ApplyDrawerExpansionState(reposition: true);
        ScheduleConfigSave();
    }

    private void ApplyDrawerExpansionState(bool reposition)
    {
        bool expanded = _config.AdvancedDrawerExpanded;
        _drawerContainer.Visible = expanded;

        Size logicalSize = new(expanded ? ExpandedWidth : CollapsedWidth, WindowHeight);
        ClientSize = IsHandleCreated ? LogicalToDeviceUnits(logicalSize) : logicalSize;

        _advancedToggleButton.Text = expanded
            ? "▾ Hide Advanced & Automation"
            : "▸ Advanced & Automation  (Color+, RGB, DDC/CI, Auto-Apps, Schedule, Hotkeys)";

        if (reposition && Visible)
        {
            Screen? screen = Screen.FromControl(this);
            Rectangle work = screen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
            if (Right > work.Right - 8)
            {
                Left = Math.Max(work.Left + 8, work.Right - Width - 12);
            }
            if (Bottom > work.Bottom - 8)
            {
                Top = Math.Max(work.Top + 8, work.Bottom - Height - 12);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Tab 1: Color+ (Tint, Black Level, Vibrance, RGB Gain, Grayscale, CVD)
    // -------------------------------------------------------------------------
    private void BuildColorPlusTab(Panel tab)
    {
        var header = new Label
        {
            Text = "ADVANCED COLOR MATRIX  (click value to type  •  2× click name)",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, 6),
            AutoSize = true
        };
        tab.Controls.Add(header);

        int y = 30;
        int step = 44;

        _tintRow = new SliderRow(
            tab, "Tint (G–M)", y,
            ColorSettings.MinTint, ColorSettings.MaxTint, ColorSettings.DefaultTint, 10,
            _fontBold9, SliderRow.FormatSignedInt, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.Tint), OnSliderValueChanged,
            sliderWidth: 214, labelWidth: 92, valueWidth: 60, toolTip: _toolTip);
        y += step;

        _blackLevelRow = new SliderRow(
            tab, "Black Level", y,
            ColorSettings.MinBlackLevel, ColorSettings.MaxBlackLevel, ColorSettings.DefaultBlackLevel, 5,
            _fontBold9, SliderRow.FormatSignedInt, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.BlackLevel), OnSliderValueChanged,
            sliderWidth: 214, labelWidth: 92, valueWidth: 60, toolTip: _toolTip);
        y += step;

        _vibranceRow = new SliderRow(
            tab, "Vibrance", y,
            ColorSettings.MinVibrance, ColorSettings.MaxVibrance, ColorSettings.DefaultVibrance, 15,
            _fontBold9, SliderRow.FormatSignedPercent, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.Vibrance), OnSliderValueChanged,
            sliderWidth: 214, labelWidth: 92, valueWidth: 60, toolTip: _toolTip);
        y += step + 8;

        var rgbHeader = new Label
        {
            Text = "PER-CHANNEL RGB GAIN",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, y),
            AutoSize = true
        };
        tab.Controls.Add(rgbHeader);
        y += 22;

        _redGainRow = new SliderRow(
            tab, "Red Gain", y,
            ColorSettings.MinRgbGain, ColorSettings.MaxRgbGain, ColorSettings.DefaultRgbGain, 10,
            _fontBold9, SliderRow.FormatPercent, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.RedGain), OnSliderValueChanged,
            sliderWidth: 214, labelWidth: 92, valueWidth: 60, toolTip: _toolTip);
        _redGainRow.ValueLabel.ForeColor = Color.FromArgb(245, 115, 115);
        y += step;

        _greenGainRow = new SliderRow(
            tab, "Green Gain", y,
            ColorSettings.MinRgbGain, ColorSettings.MaxRgbGain, ColorSettings.DefaultRgbGain, 10,
            _fontBold9, SliderRow.FormatPercent, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.GreenGain), OnSliderValueChanged,
            sliderWidth: 214, labelWidth: 92, valueWidth: 60, toolTip: _toolTip);
        _greenGainRow.ValueLabel.ForeColor = Color.FromArgb(100, 215, 145);
        y += step;

        _blueGainRow = new SliderRow(
            tab, "Blue Gain", y,
            ColorSettings.MinRgbGain, ColorSettings.MaxRgbGain, ColorSettings.DefaultRgbGain, 10,
            _fontBold9, SliderRow.FormatPercent, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.BlueGain), OnSliderValueChanged,
            sliderWidth: 214, labelWidth: 92, valueWidth: 60, toolTip: _toolTip);
        _blueGainRow.ValueLabel.ForeColor = Color.FromArgb(115, 175, 255);
        y += step + 8;

        var filterHeader = new Label
        {
            Text = "MONOCHROME & COLOR-VISION FILTERS",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, y),
            AutoSize = true
        };
        tab.Controls.Add(filterHeader);
        y += 22;

        _grayscaleRow = new SliderRow(
            tab, "Grayscale", y,
            ColorSettings.MinGrayscale, ColorSettings.MaxGrayscale, ColorSettings.DefaultGrayscale, 10,
            _fontBold9, SliderRow.FormatPercent, SliderRow.ParseIntegerInput,
            () => ResetSingleSlider(SliderKind.Grayscale), OnSliderValueChanged,
            sliderWidth: 214, labelWidth: 92, valueWidth: 60, toolTip: _toolTip);
        y += step + 4;

        _cvdLabel = new Label
        {
            Text = "Color Vision",
            Location = new Point(14, y + 4),
            Size = new Size(90, 22),
            ForeColor = ThemeColors.TextPrimary
        };

        _colorVisionCombo = new ComboBox
        {
            Location = new Point(106, y),
            Size = new Size(274, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        _colorVisionCombo.Items.AddRange([
            new ColorVisionItem(ColorVisionMode.None, "None (Standard)"),
            new ColorVisionItem(ColorVisionMode.ProtanopiaCorrect, "Protanopia (Red-Weak Correction)"),
            new ColorVisionItem(ColorVisionMode.DeuteranopiaCorrect, "Deuteranopia (Green-Weak Correction)"),
            new ColorVisionItem(ColorVisionMode.TritanopiaCorrect, "Tritanopia (Blue-Yellow Correction)"),
            new ColorVisionItem(ColorVisionMode.ProtanopiaSimulate, "Simulate: Protanopia"),
            new ColorVisionItem(ColorVisionMode.DeuteranopiaSimulate, "Simulate: Deuteranopia"),
            new ColorVisionItem(ColorVisionMode.TritanopiaSimulate, "Simulate: Tritanopia")
        ]);
        _colorVisionCombo.SelectedIndex = 0;
        _colorVisionCombo.SelectedIndexChanged += OnSliderValueChanged;

        y += 42;
        var resetColorPlusBtn = CreateFlatButton("Reset Color+ Controls", new Point(14, y), new Size(160, 28), ThemeColors.BgInput);
        resetColorPlusBtn.Font = _fontSmall;
        resetColorPlusBtn.Click += (_, _) =>
        {
            using (SuppressUiEvents())
            {
                _tintRow.Value = ColorSettings.DefaultTint;
                _blackLevelRow.Value = ColorSettings.DefaultBlackLevel;
                _vibranceRow.Value = ColorSettings.DefaultVibrance;
                _redGainRow.Value = ColorSettings.DefaultRgbGain;
                _greenGainRow.Value = ColorSettings.DefaultRgbGain;
                _blueGainRow.Value = ColorSettings.DefaultRgbGain;
                _grayscaleRow.Value = ColorSettings.DefaultGrayscale;
                _colorVisionCombo.SelectedIndex = 0;
            }
            OnSliderValueChanged(this, EventArgs.Empty);
        };

        tab.Controls.AddRange([_cvdLabel, _colorVisionCombo, resetColorPlusBtn]);
    }

    private void SetColorVisionComboValue(ColorVisionMode mode)
    {
        for (int i = 0; i < _colorVisionCombo.Items.Count; i++)
        {
            if (_colorVisionCombo.Items[i] is ColorVisionItem item && item.Mode == mode)
            {
                if (_colorVisionCombo.SelectedIndex != i)
                {
                    _colorVisionCombo.SelectedIndex = i;
                }
                return;
            }
        }
        _colorVisionCombo.SelectedIndex = 0;
    }

    private ColorVisionMode GetColorVisionComboValue() =>
        _colorVisionCombo.SelectedItem is ColorVisionItem item ? item.Mode : ColorVisionMode.None;

    // -------------------------------------------------------------------------
    // Tab 2: Hardware Brightness (DDC/CI & LCD) & Transitions
    // -------------------------------------------------------------------------
    private void BuildHardwareTab(Panel tab)
    {
        var hwHeader = new Label
        {
            Text = "HARDWARE BACKLIGHT (DDC/CI & LAPTOP LCD)",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, 10),
            AutoSize = true
        };

        var hwDesc = new Label
        {
            Text = "Controls your monitor's physical backlight to preserve full contrast ratio during daytime use. Combine with Software Brightness for extra-dim night viewing.",
            Font = _fontSmall,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, 30),
            Size = new Size(376, 42)
        };

        _hwBrightnessRow = new SliderRow(
            tab, "Backlight", 82,
            0, 100, 100, 10,
            _fontBold9, SliderRow.FormatPercent, SliderRow.ParseIntegerInput,
            () => _hwBrightnessRow.Value = 75,
            OnHardwareBrightnessSliderChanged,
            sliderWidth: 214, labelWidth: 92, valueWidth: 60, toolTip: _toolTip);

        _hwBrightnessStatusLabel = new Label
        {
            Text = "Probing monitor hardware...",
            Font = _fontSmall,
            ForeColor = ThemeColors.TextLabel,
            Location = new Point(14, 126),
            Size = new Size(274, 24)
        };

        var refreshHwBtn = CreateFlatButton("Refresh", new Point(296, 122), new Size(86, 26), ThemeColors.BgInput);
        refreshHwBtn.Font = _fontSmall;
        refreshHwBtn.Click += (_, _) =>
        {
            _hardwareBrightnessService.InvalidateCache();
            RefreshHardwareBrightnessAsync();
        };

        var uiHeader = new Label
        {
            Text = "TRANSITIONS & TRAY CONTROLS",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, 174),
            AutoSize = true
        };

        _smoothFadeCheck = new CheckBox
        {
            Text = "Smooth fade when switching presets / toggling effect",
            Location = new Point(14, 198),
            AutoSize = true,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        _smoothFadeCheck.CheckedChanged += (_, _) =>
        {
            if (IsSuppressingUiEvents) return;
            _config.SmoothFadeEnabled = _smoothFadeCheck.Checked;
            _smoothFadeMsUpDown.Enabled = _config.SmoothFadeEnabled;
            ScheduleConfigSave();
        };

        var fadeMsLabel = new Label
        {
            Text = "Fade duration (ms):",
            Location = new Point(34, 230),
            AutoSize = true,
            ForeColor = ThemeColors.TextLabel
        };

        _smoothFadeMsUpDown = new NumericUpDown
        {
            Location = new Point(164, 226),
            Size = new Size(76, 24),
            Minimum = 50,
            Maximum = 1000,
            Increment = 25,
            Value = 150,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary
        };
        _smoothFadeMsUpDown.ValueChanged += (_, _) =>
        {
            if (IsSuppressingUiEvents) return;
            _config.SmoothFadeMs = (int)_smoothFadeMsUpDown.Value;
            ScheduleConfigSave();
        };

        _trayWheelCheck = new CheckBox
        {
            Text = "Mouse-wheel scroll over tray icon adjusts brightness",
            Location = new Point(14, 268),
            AutoSize = true,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        _trayWheelCheck.CheckedChanged += (_, _) =>
        {
            if (IsSuppressingUiEvents) return;
            _config.TrayWheelBrightnessEnabled = _trayWheelCheck.Checked;
            SyncTrayWheelState();
            ScheduleConfigSave();
        };

        var multiMonNote = new Label
        {
            Text = "Tip: Select an individual monitor in the DISPLAY selector at the top left to calibrate mismatched screens independently via each display's hardware LUT and DDC/CI backlight.",
            Font = _fontSmall,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, 316),
            Size = new Size(370, 56)
        };

        tab.Controls.AddRange([
            hwHeader, hwDesc, _hwBrightnessStatusLabel, refreshHwBtn,
            uiHeader, _smoothFadeCheck, fadeMsLabel, _smoothFadeMsUpDown,
            _trayWheelCheck, multiMonNote
        ]);
    }

    private void OnHardwareBrightnessSliderChanged(object? sender, EventArgs e)
    {
        if (_suppressHwBrightnessEvent) return;
        _hwBrightnessDebounceTimer.Stop();
        _hwBrightnessDebounceTimer.Start();
    }

    private void RefreshHardwareBrightnessAsync()
    {
        int version = Interlocked.Increment(ref _hwQueryVersion);
        IReadOnlyList<DisplayInfo> displays = _activeDisplays.ToArray();
        string targetId = _config.SelectedDisplayId;

        Task.Run(() => _hardwareBrightnessService.QueryBrightness(displays, targetId))
            .ContinueWith(t =>
            {
                if (t.IsFaulted || IsDisposed || Disposing || version != Volatile.Read(ref _hwQueryVersion))
                {
                    return;
                }

                HardwareBrightnessService.HardwareBrightnessState state = t.Result;
                SafeInvokeOnUiThread(() =>
                {
                    if (IsDisposed || Disposing || version != Volatile.Read(ref _hwQueryVersion))
                    {
                        return;
                    }

                    _suppressHwBrightnessEvent = true;
                    try
                    {
                        _hwBrightnessRow.SetEnabled(state.IsSupported, "Hardware backlight control not supported on selected monitor");
                        _hwBrightnessRow.Value = state.CurrentPercent;
                        _hwBrightnessStatusLabel.Text = state.IsSupported
                            ? $"Connected via {state.BackendName} ({state.CurrentPercent}%)"
                            : $"Unavailable: {state.BackendName}";
                    }
                    finally
                    {
                        _suppressHwBrightnessEvent = false;
                    }
                });
            });
    }

    private void ApplyHardwareBrightnessAsync()
    {
        _hwBrightnessDebounceTimer.Stop();
        int targetPercent = _hwBrightnessRow.Value;
        string targetId = _config.SelectedDisplayId;
        IReadOnlyList<DisplayInfo> displays = _activeDisplays.ToArray();

        bool shouldStartWorker = false;
        lock (_hwWriteSync)
        {
            _hwPendingPercent = targetPercent;
            _hwPendingTargetId = targetId;
            _hwWritePending = true;
            if (!_hwWriteRunning)
            {
                _hwWriteRunning = true;
                shouldStartWorker = true;
            }
        }

        if (!shouldStartWorker)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            while (true)
            {
                int percentToApply;
                string idToApply;
                lock (_hwWriteSync)
                {
                    if (!_hwWritePending)
                    {
                        _hwWriteRunning = false;
                        return;
                    }

                    percentToApply = _hwPendingPercent;
                    idToApply = _hwPendingTargetId;
                    _hwWritePending = false;
                }

                if (IsDisposed || Disposing)
                {
                    lock (_hwWriteSync)
                    {
                        _hwWriteRunning = false;
                    }
                    return;
                }

                bool ok = _hardwareBrightnessService.SetBrightness(displays, idToApply, percentToApply);
                SafeInvokeOnUiThread(() =>
                {
                    if (IsDisposed || Disposing) return;
                    _hwBrightnessStatusLabel.Text = ok
                        ? $"Backlight set to {percentToApply}%"
                        : "Monitor did not accept DDC/CI command";
                });
            }
        });
    }

    // -------------------------------------------------------------------------
    // Tab 3: Per-App Auto-Profiles
    // -------------------------------------------------------------------------
    private void BuildAutoAppsTab(Panel tab)
    {
        var header = new Label
        {
            Text = "PER-APP AUTO-PROFILES",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, 10),
            AutoSize = true
        };

        var desc = new Label
        {
            Text = "Automatically switch presets or bypass effects when a specific .exe window is in focus (e.g., Gaming for games, Bypass for Photoshop or DaVinci Resolve).",
            Font = _fontSmall,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, 28),
            Size = new Size(376, 42)
        };

        _autoProfilesEnableCheck = new CheckBox
        {
            Text = "Enable Per-App Auto-Profiles",
            Location = new Point(14, 76),
            AutoSize = true,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        _autoProfilesEnableCheck.CheckedChanged += (_, _) =>
        {
            if (IsSuppressingUiEvents) return;
            _config.AutoProfilesEnabled = _autoProfilesEnableCheck.Checked;
            if (_config.AutoProfilesEnabled)
            {
                StartAutoProfileMonitoring();
            }
            else
            {
                StopAutoProfileMonitoring(restorePrevious: true);
                _autoProfileLiveLabel.Text = "Auto-Profiles paused";
            }
            ScheduleConfigSave();
        };

        _appRulesListBox = new ListBox
        {
            Location = new Point(14, 108),
            Size = new Size(370, 380),
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false
        };

        var addRuleBtn = CreateFlatButton("Add Rule...", new Point(14, 498), new Size(116, 28), ThemeColors.AccentBlue);
        addRuleBtn.Font = _fontSmall;
        addRuleBtn.Click += (_, _) => AddAppProfileRule();

        var toggleRuleBtn = CreateFlatButton("Toggle On/Off", new Point(138, 498), new Size(118, 28), ThemeColors.BgInput);
        toggleRuleBtn.Font = _fontSmall;
        toggleRuleBtn.Click += (_, _) => ToggleSelectedAppRule();

        var removeRuleBtn = CreateFlatButton("Remove", new Point(264, 498), new Size(120, 28), ThemeColors.DangerRed);
        removeRuleBtn.Font = _fontSmall;
        removeRuleBtn.Click += (_, _) => RemoveSelectedAppRule();

        _autoProfileLiveLabel = new Label
        {
            Text = "Watching foreground app when enabled...",
            Font = _fontSmall,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, 538),
            Size = new Size(370, 40)
        };

        tab.Controls.AddRange([
            header, desc, _autoProfilesEnableCheck, _appRulesListBox,
            addRuleBtn, toggleRuleBtn, removeRuleBtn, _autoProfileLiveLabel
        ]);
    }

    private void RefreshAppRulesList()
    {
        _appRulesListBox.BeginUpdate();
        try
        {
            _appRulesListBox.Items.Clear();
            foreach (AppProfileRule rule in _config.AppProfiles)
            {
                _appRulesListBox.Items.Add(rule);
            }
        }
        finally
        {
            _appRulesListBox.EndUpdate();
        }
    }

    private void AddAppProfileRule()
    {
        using var dialog = new AppRuleDialog(GetAllPresets().Select(p => p.Name));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        AppProfileRule rule = dialog.ResultRule;
        bool replacedActive = _activeAutoRule is not null &&
                              string.Equals(_activeAutoRule.ProcessName, rule.ProcessName, StringComparison.OrdinalIgnoreCase);

        _config.AppProfiles.RemoveAll(r => string.Equals(r.ProcessName, rule.ProcessName, StringComparison.OrdinalIgnoreCase));
        _config.AppProfiles.Add(rule);
        RefreshAppRulesList();

        if (replacedActive)
        {
            RestorePreAutoProfileIfActive();
        }

        _lastForegroundExe = null;
        if (_config.AutoProfilesEnabled)
        {
            PollForegroundAppAutoProfile();
        }

        FlushPendingConfigSave(forceSave: true);
    }

    private void ToggleSelectedAppRule()
    {
        if (_appRulesListBox.SelectedItem is not AppProfileRule selected) return;
        selected.Enabled = !selected.Enabled;
        int idx = _appRulesListBox.SelectedIndex;
        RefreshAppRulesList();
        if (idx >= 0 && idx < _appRulesListBox.Items.Count)
        {
            _appRulesListBox.SelectedIndex = idx;
        }

        if (!selected.Enabled && ReferenceEquals(_activeAutoRule, selected))
        {
            RestorePreAutoProfileIfActive();
        }

        _lastForegroundExe = null;
        if (_config.AutoProfilesEnabled)
        {
            PollForegroundAppAutoProfile();
        }

        FlushPendingConfigSave(forceSave: true);
    }

    private void RemoveSelectedAppRule()
    {
        if (_appRulesListBox.SelectedItem is not AppProfileRule selected) return;
        bool wasActive = ReferenceEquals(_activeAutoRule, selected);
        _config.AppProfiles.Remove(selected);
        RefreshAppRulesList();

        if (wasActive)
        {
            RestorePreAutoProfileIfActive();
        }

        _lastForegroundExe = null;
        if (_config.AutoProfilesEnabled)
        {
            PollForegroundAppAutoProfile();
        }

        FlushPendingConfigSave(forceSave: true);
    }

    private void UpdateAutoProfileLiveLabel(string exe, AppProfileRule? matched)
    {
        if (_autoProfileLiveLabel is null) return;
        _autoProfileLiveLabel.Text = matched is not null
            ? $"Foreground: {exe}  •  Matched: {matched}"
            : $"Foreground: {exe}  •  No matching rule";
    }

    // -------------------------------------------------------------------------
    // Tab 4: Time / Sunrise-Sunset Schedule
    // -------------------------------------------------------------------------
    private void BuildScheduleTab(Panel tab)
    {
        var header = new Label
        {
            Text = "TIME / SUNRISE–SUNSET SCHEDULE",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, 10),
            AutoSize = true
        };

        _scheduleEnableCheck = new CheckBox
        {
            Text = "Enable automatic Day / Night preset transitions",
            Location = new Point(14, 34),
            AutoSize = true,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        _scheduleEnableCheck.CheckedChanged += (_, _) =>
        {
            if (IsSuppressingUiEvents) return;
            UpdateScheduleControlStates();
            SaveAndApplyScheduleFromUi(showValidationErrors: false);
        };

        var dayPresetLabel = new Label { Text = "Day Preset", Location = new Point(14, 70), AutoSize = true, ForeColor = ThemeColors.TextLabel };
        _scheduleDayPresetCombo = new ComboBox
        {
            Location = new Point(116, 66),
            Size = new Size(268, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };

        var nightPresetLabel = new Label { Text = "Night Preset", Location = new Point(14, 104), AutoSize = true, ForeColor = ThemeColors.TextLabel };
        _scheduleNightPresetCombo = new ComboBox
        {
            Location = new Point(116, 100),
            Size = new Size(268, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };

        _scheduleFixedRadio = new RadioButton
        {
            Text = "Fixed Times (24h HH:mm)",
            Location = new Point(14, 144),
            AutoSize = true,
            ForeColor = ThemeColors.TextPrimary
        };
        _scheduleFixedRadio.CheckedChanged += (_, _) =>
        {
            if (!IsSuppressingUiEvents) UpdateScheduleControlStates();
        };

        var dayTimeLbl = new Label { Text = "Day Start:", Location = new Point(34, 174), AutoSize = true, ForeColor = ThemeColors.TextLabel };
        _scheduleDayTimeBox = new TextBox
        {
            Location = new Point(108, 170),
            Size = new Size(72, 24),
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        var nightTimeLbl = new Label { Text = "Night Start:", Location = new Point(200, 174), AutoSize = true, ForeColor = ThemeColors.TextLabel };
        _scheduleNightTimeBox = new TextBox
        {
            Location = new Point(282, 170),
            Size = new Size(72, 24),
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        _scheduleSolarRadio = new RadioButton
        {
            Text = "Sunrise / Sunset (100% Offline Solar Calc)",
            Location = new Point(14, 212),
            AutoSize = true,
            ForeColor = ThemeColors.TextPrimary
        };
        _scheduleSolarRadio.CheckedChanged += (_, _) =>
        {
            if (!IsSuppressingUiEvents) UpdateScheduleControlStates();
        };

        var latLbl = new Label { Text = "Latitude:", Location = new Point(34, 242), AutoSize = true, ForeColor = ThemeColors.TextLabel };
        _scheduleLatBox = new TextBox
        {
            Location = new Point(108, 238),
            Size = new Size(80, 24),
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        var lonLbl = new Label { Text = "Longitude:", Location = new Point(200, 242), AutoSize = true, ForeColor = ThemeColors.TextLabel };
        _scheduleLonBox = new TextBox
        {
            Location = new Point(282, 238),
            Size = new Size(80, 24),
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        var fadeMinLbl = new Label
        {
            Text = "Fade Duration (minutes):",
            Location = new Point(14, 286),
            AutoSize = true,
            ForeColor = ThemeColors.TextLabel
        };

        _scheduleFadeMinUpDown = new NumericUpDown
        {
            Location = new Point(176, 282),
            Size = new Size(72, 24),
            Minimum = 1,
            Maximum = 60,
            Value = 15,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary
        };

        var applyScheduleBtn = CreateFlatButton("Apply & Save Schedule", new Point(14, 326), new Size(176, 30), ThemeColors.AccentBlue);
        applyScheduleBtn.Font = _fontBold9;
        applyScheduleBtn.Click += (_, _) => SaveAndApplyScheduleFromUi(showValidationErrors: true);

        _scheduleLiveLabel = new Label
        {
            Text = "Schedule is currently off.",
            Font = _fontSmall,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, 368),
            Size = new Size(370, 56)
        };

        tab.Controls.AddRange([
            header, _scheduleEnableCheck,
            dayPresetLabel, _scheduleDayPresetCombo,
            nightPresetLabel, _scheduleNightPresetCombo,
            _scheduleFixedRadio, dayTimeLbl, _scheduleDayTimeBox, nightTimeLbl, _scheduleNightTimeBox,
            _scheduleSolarRadio, latLbl, _scheduleLatBox, lonLbl, _scheduleLonBox,
            fadeMinLbl, _scheduleFadeMinUpDown, applyScheduleBtn, _scheduleLiveLabel
        ]);
    }

    private void UpdateScheduleControlStates()
    {
        bool useSolar = _scheduleSolarRadio.Checked;
        _scheduleDayTimeBox.Enabled = !useSolar;
        _scheduleNightTimeBox.Enabled = !useSolar;
        _scheduleLatBox.Enabled = useSolar;
        _scheduleLonBox.Enabled = useSolar;
    }

    private void RefreshSchedulePresetDropdowns()
    {
        if (_scheduleDayPresetCombo is null || _scheduleNightPresetCombo is null) return;

        string[] names = GetAllPresets().Select(p => p.Name).ToArray();
        void Populate(ComboBox box, string preferred)
        {
            box.BeginUpdate();
            try
            {
                box.Items.Clear();
                foreach (string n in names) box.Items.Add(n);
                int idx = Array.FindIndex(names, n => string.Equals(n, preferred, StringComparison.OrdinalIgnoreCase));
                box.SelectedIndex = idx >= 0 ? idx : (box.Items.Count > 0 ? 0 : -1);
            }
            finally
            {
                box.EndUpdate();
            }
        }

        Populate(_scheduleDayPresetCombo, _config.Schedule.DayPresetName);
        Populate(_scheduleNightPresetCombo, _config.Schedule.NightPresetName);
    }

    private void SaveAndApplyScheduleFromUi(bool showValidationErrors)
    {
        bool useSolar = _scheduleSolarRadio.Checked;
        double lat = _config.Schedule.Latitude;
        double lon = _config.Schedule.Longitude;
        string dayTime = _config.Schedule.DayStartTime;
        string nightTime = _config.Schedule.NightStartTime;

        if (useSolar)
        {
            bool latOk = double.TryParse(_scheduleLatBox.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLat) && double.IsFinite(parsedLat);
            bool lonOk = double.TryParse(_scheduleLonBox.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLon) && double.IsFinite(parsedLon);
            if (!latOk || !lonOk)
            {
                if (showValidationErrors)
                {
                    MessageBox.Show(this, "Please enter valid numeric Latitude (-89 to 89) and Longitude (-180 to 180) values.", "Invalid Coordinates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            else
            {
                lat = parsedLat;
                lon = parsedLon;
            }
        }
        else
        {
            bool dayOk = ScheduleConfig.TryParseTimeString(_scheduleDayTimeBox.Text.Trim(), out TimeSpan parsedDay);
            bool nightOk = ScheduleConfig.TryParseTimeString(_scheduleNightTimeBox.Text.Trim(), out TimeSpan parsedNight);
            if (!dayOk || !nightOk)
            {
                if (showValidationErrors)
                {
                    MessageBox.Show(this, "Please enter valid 24-hour times in HH:mm format (e.g. 07:00 and 20:00).", "Invalid Time Format", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            else
            {
                dayTime = $"{parsedDay.Hours:00}:{parsedDay.Minutes:00}";
                nightTime = $"{parsedNight.Hours:00}:{parsedNight.Minutes:00}";
            }
        }

        _config.Schedule = new ScheduleConfig
        {
            Enabled = _scheduleEnableCheck.Checked,
            UseSunriseSunset = useSolar,
            DayPresetName = _scheduleDayPresetCombo.SelectedItem?.ToString() ?? "Balanced Desktop",
            NightPresetName = _scheduleNightPresetCombo.SelectedItem?.ToString() ?? "Night Warm",
            DayStartTime = dayTime,
            NightStartTime = nightTime,
            Latitude = lat,
            Longitude = lon,
            FadeDurationMinutes = (int)_scheduleFadeMinUpDown.Value
        }.Clamped();

        _scheduleDayTimeBox.Text = _config.Schedule.DayStartTime;
        _scheduleNightTimeBox.Text = _config.Schedule.NightStartTime;
        _scheduleLatBox.Text = _config.Schedule.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        _scheduleLonBox.Text = _config.Schedule.Longitude.ToString("0.####", CultureInfo.InvariantCulture);

        FlushPendingConfigSave(forceSave: true);

        if (_config.Schedule.Enabled)
        {
            _lastScheduleNightWeight = -1.0;
            EvaluateScheduleTick();
            _scheduleTimer.Start();
        }
        else
        {
            _scheduleTimer.Stop();
            _lastScheduleNightWeight = -1.0;
            UpdateScheduleLiveLabel("Schedule disabled.");
        }
    }

    private void UpdateScheduleLiveLabel(string summary)
    {
        if (_scheduleLiveLabel is not null)
        {
            _scheduleLiveLabel.Text = summary;
        }
    }

    // -------------------------------------------------------------------------
    // Tab 5: Global Hotkeys
    // -------------------------------------------------------------------------
    private void BuildHotkeysTab(Panel tab)
    {
        var header = new Label
        {
            Text = "GLOBAL SYSTEM-WIDE HOTKEYS",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(10, 10),
            AutoSize = true
        };

        _hotkeysEnableCheck = new CheckBox
        {
            Text = "Enable Global Hotkeys (works inside fullscreen apps & games)",
            Location = new Point(14, 34),
            AutoSize = true,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        _hotkeysEnableCheck.CheckedChanged += (_, _) =>
        {
            if (IsSuppressingUiEvents) return;
            _config.Hotkeys.Enabled = _hotkeysEnableCheck.Checked;
            RegisterGlobalHotkeys();
            ScheduleConfigSave();
        };

        int y = 76;
        int step = 42;

        _hkToggleLabel = AddHotkeyRow(tab, "Toggle Effect ON/OFF", y, () => _config.Hotkeys.ToggleEffect, b => _config.Hotkeys.ToggleEffect = b);
        y += step;
        _hkCycleLabel = AddHotkeyRow(tab, "Cycle Starred Presets", y, () => _config.Hotkeys.CycleStarredPreset, b => _config.Hotkeys.CycleStarredPreset = b);
        y += step;
        _hkBrightUpLabel = AddHotkeyRow(tab, "Brightness +5%", y, () => _config.Hotkeys.BrightnessUp, b => _config.Hotkeys.BrightnessUp = b);
        y += step;
        _hkBrightDownLabel = AddHotkeyRow(tab, "Brightness -5%", y, () => _config.Hotkeys.BrightnessDown, b => _config.Hotkeys.BrightnessDown = b);
        y += step;
        _hkTempWarmLabel = AddHotkeyRow(tab, "Color Temp Warmer", y, () => _config.Hotkeys.TempWarmer, b => _config.Hotkeys.TempWarmer = b);
        y += step;
        _hkTempCoolLabel = AddHotkeyRow(tab, "Color Temp Cooler", y, () => _config.Hotkeys.TempCooler, b => _config.Hotkeys.TempCooler = b);
        y += step + 10;

        var resetHkBtn = CreateFlatButton("Reset Default Hotkeys", new Point(14, y), new Size(168, 28), ThemeColors.BgInput);
        resetHkBtn.Font = _fontSmall;
        resetHkBtn.Click += (_, _) =>
        {
            bool wasEnabled = _config.Hotkeys.Enabled;
            _config.Hotkeys = new HotkeyConfig { Enabled = wasEnabled };
            RefreshHotkeyLabels();
            RegisterGlobalHotkeys();
            FlushPendingConfigSave(forceSave: true);
        };

        _hotkeyStatusLabel = new Label
        {
            Text = string.Empty,
            Font = _fontSmall,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, y + 38),
            Size = new Size(370, 44)
        };

        tab.Controls.AddRange([header, _hotkeysEnableCheck, resetHkBtn, _hotkeyStatusLabel]);
    }

    private string? FindConflictingHotkeyAction(string currentActionName, HotkeyBinding candidate)
    {
        (string Name, HotkeyBinding Binding)[] all =
        [
            ("Toggle Effect ON/OFF", _config.Hotkeys.ToggleEffect),
            ("Cycle Starred Presets", _config.Hotkeys.CycleStarredPreset),
            ("Brightness +5%", _config.Hotkeys.BrightnessUp),
            ("Brightness -5%", _config.Hotkeys.BrightnessDown),
            ("Color Temp Warmer", _config.Hotkeys.TempWarmer),
            ("Color Temp Cooler", _config.Hotkeys.TempCooler)
        ];

        foreach ((string name, HotkeyBinding existing) in all)
        {
            if (!string.Equals(name, currentActionName, StringComparison.OrdinalIgnoreCase) &&
                candidate.SameShortcutAs(existing))
            {
                return name;
            }
        }

        return null;
    }

    private Label AddHotkeyRow(
        Panel parent,
        string actionName,
        int y,
        Func<HotkeyBinding> getter,
        Action<HotkeyBinding> setter)
    {
        var nameLbl = new Label
        {
            Text = actionName,
            Location = new Point(14, y + 5),
            Size = new Size(156, 22),
            ForeColor = ThemeColors.TextPrimary
        };

        var bindingLbl = new Label
        {
            Text = getter().ToString(),
            Location = new Point(174, y + 5),
            Size = new Size(140, 22),
            ForeColor = ThemeColors.AccentBlue,
            Font = _fontBold9,
            TextAlign = ContentAlignment.MiddleRight
        };

        var editBtn = CreateFlatButton("Edit...", new Point(322, y + 2), new Size(62, 26), ThemeColors.BgInput);
        editBtn.Font = _fontSmall;
        editBtn.Click += (_, _) =>
        {
            using var dlg = new HotkeyCaptureDialog(actionName, getter(), candidate => FindConflictingHotkeyAction(actionName, candidate));
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                setter(dlg.ResultBinding);
                bindingLbl.Text = dlg.ResultBinding.ToString();
                RegisterGlobalHotkeys();
                FlushPendingConfigSave(forceSave: true);
            }
        };

        parent.Controls.AddRange([nameLbl, bindingLbl, editBtn]);
        return bindingLbl;
    }

    private void RefreshHotkeyLabels()
    {
        _hkToggleLabel.Text = _config.Hotkeys.ToggleEffect.ToString();
        _hkCycleLabel.Text = _config.Hotkeys.CycleStarredPreset.ToString();
        _hkBrightUpLabel.Text = _config.Hotkeys.BrightnessUp.ToString();
        _hkBrightDownLabel.Text = _config.Hotkeys.BrightnessDown.ToString();
        _hkTempWarmLabel.Text = _config.Hotkeys.TempWarmer.ToString();
        _hkTempCoolLabel.Text = _config.Hotkeys.TempCooler.ToString();
    }

    private void UpdateHotkeyStatusLabel(string status)
    {
        if (_hotkeyStatusLabel is not null)
        {
            _hotkeyStatusLabel.Text = status;
        }
    }

    private void LoadAdvancedDrawerStateFromConfig()
    {
        _smoothFadeCheck.Checked = _config.SmoothFadeEnabled;
        _smoothFadeMsUpDown.Value = Math.Clamp(_config.SmoothFadeMs, 50, 1000);
        _smoothFadeMsUpDown.Enabled = _config.SmoothFadeEnabled;
        _trayWheelCheck.Checked = _config.TrayWheelBrightnessEnabled;

        _autoProfilesEnableCheck.Checked = _config.AutoProfilesEnabled;
        RefreshAppRulesList();

        _scheduleEnableCheck.Checked = _config.Schedule.Enabled;
        _scheduleFixedRadio.Checked = !_config.Schedule.UseSunriseSunset;
        _scheduleSolarRadio.Checked = _config.Schedule.UseSunriseSunset;
        _scheduleDayTimeBox.Text = _config.Schedule.DayStartTime;
        _scheduleNightTimeBox.Text = _config.Schedule.NightStartTime;
        _scheduleLatBox.Text = _config.Schedule.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        _scheduleLonBox.Text = _config.Schedule.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
        _scheduleFadeMinUpDown.Value = Math.Clamp(_config.Schedule.FadeDurationMinutes, 1, 60);
        UpdateScheduleControlStates();
        RefreshSchedulePresetDropdowns();
        if (_config.Schedule.Enabled)
        {
            UpdateScheduleLiveLabel(SolarCalculator.Evaluate(_config.Schedule, DateTime.Now).Summary);
        }

        _hotkeysEnableCheck.Checked = _config.Hotkeys.Enabled;
        RefreshHotkeyLabels();
    }

    private sealed class ColorVisionItem(ColorVisionMode mode, string label)
    {
        public ColorVisionMode Mode { get; } = mode;
        public string Label { get; } = label;
        public override string ToString() => Label;
    }
}
