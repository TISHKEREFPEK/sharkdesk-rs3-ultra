using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SharkDesk;

public partial class MainWindow
{
    private void FillProfileLighting(MouseSettings profile)
    {
        bool wasFilling = filling; filling = true;
        LightModeBox.SelectedIndex = profile.LedMode; BrightnessSlider.Value = profile.LedBrightness; SpeedSlider.Value = profile.LedSpeed;
        filling = wasFilling; lightingDirty = true;
    }
    private readonly TextBox[] yDpiBoxes = new TextBox[6];
    private readonly TextBox[] colorBoxes = new TextBox[6];
    private readonly List<Action> rs3Translations = new();
    private ComboBox sensorMode, competitionTime, onboardProfile;
    private Button switchProfile;
    private CheckBox competition, fps20k, longRange, angleEnabled;
    private TextBox sensorAngle, wheelDebounce, releaseDebounce;
    private FrameworkElement competitionOptions, rotationOptions;
    private TextBlock sensorModeHint, longRangeHint, onboardStatus;
    private int? activeOnboardProfile;
    private AdvancedSettings advancedCapabilities;
    private ButtonAssignment[]? buttonSnapshot;

    private TextBlock Rs3Text(string ru, string en, int size = 14, bool muted = false)
    {
        var label = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap };
        if (muted) label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        TranslateRs3(() => label.Text = L(ru, en));
        return label;
    }

    private void TranslateRs3(Action translate)
    {
        rs3Translations.Add(translate);
        translate();
    }

    private void RefreshRs3Language()
    {
        foreach (Action translate in rs3Translations) translate();
        RefreshAdvancedAvailability();
        RefreshOnboardProfileActions();
    }

    private Border Rs3Card(StackPanel content) => new Border { Style = (Style)FindResource("Card"), Child = content, Margin = new Thickness(0, 0, 0, 16) };

    private void InitRs3Controls()
    {
        ModelHeading.Text = "RS3 Ultra";
        ModelSidebar.Text = "RS3 Ultra";
        SensorSidebar.Text = "PAW3955";
        Title = "SharkDesk · RS3 Ultra";
        for (int i = 0; i < 6; i++) {
            yDpiBoxes[i] = new TextBox { MinWidth = 60, FontSize = 16 };
            yDpiBoxes[i].TextChanged += Edited;
            colorBoxes[i] = new TextBox { MaxLength = 7, FontSize = 12, MinWidth = 60 };
            colorBoxes[i].TextChanged += Edited;
        }
        InitDpiEditor();
        InitAdvancedSensor();
        InitOnboardProfiles();
        var backup = new Button { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0) };
        TranslateRs3(() => backup.Content = L("Сохранить резервную копию мыши", "Back up mouse settings"));
        backup.Click += SaveBackup; ((StackPanel)((Border)SettingsPage.Children[1]).Child).Children.Add(backup);
    }

    private void InitAdvancedSensor()
    {
        var performance = Rs3Group("Производительность", "Performance");
        sensorMode = new ComboBox();
        TranslateRs3(() =>
        {
            int selected = sensorMode.SelectedIndex;
            sensorMode.ItemsSource = english ? new[] { "Low power (LP)", "Performance (HP)" } : new[] { "Экономичный (LP)", "Быстрый (HP)" };
            sensorMode.SelectedIndex = selected;
        });
        sensorModeHint = Rs3Text("Управляет расходом заряда и откликом.", "Balances battery life and responsiveness.", 12, muted: true);
        AddSensorRow(performance, "Режим сенсора", "Sensor mode", sensorModeHint, sensorMode);

        competition = new CheckBox();
        AddSensorRow(performance, "Соревновательный режим", "Competition mode",
            Rs3Text("На заданное время повышает производительность сенсора и контроллера.", "Runs the sensor and controller at higher performance for a set time.", 12, muted: true), competition);
        competitionTime = new ComboBox { ItemsSource = new[] { 10, 30, 60, 120, 300, 600, 900 } };
        competitionOptions = AddSensorRow(performance, "Длительность режима, с", "Duration, seconds", null, competitionTime);
        fps20k = new CheckBox();
        AddSensorRow(performance, "Сканирование сенсора 20K FPS", "20K FPS sensor scanning",
            Rs3Text("Сенсор считывает поверхность до 20 000 раз в секунду.", "The sensor samples the surface up to 20,000 times per second.", 12, muted: true), fps20k);

        var tracking = Rs3Group("Движение и связь", "Tracking and connection");
        longRange = new CheckBox();
        longRangeHint = Rs3Text("Полезно при обрывах связи с приёмником. Расходует больше заряда.", "Useful when the receiver drops out. Uses more battery.", 12, muted: true);
        AddSensorRow(tracking, "Дальняя связь", "Long range", longRangeHint, longRange);
        angleEnabled = new CheckBox();
        AddSensorRow(tracking, "Поворот сенсора", "Sensor rotation",
            Rs3Text("Компенсирует наклон мыши в руке, если курсор идёт по диагонали.", "Compensates for a tilted grip when straight movements send the pointer diagonally.", 12, muted: true), angleEnabled);
        sensorAngle = new TextBox();
        rotationOptions = AddSensorRow(tracking, "Угол, от −30° до 30°", "Angle, −30° to 30°", null, sensorAngle);

        var response = Rs3Group("Отклик кнопок и колеса", "Button and wheel response");
        wheelDebounce = new TextBox();
        AddSensorRow(response, "Задержка колеса, мс", "Wheel debounce, ms", null, wheelDebounce);
        releaseDebounce = new TextBox();
        AddSensorRow(response, "Задержка отпускания кнопки, мс", "Button release debounce, ms", null, releaseDebounce);

        foreach (CheckBox toggle in new[] { competition, fps20k, longRange, angleEnabled })
        {
            toggle.Checked += (_, _) => RefreshAdvancedAvailability();
            toggle.Unchecked += (_, _) => RefreshAdvancedAvailability();
            toggle.Click += Edited;
        }
        foreach (TextBox input in new[] { sensorAngle, wheelDebounce, releaseDebounce }) input.TextChanged += Edited;
        sensorMode.SelectionChanged += Edited;
        competitionTime.SelectionChanged += Edited;
        RateBox.SelectionChanged += (_, _) => RefreshAdvancedAvailability();

        AdvancedHost.Children.Add(Rs3Card(performance));
        AdvancedHost.Children.Add(Rs3Card(tracking));
        AdvancedHost.Children.Add(Rs3Card(response));
    }

    private StackPanel Rs3Group(string ru, string en)
    {
        var title = Rs3Text(ru, en, 17);
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(0, 0, 0, 10);
        var section = new StackPanel();
        section.Children.Add(title);
        return section;
    }

    private Border AddSensorRow(Panel section, string ru, string en, TextBlock? hint, Control input)
    {
        var label = Rs3Text(ru, en);
        TranslateRs3(() => AutomationProperties.SetName(input, L(ru, en)));
        var row = new DockPanel { LastChildFill = true };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(label);
        if (hint != null)
        {
            hint.Margin = new Thickness(0, 4, 0, 0);
            text.Children.Add(hint);
        }
        input.Width = input is CheckBox ? 46 : 184;
        input.Margin = new Thickness(0);
        input.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(input, Dock.Right);
        row.Children.Add(input);
        row.Children.Add(text);
        var line = new Border { Child = row, Padding = new Thickness(0, 9, 0, 9), BorderThickness = new Thickness(0, 1, 0, 0) };
        line.SetResourceReference(Border.BorderBrushProperty, "LineColor");
        section.Children.Add(line);
        return line;
    }

    private void RefreshAdvancedAvailability()
    {
        if (advancedCapabilities is not { } capabilities || competitionOptions == null) return;
        bool automaticMode = fps20k.IsChecked == true || (RateBox.SelectedItem is int rate && rate > 1000);
        sensorMode.IsEnabled = capabilities.SensorMode.HasValue && !automaticMode;
        sensorModeHint.Text = automaticMode
            ? L("Мышь выбирает режим сама при высокой частоте опроса или 20K FPS.", "The mouse selects the mode at high polling rates or with 20K FPS.")
            : L("Выбери между экономией заряда и быстрым откликом.", "Choose between battery life and responsiveness.");
        if (!capabilities.LongRange.HasValue)
            longRangeHint.Text = L("Доступно через приёмник 2,4 ГГц при поддержке прошивкой.", "Available over 2.4 GHz when supported by the firmware.");
        else
            longRangeHint.Text = L("Полезно при обрывах связи с приёмником. Расходует больше заряда.", "Useful when the receiver drops out. Uses more battery.");
        bool showDuration = capabilities.CompetitiveSeconds.HasValue && (capabilities.Competitive == null || competition.IsChecked == true);
        bool showRotation = capabilities.Angle.HasValue && (capabilities.AngleEnabled == null || angleEnabled.IsChecked == true);
        competitionTime.IsEnabled = showDuration;
        sensorAngle.IsEnabled = showRotation;
        competitionOptions.Visibility = showDuration ? Visibility.Visible : Visibility.Collapsed;
        rotationOptions.Visibility = showRotation ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InitOnboardProfiles()
    {
        var profiles = Rs3Group("Профили в памяти мыши", "Onboard profiles");
        onboardStatus = Rs3Text("", "", 13, muted: true);
        profiles.Children.Add(onboardStatus);
        var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        onboardProfile = new ComboBox { Width = 160, Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
        TranslateRs3(() =>
        {
            int selected = onboardProfile.SelectedIndex;
            onboardProfile.ItemsSource = Enumerable.Range(1, 4).Select(i => L($"Профиль {i}", $"Profile {i}")).ToArray();
            onboardProfile.SelectedIndex = selected;
            AutomationProperties.SetName(onboardProfile, L("Слот в памяти мыши", "Onboard profile slot"));
        });
        onboardProfile.SelectionChanged += (_, _) => RefreshOnboardProfileActions();
        switchProfile = new Button { IsEnabled = false };
        TranslateRs3(() => switchProfile.Content = L("Переключить на мыши", "Switch on mouse"));
        switchProfile.Click += SwitchOnboardProfile;
        actions.Children.Add(onboardProfile);
        actions.Children.Add(switchProfile);
        profiles.Children.Add(actions);
        ProfilesPage.Children.Insert(0, Rs3Card(profiles));
    }

    private void RefreshOnboardProfileActions()
    {
        if (switchProfile == null) return;
        bool selectable = connected && activeOnboardProfile.HasValue && !busy && !hubIsOpen;
        onboardProfile.IsEnabled = selectable;
        switchProfile.IsEnabled = selectable && onboardProfile.SelectedIndex >= 0 && onboardProfile.SelectedIndex != activeOnboardProfile;
        onboardStatus.Text = !connected
            ? L("Подключи мышь, чтобы выбрать профиль из её памяти.", "Connect the mouse to select a profile from its memory.")
            : activeOnboardProfile is int slot
                ? L($"Активен профиль {slot + 1}. Переключение действует сразу.", $"Profile {slot + 1} is active. Switching takes effect immediately.")
                : L("Мышь не сообщила номер активного профиля.", "The mouse did not report an active profile.");
    }

    private void FillRs3(MouseSettings settings)
    {
        for (int i = 0; i < 6; i++) {
            yDpiBoxes[i].Text = (settings.DpiY?[i] ?? settings.Dpi[i]).ToString();
            colorBoxes[i].Text = settings.DpiColors?[i] ?? new[] { "#FF0000", "#00FF00", "#0000FF", "#FFFF00", "#00FFFF", "#FF00FF" }[i];
        }
        var a = settings.Advanced ?? new AdvancedSettings();
        advancedCapabilities = a;
        sensorMode.SelectedIndex = a.SensorMode ?? -1;
        sensorAngle.Text = a.Angle?.ToString() ?? "";
        wheelDebounce.IsEnabled = a.WheelDebounce.HasValue; wheelDebounce.Text = a.WheelDebounce?.ToString() ?? "";
        releaseDebounce.IsEnabled = a.ReleaseDebounce.HasValue; releaseDebounce.Text = a.ReleaseDebounce?.ToString() ?? "";
        if (a.CompetitiveSeconds.HasValue && !competitionTime.Items.Contains(a.CompetitiveSeconds.Value))
            competitionTime.ItemsSource = new[] { 10, 30, 60, 120, 300, 600, 900, a.CompetitiveSeconds.Value }.Distinct().OrderBy(x => x).ToArray();
        competitionTime.SelectedItem = a.CompetitiveSeconds;
        void Check(CheckBox control, bool? value) { control.IsEnabled = value.HasValue; control.IsChecked = value; }
        Check(competition, a.Competitive); Check(fps20k, a.Fps20K); Check(longRange, a.LongRange); Check(angleEnabled, a.AngleEnabled);
        RefreshAdvancedAvailability();
        int? reportedSlot = lastRead?.OnboardProfile;
        if (reportedSlot != activeOnboardProfile || onboardProfile.SelectedIndex < 0)
            onboardProfile.SelectedIndex = reportedSlot ?? -1;
        activeOnboardProfile = reportedSlot;
        RefreshOnboardProfileActions();
        RefreshDpiEditor();
    }

    private void CollectRs3(MouseSettings settings)
    {
        int Number(TextBox text) => int.TryParse(text.Text, out int value) ? value : throw new ArgumentException("Введи целое число: " + text.Text);
        settings.DpiY = yDpiBoxes.Select(Number).ToArray(); settings.DpiColors = colorBoxes.Select(c => c.Text.Trim().ToUpperInvariant()).ToArray();
        var a = advancedCapabilities ?? new();
        int? rotation = a.Angle;
        if (rotationOptions.Visibility == Visibility.Visible)
            rotation = Number(sensorAngle);
        else if (a.Angle.HasValue && int.TryParse(sensorAngle.Text, out int hiddenAngle) && hiddenAngle is >= -30 and <= 30)
            rotation = hiddenAngle;
        settings.Advanced = new() {
            SensorMode = a.SensorMode.HasValue ? sensorMode.SelectedIndex : null,
            Competitive = a.Competitive.HasValue ? competition.IsChecked : null,
            CompetitiveSeconds = a.CompetitiveSeconds.HasValue ? (int?)competitionTime.SelectedItem : null,
            Angle = rotation,
            AngleEnabled = a.AngleEnabled.HasValue ? angleEnabled.IsChecked : null,
            Fps20K = a.Fps20K.HasValue ? fps20k.IsChecked : null, LongRange = a.LongRange.HasValue ? longRange.IsChecked : null,
            WheelDebounce = a.WheelDebounce.HasValue ? Number(wheelDebounce) : null,
            ReleaseDebounce = a.ReleaseDebounce.HasValue ? Number(releaseDebounce) : null
        };
        ButtonAssignment[]? assignments = pendingProfileButtons ?? buttonSnapshot;
        settings.Buttons = assignments == null ? null : CloneButtons(assignments);
        settings.LedMode = Math.Max(0, LightModeBox.SelectedIndex);
        settings.LedBrightness = (int)BrightnessSlider.Value; settings.LedSpeed = (int)SpeedSlider.Value;
    }

    internal static ButtonAssignment[] CloneButtons(ButtonAssignment[] buttons) => JsonSerializer.Deserialize<ButtonAssignment[]>(JsonSerializer.Serialize(buttons))!;

    private async void SwitchOnboardProfile(object sender, RoutedEventArgs args)
    {
        int requestedSlot = onboardProfile.SelectedIndex;
        if (busy || !connected || requestedSlot < 0 || requestedSlot == activeOnboardProfile) return;
        if (HasMouseEdits && MessageBox.Show(this,
            L("Переключить профиль мыши и сбросить правки в редакторе?", "Switch the mouse profile and discard edits in the editor?"),
            "RS3 Ultra", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        Busy(true);
        SetStatus(L("Переключаю профиль мыши…", "Switching mouse profile…"));
        await deviceGate.WaitAsync();
        bool switchAttempted = false;
        try
        {
            using MouseDevice device = await ConnectForEditor();
            switchAttempted = true;
            await device.SelectOnboardProfile(requestedSlot);
            MouseSettings updated = await device.ReadSettings();
            ButtonAssignment[] updatedButtons = await device.ReadButtons();
            lastRead = updated;
            lastRead.Buttons = updatedButtons;
            maxRate = updated.MaxRate;
            buttonSnapshot = updatedButtons;
            pendingProfileButtons = null;
            connected = true;
            latestIsReceiver = device.IsReceiver;
            mouseDirty = lightingDirty = false;
            Fill(updated);
            SyncDeviceExtras(updated);
            editorRevision++;
            SetStatus(L($"Профиль мыши {requestedSlot + 1} включён.", $"Mouse profile {requestedSlot + 1} is active."), "Positive");
        }
        catch (Exception error)
        {
            if (switchAttempted)
            {
                connected = false;
                nextMouseRead = DateTimeOffset.MinValue;
                activeOnboardProfile = null;
            }
            ShowError(error);
        }
        finally
        {
            deviceGate.Release();
            Busy(false);
        }
    }

    private async void OpenButtonEditor(object sender, RoutedEventArgs args)
    {
        if (busy) return;
        if (pendingProfileButtons != null && MessageBox.Show(this,
            L("В редактор загружены назначения кнопок из файла. Если сохранишь новые назначения в этом окне, они заменят загруженные. Открыть редактор кнопок?",
              "The editor contains button assignments loaded from a file. Saving assignments in this window will replace the loaded ones. Open the button editor?"),
            "SharkDesk", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        Busy(true);
        bool wasPaused = monitorPaused;
        await deviceGate.WaitAsync();
        try
        {
            int? profile;
            using (MouseDevice device = await ConnectForEditor())
            {
                profile = await device.ReadOnboardProfile();
                buttonSnapshot = await device.ReadButtons();
            }
            monitorPaused = true;
            var editor = new ButtonsWindow(CloneButtons(buttonSnapshot)) { Owner = this, OnboardProfile = profile };
            editor.ShowDialog();
            if (editor.Applied != null)
            {
                buttonSnapshot = CloneButtons(editor.Applied);
                if (lastRead?.OnboardProfile == profile && lastRead != null)
                    lastRead.Buttons = CloneButtons(buttonSnapshot);
                pendingProfileButtons = null;
                SetStatus(L("Назначения сохранены в мыши.", "Button assignments saved to the mouse."), "Positive");
            }
        }
        catch (Exception error)
        {
            ShowError(error);
        }
        finally
        {
            monitorPaused = wasPaused;
            deviceGate.Release();
            Busy(false);
        }
    }

    private async void SaveBackup(object sender, RoutedEventArgs args)
    {
        if (busy) return;
        Busy(true); await deviceGate.WaitAsync();
        try {
            using MouseDevice device = await ConnectForEditor();
            var snapshot = new { model = "ATTACK SHARK RS3 Ultra", cid = 124, mid = 14, at = DateTimeOffset.UtcNow, settings = await device.ReadSettings(), buttons = await device.ReadButtons(), memory = await device.ReadBackup() };
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "RS3-Ultra-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json", Filter = "Резервная копия JSON|*.json" };
            if (dialog.ShowDialog(this) == true) { File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(snapshot, Json)); StatusText.Text = "Резервная копия сохранена."; }
        } catch (Exception error) { ShowError(error); }
        finally { deviceGate.Release(); Busy(false); }
    }
}
