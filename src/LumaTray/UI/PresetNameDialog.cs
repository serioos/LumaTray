using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LumaTray.Services;

namespace LumaTray.UI;

public sealed class PresetNameDialog : Form
{
    private readonly TextBox _nameBox;
    private readonly TextBox _descriptionBox;

    public string PresetName => _nameBox.Text.Trim();
    public string PresetDescription => _descriptionBox.Text.Trim();

    public PresetNameDialog(string initialName = "", string initialDescription = "")
    {
        Text = "Save Custom Preset";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(360, 178);
        BackColor = Color.FromArgb(24, 26, 32);
        ForeColor = Color.FromArgb(238, 241, 248);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

        var nameLabel = new Label
        {
            Text = "Preset Name",
            Location = new Point(16, 14),
            AutoSize = true,
            ForeColor = Color.FromArgb(196, 203, 218)
        };

        _nameBox = new TextBox
        {
            Text = initialName,
            Location = new Point(16, 36),
            Size = new Size(328, 26),
            BackColor = Color.FromArgb(35, 39, 48),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            MaxLength = 48
        };

        var descLabel = new Label
        {
            Text = "Description (optional)",
            Location = new Point(16, 72),
            AutoSize = true,
            ForeColor = Color.FromArgb(196, 203, 218)
        };

        _descriptionBox = new TextBox
        {
            Text = initialDescription,
            Location = new Point(16, 94),
            Size = new Size(328, 26),
            BackColor = Color.FromArgb(35, 39, 48),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            MaxLength = 120
        };

        var saveButton = new Button
        {
            Text = "Save",
            DialogResult = DialogResult.OK,
            Location = new Point(182, 134),
            Size = new Size(76, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(56, 130, 246),
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        saveButton.FlatAppearance.BorderSize = 0;

        var cancelButton = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(268, 134),
            Size = new Size(76, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(46, 51, 62),
            ForeColor = Color.FromArgb(228, 232, 240),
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
}
