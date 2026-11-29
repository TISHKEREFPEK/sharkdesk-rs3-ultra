using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SharkDesk;

public sealed class ColorPickerWindow : Window
{
    private readonly Canvas spectrum = new() { Height = 170, ClipToBounds = true, Focusable = true };
    private readonly Rectangle saturationLayer = new() { IsHitTestVisible = false };
    private readonly Rectangle brightnessLayer = new() { IsHitTestVisible = false };
    private readonly Ellipse marker = new() { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
    private readonly Border focusOutline = new() { BorderThickness = new Thickness(2), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Border preview = new()
    {
        Width = 36, Height = 36, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
        Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBox hex = new() { MaxLength = 7, Width = 115, CharacterCasing = CharacterCasing.Upper };
    private readonly Slider hue = new() { Minimum = 0, Maximum = 360, SmallChange = 1, LargeChange = 15, IsMoveToPointEnabled = true };
    private readonly Button done;
    private readonly TextBlock feedback;
    private readonly bool english;
    private double h, saturation, brightness;
    private bool updating;
    public string SelectedColor { get; private set; } = "#FFFFFF";

    public ColorPickerWindow(string initial) : this(initial, false) { }

    public ColorPickerWindow(string initial, bool english)
    {
        this.english = english;
        Title = T("Цвет индикатора DPI", "DPI LED color");
        Width = 419;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");
        FontSize = 14;
        if (Application.Current?.MainWindow is Window owner)
            Resources.MergedDictionaries.Add(owner.Resources);
        SetResourceReference(BackgroundProperty, "CardBg");
        SetResourceReference(ForegroundProperty, "TextColor");
        preview.SetResourceReference(Border.BorderBrushProperty, "LineColor");
        focusOutline.SetResourceReference(Border.BorderBrushProperty, "Accent");

        var root = new StackPanel { Margin = new Thickness(22) };
        Content = root;
        root.Children.Add(spectrum);
        ConfigureSpectrum();
        var hueLabel = Caption(T("Оттенок", "Hue"));
        hueLabel.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(hueLabel);
        root.Children.Add(hue);
        ConfigureHueSlider();

        var palette = new UniformGrid { Columns = 10, Margin = new Thickness(0, 6, 0, 14) };
        foreach (string value in new[] { "#FFFFFF", "#8C95A6", "#202938", "#EF4444", "#F97316", "#FACC15", "#22C55E", "#06B6D4", "#5262D8", "#D946EF" })
        {
            TryParseRgb(value, out Color color);
            var dot = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(color),
                BorderThickness = new Thickness(1)
            };
            dot.SetResourceReference(Border.BorderBrushProperty, "LineColor");
            var swatch = new Button
            {
                Content = dot, Width = 32, Height = 34, Padding = new Thickness(4),
                Background = Brushes.Transparent, ToolTip = value
            };
            AutomationProperties.SetName(swatch, T("Цвет ", "Color ") + value);
            swatch.Click += (_, _) => SetColor(color);
            palette.Children.Add(swatch);
        }
        root.Children.Add(palette);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(preview);
        var preciseColor = new StackPanel();
        preciseColor.Children.Add(Caption("HEX"));
        preciseColor.Children.Add(hex);
        row.Children.Add(preciseColor);
        AutomationProperties.SetName(hex, T("Цвет HEX", "Hex color"));
        root.Children.Add(row);
        feedback = Caption("");
        feedback.Margin = new Thickness(0, 6, 0, 0);
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        feedback.Visibility = Visibility.Collapsed;
        root.Children.Add(feedback);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 15, 0, 0)
        };
        var cancel = new Button { Content = T("Отмена", "Cancel"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        cancel.SetResourceReference(StyleProperty, "SecondaryButton");
        done = new Button { Content = T("Выбрать цвет", "Choose color"), IsDefault = true };
        done.SetResourceReference(Control.BackgroundProperty, "Accent");
        done.SetResourceReference(Control.ForegroundProperty, "OnAccent");
        done.Click += (_, _) => DialogResult = true;
        actions.Children.Add(cancel);
        actions.Children.Add(done);
        root.Children.Add(actions);

        hex.TextChanged += (_, _) => ChangeHex();
        SetColor(TryParseRgb(initial, out Color initialColor) ? initialColor : Colors.White);
    }

    private string T(string ru, string en) => english ? en : ru;

    private TextBlock Caption(string value)
    {
        var label = new TextBlock { Text = value, FontSize = 12 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return label;
    }

    internal static bool TryParseRgb(string text, out Color color)
    {
        ReadOnlySpan<char> hex = text.AsSpan().Trim();
        if (hex.StartsWith("#", StringComparison.Ordinal)) hex = hex[1..];
        if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
        {
            color = default;
            return false;
        }
        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    private void ConfigureSpectrum()
    {
        saturationLayer.Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0);
        brightnessLayer.Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90);
        spectrum.Children.Add(saturationLayer);
        spectrum.Children.Add(brightnessLayer);
        spectrum.Children.Add(focusOutline);
        spectrum.Children.Add(marker);
        AutomationProperties.SetName(spectrum, T("Насыщенность и яркость цвета", "Saturation and brightness"));
        AutomationProperties.SetHelpText(spectrum, T("Меняй насыщенность и яркость стрелками", "Use the arrow keys to adjust saturation and brightness"));
        spectrum.Cursor = Cursors.Cross;
        spectrum.SizeChanged += (_, _) => DrawSpectrum();
        spectrum.GotKeyboardFocus += (_, _) => focusOutline.Visibility = Visibility.Visible;
        spectrum.LostKeyboardFocus += (_, _) => focusOutline.Visibility = Visibility.Collapsed;
        spectrum.MouseLeftButtonDown += (_, e) =>
        {
            spectrum.Focus();
            spectrum.CaptureMouse();
            SelectPoint(e.GetPosition(spectrum));
        };
        spectrum.MouseMove += (_, e) =>
        {
            if (spectrum.IsMouseCaptured) SelectPoint(e.GetPosition(spectrum));
        };
        spectrum.MouseLeftButtonUp += (_, _) => spectrum.ReleaseMouseCapture();
        spectrum.PreviewKeyDown += (_, e) =>
        {
            double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.1 : 0.01;
            switch (e.Key)
            {
                case Key.Left: saturation -= step; break;
                case Key.Right: saturation += step; break;
                case Key.Down: brightness -= step; break;
                case Key.Up: brightness += step; break;
                default: return;
            }
            saturation = Math.Clamp(saturation, 0, 1);
            brightness = Math.Clamp(brightness, 0, 1);
            UpdateSelected();
            DrawSpectrum();
            e.Handled = true;
        };
    }

    private void ConfigureHueSlider()
    {
        var rainbow = new LinearGradientBrush();
        Color[] colors = { Colors.Red, Colors.Yellow, Colors.Lime, Colors.Cyan, Colors.Blue, Colors.Magenta, Colors.Red };
        for (int i = 0; i < colors.Length; i++)
            rainbow.GradientStops.Add(new GradientStop(colors[i], i / 6.0));
        hue.Resources["ButtonBg"] = rainbow;
        AutomationProperties.SetName(hue, T("Оттенок цвета", "Hue"));
        hue.ValueChanged += (_, _) =>
        {
            if (updating) return;
            h = hue.Value;
            UpdateSelected();
            DrawSpectrum();
        };
    }

    private void ChangeHex()
    {
        if (updating) return;
        bool valid = TryParseRgb(hex.Text, out Color color);
        done.IsEnabled = valid;
        feedback.Text = valid ? "" : T("Введи 6 символов HEX, например 5262D8", "Enter 6 hex digits, for example 5262D8");
        feedback.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
        if (valid) SetColor(color, updateHex: false);
    }

    private void SetColor(Color color, bool updateHex = true)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        if (delta > 0)
        {
            h = max == r ? 60 * ((g - b) / delta) : max == g ? 60 * ((b - r) / delta + 2) : 60 * ((r - g) / delta + 4);
            if (h < 0) h += 360;
        }
        saturation = max == 0 ? 0 : delta / max;
        brightness = max;
        updating = true;
        hue.Value = h;
        updating = false;
        UpdateSelected(updateHex);
        DrawSpectrum();
    }

    private void SelectPoint(Point point)
    {
        saturation = Math.Clamp(point.X / Math.Max(1, spectrum.ActualWidth), 0, 1);
        brightness = 1 - Math.Clamp(point.Y / Math.Max(1, spectrum.ActualHeight), 0, 1);
        UpdateSelected();
        DrawSpectrum();
    }

    private void UpdateSelected(bool updateHex = true)
    {
        Color color = FromHsv(h, saturation, brightness);
        SelectedColor = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        preview.Background = new SolidColorBrush(color);
        done.IsEnabled = true;
        feedback.Visibility = Visibility.Collapsed;
        if (updateHex)
        {
            updating = true;
            hex.Text = SelectedColor;
            updating = false;
        }
    }

    private void DrawSpectrum()
    {
        double width = spectrum.ActualWidth, height = spectrum.ActualHeight;
        if (width <= 0 || height <= 0) return;
        spectrum.Background = new SolidColorBrush(FromHsv(h, 1, 1));
        saturationLayer.Width = brightnessLayer.Width = focusOutline.Width = width;
        saturationLayer.Height = brightnessLayer.Height = focusOutline.Height = height;
        Canvas.SetLeft(marker, Math.Clamp(saturation * width - marker.Width / 2, 0, Math.Max(0, width - marker.Width)));
        Canvas.SetTop(marker, Math.Clamp((1 - brightness) * height - marker.Height / 2, 0, Math.Max(0, height - marker.Height)));
        marker.Stroke = brightness > 0.75 && saturation < 0.4 ? Brushes.Black : Brushes.White;
    }

    private static Color FromHsv(double hue, double saturation, double brightness)
    {
        double c = brightness * saturation, x = c * (1 - Math.Abs(hue / 60 % 2 - 1)), m = brightness - c;
        (double r, double g, double b) = hue switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}
