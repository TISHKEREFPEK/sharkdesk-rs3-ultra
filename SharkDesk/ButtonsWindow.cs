using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SharkDesk;

public sealed class ButtonsWindow : Window
{
    private const int MaxMacroSteps = 70;
    private sealed record ActionChoice(string Label, int Type, int Parameter)
    {
        public override string ToString() => Label;
    }

    private sealed class ButtonDraft
    {
        public required ActionChoice Action { get; set; }
        public required string Shortcut { get; set; }
        public required string MacroName { get; set; }
        public required string RepeatCount { get; set; }
        public required string FireCount { get; set; }
        public required string FireDelay { get; set; }
        public int RepeatMode { get; set; }
        public ObservableCollection<MacroStep> Steps { get; set; } = new();

        public string Fingerprint() => Action.Type switch
        {
            4 => $"4|{FireCount}|{FireDelay}",
            5 => $"5|{Shortcut.Trim()}",
            6 => JsonSerializer.Serialize(new { RepeatMode, Repeats = RepeatMode == 0 ? RepeatCount : "", Name = MacroName.Trim(), Steps }),
            _ => $"{Action.Type}|{Action.Parameter}"
        };
    }

    private readonly ButtonDraft[] drafts;
    private ButtonAssignment[] savedAssignments;
    private readonly string[] savedFingerprints;
    private readonly ListBox buttons = new();
    private readonly ComboBox action = new();
    private readonly ComboBox repeatMode = new();
    private readonly TextBox shortcut = new();
    private readonly TextBox macroName = new();
    private readonly TextBox repeatCount = new();
    private readonly TextBox fireCount = new();
    private readonly TextBox fireDelay = new();
    private readonly DataGrid events = new();
    private readonly StackPanel shortcutPanel = new();
    private readonly StackPanel macroPanel = new();
    private readonly StackPanel firePanel = new();
    private readonly TextBlock selectedButton = new() { FontSize = 21, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock eventCount = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button apply = new() { Content = "Записать в мышь", IsEnabled = false };
    private readonly Button revert = new() { Content = "Отменить правки", IsEnabled = false };
    private readonly Button record = new() { Content = "Записать события" };
    private readonly Button capture = new() { Content = "Захватить сочетание" };
    private readonly Button addEvent = new() { Content = "Добавить строку" };
    private readonly Button addClick = new() { Content = "Добавить клик" };
    private readonly Button clear = new() { Content = "Очистить" };
    private readonly Button import = new() { Content = "Импорт…" };
    private readonly Button export = new() { Content = "Экспорт…" };
    private readonly List<ActionChoice> choices = new();
    private readonly List<TextBlock> summaries = new();
    private readonly List<TextBlock> markers = new();
    private readonly HashSet<Key> held = new();
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private int selected;
    private bool filling;
    private bool recording;
    private bool capturingShortcut;
    private bool writing;
    private long? lastEvent;

    public ButtonAssignment[]? Applied { get; private set; }
    internal int? OnboardProfile { get; init; }

    public ButtonsWindow(ButtonAssignment[] snapshot)
    {
        savedAssignments = MainWindow.CloneButtons(snapshot.OrderBy(button => button.Index).ToArray());
        BuildChoices();
        drafts = savedAssignments.Select(CreateDraft).ToArray();
        savedFingerprints = drafts.Select(draft => draft.Fingerprint()).ToArray();

        Title = "Кнопки и макросы • RS3 Ultra";
        Width = 870;
        Height = 660;
        MinWidth = 720;
        MinHeight = 500;
        MaxHeight = SystemParameters.WorkArea.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        Resources.MergedDictionaries.Add(Application.Current.MainWindow.Resources);
        SetResourceReference(BackgroundProperty, "PageBg");
        SetResourceReference(ForegroundProperty, "TextColor");
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");
        FontSize = 14;

        var root = new DockPanel { Margin = new Thickness(24, 20, 24, 20) };
        Content = root;

        var title = new TextBlock
        {
            Text = "Кнопки и макросы",
            FontSize = 27,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 18)
        };
        DockPanel.SetDock(title, Dock.Top);
        root.Children.Add(title);
        root.Children.Add(BuildFooter());

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(208) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        root.Children.Add(layout);
        layout.Children.Add(BuildButtonList());

        var editor = new StackPanel { Margin = new Thickness(20, 14, 20, 20) };
        scroll.Content = editor;
        var surface = new Border
        {
            Child = scroll,
            CornerRadius = new CornerRadius(12),
            VerticalAlignment = VerticalAlignment.Top,
            BorderThickness = new Thickness(1)
        };
        surface.SetResourceReference(Border.BackgroundProperty, "CardBg");
        surface.SetResourceReference(Border.BorderBrushProperty, "LineColor");
        Grid.SetColumn(surface, 1);
        layout.Children.Add(surface);

        editor.Children.Add(selectedButton);
        action.ItemsSource = choices;
        editor.Children.Add(Field("Действие", action));
        BuildShortcutPanel();
        BuildFirePanel();
        BuildMacroPanel();
        editor.Children.Add(shortcutPanel);
        editor.Children.Add(firePanel);
        editor.Children.Add(macroPanel);

        buttons.SelectionChanged += SelectButton;
        action.SelectionChanged += (_, _) =>
        {
            UpdatePanels();
            DraftEdited();
        };
        repeatMode.SelectionChanged += (_, _) =>
        {
            UpdateCaptureControls();
            DraftEdited();
        };
        foreach (var input in new[] { shortcut, macroName, repeatCount, fireCount, fireDelay })
            input.TextChanged += (_, _) => DraftEdited();

        events.CellEditEnding += (_, _) => Dispatcher.InvokeAsync(() => DraftEdited(), DispatcherPriority.Background);
        events.RowEditEnding += (_, _) => Dispatcher.InvokeAsync(() => DraftEdited(), DispatcherPriority.Background);
        events.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => DraftEdited()));
        events.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => DraftEdited()));
        events.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => DraftEdited()));

        buttons.SelectedIndex = 0;
        PreviewKeyDown += CaptureDown;
        PreviewKeyUp += CaptureUp;
        Deactivated += (_, _) =>
        {
            StopRecording();
            StopShortcutCapture();
        };
        Closing += ConfirmClose;
        Loaded += (_, _) => (buttons.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
        SetStatus("Назначения считаны с мыши.");
    }

    private Border BuildFooter()
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        revert.Margin = new Thickness(0, 0, 8, 0);
        revert.Click += (_, _) => RevertDrafts();
        actions.Children.Add(revert);
        apply.SetResourceReference(Control.BackgroundProperty, "Accent");
        apply.SetResourceReference(Control.ForegroundProperty, "OnAccent");
        apply.Click += Apply;
        actions.Children.Add(apply);

        var footer = new DockPanel();
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        status.FontSize = 12;
        status.Margin = new Thickness(0, 0, 12, 0);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        footer.Children.Add(status);

        var border = new Border
        {
            Child = footer,
            Margin = new Thickness(0, 16, 0, 0),
            Padding = new Thickness(0, 14, 0, 0),
            BorderThickness = new Thickness(0, 1, 0, 0)
        };
        border.SetResourceReference(Border.BorderBrushProperty, "LineColor");
        DockPanel.SetDock(border, Dock.Bottom);
        return border;
    }

    private StackPanel BuildButtonList()
    {
        var list = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        var label = Label("Кнопки мыши");
        label.Margin = new Thickness(8, 3, 0, 10);
        list.Children.Add(label);
        AutomationProperties.SetLabeledBy(buttons, label);

        buttons.BorderThickness = new Thickness(0);
        buttons.Background = Brushes.Transparent;
        buttons.SetResourceReference(Control.ForegroundProperty, "TextColor");
        buttons.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ScrollViewer.SetHorizontalScrollBarVisibility(buttons, ScrollBarVisibility.Disabled);
        var template = new ControlTemplate(typeof(ListBoxItem));
        var surface = new FrameworkElementFactory(typeof(Border), "Surface");
        surface.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        surface.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        surface.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        surface.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        surface.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        surface.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        template.VisualTree = surface;
        var pointer = new Trigger { Property = IsMouseOverProperty, Value = true };
        pointer.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("ButtonBg"), "Surface"));
        template.Triggers.Add(pointer);
        var selection = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selection.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("CardBg"), "Surface"));
        selection.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("LineColor"), "Surface"));
        template.Triggers.Add(selection);
        var focus = new Trigger { Property = IsKeyboardFocusWithinProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "Surface"));
        template.Triggers.Add(focus);

        for (int i = 0; i < drafts.Length; i++)
        {
            var name = new TextBlock
            {
                Text = ButtonAssignment.Label(i),
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var summary = Label("");
            summary.Margin = new Thickness(0, 3, 8, 0);
            summary.TextTrimming = TextTrimming.CharacterEllipsis;
            summary.TextWrapping = TextWrapping.NoWrap;
            summaries.Add(summary);

            var marker = new TextBlock { Text = "●", FontSize = 9, Margin = new Thickness(9, 4, 0, 0) };
            marker.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            markers.Add(marker);

            var labelGroup = new StackPanel();
            labelGroup.Children.Add(name);
            labelGroup.Children.Add(summary);
            var row = new DockPanel();
            DockPanel.SetDock(marker, Dock.Right);
            row.Children.Add(marker);
            row.Children.Add(labelGroup);

            var item = new ListBoxItem
            {
                Content = row,
                Padding = new Thickness(10, 9, 10, 9),
                Margin = new Thickness(0, 0, 0, 4),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                Template = template
            };
            buttons.Items.Add(item);
        }
        list.Children.Add(buttons);
        return list;
    }

    private void BuildShortcutPanel()
    {
        shortcutPanel.Margin = new Thickness(0, 10, 0, 0);
        var shortcutInput = new DockPanel();
        capture.Margin = new Thickness(8, 0, 0, 0);
        capture.Click += (_, _) => ToggleShortcutCapture();
        DockPanel.SetDock(capture, Dock.Right);
        shortcutInput.Children.Add(capture);
        shortcutInput.Children.Add(shortcut);
        shortcutPanel.Children.Add(Field("Клавиши", shortcut, shortcutInput));
        shortcutPanel.Children.Add(Label("Можно ввести вручную, например Ctrl+Shift+A или VolumeUp. До пяти клавиш."));
    }

    private void BuildFirePanel()
    {
        firePanel.Margin = new Thickness(0, 10, 0, 0);
        var fields = new UniformGrid { Columns = 2 };
        var count = Field("Число кликов", fireCount);
        count.Margin = new Thickness(0, 6, 8, 0);
        fields.Children.Add(count);
        fields.Children.Add(Field("Интервал, мс", fireDelay));
        firePanel.Children.Add(fields);
        firePanel.Children.Add(Label("От 1 до 3 кликов. 0 повторяет клик, пока кнопка зажата. Интервал от 10 до 255 мс."));
    }

    private void BuildMacroPanel()
    {
        macroPanel.Margin = new Thickness(0, 10, 0, 0);
        macroPanel.Children.Add(Field("Имя макроса", macroName));
        repeatMode.ItemsSource = new[]
        {
            "Заданное число раз",
            "Пока кнопка зажата",
            "До нажатия любой кнопки",
            "До повторного нажатия этой кнопки"
        };
        var repeatFields = new Grid();
        repeatFields.ColumnDefinitions.Add(new ColumnDefinition());
        repeatFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
        var mode = Field("Повтор", repeatMode);
        mode.Margin = new Thickness(0, 6, 8, 0);
        repeatFields.Children.Add(mode);
        var count = Field("Число повторов", repeatCount);
        Grid.SetColumn(count, 1);
        repeatFields.Children.Add(count);
        macroPanel.Children.Add(repeatFields);

        var eventsHeader = new DockPanel { Margin = new Thickness(0, 15, 0, 7) };
        eventCount.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        DockPanel.SetDock(eventCount, Dock.Right);
        eventsHeader.Children.Add(eventCount);
        eventsHeader.Children.Add(new TextBlock { Text = "Последовательность", FontWeight = FontWeights.SemiBold });

        events.AutoGenerateColumns = false;
        events.CanUserAddRows = false;
        events.CanUserDeleteRows = true;
        events.Height = 112;
        events.HeadersVisibility = DataGridHeadersVisibility.Column;
        events.RowHeaderWidth = 0;
        events.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        events.BorderThickness = new Thickness(1);
        events.SetResourceReference(Control.BorderBrushProperty, "LineColor");
        events.SetResourceReference(Control.BackgroundProperty, "CardBg");
        events.SetResourceReference(DataGrid.RowBackgroundProperty, "CardBg");
        events.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "LineColor");
        events.SetResourceReference(Control.ForegroundProperty, "TextColor");
        AutomationProperties.SetName(events, "События макроса");
        events.ColumnHeaderStyle = new Style(typeof(DataGridColumnHeader));
        events.ColumnHeaderStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("InputBg")));
        events.ColumnHeaderStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextColor")));
        events.ColumnHeaderStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));
        events.Columns.Add(new DataGridTextColumn
        {
            Header = "Клавиша",
            Binding = new Binding(nameof(MacroStep.Key)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            Width = new DataGridLength(1, DataGridLengthUnitType.Star)
        });
        events.Columns.Add(new DataGridCheckBoxColumn
        {
            Header = "Нажатие",
            Binding = new Binding(nameof(MacroStep.Down)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            Width = 86
        });
        events.Columns.Add(new DataGridTextColumn
        {
            Header = "Пауза, мс",
            Binding = new Binding(nameof(MacroStep.Delay)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            Width = 92
        });
        events.ToolTip = "Отметка «Нажатие» зажимает клавишу. Пустая клетка отпускает её. Пауза идёт после события.";

        var tools = new WrapPanel();
        record.Click += (_, _) => ToggleRecording();
        record.ToolTip = "Добавляет события в конец списка. Esc останавливает запись.";
        addEvent.Click += (_, _) => AddMacroRow();
        addClick.Click += (_, _) => AddMouseClick();
        clear.Click += (_, _) => ClearEvents();
        clear.ToolTip = "Удаляет все события этого макроса в редакторе.";
        import.Click += ImportMacro;
        export.Click += ExportMacro;
        foreach (var button in new[] { record, addEvent, addClick, clear, import, export })
        {
            button.Margin = new Thickness(0, 0, 6, 6);
            button.Padding = new Thickness(9, 7, 9, 7);
            tools.Children.Add(button);
        }
        macroPanel.Children.Add(eventsHeader);
        macroPanel.Children.Add(tools);
        macroPanel.Children.Add(events);
    }

    private static StackPanel Field(string title, Control input, UIElement? contents = null)
    {
        var field = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var label = Label(title);
        field.Children.Add(label);
        field.Children.Add(contents ?? input);
        AutomationProperties.SetLabeledBy(input, label);
        return field;
    }

    private static TextBlock Label(string text)
    {
        var label = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 5),
            FontSize = 12
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return label;
    }

    private void BuildChoices()
    {
        for (int i = 0; i < 5; i++)
            choices.Add(new(ButtonAssignment.Label(i), 1, 0x100 << i));

        choices.AddRange(new[]
        {
            new ActionChoice("Сочетание клавиш или мультимедиа", 5, 0),
            new("Макрос", 6, 0),
            new("Следующая ступень DPI", 2, 0x100),
            new("Увеличить DPI", 2, 0x200),
            new("Уменьшить DPI", 2, 0x300),
            new("Переключить частоту опроса", 7, 0),
            new("Переключить подсветку", 8, 0),
            new("Переключить профиль мыши", 9, 0),
            new("Повторять левый клик", 4, 0),
            new("Прокрутка влево", 3, 0x100),
            new("Прокрутка вправо", 3, 0x200),
            new("Прокрутка вверх", 11, 0x100),
            new("Прокрутка вниз", 11, 0x200),
            new("Перетаскивание и прокрутка", 15, 0),
            new("Отключить кнопку", 0, 0)
        });
    }

    private ButtonDraft CreateDraft(ButtonAssignment assignment)
    {
        var option = choices.FirstOrDefault(choice =>
            choice.Type == assignment.Type && (choice.Type is 4 or 5 or 6 || choice.Parameter == assignment.Parameter));
        if (option == null)
        {
            option = new ActionChoice($"Действие из прошивки ({assignment.Type:X}/{assignment.Parameter:X4})", assignment.Type, assignment.Parameter);
            choices.Add(option);
            action.Items.Refresh();
        }

        int repeat = assignment.Type == 6 ? assignment.Parameter & 255 : 1;
        return new ButtonDraft
        {
            Action = option,
            Shortcut = assignment.Shortcut,
            MacroName = assignment.Macro?.Name ?? "Макрос " + (assignment.Index + 1),
            RepeatMode = repeat switch { 254 => 1, 255 => 2, 253 => 3, _ => 0 },
            RepeatCount = (repeat is >= 1 and <= 250 ? repeat : 1).ToString(),
            FireCount = (assignment.Type == 4 ? assignment.Parameter >> 8 : 1).ToString(),
            FireDelay = (assignment.Type == 4 ? assignment.Parameter & 255 : 50).ToString(),
            Steps = new(assignment.Macro?.Steps.Select(step => new MacroStep { Key = step.Key, Down = step.Down, Delay = step.Delay }) ?? Enumerable.Empty<MacroStep>())
        };
    }

    private void SelectButton(object sender, SelectionChangedEventArgs args)
    {
        int index = buttons.SelectedIndex;
        if (filling || index < 0)
            return;
        StopRecording();
        StopShortcutCapture();
        if (action.SelectedItem != null && !CommitMacroGrid())
        {
            filling = true;
            buttons.SelectedIndex = selected;
            filling = false;
            SetStatus("Исправь значение в таблице. Пауза должна быть целым числом.");
            return;
        }
        StoreDraft();
        selected = index;
        Fill();
        SetStatus(DraftStatus());
    }

    private void Fill()
    {
        filling = true;
        var draft = drafts[selected];
        selectedButton.Text = ButtonAssignment.Label(selected);
        action.SelectedItem = draft.Action;
        shortcut.Text = draft.Shortcut;
        macroName.Text = draft.MacroName;
        repeatMode.SelectedIndex = draft.RepeatMode;
        repeatCount.Text = draft.RepeatCount;
        fireCount.Text = draft.FireCount;
        fireDelay.Text = draft.FireDelay;
        if (events.ItemsSource is ObservableCollection<MacroStep> previous)
            previous.CollectionChanged -= StepsChanged;
        events.ItemsSource = draft.Steps;
        draft.Steps.CollectionChanged += StepsChanged;
        scroll.ScrollToTop();
        filling = false;
        UpdatePanels();
        UpdateState();
    }

    private void UpdatePanels()
    {
        if (action.SelectedItem is not ActionChoice choice)
            return;
        shortcutPanel.Visibility = choice.Type == 5 ? Visibility.Visible : Visibility.Collapsed;
        macroPanel.Visibility = choice.Type == 6 ? Visibility.Visible : Visibility.Collapsed;
        firePanel.Visibility = choice.Type == 4 ? Visibility.Visible : Visibility.Collapsed;
        if (choice.Type != 6)
            StopRecording();
        if (choice.Type != 5)
            StopShortcutCapture();
    }

    private void StoreDraft()
    {
        if (filling || action.SelectedItem is not ActionChoice choice)
            return;
        var draft = drafts[selected];
        draft.Action = choice;
        draft.Shortcut = shortcut.Text;
        draft.MacroName = macroName.Text;
        draft.RepeatMode = repeatMode.SelectedIndex;
        draft.RepeatCount = repeatCount.Text;
        draft.FireCount = fireCount.Text;
        draft.FireDelay = fireDelay.Text;
    }

    private void StepsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => DraftEdited();

    private void DraftEdited()
    {
        if (filling || action.SelectedItem == null)
            return;
        StoreDraft();
        UpdateState();
        if (!recording && !capturingShortcut && !writing)
            SetStatus(DraftStatus());
    }

    private bool HasChanges() => drafts.Where((draft, index) => draft.Fingerprint() != savedFingerprints[index]).Any();

    private string DraftStatus() => HasChanges() ? "Есть правки. Запиши их в память мыши." : "Правок нет.";

    private void UpdateState()
    {
        for (int i = 0; i < drafts.Length; i++)
        {
            var draft = drafts[i];
            summaries[i].Text = draft.Action.Type switch
            {
                5 when !string.IsNullOrWhiteSpace(draft.Shortcut) => draft.Shortcut,
                6 => draft.MacroName,
                1 when draft.Action.Parameter == 0x100 << i => "Обычное действие",
                _ => draft.Action.Label
            };
            bool changed = draft.Fingerprint() != savedFingerprints[i];
            markers[i].Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(buttons.Items[i] as ListBoxItem,
                $"{ButtonAssignment.Label(i)}, {summaries[i].Text}" + (changed ? ", есть правки" : ""));
        }
        bool dirty = HasChanges();
        revert.IsEnabled = dirty && !writing && !recording && !capturingShortcut;
        apply.IsEnabled = dirty && !writing && !recording && !capturingShortcut;
        UpdateCaptureControls();
    }

    private void UpdateCaptureControls()
    {
        repeatCount.IsEnabled = repeatMode.SelectedIndex == 0;
        if (drafts.Length == 0)
            return;
        int count = drafts[selected].Steps.Count;
        eventCount.Text = $"{count} / {MaxMacroSteps}";
        addEvent.IsEnabled = !recording && count < MaxMacroSteps;
        addClick.IsEnabled = !recording && count <= MaxMacroSteps - 2;
        clear.IsEnabled = !recording && count > 0;
        import.IsEnabled = !recording;
        export.IsEnabled = !recording && count > 0;
        events.IsReadOnly = recording;
    }

    private void SetStatus(string message) => status.Text = message;

    private void RevertDrafts()
    {
        if (writing)
            return;
        events.CancelEdit(DataGridEditingUnit.Cell);
        events.CancelEdit(DataGridEditingUnit.Row);
        for (int i = 0; i < drafts.Length; i++)
            drafts[i] = CreateDraft(savedAssignments[i]);
        Fill();
        SetStatus("Восстановлены последние сохранённые назначения.");
    }

    private void ConfirmClose(object? sender, CancelEventArgs args)
    {
        if (writing)
        {
            args.Cancel = true;
            return;
        }
        StopRecording();
        StopShortcutCapture();
        bool validRow = CommitMacroGrid();
        StoreDraft();
        if ((HasChanges() || !validRow) &&
            MessageBox.Show(this, "Закрыть редактор и отбросить правки?", "Кнопки и макросы",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            args.Cancel = true;
    }

    private bool CommitMacroGrid() =>
        events.CommitEdit(DataGridEditingUnit.Cell, true) && events.CommitEdit(DataGridEditingUnit.Row, true);

    private static MouseMacro ReadMacro(ButtonDraft draft)
    {
        string name = draft.MacroName.Trim();
        if (Encoding.UTF8.GetByteCount(name) is < 1 or > 30)
            throw new ArgumentException("Введи имя макроса до 30 байт, примерно 15 букв кириллицей.");
        if (draft.Steps.Count is < 1 or > MaxMacroSteps)
            throw new ArgumentException($"Запиши от 1 до {MaxMacroSteps} событий макроса.");
        var macro = new MouseMacro { Name = name, Steps = draft.Steps.ToList() };
        HubCodec.EncodeMacro(macro);
        return macro;
    }

    private ButtonAssignment BuildAssignment(int index)
    {
        var draft = drafts[index];
        var assignment = new ButtonAssignment
        {
            Index = index,
            Type = draft.Action.Type,
            Parameter = draft.Action.Parameter
        };
        switch (assignment.Type)
        {
            case 4:
                if (!int.TryParse(draft.FireCount, out int count) || count is < 0 or > 3 ||
                    !int.TryParse(draft.FireDelay, out int delay) || delay is < 10 or > 255)
                    throw new ArgumentException("Укажи от 0 до 3 кликов и интервал от 10 до 255 мс.");
                assignment.Parameter = count << 8 | delay;
                break;
            case 5:
                assignment.Shortcut = draft.Shortcut.Trim();
                if (savedAssignments[index].Type == 5)
                    assignment.Parameter = savedAssignments[index].Parameter;
                HubCodec.EncodeShortcut(assignment.Shortcut);
                break;
            case 6:
                int repeats = draft.RepeatMode switch
                {
                    1 => 254,
                    2 => 255,
                    3 => 253,
                    _ => NumberOfRepeats(draft.RepeatCount)
                };
                assignment.Parameter = index << 8 | repeats;
                assignment.Macro = ReadMacro(draft);
                break;
        }
        return assignment;
    }

    private static int NumberOfRepeats(string value)
    {
        if (!int.TryParse(value, out int count) || count is < 1 or > 250)
            throw new ArgumentException("Укажи число повторов от 1 до 250.");
        return count;
    }

    private async void Apply(object sender, RoutedEventArgs args)
    {
        if (writing || recording || capturingShortcut || !HasChanges())
            return;
        if (!CommitMacroGrid())
        {
            SetStatus("Исправь значение в таблице. Пауза должна быть целым числом.");
            return;
        }
        StoreDraft();
        int index = 0;
        var assignments = new ButtonAssignment[drafts.Length];
        try
        {
            for (; index < assignments.Length; index++)
                assignments[index] = BuildAssignment(index);
            HubCodec.ValidateButtons(assignments);
        }
        catch (ArgumentException error)
        {
            if (index < assignments.Length)
                buttons.SelectedIndex = index;
            SetStatus(error.Message);
            return;
        }

        writing = true;
        buttons.IsEnabled = scroll.IsEnabled = false;
        apply.Content = "Запись…";
        UpdateState();
        SetStatus("Сохраняю назначения в памяти мыши…");
        try
        {
            if (Process.GetProcessesByName("ATTACK  SHARK MOUSE HUB").Any())
                throw new IOException("Закрой официальный HUB и повтори запись.");
            using var device = await MouseDevice.Connect();
            if (OnboardProfile is int profile && await device.ReadOnboardProfile() != profile)
                throw new IOException("Активный профиль мыши изменился. Открой редактор кнопок заново.");
            await device.ApplyButtons(assignments);
            Applied = MainWindow.CloneButtons(assignments);
            savedAssignments = MainWindow.CloneButtons(assignments);
            for (int i = 0; i < drafts.Length; i++)
                savedFingerprints[i] = drafts[i].Fingerprint();
            SetStatus("Назначения записаны и проверены.");
        }
        catch (Exception error)
        {
            SetStatus(error.Message);
        }
        finally
        {
            writing = false;
            buttons.IsEnabled = scroll.IsEnabled = true;
            apply.Content = "Записать в мышь";
            UpdateState();
        }
    }

    private void ImportMacro(object sender, RoutedEventArgs args)
    {
        try
        {
            if (!CommitMacroGrid())
                throw new ArgumentException("Исправь значение паузы в таблице.");
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Макрос SharkDesk (*.json)|*.json" };
            if (dialog.ShowDialog(this) != true)
                return;
            var macro = JsonSerializer.Deserialize<MouseMacro>(File.ReadAllText(dialog.FileName))
                ?? throw new ArgumentException("В файле нет макроса.");
            HubCodec.EncodeMacro(macro);
            StoreDraft();
            drafts[selected].MacroName = macro.Name;
            drafts[selected].Steps = new(macro.Steps);
            Fill();
            SetStatus("Макрос загружен. Запиши его в мышь, чтобы использовать.");
        }
        catch (Exception error)
        {
            SetStatus(error.Message);
        }
    }

    private void ExportMacro(object sender, RoutedEventArgs args)
    {
        try
        {
            if (!CommitMacroGrid())
                throw new ArgumentException("Исправь значение паузы в таблице.");
            StoreDraft();
            var macro = ReadMacro(drafts[selected]);
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Макрос SharkDesk (*.json)|*.json",
                FileName = "RS3-Ultra-macro.json"
            };
            if (dialog.ShowDialog(this) != true)
                return;
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(macro, new JsonSerializerOptions { WriteIndented = true }));
            SetStatus("Макрос экспортирован.");
        }
        catch (Exception error)
        {
            SetStatus(error.Message);
        }
    }

    private void AddMouseClick()
    {
        if (!CommitMacroGrid())
            return;
        var steps = drafts[selected].Steps;
        if (steps.Count > MaxMacroSteps - 2)
            return;
        steps.Add(new MacroStep { Key = "MouseLeft", Down = true, Delay = 20 });
        steps.Add(new MacroStep { Key = "MouseLeft", Down = false, Delay = 20 });
        events.ScrollIntoView(steps[^1]);
    }

    private void AddMacroRow()
    {
        if (!CommitMacroGrid() || drafts[selected].Steps.Count >= MaxMacroSteps)
            return;
        var step = new MacroStep();
        drafts[selected].Steps.Add(step);
        events.ScrollIntoView(step);
        events.SelectedItem = step;
        events.CurrentCell = new DataGridCellInfo(step, events.Columns[0]);
        events.BeginEdit();
    }

    private void ClearEvents()
    {
        events.CancelEdit(DataGridEditingUnit.Cell);
        events.CancelEdit(DataGridEditingUnit.Row);
        drafts[selected].Steps.Clear();
    }

    private void ToggleRecording()
    {
        if (recording)
        {
            StopRecording();
            SetStatus(DraftStatus());
            return;
        }
        if (!CommitMacroGrid())
        {
            SetStatus("Исправь значение паузы в таблице.");
            return;
        }
        if (drafts[selected].Steps.Count > MaxMacroSteps - 2)
        {
            SetStatus($"Освободи два места из {MaxMacroSteps}, чтобы продолжить запись.");
            return;
        }
        recording = true;
        held.Clear();
        record.Content = "Остановить запись";
        lastEvent = null;
        record.Focus();
        UpdateState();
        SetStatus("Запись активна. Нажимай клавиши. Esc завершает запись.");
    }

    private void StopRecording()
    {
        if (!recording)
            return;
        foreach (Key key in held)
            AppendKey(key, false);
        held.Clear();
        recording = false;
        record.Content = "Записать события";
        UpdateState();
        SetStatus(DraftStatus());
    }

    private void ToggleShortcutCapture()
    {
        if (capturingShortcut)
        {
            StopShortcutCapture();
            return;
        }
        capturingShortcut = true;
        capture.Content = "Отменить захват";
        capture.Focus();
        UpdateState();
        SetStatus("Нажми нужное сочетание. Esc отменяет захват.");
    }

    private void StopShortcutCapture()
    {
        if (!capturingShortcut)
            return;
        capturingShortcut = false;
        capture.Content = "Захватить сочетание";
        UpdateState();
        SetStatus(DraftStatus());
    }

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num" + ((int)key - (int)Key.NumPad0),
        Key.OemMinus => "Minus",
        Key.OemPlus => "Plus",
        Key.OemComma => "Comma",
        Key.OemPeriod => "Period",
        Key.OemQuestion => "Slash",
        Key.Oem1 => "Semicolon",
        Key.OemQuotes => "Quote",
        Key.OemOpenBrackets => "LeftBracket",
        Key.OemCloseBrackets => "RightBracket",
        Key.OemPipe => "Backslash",
        Key.OemTilde => "Tilde",
        _ => key.ToString()
    };

    private static readonly Key[] Modifiers =
    {
        Key.LeftCtrl, Key.RightCtrl, Key.LeftShift, Key.RightShift, Key.LeftAlt, Key.RightAlt, Key.LWin, Key.RWin
    };

    private void CaptureDown(object sender, KeyEventArgs args)
    {
        if (!recording && !capturingShortcut)
        {
            if (args.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && apply.IsEnabled)
            {
                args.Handled = true;
                Apply(apply, new RoutedEventArgs());
            }
            return;
        }
        args.Handled = true;
        Key key = args.Key == Key.System ? args.SystemKey : args.Key;
        if (key == Key.Escape)
        {
            StopRecording();
            StopShortcutCapture();
            return;
        }
        if (args.IsRepeat)
            return;

        try
        {
            if (capturingShortcut)
            {
                if (Modifiers.Contains(key))
                    return;
                var keys = Modifiers.Where(Keyboard.IsKeyDown).Append(key).Select(value => HidKeys.Parse(KeyName(value)));
                string chord = string.Join('+', keys.Select(value => HidKeys.Name(value.Type, value.Value)));
                HubCodec.EncodeShortcut(chord);
                shortcut.Text = chord;
                StopShortcutCapture();
                return;
            }

            HidKeys.Parse(KeyName(key));
            if (held.Contains(key))
                return;
            if (drafts[selected].Steps.Count + held.Count + 2 > MaxMacroSteps)
            {
                StopRecording();
                SetStatus($"Достигнут предел в {MaxMacroSteps} событий.");
                return;
            }
            held.Add(key);
            AppendKey(key, true);
        }
        catch (ArgumentException error)
        {
            SetStatus(error.Message);
        }
    }

    private void CaptureUp(object sender, KeyEventArgs args)
    {
        if (!recording && !capturingShortcut)
            return;
        args.Handled = true;
        Key key = args.Key == Key.System ? args.SystemKey : args.Key;
        if (recording && held.Remove(key))
            AppendKey(key, false);
    }

    private void AppendKey(Key key, bool down)
    {
        var steps = drafts[selected].Steps;
        long now = Stopwatch.GetTimestamp();
        if (steps.Count > 0 && lastEvent.HasValue)
            steps[^1].Delay = (int)Math.Clamp(Stopwatch.GetElapsedTime(lastEvent.Value, now).TotalMilliseconds, 0, 65535);
        var step = new MacroStep { Key = KeyName(key), Down = down, Delay = 10 };
        steps.Add(step);
        lastEvent = now;
        events.Items.Refresh();
        events.ScrollIntoView(step);
    }
}
