using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace FunctionRowRemapper.WpfPort;

public partial class MainWindow : Window
{
    sealed class ActionChoice
    {
        public string Label { get; init; } = "";
        public Mapping Value { get; init; } = new();
        public override string ToString() => Label;
    }

    sealed class KeyRow
    {
        public string Key { get; init; } = "";
        public string Summary { get; init; } = "";
        public int Index { get; init; }
    }

    static readonly string[] FunctionCategories = { "Normal behavior", "Disable this key", "Keyboard input", "Media and sound", "Open or run something", "Monitor controls", "Custom action" };
    static readonly string[] CustomCategories = { "Keyboard input", "Media and sound", "Open or run something", "Custom action" };
    readonly bool trayLaunch;
    readonly Forms.NotifyIcon tray = new();
    readonly Dictionary<int, CustomHotkey> registeredHotkeys = new();
    HwndSource? windowSource;
    Configuration saved = new();
    Configuration draft = new();
    UserPreferences preferences = new();
    KeyboardEngine? engine;
    int selectedKey;
    int selectedCustomHotkey = -1;
    bool customHotkeyPage;
    bool loading, forceExit;
    DdcMonitor[] monitors = Array.Empty<DdcMonitor>();

    public MainWindow(bool startInTray)
    {
        InitializeComponent();
        trayLaunch = startInTray;
        SourceInitialized += Window_SourceInitialized;
        CategoryBox.ItemsSource = FunctionCategories;
        preferences = UserPreferences.Load(UserPreferences.DefaultPath);
        try
        {
            if (File.Exists(ConfigStore.DefaultPath)) saved = ConfigStore.Load(ConfigStore.DefaultPath);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Saved setup could not be loaded. Shortcuts remain off; the original file was left untouched. " + ex.Message;
        }
        draft = saved.Copy();
        ConfigureTray();
        RefreshRows();
        loading = true;
        EnabledBox.IsChecked = saved.Enabled;
        loading = false;

        try
        {
            engine = new KeyboardEngine();
            engine.Error += message => Dispatcher.BeginInvoke(() => SetStatus(message, true));
            engine.EmergencyDisabled += () => Dispatcher.BeginInvoke(() =>
            {
                draft.Enabled = saved.Enabled = false;
                EnabledBox.IsChecked = false;
                try { ConfigStore.Save(ConfigStore.DefaultPath, saved); } catch { }
                SetStatus("Emergency pause activated. Shortcuts are off.", false);
            });
            engine.Apply(saved);
            ApplyCustomHotkeys(saved);
        }
        catch (Exception ex)
        {
            saved.Enabled = draft.Enabled = false;
            EnabledBox.IsChecked = false;
            SetStatus("KiWeave could not start its keyboard hook. Shortcuts are off. " + ex.Message, true);
        }

        if (trayLaunch && preferences.UseTray)
        {
            new WindowInteropHelper(this).EnsureHandle();
            Hide();
        }
        if (!trayLaunch || !preferences.UseTray) Show();
    }

    void ConfigureTray()
    {
        tray.Icon = Program.TrayIcon();
        tray.Text = "KiWeave";
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open KiWeave", null, (_, _) => Dispatcher.BeginInvoke(ShowWindow));
        menu.Items.Add("Pause / resume shortcuts", null, (_, _) => Dispatcher.BeginInvoke(ToggleEnabled));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit KiWeave", null, (_, _) => Dispatcher.BeginInvoke(ExitApp));
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Dispatcher.BeginInvoke(ShowWindow);
        tray.Visible = preferences.UseTray;
    }

    void RefreshRows()
    {
        KeyList.ItemsSource = customHotkeyPage
            ? (draft.CustomHotkeys ?? Array.Empty<CustomHotkey>()).Select((hotkey, i) => new KeyRow
                { Index = i, Key = HotkeyLabel(hotkey.Shortcut), Summary = hotkey.Summary }).ToArray()
            : Enumerable.Range(0, 12).Select(i => new KeyRow
                { Index = i, Key = "F" + (i + 1), Summary = draft.Mappings[i].Summary }).ToArray();
        KeyList.SelectedIndex = customHotkeyPage ? selectedCustomHotkey : selectedKey;
    }

    void KeyList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || KeyList.SelectedItem is not KeyRow row) return;
        if (customHotkeyPage && row.Index == selectedCustomHotkey || !customHotkeyPage && row.Index == selectedKey) return;
        CommitEditor();
        if (customHotkeyPage)
        {
            selectedCustomHotkey = row.Index;
            if (selectedCustomHotkey >= 0 && selectedCustomHotkey < draft.CustomHotkeys.Length)
            {
                CustomShortcutPanel.Visibility = Visibility.Visible;
                CustomShortcutBox.Text = draft.CustomHotkeys[selectedCustomHotkey].Shortcut;
                LoadEditor(draft.CustomHotkeys[selectedCustomHotkey].Action);
            }
        }
        else
        {
            selectedKey = row.Index;
            CustomShortcutPanel.Visibility = Visibility.Collapsed;
            LoadEditor(draft.Mappings[selectedKey]);
        }
    }

    void LoadEditor(Mapping mapping)
    {
        loading = true;
        SelectedKey.Text = customHotkeyPage && selectedCustomHotkey >= 0 && selectedCustomHotkey < draft.CustomHotkeys.Length
            ? HotkeyLabel(draft.CustomHotkeys[selectedCustomHotkey].Shortcut)
            : "F" + (selectedKey + 1);
        CategoryBox.ItemsSource = customHotkeyPage ? CustomCategories : FunctionCategories;
        CategoryBox.SelectedItem = CategoryFor(mapping);
        PopulateActionChoices(mapping);
        TargetBox.Text = mapping.Target;
        ArgumentsBox.Text = mapping.Arguments;
        WorkingDirectoryBox.Text = mapping.WorkingDirectory;
        MonitorStepBox.Text = Math.Clamp(mapping.MonitorStep, 1, 20).ToString();
        if (mapping.Kind == ActionKind.Monitor)
        {
            MonitorFields.Visibility = Visibility.Visible;
            TargetFields.Visibility = Visibility.Collapsed;
            MonitorControlBox.ItemsSource = DdcOperation.All;
            MonitorControlBox.SelectedItem = DdcOperation.Find(mapping.MonitorControl);
            MonitorBox.ItemsSource = monitors;
            MonitorBox.SelectedItem = monitors.FirstOrDefault(m => m.Id == mapping.MonitorId);
        }
        else
        {
            MonitorFields.Visibility = Visibility.Collapsed;
            TargetFields.Visibility = NeedsTarget(mapping.Kind) ? Visibility.Visible : Visibility.Collapsed;
            WorkingDirectoryFields.Visibility = NeedsWorkingDirectory(mapping.Kind) ? Visibility.Visible : Visibility.Collapsed;
        }
        loading = false;
    }

    void PopulateActionChoices(Mapping current)
    {
        int categoryIndex = Math.Max(0, CategoryBox.SelectedIndex);
        var choices = MainForm.ChoicesFor(categoryIndex, customHotkeyPage)
            .Where(c => c.Mapping.Kind != ActionKind.Conditional && c.Mapping.Kind != ActionKind.Sequence)
            .Select(c => new ActionChoice { Label = c.Label, Value = c.Mapping.Copy() }).ToList();
        ActionBox.ItemsSource = choices;
        ActionChoice? selected = choices.FirstOrDefault(c => SameAction(c.Value, current));
        if (selected?.Value.Kind == ActionKind.Monitor)
        {
            selected.Value.MonitorId = current.MonitorId;
            selected.Value.MonitorStep = current.MonitorStep;
        }
        ActionBox.SelectedItem = selected ?? choices.FirstOrDefault();
    }

    static bool SameAction(Mapping left, Mapping right) => left.Kind == right.Kind && (left.Kind == ActionKind.Monitor ? left.MonitorControl == right.MonitorControl : left.Target == right.Target);

    string CategoryFor(Mapping mapping) => mapping.Kind switch
    {
        ActionKind.PassThrough => "Normal behavior",
        ActionKind.Unbound => "Disable this key",
        ActionKind.SendKey or ActionKind.SendShortcut => customHotkeyPage ? CustomCategories[0] : FunctionCategories[2],
        ActionKind.Media => customHotkeyPage ? CustomCategories[1] : FunctionCategories[3],
        ActionKind.Application or ActionKind.FileOrFolder or ActionKind.WindowsShortcut or ActionKind.Command or ActionKind.Python or ActionKind.HttpRequest => customHotkeyPage ? CustomCategories[2] : FunctionCategories[4],
        ActionKind.Monitor => customHotkeyPage ? CustomCategories[3] : FunctionCategories[5],
        _ => customHotkeyPage ? CustomCategories[3] : FunctionCategories[6]
    };

    static bool NeedsTarget(ActionKind kind) => kind is ActionKind.SendKey or ActionKind.SendShortcut or ActionKind.Application or ActionKind.FileOrFolder or ActionKind.WindowsShortcut or ActionKind.Command or ActionKind.Python or ActionKind.HttpRequest;
    static bool NeedsWorkingDirectory(ActionKind kind) => kind is ActionKind.Application or ActionKind.Command or ActionKind.Python;

    void CommitEditor()
    {
        if (ActionBox.SelectedItem is not ActionChoice choice) return;
        Mapping mapping = choice.Value.Copy();
        if (mapping.Kind == ActionKind.Monitor)
        {
            Mapping existing = customHotkeyPage && selectedCustomHotkey >= 0 && selectedCustomHotkey < draft.CustomHotkeys.Length
                ? draft.CustomHotkeys[selectedCustomHotkey].Action : draft.Mappings[selectedKey];
            mapping.MonitorId = (MonitorBox.SelectedItem as DdcMonitor)?.Id ?? existing.MonitorId;
            if (MonitorControlBox.SelectedItem is DdcOperation operation) mapping.MonitorControl = operation.Id;
            if (!int.TryParse(MonitorStepBox.Text, out int step) || step < 1 || step > 20) step = 5;
            mapping.MonitorStep = step;
        }
        else if (NeedsTarget(mapping.Kind))
        {
            mapping.Target = TargetBox.Text.Trim();
            mapping.Arguments = mapping.Kind is ActionKind.Application or ActionKind.Command or ActionKind.Python or ActionKind.HttpRequest ? ArgumentsBox.Text : "";
            mapping.WorkingDirectory = NeedsWorkingDirectory(mapping.Kind) ? WorkingDirectoryBox.Text.Trim() : "";
        }
        if (customHotkeyPage)
        {
            if (selectedCustomHotkey < 0 || selectedCustomHotkey >= draft.CustomHotkeys.Length) return;
            draft.CustomHotkeys[selectedCustomHotkey] = new CustomHotkey
            {
                Shortcut = CustomShortcutBox.Text.Trim(),
                Action = mapping
            };
            KeyList.ItemsSource = draft.CustomHotkeys.Select((hotkey, i) => new KeyRow
                { Index = i, Key = HotkeyLabel(hotkey.Shortcut), Summary = hotkey.Summary }).ToArray();
            KeyList.SelectedIndex = selectedCustomHotkey;
        }
        else draft.Mappings[selectedKey] = mapping;
    }

    void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        var current = ActionBox.SelectedItem is ActionChoice selected ? selected.Value : new Mapping();
        PopulateActionChoices(current);
        if (ActionBox.SelectedItem is ActionChoice choice) LoadEditor(choice.Value);
    }

    void ActionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || ActionBox.SelectedItem is not ActionChoice choice) return;
        bool isMonitor = choice.Value.Kind == ActionKind.Monitor;
        MonitorFields.Visibility = isMonitor ? Visibility.Visible : Visibility.Collapsed;
        TargetFields.Visibility = NeedsTarget(choice.Value.Kind) ? Visibility.Visible : Visibility.Collapsed;
        WorkingDirectoryFields.Visibility = NeedsWorkingDirectory(choice.Value.Kind) ? Visibility.Visible : Visibility.Collapsed;
        if (isMonitor)
        {
            MonitorControlBox.ItemsSource = DdcOperation.All;
            MonitorControlBox.SelectedItem = DdcOperation.Find(choice.Value.MonitorControl);
            MonitorBox.ItemsSource = monitors;
        }
        else
        {
            TargetBox.Text = choice.Value.Target;
            ArgumentsBox.Text = choice.Value.Arguments;
            WorkingDirectoryBox.Text = choice.Value.WorkingDirectory;
        }
    }

    void MonitorBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!loading) CommitEditor(); }
    void MonitorControlBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!loading) CommitEditor(); }

    async void DetectMonitors_Click(object sender, RoutedEventArgs e)
    {
        DetectMonitors.IsEnabled = false;
        StatusText.Text = "Checking connected displays…";
        try
        {
            monitors = await Task.Run(() => DdcService.Shared.Scan());
            var selectedId = (MonitorBox.SelectedItem as DdcMonitor)?.Id;
            loading = true;
            MonitorBox.ItemsSource = monitors;
            MonitorBox.SelectedItem = monitors.FirstOrDefault(m => m.Id == selectedId) ?? monitors.FirstOrDefault();
            loading = false;
            StatusText.Text = monitors.Length == 0 ? "No compatible displays were found." : String.Join(" ", monitors.Select(m => m.Status));
            CommitEditor();
        }
        catch (Exception ex) { loading = false; SetStatus("Display check failed: " + ex.Message, true); }
        finally { DetectMonitors.IsEnabled = true; }
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        CommitEditor();
        try
        {
            if (customHotkeyPage)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (CustomHotkey hotkey in draft.CustomHotkeys)
                {
                    hotkey.Shortcut = HotkeyChord.Normalize(hotkey.Shortcut);
                    if (!seen.Add(hotkey.Shortcut)) throw new ArgumentException("Each custom shortcut needs a unique key combination.");
                }
            }
            draft.Enabled = engine?.Enabled ?? saved.Enabled;
            ConfigStore.Validate(draft, true);
            ConfigStore.Save(ConfigStore.DefaultPath, draft);
            engine?.Apply(draft);
            string[] registrationErrors = ApplyCustomHotkeys(draft);
            saved = draft.Copy();
            RefreshRows();
            SetStatus(registrationErrors.Length == 0
                ? "Saved changes to " + ConfigStore.DefaultPath
                : "Saved, but some custom shortcuts could not register: " + String.Join(" ", registrationErrors), registrationErrors.Length != 0);
        }
        catch (Exception ex) { SetStatus("Could not save: " + ex.Message, true); }
    }

    void EnabledBox_Click(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        bool enabled = EnabledBox.IsChecked == true;
        draft.Enabled = enabled;
        try
        {
            ConfigStore.Validate(draft, false);
            ConfigStore.Save(ConfigStore.DefaultPath, draft);
            engine?.Apply(draft);
            string[] registrationErrors = ApplyCustomHotkeys(draft);
            saved = draft.Copy();
            SetStatus(registrationErrors.Length > 0
                ? String.Join(" ", registrationErrors)
                : enabled ? "Shortcuts are on." : "Shortcuts are paused.", registrationErrors.Length > 0);
        }
        catch (Exception ex)
        {
            loading = true; EnabledBox.IsChecked = engine?.Enabled ?? saved.Enabled; loading = false;
            SetStatus("Could not change shortcut state: " + ex.Message, true);
        }
    }

    void ToggleEnabled()
    {
        EnabledBox.IsChecked = !(EnabledBox.IsChecked == true);
        EnabledBox_Click(EnabledBox, new RoutedEventArgs());
    }

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Settings", FontSize = 24, Margin = new Thickness(0, 0, 0, 16) });
        var startup = new CheckBox { Content = "Start with Windows", IsChecked = Startup.Enabled, Margin = new Thickness(0, 0, 0, 12) };
        var useTray = new CheckBox { Content = "Keep running in tray", IsChecked = preferences.UseTray, Margin = new Thickness(0, 0, 0, 16) };
        panel.Children.Add(startup); panel.Children.Add(useTray);
        var save = new Button { Content = "Save settings", HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(save);
        var dialog = new Window { Title = "KiWeave settings", Owner = this, Width = 380, Height = 220, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = (Brush)FindResource("Canvas"), Content = panel, ResizeMode = ResizeMode.NoResize };
        save.Click += (_, _) =>
        {
            try
            {
                Startup.Set(startup.IsChecked == true);
                preferences.UseTray = useTray.IsChecked == true;
                UserPreferences.Save(UserPreferences.DefaultPath, preferences);
                tray.Visible = preferences.UseTray;
                dialog.Close();
                SetStatus("Settings saved.", false);
            }
            catch (Exception ex) { SetStatus("Could not save settings: " + ex.Message, true); }
        };
        dialog.ShowDialog();
    }

    void FunctionKeys_Click(object sender, RoutedEventArgs e)
    {
        CommitEditor();
        customHotkeyPage = false;
        ListTitle.Text = "Your function row";
        CustomCommands.Visibility = Visibility.Collapsed;
        CustomShortcutPanel.Visibility = Visibility.Collapsed;
        PageTitle.Text = "Function keys";
        RefreshRows();
        LoadEditor(draft.Mappings[selectedKey]);
    }

    void CustomHotkeys_Click(object sender, RoutedEventArgs e)
    {
        CommitEditor();
        customHotkeyPage = true;
        ListTitle.Text = "Your shortcuts";
        CustomCommands.Visibility = Visibility.Visible;
        CustomShortcutPanel.Visibility = Visibility.Visible;
        PageTitle.Text = "Custom hotkeys";
        if (draft.CustomHotkeys.Length == 0) AddCustomHotkey();
        else
        {
            selectedCustomHotkey = Math.Clamp(selectedCustomHotkey, 0, draft.CustomHotkeys.Length - 1);
            RefreshRows();
            LoadCustomHotkeyEditor();
        }
    }

    void AddCustomHotkey_Click(object sender, RoutedEventArgs e) => AddCustomHotkey();

    void AddCustomHotkey()
    {
        if (draft.CustomHotkeys.Length >= 32) { SetStatus("KiWeave supports up to 32 custom shortcuts.", true); return; }
        CommitEditor();
        var hotkey = new CustomHotkey { Shortcut = "Ctrl+Alt+K", Action = new Mapping { Kind = ActionKind.SendShortcut } };
        draft.CustomHotkeys = draft.CustomHotkeys.Concat(new[] { hotkey }).ToArray();
        selectedCustomHotkey = draft.CustomHotkeys.Length - 1;
        RefreshRows();
        LoadCustomHotkeyEditor();
        SetStatus("Choose a unique shortcut and action, then save changes.", false);
    }

    void DuplicateCustomHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (selectedCustomHotkey < 0 || selectedCustomHotkey >= draft.CustomHotkeys.Length || draft.CustomHotkeys.Length >= 32) return;
        CommitEditor();
        var copy = draft.CustomHotkeys[selectedCustomHotkey].Copy();
        copy.Shortcut = "Ctrl+Alt+K";
        draft.CustomHotkeys = draft.CustomHotkeys.Concat(new[] { copy }).ToArray();
        selectedCustomHotkey = draft.CustomHotkeys.Length - 1;
        RefreshRows();
        LoadCustomHotkeyEditor();
        SetStatus("Copied as a template. Choose a different shortcut before saving.", false);
    }

    void RemoveCustomHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (selectedCustomHotkey < 0 || selectedCustomHotkey >= draft.CustomHotkeys.Length) return;
        draft.CustomHotkeys = draft.CustomHotkeys.Where((_, index) => index != selectedCustomHotkey).ToArray();
        selectedCustomHotkey = Math.Min(selectedCustomHotkey, draft.CustomHotkeys.Length - 1);
        RefreshRows();
        if (selectedCustomHotkey >= 0) LoadCustomHotkeyEditor();
        else
        {
            CustomShortcutBox.Clear();
            CategoryBox.SelectedIndex = 0;
            PopulateActionChoices(new Mapping());
            LoadEditor(new Mapping());
        }
    }

    void LoadCustomHotkeyEditor()
    {
        if (selectedCustomHotkey < 0 || selectedCustomHotkey >= draft.CustomHotkeys.Length) return;
        loading = true;
        CustomShortcutBox.Text = draft.CustomHotkeys[selectedCustomHotkey].Shortcut;
        loading = false;
        LoadEditor(draft.CustomHotkeys[selectedCustomHotkey].Action);
    }

    static string HotkeyLabel(string shortcut) => String.IsNullOrWhiteSpace(shortcut) ? "New shortcut" : shortcut;

    void Window_SourceInitialized(object? sender, EventArgs e)
    {
        windowSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        windowSource?.AddHook(WindowMessageHook);
        if (windowSource != null) ApplyCustomHotkeys(saved);
    }

    IntPtr WindowMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmHotkey = 0x0312;
        if (message == WmHotkey && registeredHotkeys.TryGetValue(wParam.ToInt32(), out CustomHotkey? hotkey))
        {
            handled = true;
            if (engine == null || !engine.TriggerCustomHotkey(hotkey.Shortcut))
                SetStatus("The shortcut fired, but its action could not run while shortcuts are paused or busy.", true);
        }
        return IntPtr.Zero;
    }

    string[] ApplyCustomHotkeys(Configuration configuration)
    {
        if (windowSource == null) return Array.Empty<string>();
        return HotkeyRegistration.Apply(configuration, windowSource.Handle, registeredHotkeys,
            configuration.Enabled, false, Native.RegisterHotKey,
            Native.UnregisterHotKey, Marshal.GetLastWin32Error);
    }
    void More_Click(object sender, RoutedEventArgs e) => SetStatus("More tools are being ported from the existing public app.", false);
    void HideToTray_Click(object sender, RoutedEventArgs e) { if (preferences.UseTray) Hide(); else SetStatus("Turn on Keep running in tray in Settings first.", true); }
    void ShowWindow() { Show(); WindowState = WindowState.Normal; Activate(); }

    void ExitApp()
    {
        forceExit = true;
        tray.Visible = false;
        engine?.Dispose();
        Close();
        Application.Current.Shutdown();
    }

    void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!forceExit && preferences.UseTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        tray.Visible = false;
        foreach (int id in registeredHotkeys.Keys.ToArray()) Native.UnregisterHotKey(windowSource?.Handle ?? IntPtr.Zero, id);
        registeredHotkeys.Clear();
        windowSource?.RemoveHook(WindowMessageHook);
        engine?.Dispose();
        tray.Dispose();
    }

    void SetStatus(string message, bool error)
    {
        StatusText.Text = message;
        FooterText.Text = error ? "Needs attention" : "Ready";
        FooterText.Foreground = error ? Brushes.OrangeRed : (Brush)FindResource("Muted");
    }
}
