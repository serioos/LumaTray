using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using LumaTray.Models;
using LumaTray.Services;

namespace LumaTray.UI;

public sealed class AppRuleDialog : Form
{
    private readonly Font _dialogFont;
    private readonly ComboBox _processCombo;
    private readonly ComboBox _actionCombo;
    private readonly ComboBox _presetCombo;

    public AppProfileRule ResultRule => new()
    {
        ProcessName = Path.GetFileName(_processCombo.Text.Trim()),
        Action = _actionCombo.SelectedIndex == 1 ? AppProfileAction.BypassEffect : AppProfileAction.ApplyPreset,
        PresetName = _actionCombo.SelectedIndex == 1 ? null : _presetCombo.SelectedItem?.ToString(),
        Enabled = true
    };

    public AppRuleDialog(IEnumerable<string> presetNames)
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Add Per-App Auto-Profile Rule";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = ThemeColors.BgWindow;
        ForeColor = ThemeColors.TextPrimary;
        _dialogFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        Font = _dialogFont;
        ClientSize = new Size(390, 238);

        var procLabel = new Label
        {
            Text = "Application Executable (.exe) — pick running app or type/browse",
            Location = new Point(16, 14),
            AutoSize = true,
            ForeColor = ThemeColors.TextLabel
        };

        _processCombo = new ComboBox
        {
            Location = new Point(16, 36),
            Size = new Size(276, 26),
            DropDownStyle = ComboBoxStyle.DropDown,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };

        var browseBtn = new Button
        {
            Text = "Browse...",
            Location = new Point(298, 35),
            Size = new Size(76, 27),
            FlatStyle = FlatStyle.Flat,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        browseBtn.FlatAppearance.BorderSize = 0;
        browseBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Select Application Executable",
                Filter = "Applications (*.exe)|*.exe|All Files (*.*)|*.*",
                CheckFileExists = true
            };
            if (ofd.ShowDialog(this) == DialogResult.OK)
            {
                _processCombo.Text = Path.GetFileName(ofd.FileName);
            }
        };

        var actionLabel = new Label
        {
            Text = "Action When Focused",
            Location = new Point(16, 74),
            AutoSize = true,
            ForeColor = ThemeColors.TextLabel
        };

        _actionCombo = new ComboBox
        {
            Location = new Point(16, 96),
            Size = new Size(358, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        _actionCombo.Items.AddRange(["Apply Preset", "Bypass Effect (OFF)"]);
        _actionCombo.SelectedIndex = 0;

        var presetLabel = new Label
        {
            Text = "Target Preset",
            Location = new Point(16, 134),
            AutoSize = true,
            ForeColor = ThemeColors.TextLabel
        };

        _presetCombo = new ComboBox
        {
            Location = new Point(16, 156),
            Size = new Size(358, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        foreach (string name in presetNames)
        {
            _presetCombo.Items.Add(name);
        }
        if (_presetCombo.Items.Count > 0)
        {
            _presetCombo.SelectedIndex = 0;
        }

        _actionCombo.SelectedIndexChanged += (_, _) =>
        {
            _presetCombo.Enabled = _actionCombo.SelectedIndex == 0;
        };

        var addBtn = new Button
        {
            Text = "Add Rule",
            DialogResult = DialogResult.OK,
            Location = new Point(212, 194),
            Size = new Size(78, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = ThemeColors.AccentBlue,
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        addBtn.FlatAppearance.BorderSize = 0;
        addBtn.Click += (_, _) =>
        {
            string exe = Path.GetFileName(_processCombo.Text.Trim());
            if (string.IsNullOrWhiteSpace(exe))
            {
                MessageBox.Show(this, "Please enter or select an executable name (e.g. Photoshop.exe).", "LumaTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.None;
                _processCombo.Focus();
                return;
            }
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                _processCombo.Text = exe + ".exe";
            }
        };

        var cancelBtn = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(298, 194),
            Size = new Size(76, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };
        cancelBtn.FlatAppearance.BorderSize = 0;

        AcceptButton = addBtn;
        CancelButton = cancelBtn;

        Controls.AddRange([procLabel, _processCombo, browseBtn, actionLabel, _actionCombo, presetLabel, _presetCombo, addBtn, cancelBtn]);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Task.Run(GetRunningWindowedExecutables)
            .ContinueWith(t =>
            {
                if (t.IsFaulted || IsDisposed || Disposing || !IsHandleCreated) return;
                List<string> exes = t.Result;
                try
                {
                    BeginInvoke(() =>
                    {
                        if (IsDisposed || Disposing) return;
                        _processCombo.BeginUpdate();
                        try
                        {
                            _processCombo.Items.Clear();
                            foreach (string exe in exes)
                            {
                                _processCombo.Items.Add(exe);
                            }
                        }
                        finally
                        {
                            _processCombo.EndUpdate();
                        }
                    });
                }
                catch
                {
                    // Ignore if dialog closed before completion
                }
            });
    }

    private static List<string> GetRunningWindowedExecutables()
    {
        var seenPids = new HashSet<uint>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        uint currentPid = (uint)Environment.ProcessId;

        try
        {
            NativeMethods.EnumWindowsProc callback = (IntPtr hwnd, IntPtr lParam) =>
            {
                if (NativeMethods.IsWindowVisible(hwnd))
                {
                    NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                    if (pid != 0 && pid != currentPid && seenPids.Add(pid))
                    {
                        string? exe = ForegroundAppService.GetProcessExeNameByPid(pid);
                        if (!string.IsNullOrWhiteSpace(exe))
                        {
                            names.Add(exe);
                        }
                    }
                }
                return true;
            };

            NativeMethods.EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);
        }
        catch
        {
            // Ignore enumeration errors
        }

        return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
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
