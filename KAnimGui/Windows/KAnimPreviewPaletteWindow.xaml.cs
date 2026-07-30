using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KAnimGui.Presentation.Preview;
using KAnimGui.Presentation.Theme;

namespace KAnimGui.Windows;

public partial class KAnimPreviewPaletteWindow : Window
{
    private Color paletteColor = Colors.White;
    private double hue;
    private double saturation = 1;
    private double value = 1;
    private bool suppressChanges;
    private bool updatingColorFields;
    private bool isDraggingColorField;
    private bool isDraggingHue;
    private PreviewColorAdjustmentScope currentScope = PreviewColorAdjustmentScope.Smart;
    private PreviewColorAdjustment lastUserAdjustment;

    public KAnimPreviewPaletteWindow()
    {
        InitializeComponent();
        WindowThemeAssist.ApplyNativeTitleBar(this, Properties.Default.Theme != AppTheme.Light);
        Loaded += (_, _) => UpdatePickerVisuals();
        Closed += (_, _) => Properties.Default.Save();
        lastUserAdjustment = LoadPersistedAdjustment();
        SetAdjustment(lastUserAdjustment, false);
    }

    public event Action<PreviewColorAdjustment>? AdjustmentChanged;

    /// <summary>
    /// Last values edited by the user. Selection-specific values shown by
    /// <see cref="SetAdjustment"/> do not overwrite this fallback profile.
    /// </summary>
    public PreviewColorAdjustment LastUserAdjustment => lastUserAdjustment;

    public void SetAdjustment(
        PreviewColorAdjustment adjustment,
        bool hasSelection = true,
        bool allowBuildScope = false,
        bool allowAnimationScope = false)
    {
        adjustment = adjustment.Normalize();
        suppressChanges = true;
        currentScope = adjustment.Scope;
        paletteColor = adjustment.Color;
        RgbToHsv(paletteColor, out hue, out saturation, out value);
        PaletteBlendModeComboBox.SelectedIndex = Math.Clamp((int)adjustment.BlendMode, 0, 10);
        PaletteOpacitySlider.Value = adjustment.Opacity;
        PaletteEnabledCheckBox.IsChecked = adjustment.Enabled;
        PaletteGlobalScopeItem.IsEnabled = true;
        PalettePreviewScopeItem.IsEnabled = true;
        PaletteBuildScopeItem.IsEnabled = hasSelection && allowBuildScope;
        PaletteAnimationFrameScopeItem.IsEnabled = hasSelection && allowAnimationScope;
        PaletteAnimationSequenceScopeItem.IsEnabled = hasSelection && allowAnimationScope;
        PaletteScopeComboBox.IsEnabled = true;
        PaletteScopeComboBox.SelectedIndex = ScopeToIndex(currentScope);
        PaletteOpacityText.Text = $"{adjustment.Opacity:P0}";
        UpdateColorFields();
        UpdateScopeDescription();
        suppressChanges = false;
    }

    private void ColorField_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        isDraggingColorField = true;
        ColorField.CaptureMouse();
        UpdateColorFieldFromPoint(e.GetPosition(ColorField));
        e.Handled = true;
    }

    private void ColorField_MouseMove(object sender, MouseEventArgs e)
    {
        if (isDraggingColorField)
        {
            UpdateColorFieldFromPoint(e.GetPosition(ColorField));
        }
    }

    private void ColorField_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        isDraggingColorField = false;
        ColorField.ReleaseMouseCapture();
    }

    private void HueBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        isDraggingHue = true;
        HueBar.CaptureMouse();
        UpdateHueFromPoint(e.GetPosition(HueBar));
        e.Handled = true;
    }

    private void HueBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (isDraggingHue)
        {
            UpdateHueFromPoint(e.GetPosition(HueBar));
        }
    }

    private void HueBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        isDraggingHue = false;
        HueBar.ReleaseMouseCapture();
    }

    private void CustomColorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressChanges || updatingColorFields)
        {
            return;
        }

        bool preferRgb = sender is TextBox textBox &&
            !ReferenceEquals(textBox, HexColorTextBox);
        if (!TryReadCustomColor(preferRgb, out Color color))
        {
            return;
        }

        paletteColor = color;
        RgbToHsv(paletteColor, out hue, out saturation, out value);
        UpdatePickerVisuals();
        PaletteEnabledCheckBox.IsChecked = true;
        ApplyPalette();
    }

    private void PaletteBlendModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyPalette();

    private void PaletteOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (PaletteOpacityText is not null)
        {
            PaletteOpacityText.Text = $"{PaletteOpacitySlider.Value:P0}";
        }

        ApplyPalette();
    }

    private void PaletteEnabledCheckBox_Changed(object sender, RoutedEventArgs e) => ApplyPalette();

    private void PaletteScopeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressChanges || PaletteScopeComboBox.SelectedItem is not ComboBoxItem { Tag: string tag })
        {
            return;
        }

        if (Enum.TryParse(tag, out PreviewColorAdjustmentScope scope))
        {
            currentScope = scope;
            UpdateScopeDescription();
            ApplyPalette();
        }
    }

    private void PaletteResetButton_Click(object sender, RoutedEventArgs e)
    {
        suppressChanges = true;
        paletteColor = Colors.White;
        PaletteBlendModeComboBox.SelectedIndex = 0;
        PaletteOpacitySlider.Value = 1;
        PaletteEnabledCheckBox.IsChecked = false;
        currentScope = PreviewColorAdjustmentScope.Smart;
        PaletteScopeComboBox.SelectedIndex = ScopeToIndex(currentScope);
        suppressChanges = false;
        UpdateColorFields();
        UpdateScopeDescription();
        ApplyPalette();
    }

    private void DoneButton_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateScopeDescription()
    {
        if (ScopeDescriptionText is null)
        {
            return;
        }

        ScopeDescriptionText.Text = currentScope switch
        {
            PreviewColorAdjustmentScope.Global => "应用到当前预览中的全部元素。",
            PreviewColorAdjustmentScope.BuildFrame => "应用到当前 Build 资源的所有引用。",
            PreviewColorAdjustmentScope.AnimationFrame => "只调整当前动画帧中的所选元素。",
            PreviewColorAdjustmentScope.AnimationSequence => "应用到当前动画序列中的对应元素。",
            _ => "根据当前选择，自动使用最合适的应用范围。"
        };
    }

    private void ApplyPalette()
    {
        if (PaletteOpacityText is not null && PaletteOpacitySlider is not null)
        {
            PaletteOpacityText.Text = $"{PaletteOpacitySlider.Value:P0}";
        }

        if (suppressChanges ||
            PaletteBlendModeComboBox is null ||
            PaletteOpacitySlider is null ||
            PaletteEnabledCheckBox is null)
        {
            return;
        }

        PreviewColorAdjustment adjustment = new(
            PaletteEnabledCheckBox.IsChecked == true,
            paletteColor,
            PaletteOpacitySlider.Value,
            (PreviewBlendMode)Math.Clamp(PaletteBlendModeComboBox.SelectedIndex, 0, 10),
            currentScope == PreviewColorAdjustmentScope.Global
                ? PreviewColorAdjustmentTarget.AllElements
                : PreviewColorAdjustmentTarget.SelectedElements,
            currentScope);
        lastUserAdjustment = adjustment.Normalize();
        PersistAdjustment(lastUserAdjustment);
        AdjustmentChanged?.Invoke(lastUserAdjustment);
    }

    private static PreviewColorAdjustment LoadPersistedAdjustment()
    {
        Color color = TryParseHexColor(Properties.Default.PreviewPaletteColor, out Color parsed)
            ? parsed
            : Colors.White;
        PreviewBlendMode blendMode = Enum.IsDefined(typeof(PreviewBlendMode), Properties.Default.PreviewPaletteBlendMode)
            ? (PreviewBlendMode)Properties.Default.PreviewPaletteBlendMode
            : PreviewBlendMode.Normal;
        PreviewColorAdjustmentScope scope = Enum.IsDefined(
                typeof(PreviewColorAdjustmentScope),
                Properties.Default.PreviewPaletteScope)
            ? (PreviewColorAdjustmentScope)Properties.Default.PreviewPaletteScope
            : PreviewColorAdjustmentScope.Smart;
        return new PreviewColorAdjustment(
            Properties.Default.PreviewPaletteEnabled,
            color,
            double.IsFinite(Properties.Default.PreviewPaletteOpacity)
                ? Properties.Default.PreviewPaletteOpacity
                : 1,
            blendMode,
            scope is PreviewColorAdjustmentScope.Global
                ? PreviewColorAdjustmentTarget.AllElements
                : PreviewColorAdjustmentTarget.SelectedElements,
            scope).Normalize();
    }

    private static void PersistAdjustment(PreviewColorAdjustment adjustment)
    {
        Properties.Default.PreviewPaletteColor = adjustment.Color.A == 255
            ? $"#{adjustment.Color.R:X2}{adjustment.Color.G:X2}{adjustment.Color.B:X2}"
            : $"#{adjustment.Color.A:X2}{adjustment.Color.R:X2}{adjustment.Color.G:X2}{adjustment.Color.B:X2}";
        Properties.Default.PreviewPaletteOpacity = adjustment.Opacity;
        Properties.Default.PreviewPaletteBlendMode = (int)adjustment.BlendMode;
        Properties.Default.PreviewPaletteEnabled = adjustment.Enabled;
        Properties.Default.PreviewPaletteScope = (int)adjustment.Scope;
    }

    private static int ScopeToIndex(PreviewColorAdjustmentScope scope) => scope switch
    {
        PreviewColorAdjustmentScope.Global => 1,
        PreviewColorAdjustmentScope.BuildFrame => 2,
        PreviewColorAdjustmentScope.AnimationFrame => 3,
        PreviewColorAdjustmentScope.AnimationSequence => 4,
        _ => 0
    };

    private void UpdateColorFields()
    {
        updatingColorFields = true;
        try
        {
            if (CustomColorPreview is not null)
            {
                CustomColorPreview.Background = new SolidColorBrush(paletteColor);
            }

            UpdatePickerVisuals();

            if (HexColorTextBox is not null)
            {
                HexColorTextBox.Text = paletteColor.A == 255
                    ? $"#{paletteColor.R:X2}{paletteColor.G:X2}{paletteColor.B:X2}"
                    : $"#{paletteColor.A:X2}{paletteColor.R:X2}{paletteColor.G:X2}{paletteColor.B:X2}";
            }

            if (RedTextBox is not null)
            {
                RedTextBox.Text = paletteColor.R.ToString();
                GreenTextBox.Text = paletteColor.G.ToString();
                BlueTextBox.Text = paletteColor.B.ToString();
            }
        }
        finally
        {
            updatingColorFields = false;
        }
    }

    private bool TryReadCustomColor(bool preferRgb, out Color color)
    {
        string hex = HexColorTextBox.Text.Trim();
        if (!preferRgb && hex.Length > 0 &&
            (TryParseHexColor(hex, out color) || TryParseRgbColor(hex, out color)))
        {
            return true;
        }

        if (byte.TryParse(RedTextBox.Text.Trim(), out byte red) &&
            byte.TryParse(GreenTextBox.Text.Trim(), out byte green) &&
            byte.TryParse(BlueTextBox.Text.Trim(), out byte blue))
        {
            color = Color.FromRgb(red, green, blue);
            return true;
        }

        color = default;
        return false;
    }

    private static bool TryParseRgbColor(string value, out Color color)
    {
        string text = value.Trim();
        if (text.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && text.EndsWith(')'))
        {
            text = text[4..^1];
        }
        else if (text.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase) && text.EndsWith(')'))
        {
            text = text[5..^1];
        }

        string[] parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is not (3 or 4) ||
            !byte.TryParse(parts[0], out byte red) ||
            !byte.TryParse(parts[1], out byte green) ||
            !byte.TryParse(parts[2], out byte blue))
        {
            color = default;
            return false;
        }

        byte alpha = 255;
        if (parts.Length == 4 && !byte.TryParse(parts[3], out alpha))
        {
            color = default;
            return false;
        }

        color = Color.FromArgb(alpha, red, green, blue);
        return true;
    }

    private void UpdateColorFieldFromPoint(Point point)
    {
        if (ColorField.ActualWidth <= 0 || ColorField.ActualHeight <= 0)
        {
            return;
        }

        saturation = Math.Clamp(point.X / ColorField.ActualWidth, 0, 1);
        value = Math.Clamp(1 - (point.Y / ColorField.ActualHeight), 0, 1);
        paletteColor = HsvToColor(hue, saturation, value, paletteColor.A);
        UpdateColorFields();
        PaletteEnabledCheckBox.IsChecked = true;
        ApplyPalette();
    }

    private void UpdateHueFromPoint(Point point)
    {
        if (HueBar.ActualHeight <= 0)
        {
            return;
        }

        hue = Math.Clamp(point.Y / HueBar.ActualHeight, 0, 1) * 360;
        paletteColor = HsvToColor(hue, saturation, value, paletteColor.A);
        UpdateColorFields();
        PaletteEnabledCheckBox.IsChecked = true;
        ApplyPalette();
    }

    private void UpdatePickerVisuals()
    {
        if (HueColorLayer is not null)
        {
            HueColorLayer.Background = new SolidColorBrush(HsvToColor(hue, 1, 1, 255));
        }

        if (ColorFieldThumb is not null && ColorField.ActualWidth > 0 && ColorField.ActualHeight > 0)
        {
            Canvas.SetLeft(ColorFieldThumb, saturation * ColorField.ActualWidth - ColorFieldThumb.Width / 2);
            Canvas.SetTop(ColorFieldThumb, (1 - value) * ColorField.ActualHeight - ColorFieldThumb.Height / 2);
        }

        if (HueThumb is not null && HueBar.ActualHeight > 0)
        {
            Canvas.SetTop(HueThumb, Math.Clamp(hue / 360 * HueBar.ActualHeight, 0, HueBar.ActualHeight - HueThumb.Height));
        }
    }

    private static Color HsvToColor(double hue, double saturation, double value, byte alpha)
    {
        double chroma = value * saturation;
        double sector = (hue / 60) % 6;
        double x = chroma * (1 - Math.Abs((sector % 2) - 1));
        double match = value - chroma;
        (double red, double green, double blue) = sector switch
        {
            < 1 => (chroma, x, 0d),
            < 2 => (x, chroma, 0d),
            < 3 => (0d, chroma, x),
            < 4 => (0d, x, chroma),
            < 5 => (x, 0d, chroma),
            _ => (chroma, 0d, x)
        };

        return Color.FromArgb(
            alpha,
            ToByte(red + match),
            ToByte(green + match),
            ToByte(blue + match));
    }

    private static void RgbToHsv(Color color, out double hue, out double saturation, out double value)
    {
        double red = color.R / 255.0;
        double green = color.G / 255.0;
        double blue = color.B / 255.0;
        double max = Math.Max(red, Math.Max(green, blue));
        double min = Math.Min(red, Math.Min(green, blue));
        double delta = max - min;

        hue = delta <= double.Epsilon
            ? 0
            : max == red
                ? 60 * (((green - blue) / delta) % 6)
                : max == green
                    ? 60 * (((blue - red) / delta) + 2)
                    : 60 * (((red - green) / delta) + 4);
        if (hue < 0)
        {
            hue += 360;
        }

        saturation = max <= double.Epsilon ? 0 : delta / max;
        value = max;
    }

    private static byte ToByte(double component) => (byte)Math.Round(Math.Clamp(component, 0, 1) * 255);

    private static bool TryParseHexColor(string value, out Color color)
    {
        string hex = value.Trim().TrimStart('#');
        if (hex.Length is not (6 or 8) ||
            !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint raw))
        {
            color = default;
            return false;
        }

        if (hex.Length == 6)
        {
            color = Color.FromRgb(
                (byte)(raw >> 16),
                (byte)(raw >> 8),
                (byte)raw);
        }
        else
        {
            color = Color.FromArgb(
                (byte)(raw >> 24),
                (byte)(raw >> 16),
                (byte)(raw >> 8),
                (byte)raw);
        }

        return true;
    }
}
