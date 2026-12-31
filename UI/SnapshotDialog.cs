using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskFreeze.Models;
using DeskFreeze.Services;
using DeskFreeze.UI.Views;
using WpfCursors = System.Windows.Input.Cursors;
using WpfImage = System.Windows.Controls.Image;
using WpfKey = System.Windows.Input.Key;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace DeskFreeze.UI;

public sealed class SnapshotDialog : Window
{
    public const int SectionApps = 0;
    public const int SectionFolders = 1;
    public const int SectionUrls = 2;
    public const int SectionNotesFiles = 3;
    public const int SectionSavedSnapshots = 4;
    public const int SectionSettings = 5;

    private readonly AppSettings _settings;
    private readonly Func<string?> _editQuickFreezeHotkey;
    private readonly Action _onRequestExit;

    private readonly FreezeView _freezeView;
    private readonly SavedSnapshotsView _savedView;
    private readonly SettingsView _settingsView;

    private readonly Border _navAppsBtn;
    private readonly Border _navFoldersBtn;
    private readonly Border _navUrlsBtn;
    private readonly Border _navNotesBtn;
    private readonly Border _navSavedBtn;
    private readonly Border _navSettingsBtn;

    private readonly TextBlock _navAppsCount;
    private readonly TextBlock _navFoldersCount;
    private readonly TextBlock _navUrlsCount;
    private readonly TextBlock _navNotesCount;
    private readonly TextBlock _navSavedCount;
    private readonly TextBlock _quickHotkeyText;

    private int _currentSection;

    internal int CurrentSection => _currentSection;
    public bool AllowRealClose { get; set; }

    public SnapshotDialog(
        CaptureResult initialCapture,
        Func<CaptureResult> recaptureFunc,
        ISnapshotStorage storage,
        SystemIntegrationService systemIntegration,
        AppSettings settings,
        Action<AppSettings> onSettingsChanged,
        Func<string, string?, string?> hotkeyConflictChecker,
        Func<string?> editQuickFreezeHotkey,
        Action<WorkspaceSnapshot> onSaveSnapshot,
        Action<WorkspaceSnapshot, bool> onRestoreSnapshot,
        Action<WorkspaceSnapshot> onAssignSnapshotHotkey,
        Action<WorkspaceSnapshot> onDeleteSnapshot,
        Action onQuickFreeze,
        Action onOpenSnapshotsFolder,
        Action onRequestExit)
    {
        _settings = settings;
        _editQuickFreezeHotkey = editQuickFreezeHotkey;
        _onRequestExit = onRequestExit;

        Title = "DeskFreeze — Çalışma Bağlamı Kontrol Merkezi";
        Width = 960;
        Height = 700;
        MinWidth = 640;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WpfTheme.ApplyWindowChrome(this);

        var shell = new Grid();
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(226) });
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // LEFT SIDEBAR
        var sidebar = new Border
        {
            Background = WpfTheme.BgSidebar,
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(14, 18, 14, 14)
        };
        var sidebarGrid = new Grid();
        sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var brandRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(4, 0, 0, 20) };
        if (WpfTheme.AppLogo is not null)
        {
            brandRow.Children.Add(new WpfImage
            {
                Source = WpfTheme.AppLogo,
                Width = 30,
                Height = 30,
                Margin = new Thickness(0, 2, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        var brandTitles = new StackPanel();
        brandTitles.Children.Add(new TextBlock { Text = "DeskFreeze", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = WpfTheme.TextPrimary });
        brandTitles.Children.Add(new TextBlock { Text = "Çalışma bağlamını dondur", FontSize = 11, Foreground = WpfTheme.TextSecondary });
        brandRow.Children.Add(brandTitles);

        var navStack = new StackPanel();
        navStack.Children.Add(CreateNavGroupHeader("ÇALIŞMA ALANINI DONDUR"));
        (_navAppsBtn, _navAppsCount) = CreateNavItem("Uygulamalar", () => NavigateToSection(SectionApps));
        (_navFoldersBtn, _navFoldersCount) = CreateNavItem("Klasörler", () => NavigateToSection(SectionFolders));
        (_navUrlsBtn, _navUrlsCount) = CreateNavItem("Web Siteleri", () => NavigateToSection(SectionUrls));
        (_navNotesBtn, _navNotesCount) = CreateNavItem("Not & Dosyalar", () => NavigateToSection(SectionNotesFiles));
        navStack.Children.Add(_navAppsBtn);
        navStack.Children.Add(_navFoldersBtn);
        navStack.Children.Add(_navUrlsBtn);
        navStack.Children.Add(_navNotesBtn);

        navStack.Children.Add(new Border { Height = 1, Background = WpfTheme.BorderSubtle, Margin = new Thickness(4, 10, 4, 12) });
        navStack.Children.Add(CreateNavGroupHeader("YÖNETİM"));
        (_navSavedBtn, _navSavedCount) = CreateNavItem("Kayıtlı Snapshotlar", () => NavigateToSection(SectionSavedSnapshots));
        (_navSettingsBtn, _) = CreateNavItem("Ayarlar", () => NavigateToSection(SectionSettings), showCountPill: false);
        navStack.Children.Add(_navSavedBtn);
        navStack.Children.Add(_navSettingsBtn);

        _quickHotkeyText = new TextBlock
        {
            Text = _settings.QuickFreezeHotkey,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.Accent,
            Margin = new Thickness(0, 3, 0, 0)
        };
        var hotkeyStack = new StackPanel();
        hotkeyStack.Children.Add(new TextBlock { Text = "Hızlı Dondur Kısayolu", FontSize = 11, Foreground = WpfTheme.TextSecondary });
        hotkeyStack.Children.Add(_quickHotkeyText);

        var quickHotkeyCard = new Border
        {
            Background = WpfTheme.BgCard,
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Cursor = WpfCursors.Hand,
            ToolTip = "Hızlı Dondur kısayolunu değiştirmek için tıklayın",
            Child = hotkeyStack
        };
        quickHotkeyCard.MouseEnter += (_, _) => quickHotkeyCard.Background = WpfTheme.BgCardHover;
        quickHotkeyCard.MouseLeave += (_, _) => quickHotkeyCard.Background = WpfTheme.BgCard;
        quickHotkeyCard.MouseLeftButtonUp += (_, _) => HandleQuickFreezeHotkeyEdit();

        Grid.SetRow(brandRow, 0);
        Grid.SetRow(navStack, 1);
        Grid.SetRow(quickHotkeyCard, 2);
        sidebarGrid.Children.Add(brandRow);
        sidebarGrid.Children.Add(navStack);
        sidebarGrid.Children.Add(quickHotkeyCard);
        sidebar.Child = sidebarGrid;

        // RIGHT CONTENT HOST (3 modular views)
        _freezeView = new FreezeView(
            this,
            initialCapture,
            recaptureFunc,
            hotkeyConflictChecker,
            snapshot =>
            {
                onSaveSnapshot(snapshot);
                RefreshSavedSnapshots();
                NavigateToSection(SectionSavedSnapshots);
            },
            Close,
            (apps, folders, urls, files) =>
            {
                _navAppsCount.Text = apps.ToString();
                _navFoldersCount.Text = folders.ToString();
                _navUrlsCount.Text = urls.ToString();
                _navNotesCount.Text = files.ToString();
            });

        _savedView = new SavedSnapshotsView(
            storage,
            onRestoreSnapshot,
            snap =>
            {
                _freezeView.LoadSnapshotForEditing(snap);
                NavigateToSection(SectionApps);
            },
            onAssignSnapshotHotkey,
            onDeleteSnapshot,
            onQuickFreeze,
            onOpenSnapshotsFolder,
            count => _navSavedCount.Text = count.ToString());

        _settingsView = new SettingsView(
            systemIntegration,
            settings,
            onSettingsChanged,
            HandleQuickFreezeHotkeyEdit,
            onOpenSnapshotsFolder);

        var contentHost = new Grid { Margin = new Thickness(24, 20, 24, 18) };
        contentHost.Children.Add(_freezeView);
        contentHost.Children.Add(_savedView);
        contentHost.Children.Add(_settingsView);

        Grid.SetColumn(sidebar, 0);
        Grid.SetColumn(contentHost, 1);
        shell.Children.Add(sidebar);
        shell.Children.Add(contentHost);
        Content = shell;

        PreviewKeyDown += OnDialogPreviewKeyDown;
        Closing += (_, _) =>
        {
            if (!AllowRealClose && !_settings.MinimizeToTrayOnClose)
            {
                _onRequestExit();
            }
        };
        Closed += (_, _) => _freezeView.ClearTransientData();

        RefreshSavedSnapshots();
        NavigateToSection(SectionApps);
    }

    private void OnDialogPreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.IsRepeat || _currentSection > SectionNotesFiles)
        {
            return;
        }

        var isF5 = e.Key == WpfKey.F5 && Keyboard.Modifiers == ModifierKeys.None;
        var isCtrlR = e.Key == WpfKey.R && Keyboard.Modifiers == ModifierKeys.Control;
        if (isF5 || isCtrlR)
        {
            e.Handled = true;
            _freezeView.TriggerRecapture();
        }
    }

    public void NavigateToSection(int index)
    {
        _currentSection = index;

        var isFreeze = index <= SectionNotesFiles;
        _freezeView.Visibility = isFreeze ? Visibility.Visible : Visibility.Collapsed;
        _savedView.Visibility = index == SectionSavedSnapshots ? Visibility.Visible : Visibility.Collapsed;
        _settingsView.Visibility = index == SectionSettings ? Visibility.Visible : Visibility.Collapsed;

        if (isFreeze)
        {
            _freezeView.ShowSubSection(index);
        }
        else if (index == SectionSavedSnapshots)
        {
            RefreshSavedSnapshots();
        }
        else if (index == SectionSettings)
        {
            _settingsView.RefreshSummary(_savedView.Refresh());
        }

        StyleNavItem(_navAppsBtn, index == SectionApps);
        StyleNavItem(_navFoldersBtn, index == SectionFolders);
        StyleNavItem(_navUrlsBtn, index == SectionUrls);
        StyleNavItem(_navNotesBtn, index == SectionNotesFiles);
        StyleNavItem(_navSavedBtn, index == SectionSavedSnapshots);
        StyleNavItem(_navSettingsBtn, index == SectionSettings);
    }

    public void RefreshSavedSnapshots()
    {
        var all = _savedView.Refresh();
        _settingsView.RefreshSummary(all);
    }

    public void RefreshLiveCaptureIfNotEditing() => _freezeView.RefreshLiveCaptureIfNotEditing();

    public void NotifySnapshotDeleted(string deletedSnapshotId)
    {
        _freezeView.NotifySnapshotDeleted(deletedSnapshotId);
        RefreshSavedSnapshots();
    }

    internal bool IsEditingSnapshot(string snapshotId) => _freezeView.IsEditingSnapshot(snapshotId);

    public void UpdateQuickFreezeHotkeyDisplay(string hotkey)
    {
        _quickHotkeyText.Text = hotkey;
        _settingsView.UpdateQuickHotkeyDisplay(hotkey);
    }

    private void HandleQuickFreezeHotkeyEdit()
    {
        var updated = _editQuickFreezeHotkey();
        if (!string.IsNullOrWhiteSpace(updated))
        {
            UpdateQuickFreezeHotkeyDisplay(updated);
            if (_currentSection == SectionSettings)
            {
                _settingsView.ShowSavedIndicator();
            }
        }
    }

    private static TextBlock CreateNavGroupHeader(string text) => new()
    {
        Text = text,
        FontSize = 10.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = WpfTheme.TextSecondary,
        Margin = new Thickness(10, 0, 0, 6)
    };

    private static (Border Button, TextBlock CountBadge) CreateNavItem(string label, Action onClick, bool showCountPill = true)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new TextBlock
        {
            Text = label,
            FontSize = 13.5,
            FontWeight = FontWeights.Medium,
            Foreground = WpfTheme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center
        };
        var countText = new TextBlock { Text = "0", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = WpfTheme.TextSecondary };

        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        if (showCountPill)
        {
            var pill = new Border
            {
                Background = WpfTheme.BgMain,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = countText
            };
            Grid.SetColumn(pill, 1);
            grid.Children.Add(pill);
        }

        var container = new Border
        {
            Background = System.Windows.Media.Brushes.Transparent,
            BorderBrush = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(3, 0, 0, 0),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 4),
            Cursor = WpfCursors.Hand,
            Focusable = true,
            FocusVisualStyle = null,
            Child = grid
        };
        container.MouseLeftButtonUp += (_, _) => onClick();
        container.KeyDown += (_, e) =>
        {
            if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space)
            {
                e.Handled = true;
                onClick();
            }
        };
        container.GotKeyboardFocus += (_, _) => { if (container.Tag is not true) container.Background = WpfTheme.BgCard; };
        container.LostKeyboardFocus += (_, _) => { if (container.Tag is not true) container.Background = System.Windows.Media.Brushes.Transparent; };
        container.MouseEnter += (_, _) => { if (container.Tag is not true) container.Background = WpfTheme.BgCard; };
        container.MouseLeave += (_, _) => { if (container.Tag is not true && !container.IsKeyboardFocused) container.Background = System.Windows.Media.Brushes.Transparent; };
        return (container, countText);
    }

    private static void StyleNavItem(Border nav, bool active)
    {
        nav.Tag = active;
        nav.Background = active ? WpfTheme.BgCard : System.Windows.Media.Brushes.Transparent;
        nav.BorderBrush = active ? WpfTheme.Accent : System.Windows.Media.Brushes.Transparent;
    }
}
