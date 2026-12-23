using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LumaTray.Models;
using LumaTray.Services;

namespace LumaTray.UI;

public sealed class HotkeyCaptureDialog : Form
{
    private readonly Font _dialogFont;
    private readonly CheckBox _ctrlCheck;
    private readonly CheckBox _altCheck;
    private readonly CheckBox _shiftCheck;
    private readonly CheckBox _winCheck;
    private readonly TextBox _keyBox;
    private readonly Func<HotkeyBinding, string?>? _conflictChecker;
    private Keys _capturedKey;

    public HotkeyBinding ResultBinding => new()
    {
        Control = _ctrlCheck.Checked,
        Alt = _altCheck.Checked,
        Shift = _shiftCheck.Checked,
        Win = _winCheck.Checked,
        Key = _capturedKey & Keys.KeyCode
    };

    public HotkeyCaptureDialog(
        string actionLabel,
        HotkeyBinding current,
        Func<HotkeyBinding, string?>? conflictChecker = null)
    {
        _conflictChecker = conflictChecker;

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = $"Edit Hotkey — {actionLabel}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = ThemeColors.BgWindow;
        ForeColor = ThemeColors.TextPrimary;
        _dialogFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        Font = _dialogFont;
        ClientSize = new Size(340, 178);

        _capturedKey = current.Key & Keys.KeyCode;

        var modLabel = new Label
        {
            Text = "Modifiers",
            Location = new Point(16, 14),
            AutoSize = true,
            ForeColor = ThemeColors.TextLabel
        };

        _ctrlCheck = new CheckBox { Text = "Ctrl", Checked = current.Control, Location = new Point(16, 38), AutoSize = true, ForeColor = ThemeColors.TextPrimary };
        _altCheck = new CheckBox { Text = "Alt", Checked = current.Alt, Location = new Point(82, 38), AutoSize = true, ForeColor = ThemeColors.TextPrimary };
        _shiftCheck = new CheckBox { Text = "Shift", Checked = current.Shift, Location = new Point(144, 38), AutoSize = true, ForeColor = ThemeColors.TextPrimary };
        _winCheck = new CheckBox { Text = "Win", Checked = current.Win, Location = new Point(216, 38), AutoSize = true, ForeColor = ThemeColors.TextPrimary };

        var keyLabel = new Label
        {
            Text = "Key (click box and press desired key or combo)",
            Location = new Point(16, 72),
            AutoSize = true,
            ForeColor = ThemeColors.TextLabel
        };

        _keyBox = new TextBox
        {
            Text = _capturedKey == Keys.None ? "(None)" : _capturedKey.ToString(),
            Location = new Point(16, 94),
            Size = new Size(218, 26),
            ReadOnly = true,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        var clearBtn = new Button
        {
            Text = "Disable",
            Location = new Point(242, 93),
            Size = new Size(82, 27),
            FlatStyle = FlatStyle.Flat,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        clearBtn.FlatAppearance.BorderSize = 0;
        clearBtn.Click += (_, _) =>
        {
            _capturedKey = Keys.None;
            _keyBox.Text = "(None)";
        };

        var saveBtn = new Button
        {
            Text = "Save",
            DialogResult = DialogResult.OK,
            Location = new Point(162, 134),
            Size = new Size(76, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = ThemeColors.AccentBlue,
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        saveBtn.FlatAppearance.BorderSize = 0;
        saveBtn.Click += (_, _) =>
        {
            HotkeyBinding candidate = ResultBinding;
            if (candidate.Key != Keys.None && !candidate.IsValid)
            {
                MessageBox.Show(this, "Global hotkeys require at least one modifier (Ctrl, Alt, Shift, or Win).", "LumaTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.None;
                return;
            }

            if (candidate.IsValid && _conflictChecker is not null)
            {
                string? conflict = _conflictChecker(candidate);
                if (!string.IsNullOrWhiteSpace(conflict))
                {
                    MessageBox.Show(this, $"This shortcut is already assigned to \"{conflict}\". Please choose a different combination.", "Duplicate Hotkey", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.None;
                }
            }
        };

        var cancelBtn = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(248, 134),
            Size = new Size(76, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        cancelBtn.FlatAppearance.BorderSize = 0;

        AcceptButton = saveBtn;
        CancelButton = cancelBtn;

        Controls.AddRange([modLabel, _ctrlCheck, _altCheck, _shiftCheck, _winCheck, keyLabel, _keyBox, clearBtn, saveBtn, cancelBtn]);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_keyBox.Focused)
        {
            Keys keyCode = keyData & Keys.KeyCode;
            if (keyCode is Keys.ControlKey or Keys.Menu or Keys.ShiftKey or Keys.LWin or Keys.RWin)
            {
                return true;
            }

            // Allow Escape without modifiers to clear focus / let user press Cancel
            if (keyCode == Keys.Escape && (keyData & Keys.Modifiers) == Keys.None)
            {
                return base.ProcessCmdKey(ref msg, keyData);
            }

            // Sync modifier checkboxes automatically when user presses a combo in the box
            if ((keyData & Keys.Modifiers) != Keys.None)
            {
                _ctrlCheck.Checked = (keyData & Keys.Control) != 0;
                _altCheck.Checked = (keyData & Keys.Alt) != 0;
                _shiftCheck.Checked = (keyData & Keys.Shift) != 0;
            }

            _capturedKey = keyCode;
            _keyBox.Text = keyCode.ToString();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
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
