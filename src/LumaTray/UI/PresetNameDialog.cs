using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LumaTray.Services;

namespace LumaTray.UI;

public sealed class PresetNameDialog : Form
{
    private readonly Font _dialogFont;
    private readonly TextBox _nameBox;
    private readonly TextBox _descriptionBox;

    public string PresetName => _nameBox.Text.Trim();
    public string PresetDescription => _descriptionBox.Text.Trim();

    public PresetNameDialog(string initialName = "", string initialDescription = "")
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Save Custom Preset";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = ThemeColors.BgWindow;
        ForeColor = ThemeColors.TextPrimary;
        _dialogFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        Font = _dialogFont;
        ClientSize = new Size(360, 184);

        var nameLabel = new Label
        {
            Text = "Preset Name",
            Location = new Point(16, 14),
            AutoSize = true,
            ForeColor = ThemeColors.TextLabel
        };

        _nameBox = new TextBox
        {
            Text = initialName,
            Location = new Point(16, 36),
            Size = new Size(328, 26),
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            MaxLength = StorageService.MaxPresetNameLength
        };

        var descLabel = new Label
        {
            Text = "Description (optional)",
            Location = new Point(16, 74),
            AutoSize = true,
            ForeColor = ThemeColors.TextLabel
        };

        _descriptionBox = new TextBox
        {
            Text = initialDescription,
            Location = new Point(16, 96),
            Size = new Size(328, 26),
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            MaxLength = StorageService.MaxPresetDescriptionLength
        };

        var saveButton = new Button
        {
            Text = "Save",
            DialogResult = DialogResult.OK,
            Location = new Point(182, 138),
            Size = new Size(76, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = ThemeColors.AccentBlue,
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        saveButton.FlatAppearance.BorderSize = 0;

        var cancelButton = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(268, 138),
            Size = new Size(76, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        cancelButton.FlatAppearance.BorderSize = 0;

        saveButton.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_nameBox.Text))
            {
                MessageBox.Show(
                    this,
                    "Please enter a preset name.",
                    "LumaTray",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                DialogResult = DialogResult.None;
                _nameBox.Focus();
            }
        };

        AcceptButton = saveButton;
        CancelButton = cancelButton;

        Controls.AddRange([nameLabel, _nameBox, descLabel, _descriptionBox, saveButton, cancelButton]);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, Marshal.SizeOf<int>());
        int round = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, Marshal.SizeOf<int>());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dialogFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
