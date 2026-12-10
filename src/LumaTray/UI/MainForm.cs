using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using LumaTray.Models;
using LumaTray.Services;

namespace LumaTray.UI;

public sealed class MainForm : Form
{
    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly DisplayColorService _displayService;
    private readonly StorageService _storageService;
    private readonly IReadOnlyList<ColorPreset> _builtInPresets;
    private readonly List<ColorPreset> _customPresets;
    private readonly AppConfig _config;
    private readonly Icon _appIcon;

    private readonly Font _fontRegular;
    private readonly Font _fontTitle;
    private readonly Font _fontSubtitle;
    private readonly Font _fontSection;
    private readonly Font _fontBold9;
    private readonly Font _fontSmall;

    private readonly System.Windows.Forms.Timer _saveDebounceTimer;
    private bool _hasPendingConfigSave;

    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _trayMenu;
    private readonly ToolStripMenuItem _trayPresetsMenu;
    private readonly ToolStripMenuItem _trayToggleEffectItem;
    private readonly ToolStripMenuItem _trayStartWindowsItem;
    private readonly ToolStripMenuItem _trayStartMinimizedItem;

    private readonly Button _toggleEffectButton;
    private readonly ComboBox _presetCombo;
    private readonly Label _presetDescriptionLabel;
    private readonly Button _deletePresetButton;

    private readonly TrackBar _brightnessSlider;
    private readonly Label _brightnessValue;
    private readonly TrackBar _contrastSlider;
    private readonly Label _contrastValue;
    private readonly TrackBar _saturationSlider;
    private readonly Label _saturationValue;
    private readonly TrackBar _hueSlider;
    private readonly Label _hueValue;
    private readonly TrackBar _gammaSlider;
    private readonly Label _gammaValue;
    private readonly TrackBar _tempSlider;
    private readonly Label _tempValue;

    private readonly CheckBox _startWithWindowsCheck;
    private readonly CheckBox _startMinimizedCheck;
    private readonly Label _statusLabel;

    private bool _allowVisible;
    private bool _isExiting;
    private bool _suppressUiEvents;

    public MainForm(
        DisplayColorService displayService,
        StorageService storageService,
        bool startMinimizedArg)
    {
        _displayService = displayService;
        _storageService = storageService;
        _builtInPresets = ColorPreset.CreateBuiltInPresets();
        _customPresets = _storageService.LoadCustomPresets();
        _config = _storageService.LoadConfig();
        _appIcon = TrayIconHelper.LoadAppIcon();

        _fontRegular = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        _fontTitle = new Font("Segoe UI", 13.5f, FontStyle.Bold);
        _fontSubtitle = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        _fontSection = new Font("Segoe UI", 8f, FontStyle.Bold);
        _fontBold9 = new Font("Segoe UI", 9f, FontStyle.Bold);
        _fontSmall = new Font("Segoe UI", 8.2f, FontStyle.Regular);

        _saveDebounceTimer = new System.Windows.Forms.Timer { Interval = 400 };
        _saveDebounceTimer.Tick += (_, _) => FlushPendingConfigSave();

        bool startHidden = startMinimizedArg || _config.StartMinimized;
        _allowVisible = !startHidden;

        // Window configuration (set AutoScaleMode and Font before ClientSize)
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = _fontRegular;
        Text = "LumaTray";
        Icon = _appIcon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        ShowInTaskbar = !startHidden;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(440, 646);
        BackColor = ThemeColors.BgWindow;
        ForeColor = ThemeColors.TextPrimary;
        DoubleBuffered = true;

        // Header bar
        var titleLabel = new Label
        {
            Text = "LumaTray",
            Font = _fontTitle,
            ForeColor = ThemeColors.TextPrimary,
            Location = new Point(18, 14),
            AutoSize = true
        };

        var subtitleLabel = new Label
        {
            Text = "Portable Display Color Control",
            Font = _fontSubtitle,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(19, 40),
            AutoSize = true
        };

        _toggleEffectButton = CreateFlatButton("Effect: ON", new Point(316, 18), new Size(106, 32), ThemeColors.AccentGreen);
        _toggleEffectButton.Font = _fontBold9;
        _toggleEffectButton.Click += (_, _) => ToggleEffectEnabled();

        // Presets Card
        var presetsCard = CreateCardPanel(new Point(16, 68), new Size(408, 118));

        var presetsHeader = new Label
        {
            Text = "COLOR PRESET",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, 10),
            AutoSize = true
        };

        _presetCombo = new ComboBox
        {
            Location = new Point(14, 30),
            Size = new Size(380, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        _presetCombo.SelectedIndexChanged += OnPresetComboChanged;

        _presetDescriptionLabel = new Label
        {
            Text = string.Empty,
            Font = _fontSmall,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, 60),
            Size = new Size(380, 18),
            AutoEllipsis = true
        };

        var savePresetBtn = CreateFlatButton("Save As...", new Point(14, 82), new Size(92, 26), ThemeColors.AccentBlue);
        savePresetBtn.Click += (_, _) => SaveCurrentAsPreset();

        _deletePresetButton = CreateFlatButton("Delete", new Point(112, 82), new Size(76, 26), ThemeColors.DangerRed);
        _deletePresetButton.Click += (_, _) => DeleteSelectedCustomPreset();

        var importBtn = CreateFlatButton("Import...", new Point(214, 82), new Size(86, 26), ThemeColors.BgInput);
        importBtn.Click += (_, _) => ImportPresets();

        var exportBtn = CreateFlatButton("Export...", new Point(308, 82), new Size(86, 26), ThemeColors.BgInput);
        exportBtn.Click += (_, _) => ExportPresets();

        presetsCard.Controls.AddRange([
            presetsHeader, _presetCombo, _presetDescriptionLabel,
            savePresetBtn, _deletePresetButton, importBtn, exportBtn
        ]);

        // Adjustments Card
        var slidersCard = CreateCardPanel(new Point(16, 198), new Size(408, 300));

        var slidersHeader = new Label
        {
            Text = "DISPLAY ADJUSTMENTS  (double-click label or value to reset)",
            Font = _fontSection,
            ForeColor = ThemeColors.TextSecondary,
            Location = new Point(14, 10),
            AutoSize = true
        };
        slidersCard.Controls.Add(slidersHeader);

        int y = 34;
        int rowStep = 43;

        (_brightnessSlider, _brightnessValue) = AddSliderRow(
            slidersCard, "Brightness", y,
            ColorSettings.MinBrightness, ColorSettings.MaxBrightness, ColorSettings.DefaultBrightness, 10,
            () => ResetSingleSlider(SliderKind.Brightness));
        y += rowStep;

        (_contrastSlider, _contrastValue) = AddSliderRow(
            slidersCard, "Contrast", y,
            ColorSettings.MinContrast, ColorSettings.MaxContrast, ColorSettings.DefaultContrast, 10,
            () => ResetSingleSlider(SliderKind.Contrast));
        y += rowStep;

        (_saturationSlider, _saturationValue) = AddSliderRow(
            slidersCard, "Saturation", y,
            ColorSettings.MinSaturation, ColorSettings.MaxSaturation, ColorSettings.DefaultSaturation, 20,
            () => ResetSingleSlider(SliderKind.Saturation));
        y += rowStep;

        (_hueSlider, _hueValue) = AddSliderRow(
            slidersCard, "Hue", y,
            ColorSettings.MinHue, ColorSettings.MaxHue, ColorSettings.DefaultHue, 30,
            () => ResetSingleSlider(SliderKind.Hue));
        y += rowStep;

        (_gammaSlider, _gammaValue) = AddSliderRow(
            slidersCard, "Gamma", y,
            50, 250, 100, 25,
            () => ResetSingleSlider(SliderKind.Gamma));
        y += rowStep;

        (_tempSlider, _tempValue) = AddSliderRow(
            slidersCard, "Color Temp", y,
            ColorSettings.MinTemperature, ColorSettings.MaxTemperature, ColorSettings.DefaultTemperature, 500,
            () => ResetSingleSlider(SliderKind.Temperature));

        // Startup & Behavior Card
        var optionsCard = CreateCardPanel(new Point(16, 508), new Size(408, 74));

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
            Location = new Point(18, 592),
            Size = new Size(404, 42),
            AutoEllipsis = true
        };

        Controls.AddRange([titleLabel, subtitleLabel, _toggleEffectButton, presetsCard, slidersCard, optionsCard, _statusLabel]);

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

        _trayPresetsMenu = new ToolStripMenuItem("Presets") { ForeColor = ThemeColors.TextPrimary };

        _trayToggleEffectItem = new ToolStripMenuItem("Effect Enabled")
        {
            CheckOnClick = false,
            ForeColor = ThemeColors.TextPrimary
        };
        _trayToggleEffectItem.Click += (_, _) => ToggleEffectEnabled();

        var trayResetItem = new ToolStripMenuItem("Reset to Neutral") { ForeColor = ThemeColors.TextPrimary };
        trayResetItem.Click += (_, _) => ResetAllToNeutral();

        _trayStartWindowsItem = new ToolStripMenuItem("Start with Windows") { ForeColor = ThemeColors.TextPrimary };
        _trayStartWindowsItem.Click += (_, _) =>
        {
            _startWithWindowsCheck.Checked = !_startWithWindowsCheck.Checked;
        };

        _trayStartMinimizedItem = new ToolStripMenuItem("Start Minimized") { ForeColor = ThemeColors.TextPrimary };
        _trayStartMinimizedItem.Click += (_, _) =>
        {
            _startMinimizedCheck.Checked = !_startMinimizedCheck.Checked;
        };

        var trayExitItem = new ToolStripMenuItem("Exit") { ForeColor = ThemeColors.TextPrimary };
        trayExitItem.Click += (_, _) => ExitApplication();

        _trayMenu.Items.AddRange([
            openItem,
            new ToolStripSeparator(),
            _trayPresetsMenu,
            _trayToggleEffectItem,
            trayResetItem,
            new ToolStripSeparator(),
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

        // Load saved state into UI and apply to display
        _suppressUiEvents = true;
        _startWithWindowsCheck.Checked = StartupService.IsStartWithWindowsEnabled();
        _startMinimizedCheck.Checked = _config.StartMinimized;
        RefreshPresetLists(_config.ActivePresetName);
        if (_presetCombo.SelectedIndex == -1)
        {
            _config.ActivePresetName = null;
        }
        LoadSettingsIntoSliders(_config.CurrentSettings);
        UpdateToggleVisuals();
        _suppressUiEvents = false;

        PositionNearTray(nearCursor: false);
        ApplyCurrentSettings();

        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, Marshal.SizeOf<int>());
        int round = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, Marshal.SizeOf<int>());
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

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Program.ShowWindowMessage && Program.ShowWindowMessage != 0)
        {
            ShowFromTray(nearCursor: false);
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_isExiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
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

            _saveDebounceTimer.Stop();
            _saveDebounceTimer.Dispose();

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
        void HandleDisplayChange()
        {
            _displayService.OnDisplayTopologyChanged();
            UpdateStatusAndTrayText();
        }

        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(HandleDisplayChange);
        }
        else
        {
            HandleDisplayChange();
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume)
        {
            return;
        }

        void HandleResume()
        {
            _displayService.ReapplyCurrentState();
            UpdateStatusAndTrayText();
        }

        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(HandleResume);
        }
        else
        {
            HandleResume();
        }
    }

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
        FlushPendingConfigSave(forceSave: true);
        Close();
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
            _hasPendingConfigSave = false;
            _storageService.SaveConfig(_config);
        }
    }

    private IEnumerable<ColorPreset> GetAllPresets() => _builtInPresets.Concat(_customPresets);

    private void RefreshPresetLists(string? selectName)
    {
        bool prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;

        _presetCombo.Items.Clear();

        // Dispose old dynamic menu items before clearing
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
        UpdatePresetSelectionMetadata();
        UpdateTrayPresetCheckmarks();

        _suppressUiEvents = prevSuppress;
    }

    private void AddTrayPresetItem(ColorPreset preset)
    {
        string label = preset.IsBuiltIn ? preset.Name : $"★ {preset.Name}";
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
                menuItem.Checked = string.Equals(name, _config.ActivePresetName, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private void SelectPresetByName(string presetName)
    {
        ColorPreset? preset = GetAllPresets()
            .FirstOrDefault(p => string.Equals(p.Name, presetName, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
        {
            return;
        }

        _suppressUiEvents = true;
        _config.ActivePresetName = preset.Name;
        _config.CurrentSettings = preset.Settings.Clamped();
        _config.EffectEnabled = true;

        for (int i = 0; i < _presetCombo.Items.Count; i++)
        {
            if (_presetCombo.Items[i] is PresetListItem item &&
                string.Equals(item.Preset.Name, preset.Name, StringComparison.OrdinalIgnoreCase))
            {
                _presetCombo.SelectedIndex = i;
                break;
            }
        }

        LoadSettingsIntoSliders(_config.CurrentSettings);
        UpdatePresetSelectionMetadata();
        UpdateToggleVisuals();
        UpdateTrayPresetCheckmarks();
        _suppressUiEvents = false;

        ApplyCurrentSettings();
        FlushPendingConfigSave(forceSave: true);
    }

    private void OnPresetComboChanged(object? sender, EventArgs e)
    {
        if (_suppressUiEvents)
        {
            return;
        }

        if (_presetCombo.SelectedItem is PresetListItem selected)
        {
            SelectPresetByName(selected.Preset.Name);
        }
    }

    private void UpdatePresetSelectionMetadata()
    {
        if (_presetCombo.SelectedItem is PresetListItem selected)
        {
            _presetDescriptionLabel.Text = string.IsNullOrWhiteSpace(selected.Preset.Description)
                ? (selected.Preset.IsBuiltIn ? "Built-in preset" : "Custom preset")
                : selected.Preset.Description;
            _deletePresetButton.Enabled = !selected.Preset.IsBuiltIn;
            _deletePresetButton.BackColor = selected.Preset.IsBuiltIn ? ThemeColors.AccentMuted : ThemeColors.DangerRed;
        }
        else
        {
            _presetDescriptionLabel.Text = "Custom unsaved adjustment — click 'Save As...' to store it.";
            _deletePresetButton.Enabled = false;
            _deletePresetButton.BackColor = ThemeColors.AccentMuted;
        }
    }

    private void SaveCurrentAsPreset()
    {
        string initialName = string.Empty;
        string initialDesc = string.Empty;
        if (_presetCombo.SelectedItem is PresetListItem selected && !selected.Preset.IsBuiltIn)
        {
            initialName = selected.Preset.Name;
            initialDesc = selected.Preset.Description;
        }

        using var dialog = new PresetNameDialog(initialName, initialDesc);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        string name = dialog.PresetName;
        if (_builtInPresets.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(
                this,
                $"\"{name}\" is a built-in preset name. Please choose a different name for your custom preset.",
                "LumaTray",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        ColorPreset? existing = _customPresets.FirstOrDefault(
            p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        List<ColorPreset> backup = _customPresets.Select(p => p.Clone()).ToList();

        if (existing is not null)
        {
            DialogResult overwrite = MessageBox.Show(
                this,
                $"A custom preset named \"{name}\" already exists. Overwrite it?",
                "Overwrite Preset",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (overwrite != DialogResult.Yes)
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
                IsBuiltIn = false,
                Settings = ReadSettingsFromSliders()
            });
        }

        try
        {
            _storageService.SaveCustomPresets(_customPresets);
        }
        catch (Exception ex)
        {
            _customPresets.Clear();
            _customPresets.AddRange(backup);
            MessageBox.Show(
                this,
                $"Failed to save custom preset:\n{ex.Message}",
                "Save Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        _config.ActivePresetName = name;
        FlushPendingConfigSave(forceSave: true);
        RefreshPresetLists(name);
        UpdateStatusAndTrayText();
    }

    private void DeleteSelectedCustomPreset()
    {
        if (_presetCombo.SelectedItem is not PresetListItem selected || selected.Preset.IsBuiltIn)
        {
            return;
        }

        DialogResult confirm = MessageBox.Show(
            this,
            $"Delete custom preset \"{selected.Preset.Name}\"?",
            "Delete Preset",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes)
        {
            return;
        }

        List<ColorPreset> backup = _customPresets.Select(p => p.Clone()).ToList();
        _customPresets.RemoveAll(p => string.Equals(p.Name, selected.Preset.Name, StringComparison.OrdinalIgnoreCase));

        try
        {
            _storageService.SaveCustomPresets(_customPresets);
        }
        catch (Exception ex)
        {
            _customPresets.Clear();
            _customPresets.AddRange(backup);
            MessageBox.Show(
                this,
                $"Failed to delete custom preset:\n{ex.Message}",
                "Delete Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        _config.ActivePresetName = null;
        FlushPendingConfigSave(forceSave: true);
        RefreshPresetLists(null);
        UpdateStatusAndTrayText();
    }

    private void ImportPresets()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Import Color Presets",
            Filter = "LumaTray Preset Files (*.json)|*.json|All Files (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            List<ColorPreset> imported = _storageService.ImportPresetsFromFile(dialog.FileName);
            if (imported.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "No valid presets were found in the selected file.",
                    "Import Presets",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            // Resolve built-in name collisions before merging
            var resolved = new List<(string Name, ColorPreset Source)>();
            var batchNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ColorPreset preset in imported)
            {
                string targetName = preset.Name;
                if (_builtInPresets.Any(b => string.Equals(b.Name, targetName, StringComparison.OrdinalIgnoreCase)))
                {
                    targetName = $"{targetName} (Imported)";
                }

                string uniqueName = targetName;
                int suffix = 2;
                while (!batchNames.Add(uniqueName))
                {
                    uniqueName = $"{targetName} ({suffix++})";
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

                if (overwriteChoice == DialogResult.Cancel)
                {
                    return;
                }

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
                    if (!allowOverwrite)
                    {
                        continue;
                    }

                    existing.Name = targetName;
                    existing.Description = preset.Description;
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
                        IsBuiltIn = false,
                        Settings = preset.Settings.Clamped()
                    });
                }

                lastImportedName = targetName;
                addedOrUpdated++;
            }

            if (addedOrUpdated == 0)
            {
                MessageBox.Show(
                    this,
                    "No presets were imported.",
                    "Import Presets",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _storageService.SaveCustomPresets(_customPresets);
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

            MessageBox.Show(
                this,
                $"Imported {addedOrUpdated} preset(s) successfully.",
                "Import Presets",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Failed to import presets:\n{ex.Message}",
                "Import Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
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

            if (choice == DialogResult.Cancel)
            {
                return;
            }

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

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            _storageService.ExportPresetsToFile(dialog.FileName, toExport);
            MessageBox.Show(
                this,
                $"Exported {toExport.Count} preset(s) to:\n{dialog.FileName}",
                "Export Complete",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Failed to export presets:\n{ex.Message}",
                "Export Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private ColorPreset BuildCurrentPresetSnapshot()
    {
        string name = !string.IsNullOrWhiteSpace(_config.ActivePresetName)
            ? _config.ActivePresetName
            : "Custom Preset";

        string desc = _presetCombo.SelectedItem is PresetListItem item
            ? item.Preset.Description
            : "Exported from LumaTray";

        return new ColorPreset
        {
            Name = name,
            Description = desc,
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

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return "lumatray-preset";
        }

        string normalized = cleaned.ToLowerInvariant().Replace(' ', '-');
        return ReservedWindowsNames.Contains(normalized)
            ? $"preset-{normalized}"
            : normalized;
    }

    private void ToggleEffectEnabled()
    {
        _config.EffectEnabled = !_config.EffectEnabled;
        UpdateToggleVisuals();
        ApplyCurrentSettings();
        FlushPendingConfigSave(forceSave: true);
    }

    private void UpdateToggleVisuals()
    {
        _toggleEffectButton.Text = _config.EffectEnabled ? "Effect: ON" : "Effect: OFF";
        _toggleEffectButton.BackColor = _config.EffectEnabled ? ThemeColors.AccentGreen : ThemeColors.AccentMuted;
        _trayToggleEffectItem.Checked = _config.EffectEnabled;
    }

    private void ResetAllToNeutral()
    {
        SelectPresetByName("Neutral (Default)");
    }

    private void ResetSingleSlider(SliderKind kind)
    {
        switch (kind)
        {
            case SliderKind.Brightness:
                _brightnessSlider.Value = ColorSettings.DefaultBrightness;
                break;
            case SliderKind.Contrast:
                _contrastSlider.Value = ColorSettings.DefaultContrast;
                break;
            case SliderKind.Saturation:
                _saturationSlider.Value = ColorSettings.DefaultSaturation;
                break;
            case SliderKind.Hue:
                _hueSlider.Value = ColorSettings.DefaultHue;
                break;
            case SliderKind.Gamma:
                _gammaSlider.Value = (int)Math.Round(ColorSettings.DefaultGamma * 100.0);
                break;
            case SliderKind.Temperature:
                _tempSlider.Value = ColorSettings.DefaultTemperature;
                break;
        }
    }

    private void OnSliderValueChanged(object? sender, EventArgs e)
    {
        UpdateSliderValueLabels();
        if (_suppressUiEvents)
        {
            return;
        }

        _config.CurrentSettings = ReadSettingsFromSliders();
        _config.EffectEnabled = true;

        ColorPreset? matching = GetAllPresets().FirstOrDefault(p => p.Settings.ValueEquals(_config.CurrentSettings));
        _config.ActivePresetName = matching?.Name;

        _suppressUiEvents = true;
        if (matching is null)
        {
            _presetCombo.SelectedIndex = -1;
        }
        else
        {
            for (int i = 0; i < _presetCombo.Items.Count; i++)
            {
                if (_presetCombo.Items[i] is PresetListItem item &&
                    string.Equals(item.Preset.Name, matching.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _presetCombo.SelectedIndex = i;
                    break;
                }
            }
        }
        UpdatePresetSelectionMetadata();
        UpdateToggleVisuals();
        UpdateTrayPresetCheckmarks();
        _suppressUiEvents = false;

        ApplyCurrentSettings();
        ScheduleConfigSave();
    }

    private void LoadSettingsIntoSliders(ColorSettings settings)
    {
        ColorSettings s = settings.Clamped();
        _brightnessSlider.Value = s.Brightness;
        _contrastSlider.Value = s.Contrast;
        _saturationSlider.Value = s.Saturation;
        _hueSlider.Value = s.Hue;
        _gammaSlider.Value = Math.Clamp((int)Math.Round(s.Gamma * 100.0), 50, 250);
        _tempSlider.Value = s.ColorTemperature;
        UpdateSliderValueLabels();
    }

    private ColorSettings ReadSettingsFromSliders() => new()
    {
        Brightness = _brightnessSlider.Value,
        Contrast = _contrastSlider.Value,
        Saturation = _saturationSlider.Value,
        Hue = _hueSlider.Value,
        Gamma = Math.Round(_gammaSlider.Value / 100.0, 2),
        ColorTemperature = _tempSlider.Value
    };

    private void UpdateSliderValueLabels()
    {
        int b = _brightnessSlider.Value;
        _brightnessValue.Text = b > 0 ? $"+{b}%" : $"{b}%";
        _contrastValue.Text = $"{_contrastSlider.Value}%";
        _saturationValue.Text = $"{_saturationSlider.Value}%";
        int h = _hueSlider.Value;
        _hueValue.Text = h > 0 ? $"+{h}°" : $"{h}°";
        _gammaValue.Text = $"{_gammaSlider.Value / 100.0:0.00}";
        _tempValue.Text = $"{_tempSlider.Value}K";
    }

    private void ApplyCurrentSettings()
    {
        _displayService.Apply(_config.CurrentSettings, _config.EffectEnabled);
        UpdateStatusAndTrayText();
    }

    private void UpdateStatusAndTrayText()
    {
        string activeLabel = _config.ActivePresetName ?? "Custom";
        _statusLabel.Text = $"{_displayService.LastStatusNote}  •  Profile: {activeLabel}\nPortable data: {_storageService.DataDirectory}";

        string trayTip = _config.EffectEnabled
            ? $"LumaTray — {activeLabel}"
            : "LumaTray — Bypassed";
        _trayIcon.Text = trayTip.Length > 63 ? trayTip[..63] : trayTip;
    }

    private void OnStartWithWindowsChanged(object? sender, EventArgs e)
    {
        _trayStartWindowsItem.Checked = _startWithWindowsCheck.Checked;
        if (_suppressUiEvents)
        {
            return;
        }

        bool desired = _startWithWindowsCheck.Checked;
        bool ok = StartupService.SetStartWithWindows(desired, _startMinimizedCheck.Checked);
        if (!ok)
        {
            _suppressUiEvents = true;
            _startWithWindowsCheck.Checked = !desired;
            _trayStartWindowsItem.Checked = !desired;
            _suppressUiEvents = false;

            MessageBox.Show(
                this,
                "Could not update the Windows startup registry entry.",
                "LumaTray",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void OnStartMinimizedChanged(object? sender, EventArgs e)
    {
        _trayStartMinimizedItem.Checked = _startMinimizedCheck.Checked;
        if (_suppressUiEvents)
        {
            return;
        }

        _config.StartMinimized = _startMinimizedCheck.Checked;
        FlushPendingConfigSave(forceSave: true);

        if (_startWithWindowsCheck.Checked)
        {
            bool ok = StartupService.SetStartWithWindows(true, _config.StartMinimized);
            if (!ok)
            {
                MessageBox.Show(
                    this,
                    "Saved minimized preference, but could not update the Windows startup registry entry.",
                    "LumaTray",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
    }

    private (TrackBar Slider, Label ValueLabel) AddSliderRow(
        Control parent,
        string labelText,
        int y,
        int min,
        int max,
        int defaultValue,
        int tickFrequency,
        Action onReset)
    {
        var label = new Label
        {
            Text = labelText,
            Location = new Point(14, y + 6),
            Size = new Size(88, 22),
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        label.DoubleClick += (_, _) => onReset();

        var slider = new TrackBar
        {
            Location = new Point(102, y),
            Size = new Size(230, 36),
            Minimum = min,
            Maximum = max,
            Value = defaultValue,
            TickFrequency = tickFrequency,
            TickStyle = TickStyle.None,
            BackColor = ThemeColors.BgCard
        };
        slider.ValueChanged += OnSliderValueChanged;

        var valueLabel = new Label
        {
            Text = string.Empty,
            Location = new Point(334, y + 6),
            Size = new Size(60, 22),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = ThemeColors.AccentBlue,
            Font = _fontBold9,
            Cursor = Cursors.Hand
        };
        valueLabel.DoubleClick += (_, _) => onReset();

        parent.Controls.AddRange([label, slider, valueLabel]);
        return (slider, valueLabel);
    }

    private static Panel CreateCardPanel(Point location, Size size) => new()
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

    private enum SliderKind
    {
        Brightness,
        Contrast,
        Saturation,
        Hue,
        Gamma,
        Temperature
    }

    private sealed class PresetListItem(ColorPreset preset)
    {
        public ColorPreset Preset { get; } = preset;

        public override string ToString() => Preset.IsBuiltIn
            ? Preset.Name
            : $"★ {Preset.Name}";
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColorTable())
        {
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle rect = e.ImageRectangle;
            using var bgBrush = new SolidBrush(ThemeColors.AccentBlue);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillRectangle(bgBrush, rect);

            using var pen = new Pen(Color.White, 1.8f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            PointF p1 = new(rect.Left + rect.Width * 0.24f, rect.Top + rect.Height * 0.52f);
            PointF p2 = new(rect.Left + rect.Width * 0.44f, rect.Top + rect.Height * 0.72f);
            PointF p3 = new(rect.Left + rect.Width * 0.78f, rect.Top + rect.Height * 0.30f);
            e.Graphics.DrawLines(pen, [p1, p2, p3]);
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
