using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace LumaTray.UI;

/// <summary>
/// Manages a single labeled slider row with double-click-name-to-reset and click-value-to-type inline editing.
/// All numeric formatting uses CultureInfo.InvariantCulture so decimal points always render as '.'.
/// </summary>
internal sealed class SliderRow
{
    private readonly Control _parent;
    private readonly Func<int, string> _formatter;
    private readonly Func<string, int?> _parser;
    private readonly Action _onReset;
    private readonly ToolTip? _toolTip;
    private readonly string _labelText;
    private TextBox? _inlineEditor;
    private bool _committing;

    public Label NameLabel { get; }
    public TrackBar Slider { get; }
    public Label ValueLabel { get; }

    public int Value
    {
        get => Slider.Value;
        set
        {
            int clamped = Math.Clamp(value, Slider.Minimum, Slider.Maximum);
            if (Slider.Value != clamped)
            {
                Slider.Value = clamped;
            }
            RefreshValueText();
        }
    }

    public SliderRow(
        Control parent,
        string labelText,
        int y,
        int min,
        int max,
        int defaultValue,
        int tickFrequency,
        Font boldFont,
        Func<int, string> formatter,
        Func<string, int?> parser,
        Action onReset,
        EventHandler onValueChanged,
        int sliderWidth = 228,
        int labelWidth = 88,
        int valueWidth = 62,
        ToolTip? toolTip = null)
    {
        _parent = parent;
        _labelText = labelText;
        _formatter = formatter;
        _parser = parser;
        _onReset = onReset;
        _toolTip = toolTip;

        int sliderX = 14 + labelWidth;
        int valueX = sliderX + sliderWidth + 2;

        NameLabel = new Label
        {
            Text = labelText,
            Location = new Point(14, y + 6),
            Size = new Size(labelWidth, 22),
            ForeColor = ThemeColors.TextPrimary,
            Cursor = Cursors.Hand
        };

        Slider = new TrackBar
        {
            Location = new Point(sliderX, y),
            Size = new Size(sliderWidth, 36),
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(defaultValue, min, max),
            TickFrequency = tickFrequency,
            TickStyle = TickStyle.None,
            BackColor = ThemeColors.BgCard
        };

        NameLabel.DoubleClick += (_, _) =>
        {
            if (Slider.Enabled)
            {
                _onReset();
            }
        };
        Slider.ValueChanged += (s, e) =>
        {
            RefreshValueText();
            onValueChanged(s, e);
        };

        ValueLabel = new Label
        {
            Text = string.Empty,
            Location = new Point(valueX, y + 6),
            Size = new Size(valueWidth, 22),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = ThemeColors.AccentBlue,
            Font = boldFont,
            Cursor = Cursors.IBeam
        };
        ValueLabel.Click += (_, _) => BeginInlineEdit();

        if (toolTip is not null)
        {
            toolTip.SetToolTip(NameLabel, $"Double-click to reset {labelText}");
            toolTip.SetToolTip(ValueLabel, $"Click to type an exact {labelText} value");
        }

        parent.Controls.AddRange([NameLabel, Slider, ValueLabel]);
        RefreshValueText();
    }

    public void SetEnabled(bool enabled, string? disabledReason = null)
    {
        if (!enabled)
        {
            CancelInlineEdit();
        }

        Slider.Enabled = enabled;
        NameLabel.ForeColor = enabled ? ThemeColors.TextPrimary : ThemeColors.TextSecondary;
        NameLabel.Cursor = enabled ? Cursors.Hand : Cursors.Default;
        ValueLabel.Cursor = enabled ? Cursors.IBeam : Cursors.Default;

        if (_toolTip is not null)
        {
            if (enabled)
            {
                _toolTip.SetToolTip(NameLabel, $"Double-click to reset {_labelText}");
                _toolTip.SetToolTip(ValueLabel, $"Click to type an exact {_labelText} value");
                _toolTip.SetToolTip(Slider, string.Empty);
            }
            else if (!string.IsNullOrWhiteSpace(disabledReason))
            {
                _toolTip.SetToolTip(NameLabel, disabledReason);
                _toolTip.SetToolTip(ValueLabel, disabledReason);
                _toolTip.SetToolTip(Slider, disabledReason);
            }
        }
    }

    public void RefreshValueText()
    {
        if (ValueLabel.IsDisposed)
        {
            return;
        }

        string text = _formatter(Slider.Value);
        if (ValueLabel.Text != text)
        {
            ValueLabel.Text = text;
        }
    }

    public void CancelInlineEdit()
    {
        CommitInlineEdit(apply: false);
    }

    public void BeginInlineEdit()
    {
        if (!Slider.Enabled || _inlineEditor is not null || _parent.IsDisposed)
        {
            return;
        }

        var box = new TextBox
        {
            Location = new Point(ValueLabel.Left - 2, ValueLabel.Top - 1),
            Size = new Size(ValueLabel.Width + 4, ValueLabel.Height + 2),
            Text = StripUnitsForEdit(_formatter(Slider.Value)),
            TextAlign = HorizontalAlignment.Right,
            BackColor = ThemeColors.BgInput,
            ForeColor = ThemeColors.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Font = ValueLabel.Font
        };

        _inlineEditor = box;
        _parent.Controls.Add(box);
        box.BringToFront();
        ValueLabel.Visible = false;
        box.Focus();
        box.SelectAll();

        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                CommitInlineEdit(apply: true);
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                CommitInlineEdit(apply: false);
            }
        };

        box.LostFocus += (_, _) => CommitInlineEdit(apply: true);
    }

    private void CommitInlineEdit(bool apply)
    {
        if (_committing || _inlineEditor is null)
        {
            return;
        }

        _committing = true;
        TextBox box = _inlineEditor;
        _inlineEditor = null;

        try
        {
            string rawText = box.IsDisposed ? string.Empty : box.Text.Trim();
            if (!_parent.IsDisposed)
            {
                _parent.Controls.Remove(box);
            }
            if (!box.IsDisposed)
            {
                box.Dispose();
            }
            if (!ValueLabel.IsDisposed)
            {
                ValueLabel.Visible = true;
            }

            if (apply && !Slider.IsDisposed && !string.IsNullOrWhiteSpace(rawText))
            {
                int? parsed = _parser(rawText);
                if (parsed.HasValue)
                {
                    int clamped = Math.Clamp(parsed.Value, Slider.Minimum, Slider.Maximum);
                    if (Slider.Value != clamped)
                    {
                        Slider.Value = clamped;
                    }
                    else
                    {
                        RefreshValueText();
                    }
                }
            }
        }
        finally
        {
            _committing = false;
        }
    }

    private static string StripUnitsForEdit(string formatted) =>
        formatted.Replace("%", string.Empty)
                 .Replace("°", string.Empty)
                 .Replace("K", string.Empty)
                 .Replace("k", string.Empty)
                 .Trim();

    public static int? ParseIntegerInput(string raw)
    {
        string cleaned = StripUnitsForEdit(raw).Replace(',', '.');
        if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
        {
            return (int)Math.Round(d);
        }
        return null;
    }

    public static int? ParseGammaScaledInput(string raw)
    {
        string cleaned = StripUnitsForEdit(raw).Replace(',', '.').Replace('/', '.');
        if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
        {
            // Allow typing either 1.20 or 120 (threshold at 50 matches MinGamma * 100)
            if (d >= 50.0)
            {
                return (int)Math.Round(d);
            }
            return (int)Math.Round(d * 100.0);
        }
        return null;
    }

    public static string FormatSignedPercent(int v) =>
        v > 0
            ? $"+{v.ToString(CultureInfo.InvariantCulture)}%"
            : $"{v.ToString(CultureInfo.InvariantCulture)}%";

    public static string FormatPercent(int v) =>
        $"{v.ToString(CultureInfo.InvariantCulture)}%";

    public static string FormatSignedDegrees(int v) =>
        v > 0
            ? $"+{v.ToString(CultureInfo.InvariantCulture)}°"
            : $"{v.ToString(CultureInfo.InvariantCulture)}°";

    public static string FormatSignedInt(int v) =>
        v > 0
            ? $"+{v.ToString(CultureInfo.InvariantCulture)}"
            : v.ToString(CultureInfo.InvariantCulture);

    public static string FormatGamma(int scaledValue) =>
        (scaledValue / 100.0).ToString("0.00", CultureInfo.InvariantCulture);

    public static string FormatKelvin(int k) =>
        $"{k.ToString(CultureInfo.InvariantCulture)}K";
}
