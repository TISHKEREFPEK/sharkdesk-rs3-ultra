using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SharkDesk;

public partial class MainWindow
{
    private const int StageCapacity = 6;
    private const int SliderMinimumDpi = 50;
    private const int FineStepThreshold = 100;
    private readonly Button[] dpiChips = new Button[StageCapacity];
    private readonly Border[] dpiChipBorders = new Border[StageCapacity];
    private readonly Ellipse[] dpiDots = new Ellipse[StageCapacity];
    private readonly TextBlock[] dpiChipLabels = new TextBlock[StageCapacity];
    private readonly TextBlock[] dpiChipValues = new TextBlock[StageCapacity];
    private readonly bool[] splitDpiByStage = new bool[StageCapacity];
    private readonly string?[] invalidDpiX = new string?[StageCapacity];
    private readonly string?[] invalidDpiY = new string?[StageCapacity];
    private TextBox dpiValue, dpiValueY;
    private Slider dpiSlider;
    private CheckBox separateAxes;
    private StackPanel dpiYPanel;
    private Border colorPreview;
    private TextBlock dpiUnit, dpiColorLabel, dpiFeedback, dpiMaximumLabel, dpiPresetLabel;
    private Button dpiColorButton, dpiDecrease, dpiIncrease;
    private UniformGrid dpiChipStrip;
    private bool updatingDpi, movingDpiSlider;
    private int editingStage;

    private void InitDpiEditor()
    {
        var editor = new StackPanel();
        DpiPanel.Children.Clear();
        DpiPanel.Children.Add(editor);

        dpiChipStrip = new UniformGrid { Columns = StageCapacity, Margin = new Thickness(0, 0, 0, 16) };
        for (int i = 0; i < StageCapacity; i++)
            dpiChipStrip.Children.Add(CreateDpiStageButton(i));
        editor.Children.Add(dpiChipStrip);

        var valueRow = new DockPanel { LastChildFill = true };
        colorPreview = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center
        };
        colorPreview.SetResourceReference(Border.BorderBrushProperty, "Muted");
        dpiColorLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0) };
        var swatch = new StackPanel { Orientation = Orientation.Horizontal };
        swatch.Children.Add(colorPreview);
        swatch.Children.Add(dpiColorLabel);
        dpiColorButton = new Button { Content = swatch, VerticalAlignment = VerticalAlignment.Center };
        dpiColorButton.SetResourceReference(StyleProperty, "SecondaryButton");
        dpiColorButton.Click += (_, _) => PickStageColor();
        DockPanel.SetDock(dpiColorButton, Dock.Right);
        valueRow.Children.Add(dpiColorButton);

        var numbers = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        dpiUnit = DpiCaption("DPI");
        dpiValue = CreateDpiInput(false);
        numbers.Children.Add(dpiValue);
        numbers.Children.Add(dpiUnit);
        dpiYPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 0, 0, 0) };
        dpiValueY = CreateDpiInput(true);
        dpiYPanel.Children.Add(dpiValueY);
        dpiYPanel.Children.Add(DpiCaption("DPI Y"));
        numbers.Children.Add(dpiYPanel);
        valueRow.Children.Add(numbers);
        editor.Children.Add(valueRow);

        var sliderRow = new DockPanel { Margin = new Thickness(0, 9, 0, 0), LastChildFill = true };
        dpiDecrease = CreateDpiStepButton("−", -1);
        dpiIncrease = CreateDpiStepButton("+", 1);
        DockPanel.SetDock(dpiIncrease, Dock.Right);
        sliderRow.Children.Add(dpiDecrease);
        sliderRow.Children.Add(dpiIncrease);
        dpiSlider = new Slider
        {
            Minimum = 0, Maximum = 1, LargeChange = 0.05, IsMoveToPointEnabled = true,
            Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center
        };
        dpiSlider.ValueChanged += (_, _) => MoveDpiSlider();
        dpiSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => SyncDpiSlider()));
        dpiSlider.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Left:
                case Key.Down:
                    StepDpi(-1);
                    break;
                case Key.Right:
                case Key.Up:
                    StepDpi(1);
                    break;
                case Key.Home:
                    SetDpiValue(SliderMinimumDpi);
                    break;
                case Key.End:
                    SetDpiValue(currentSpec.MaxDpi);
                    break;
                default:
                    return;
            }
            e.Handled = true;
        };
        sliderRow.Children.Add(dpiSlider);
        editor.Children.Add(sliderRow);

        var scale = new DockPanel { Margin = new Thickness(45, 0, 45, 8), LastChildFill = true };
        var minimum = DpiCaption(SliderMinimumDpi.ToString(CultureInfo.InvariantCulture), 0);
        dpiMaximumLabel = DpiCaption("", 0);
        DockPanel.SetDock(dpiMaximumLabel, Dock.Right);
        scale.Children.Add(dpiMaximumLabel);
        scale.Children.Add(minimum);
        editor.Children.Add(scale);

        var tools = new WrapPanel { Orientation = Orientation.Horizontal };
        dpiPresetLabel = DpiCaption("", 0);
        dpiPresetLabel.Margin = new Thickness(0, 0, 10, 0);
        tools.Children.Add(dpiPresetLabel);
        foreach (int value in new[] { 400, 800, 1600, 3200 })
        {
            var preset = new Button
            {
                Content = value.ToString(CultureInfo.InvariantCulture), FontSize = 12,
                Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 5, 0)
            };
            preset.SetResourceReference(StyleProperty, "SecondaryButton");
            preset.Click += (_, _) => SetDpiValue(value);
            tools.Children.Add(preset);
        }
        separateAxes = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(15, 6, 0, 6) };
        separateAxes.Click += (_, _) => UpdateSplitAxes();
        tools.Children.Add(separateAxes);
        editor.Children.Add(tools);

        dpiFeedback = new TextBlock { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        dpiFeedback.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        AutomationProperties.SetLiveSetting(dpiFeedback, AutomationLiveSetting.Polite);
        editor.Children.Add(dpiFeedback);
        UpdateDpiLanguage();
    }

    private Button CreateDpiStageButton(int index)
    {
        dpiChipLabels[index] = DpiCaption("", 0);
        dpiChipValues[index] = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold };
        dpiDots[index] = new Ellipse
        {
            Width = 8, Height = 8, StrokeThickness = 1,
            Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
        };
        dpiDots[index].SetResourceReference(Shape.StrokeProperty, "Muted");
        var reading = new StackPanel { Orientation = Orientation.Horizontal };
        reading.Children.Add(dpiDots[index]);
        reading.Children.Add(dpiChipValues[index]);
        var content = new StackPanel();
        content.Children.Add(dpiChipLabels[index]);
        content.Children.Add(reading);
        var surface = dpiChipBorders[index] = new Border
        {
            Child = content, MinWidth = 73, CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1), Padding = new Thickness(9, 5, 9, 6)
        };
        var button = dpiChips[index] = new Button
        {
            Content = surface, Padding = new Thickness(0), Background = Brushes.Transparent,
            Margin = new Thickness(0, 0, 6, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        button.Click += (_, _) => ChooseStage(index);
        return button;
    }

    private TextBlock DpiCaption(string text, double leftMargin = 8)
    {
        var label = new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(leftMargin, 0, 0, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return label;
    }

    private TextBox CreateDpiInput(bool y)
    {
        var input = new TextBox
        {
            FontSize = 32, FontWeight = FontWeights.SemiBold, Width = 132,
            TextAlignment = TextAlignment.Center, Padding = new Thickness(4, 1, 4, 1), MaxLength = 5
        };
        input.TextChanged += (_, _) => CommitDpiText(y);
        input.GotKeyboardFocus += (_, _) => input.SelectAll();
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down)) return;
            StepDpi(e.Key == Key.Up ? 1 : -1, y);
            e.Handled = true;
        };
        return input;
    }

    private Button CreateDpiStepButton(string text, int direction)
    {
        var button = new Button { Content = text, MinWidth = 32, FontSize = 18, Padding = new Thickness(6, 1, 6, 1) };
        button.SetResourceReference(StyleProperty, "SecondaryButton");
        button.Click += (_, _) => StepDpi(direction);
        return button;
    }

    private int VisibleDpiStages => (int)(CountBox.SelectedItem ?? StageCapacity);

    private void UpdateDpiLanguage()
    {
        if (separateAxes == null) return;
        separateAxes.Content = L("Раздельные X/Y", "Separate X/Y");
        separateAxes.ToolTip = L("Свой DPI для каждого направления движения", "Set DPI separately for horizontal and vertical motion");
        dpiPresetLabel.Text = L("Быстрый выбор", "Presets");
        dpiColorLabel.Text = L("Цвет", "Color");
        dpiColorButton.ToolTip = L("Цвет индикатора выбранной ступени", "LED color for the selected stage");
        AutomationProperties.SetName(dpiColorButton, L("Выбрать цвет ступени DPI", "Choose DPI stage color"));
        AutomationProperties.SetName(dpiSlider, L("Ползунок чувствительности DPI", "DPI sensitivity slider"));
        AutomationProperties.SetName(dpiDecrease, L("Уменьшить DPI", "Decrease DPI"));
        AutomationProperties.SetName(dpiIncrease, L("Увеличить DPI", "Increase DPI"));
        AutomationProperties.SetName(dpiValue, L("Чувствительность DPI X", "Horizontal DPI"));
        AutomationProperties.SetName(dpiValueY, L("Чувствительность DPI Y", "Vertical DPI"));
        RefreshDpiLabels();
    }

    private void ChooseStage(int index)
    {
        if (filling || updatingDpi || index < 0 || index >= VisibleDpiStages || index == editingStage) return;
        filling = true;
        for (int i = 0; i < StageCapacity; i++)
            stages[i].IsChecked = i == index;
        filling = false;
        RefreshDpiEditor();
        Edited(this, new RoutedEventArgs());
    }

    private void RefreshDpiEditor()
    {
        if (dpiValue == null) return;
        if (filling)
        {
            Array.Clear(invalidDpiX);
            Array.Clear(invalidDpiY);
            for (int i = 0; i < StageCapacity; i++)
                splitDpiByStage[i] = dpiBoxes[i].Text != yDpiBoxes[i].Text;
        }
        int count = VisibleDpiStages;
        int active = Array.FindIndex(stages, stage => stage.IsChecked == true);
        editingStage = Math.Clamp(active, 0, count - 1);
        dpiChipStrip.Columns = count;

        updatingDpi = true;
        for (int i = 0; i < StageCapacity; i++)
        {
            dpiChips[i].Visibility = i < count ? Visibility.Visible : Visibility.Collapsed;
            if (i >= count)
            {
                invalidDpiX[i] = null;
                invalidDpiY[i] = null;
            }
            dpiChipBorders[i].SetResourceReference(Border.BorderBrushProperty, i == editingStage ? "Accent" : "LineColor");
            dpiChipBorders[i].SetResourceReference(Border.BackgroundProperty, i == editingStage ? "AccentSoft" : "CardBg");
            dpiDots[i].Fill = StageColor(i);
        }
        dpiValue.Text = invalidDpiX[editingStage] ?? dpiBoxes[editingStage].Text;
        dpiValueY.Text = invalidDpiY[editingStage] ?? yDpiBoxes[editingStage].Text;
        separateAxes.IsChecked = splitDpiByStage[editingStage];
        dpiYPanel.Visibility = splitDpiByStage[editingStage] ? Visibility.Visible : Visibility.Collapsed;
        dpiUnit.Text = splitDpiByStage[editingStage] ? "DPI X" : "DPI";
        colorPreview.Background = StageColor(editingStage);
        updatingDpi = false;
        SyncDpiSlider();
        RefreshDpiLabels();
    }

    private Brush StageColor(int index) => ColorPickerWindow.TryParseRgb(colorBoxes[index].Text, out var color)
        ? new SolidColorBrush(color)
        : Brushes.Transparent;

    private void RefreshDpiLabels()
    {
        if (dpiFeedback == null) return;
        for (int i = 0; i < StageCapacity; i++)
        {
            string stageName = L($"Ступень {i + 1}", $"Stage {i + 1}");
            bool invalid = invalidDpiX[i] != null || invalidDpiY[i] != null;
            dpiChipLabels[i].Text = invalid ? stageName + " !" : stageName;
            dpiChipValues[i].Text = dpiBoxes[i].Text;
            AutomationProperties.SetName(dpiChips[i], stageName + ", " + dpiBoxes[i].Text + " DPI");
            AutomationProperties.SetItemStatus(dpiChips[i], i == editingStage ? L("Активна", "Active") : "");
            dpiChips[i].ToolTip = i == editingStage
                ? L("Эта ступень будет активна после применения", "This stage will be active after applying changes")
                : L("Выбрать активную ступень", "Select the active stage");
        }
        dpiMaximumLabel.Text = currentSpec.MaxDpi.ToString("N0", CultureInfo.CurrentCulture);
        string? error = GetDpiError(editingStage);
        dpiFeedback.Text = error ?? "";
        dpiFeedback.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        SetDpiErrorBorder(dpiValue, invalidDpiX[editingStage] != null);
        SetDpiErrorBorder(dpiValueY, invalidDpiY[editingStage] != null);
    }

    private static void SetDpiErrorBorder(TextBox input, bool invalid)
    {
        if (invalid)
            input.BorderBrush = Brushes.IndianRed;
        else
            input.ClearValue(BorderBrushProperty);
    }

    private string? GetDpiError(int stage)
    {
        string? invalid = invalidDpiX[stage] ?? invalidDpiY[stage];
        if (invalid == null) return null;
        string axis = splitDpiByStage[stage] ? (invalidDpiX[stage] != null ? "DPI X" : "DPI Y") : "DPI";
        string max = currentSpec.MaxDpi.ToString("N0", CultureInfo.CurrentCulture);
        if (currentSpec.Sensor == "3950")
            return L($"{axis}: введи число от 50 до {max} (шаг 50, выше 30 000 — 100).", $"{axis}: enter 50–{max} in steps of 50, or 100 above 30,000.");
        if (int.TryParse(invalid, out int value) && value > 42000 && value <= currentSpec.MaxDpi)
            return L($"{axis} выше 42 000 должен быть чётным.", $"{axis} above 42,000 must be even.");
        return L($"{axis}: введи целое число от 1 до {max}.", $"{axis}: enter a whole number from 1 to {max}.");
    }

    private void ValidateDpiEditor()
    {
        for (int i = 0; i < VisibleDpiStages; i++)
        {
            string? error = GetDpiError(i);
            if (error != null)
                throw new ArgumentException(L($"Ступень {i + 1}. {error}", $"Stage {i + 1}. {error}"));
        }
    }

    private void CommitDpiText(bool y)
    {
        if (updatingDpi || filling) return;
        string text = (y ? dpiValueY : dpiValue).Text;
        string?[] invalid = y ? invalidDpiY : invalidDpiX;
        if (int.TryParse(text, out int value) && currentSpec.ValidDpi(value))
        {
            invalid[editingStage] = null;
            (y ? yDpiBoxes : dpiBoxes)[editingStage].Text = value.ToString(CultureInfo.InvariantCulture);
            if (!y && !splitDpiByStage[editingStage])
                yDpiBoxes[editingStage].Text = dpiBoxes[editingStage].Text;
            if (!y && !movingDpiSlider) SyncDpiSlider();
        }
        else
        {
            invalid[editingStage] = text;
            // Hold invalid text in the editor, so a background refresh can't replace it.
            Edited(this, new RoutedEventArgs());
        }
        RefreshDpiLabels();
    }

    private void UpdateSplitAxes()
    {
        if (updatingDpi) return;
        bool split = separateAxes.IsChecked == true;
        splitDpiByStage[editingStage] = split;
        if (!split)
        {
            invalidDpiY[editingStage] = null;
            yDpiBoxes[editingStage].Text = dpiBoxes[editingStage].Text;
        }
        RefreshDpiEditor();
    }

    private void SyncDpiSlider()
    {
        bool wasUpdating = updatingDpi;
        updatingDpi = true;
        double dpi = int.Parse(dpiBoxes[editingStage].Text, CultureInfo.InvariantCulture);
        dpiSlider.Value = Math.Clamp(Math.Log(dpi / SliderMinimumDpi) / Math.Log((double)currentSpec.MaxDpi / SliderMinimumDpi), 0, 1);
        updatingDpi = wasUpdating;
    }

    private void MoveDpiSlider()
    {
        if (updatingDpi) return;
        double dpi = SliderMinimumDpi * Math.Pow((double)currentSpec.MaxDpi / SliderMinimumDpi, dpiSlider.Value);
        int step = currentSpec.Sensor == "3950" ? (dpi > 30000 ? 100 : 50) : dpi > 42000 ? 2 : dpi < FineStepThreshold ? 1 : 50;
        movingDpiSlider = true;
        SetDpiValue(Math.Clamp((int)Math.Round(dpi / step) * step, SliderMinimumDpi, currentSpec.MaxDpi));
        movingDpiSlider = false;
    }

    private void SetDpiValue(int value) => dpiValue.Text = value.ToString(CultureInfo.InvariantCulture);

    private void StepDpi(int direction, bool y = false)
    {
        var input = y ? dpiValueY : dpiValue;
        var stored = (y ? yDpiBoxes : dpiBoxes)[editingStage];
        int value = int.Parse(stored.Text, CultureInfo.InvariantCulture);
        int minimum = currentSpec.Sensor == "3950" ? 50 : 1;
        int step = currentSpec.Sensor == "3950" ? (value > 30000 ? 100 : 50) : value > 42000 || (value == 42000 && direction > 0) ? 2 : value < FineStepThreshold ? 1 : 50;
        int next = Math.Clamp(value + step * direction, minimum, currentSpec.MaxDpi);
        while (!currentSpec.ValidDpi(next) && next > minimum && next < currentSpec.MaxDpi)
            next += direction;
        input.Text = next.ToString(CultureInfo.InvariantCulture);
    }

    private void PickStageColor()
    {
        int stage = editingStage;
        var picker = new ColorPickerWindow(colorBoxes[stage].Text, english) { Owner = this };
        if (picker.ShowDialog() != true) return;
        colorBoxes[stage].Text = picker.SelectedColor;
        RefreshDpiEditor();
    }
}
