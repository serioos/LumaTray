using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using LumaTray.Models;
using LumaTray.Services;

namespace LumaTray.UI;

public sealed class MainForm : Form
{
    private static readonly Color BgWindow = Color.FromArgb(22, 24, 30);
    private static readonly Color BgCard = Color.FromArgb(31, 34, 43);
    private static readonly Color BgInput = Color.FromArgb(40, 44, 55);
    private static readonly Color AccentBlue = Color.FromArgb(64, 142, 255);
    private static readonly Color AccentGreen = Color.FromArgb(46, 178, 114);
    private static readonly Color AccentMuted = Color.FromArgb(72, 78, 94);
    private static readonly Color TextPrimary = Color.FromArgb(240, 243, 249);
    private static readonly Color TextSecondary = Color.FromArgb(156, 164, 182);
    private static readonly Color DangerRed = Color.FromArgb(196, 68, 76);

    private readonly DisplayColorService _displayService;
    private readonly StorageService _storageService;
    private readonly IReadOnlyList<ColorPreset> _builtInPresets;
    private readonly List<ColorPreset> _customPresets;
    private readonly AppConfig _config;
    private readonly Icon _appIcon;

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

        bool startHidden = startMinimizedArg || _config.StartMinimized;
        _allowVisible = !startHidden;

        // Window configuration
        Text = "LumaTray";
        Icon = _appIcon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        ShowInTaskbar = !startHidden;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(440, 624);
        BackColor = BgWindow;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        DoubleBuffered = true;

        // Header bar
        var titleLabel = new Label
        {
            Text = "LumaTray",
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = TextPrimary,
            Location = new Point(18, 14),
            AutoSize = true
        };

        var subtitleLabel = new Label
        {
            Text = "Portable Display Color Control",
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
            ForeColor = TextSecondary,
            Location = new Point(19, 40),
            AutoSize = true
        };

        _toggleEffectButton = CreateFlatButton("Effect: ON", new Point(316, 18), new Size(106, 32), AccentGreen);
        _toggleEffectButton.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        _toggleEffectButton.Click += (_, _) => ToggleEffectEnabled();

        // Presets Card
        var presetsCard = CreateCardPanel(new Point(16, 68), new Size(408, 118));

        var presetsHeader = new Label
        {
            Text = "COLOR PRESET",
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
            ForeColor = TextSecondary,
            Location = new Point(14, 10),
            AutoSize = true
        };

        _presetCombo = new ComboBox
        {
            Location = new Point(14, 30),
            Size = new Size(380, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = BgInput,
            ForeColor = TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        _presetCombo.SelectedIndexChanged += OnPresetComboChanged;

        _presetDescriptionLabel = new Label
        {
            Text = string.Empty,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Regular),
            ForeColor = TextSecondary,
            Location = new Point(14, 60),
            Size = new Size(380, 18),
            AutoEllipsis = true
        };

        var savePresetBtn = CreateFlatButton("Save As...", new Point(14, 82), new Size(92, 26), AccentBlue);
        savePresetBtn.Click += (_, _) => SaveCurrentAsPreset();

        _deletePresetButton = CreateFlatButton("Delete", new Point(112, 82), new Size(76, 26), DangerRed);
        _deletePresetButton.Click += (_, _) => DeleteSelectedCustomPreset();

        var importBtn = CreateFlatButton("Import...", new Point(214, 82), new Size(86, 26), BgInput);
        importBtn.Click += (_, _) => ImportPresets();

        var exportBtn = CreateFlatButton("Export...", new Point(308, 82), new Size(86, 26), BgInput);
        exportBtn.Click += (_, _) => ExportPresets();

        presetsCard.Controls.AddRange([
            presetsHeader, _presetCombo, _presetDescriptionLabel,
            savePresetBtn, _deletePresetButton, importBtn, exportBtn
        ]);

        // Adjustments Card
        var slidersCard = CreateCardPanel(new Point(16, 198), new Size(408, 300));

        var slidersHeader = new Label
        {
            Text = "DISPLAY ADJUSTMENTS  (double-click a label to reset)",
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
            ForeColor = TextSecondary,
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
        var optionsCard = CreateCardPanel(new Point(16, 508), new Size(408, 60));

        _startWithWindowsCheck = new CheckBox
        {
            Text = "Start with Windows",
            Location = new Point(14, 10),
            AutoSize = true,
            ForeColor = TextPrimary,
            Cursor = Cursors.Hand
        };
        _startWithWindowsCheck.CheckedChanged += OnStartWithWindowsChanged;

        _startMinimizedCheck = new CheckBox
        {
            Text = "Start minimized to tray",
            Location = new Point(206, 10),
            AutoSize = true,
            ForeColor = TextPrimary,
            Cursor = Cursors.Hand
        };
        _startMinimizedCheck.CheckedChanged += OnStartMinimizedChanged;

        var resetAllBtn = CreateFlatButton("Reset Neutral", new Point(14, 32), new Size(116, 22), BgInput);
        resetAllBtn.Font = new Font("Segoe UI", 8.2f, FontStyle.Regular);
        resetAllBtn.Click += (_, _) => ResetAllToNeutral();

        var hideBtn = CreateFlatButton("Hide to Tray", new Point(216, 32), new Size(96, 22), BgInput);
        hideBtn.Font = new Font("Segoe UI", 8.2f, FontStyle.Regular);
        hideBtn.Click += (_, _) => HideToTray();

        var exitBtn = CreateFlatButton("Exit", new Point(320, 32), new Size(74, 22), DangerRed);
        exitBtn.Font = new Font("Segoe UI", 8.2f, FontStyle.Regular);
        exitBtn.Click += (_, _) => ExitApplication();

        optionsCard.Controls.AddRange([
            _startWithWindowsCheck, _startMinimizedCheck,
            resetAllBtn, hideBtn, exitBtn
        ]);

        // Status bar label
        _statusLabel = new Label
        {
            Text = "Initializing...",
            Font = new Font("Segoe UI", 8.2f, FontStyle.Regular),
            ForeColor = TextSecondary,
            Location = new Point(18, 580),
            Size = new Size(404, 32),
            AutoEllipsis = true
        };

        Controls.AddRange([titleLabel, subtitleLabel, _toggleEffectButton, presetsCard, slidersCard, optionsCard, _statusLabel]);

        // System Tray Menu & Icon
        _trayMenu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new DarkMenuColorTable()),
            ForeColor = TextPrimary,
            BackColor = BgCard,
            ShowImageMargin = true
        };

        var openItem = new ToolStripMenuItem("Open LumaTray")
        {
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = TextPrimary
        };
        openItem.Click += (_, _) => ShowFromTray();

        _trayPresetsMenu = new ToolStripMenuItem("Presets") { ForeColor = TextPrimary };

        _trayToggleEffectItem = new ToolStripMenuItem("Effect Enabled")
        {
            CheckOnClick = false,
            ForeColor = TextPrimary
        };
        _trayToggleEffectItem.Click += (_, _) => ToggleEffectEnabled();

        var trayResetItem = new ToolStripMenuItem("Reset to Neutral") { ForeColor = TextPrimary };
        trayResetItem.Click += (_, _) => ResetAllToNeutral();

        _trayStartWindowsItem = new ToolStripMenuItem("Start with Windows") { ForeColor = TextPrimary };
        _trayStartWindowsItem.Click += (_, _) =>
        {
            _startWithWindowsCheck.Checked = !_startWithWindowsCheck.Checked;
        };

        _trayStartMinimizedItem = new ToolStripMenuItem("Start Minimized") { ForeColor = TextPrimary };
        _trayStartMinimizedItem.Click += (_, _) =>
        {
            _startMinimizedCheck.Checked = !_startMinimizedCheck.Checked;
        };

        var trayExitItem = new ToolStripMenuItem("Exit") { ForeColor = TextPrimary };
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
                if (Visible)
                {
                    HideToTray();
                }
                else
                {
                    ShowFromTray();
                }
            }
        };

        // Load saved state into UI and apply to display
        _suppressUiEvents = true;
        _startWithWindowsCheck.Checked = StartupService.IsStartWithWindowsEnabled();
        _startMinimizedCheck.Checked = _config.StartMinimized;
        RefreshPresetLists(_config.ActivePresetName);
        LoadSettingsIntoSliders(_config.CurrentSettings);
        UpdateToggleVisuals();
        _suppressUiEvents = false;

        PositionNearTray();
        ApplyCurrentSettings();

        SystemEvents.SessionEnding += OnSessionEnding;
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
            ShowFromTray();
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

        SystemEvents.SessionEnding -= OnSessionEnding;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _displayService.Dispose();
        _appIcon.Dispose();
        base.OnFormClosing(e);
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        _storageService.SaveConfig(_config);
        _displayService.ResetToSystemDefaults();
    }

    private void ShowFromTray()
    {
        _allowVisible = true;
        ShowInTaskbar = true;
        PositionNearTray();
        Show();
        WindowState = FormWindowState.Normal;
        BringToFront();
        Activate();
    }

    private void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
    }

    private void PositionNearTray()
    {
        Rectangle workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        int x = Math.Max(workArea.Left + 12, workArea.Right - Width - 14);
        int y = Math.Max(workArea.Top + 12, workArea.Bottom - Height - 14);
        Location = new Point(x, y);
    }

    private void ExitApplication()
    {
        _isExiting = true;
        _storageService.SaveConfig(_config);
        Close();
    }

    private IEnumerable<ColorPreset> GetAllPresets() => _builtInPresets.Concat(_customPresets);

    private void RefreshPresetLists(string? selectName)
    {
        bool prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;

        _presetCombo.Items.Clear();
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
        var item = new ToolStripMenuItem(label)
        {
            Tag = preset.Name,
            ForeColor = TextPrimary
        };
        item.Click += (_, _) => SelectPresetByName(preset.Name);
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
        _storageService.SaveConfig(_config);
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
            _deletePresetButton.BackColor = selected.Preset.IsBuiltIn ? AccentMuted : DangerRed;
        }
        else
        {
            _presetDescriptionLabel.Text = "Custom unsaved adjustment — click 'Save As...' to store it.";
            _deletePresetButton.Enabled = false;
            _deletePresetButton.BackColor = AccentMuted;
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

        _storageService.SaveCustomPresets(_customPresets);
        _config.ActivePresetName = name;
        _storageService.SaveConfig(_config);
        RefreshPresetLists(name);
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

        _customPresets.RemoveAll(p => string.Equals(p.Name, selected.Preset.Name, StringComparison.OrdinalIgnoreCase));
        _storageService.SaveCustomPresets(_customPresets);
        _config.ActivePresetName = null;
        _storageService.SaveConfig(_config);
        RefreshPresetLists(null);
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

            int addedOrUpdated = 0;
            string? lastImportedName = null;

            foreach (ColorPreset preset in imported)
            {
                string targetName = preset.Name;
                if (_builtInPresets.Any(b => string.Equals(b.Name, targetName, StringComparison.OrdinalIgnoreCase)))
                {
                    targetName = $"{targetName} (Imported)";
                }

                ColorPreset? existing = _customPresets.FirstOrDefault(
                    c => string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase));

                if (existing is not null)
                {
                    existing.Description = preset.Description;
                    existing.Settings = preset.Settings.Clamped();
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

            _storageService.SaveCustomPresets(_customPresets);
            RefreshPresetLists(_config.ActivePresetName);

            if (addedOrUpdated == 1 && lastImportedName is not null)
            {
                SelectPresetByName(lastImportedName);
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
        string cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "lumatray-preset" : cleaned.ToLowerInvariant().Replace(' ', '-');
    }

    private void ToggleEffectEnabled()
    {
        _config.EffectEnabled = !_config.EffectEnabled;
        UpdateToggleVisuals();
        ApplyCurrentSettings();
        _storageService.SaveConfig(_config);
    }

    private void UpdateToggleVisuals()
    {
        _toggleEffectButton.Text = _config.EffectEnabled ? "Effect: ON" : "Effect: OFF";
        _toggleEffectButton.BackColor = _config.EffectEnabled ? AccentGreen : AccentMuted;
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
        _storageService.SaveConfig(_config);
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

        bool ok = StartupService.SetStartWithWindows(_startWithWindowsCheck.Checked, _startMinimizedCheck.Checked);
        if (!ok)
        {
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
        _storageService.SaveConfig(_config);

        if (_startWithWindowsCheck.Checked)
        {
            StartupService.SetStartWithWindows(true, _config.StartMinimized);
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
            ForeColor = TextPrimary,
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
            BackColor = BgCard
        };
        slider.ValueChanged += OnSliderValueChanged;

        var valueLabel = new Label
        {
            Text = string.Empty,
            Location = new Point(334, y + 6),
            Size = new Size(60, 22),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = AccentBlue,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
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
        BackColor = BgCard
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
            ForeColor = TextPrimary,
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

    private sealed class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => Color.FromArgb(56, 62, 76);
        public override Color MenuItemBorder => Color.FromArgb(64, 142, 255);
        public override Color MenuItemSelected => Color.FromArgb(46, 52, 66);
        public override Color MenuStripGradientBegin => BgCard;
        public override Color MenuStripGradientEnd => BgCard;
        public override Color ToolStripDropDownBackground => BgCard;
        public override Color ImageMarginGradientBegin => BgCard;
        public override Color ImageMarginGradientMiddle => BgCard;
        public override Color ImageMarginGradientEnd => BgCard;
        public override Color SeparatorDark => Color.FromArgb(54, 60, 74);
        public override Color SeparatorLight => Color.FromArgb(54, 60, 74);
        public override Color CheckBackground => Color.FromArgb(52, 92, 168);
        public override Color CheckSelectedBackground => Color.FromArgb(64, 142, 255);
    }
}
