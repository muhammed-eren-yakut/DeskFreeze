using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using DeskFreeze.Models;
using DeskFreeze.Services;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace DeskFreeze.UI.Views;

internal sealed class SettingsView : ScrollViewer
{
    private readonly SystemIntegrationService _systemIntegration;
    private readonly AppSettings _settings;
    private readonly Action<AppSettings> _onSettingsChanged;
    private readonly Action _onEditQuickFreezeHotkey;
    private readonly Action _onOpenSnapshotsFolder;

    private readonly TextBlock _savedIndicator;
    private readonly TextBlock _quickHotkeyText;
    private readonly TextBlock _desktopStatusText;
    private readonly StackPanel _assignedHotkeysPanel;

    public SettingsView(
        SystemIntegrationService systemIntegration,
        AppSettings settings,
        Action<AppSettings> onSettingsChanged,
        Action onEditQuickFreezeHotkey,
        Action onOpenSnapshotsFolder)
    {
        _systemIntegration = systemIntegration;
        _settings = settings;
        _onSettingsChanged = onSettingsChanged;
        _onEditQuickFreezeHotkey = onEditQuickFreezeHotkey;
        _onOpenSnapshotsFolder = onOpenSnapshotsFolder;

        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

        var stack = new StackPanel { Margin = new Thickness(0, 0, 6, 12) };

        var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        headerGrid.Children.Add(new TextBlock
        {
            Text = "Ayarlar",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Foreground = WpfTheme.TextPrimary
        });

        _savedIndicator = new TextBlock
        {
            Text = "Kaydedildi ✓",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.Success,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Hidden
        };
        Grid.SetColumn(_savedIndicator, 1);
        headerGrid.Children.Add(_savedIndicator);
        stack.Children.Add(headerGrid);

        // Card 1: Başlangıç ve Davranış
        var startupCard = new StackPanel();
        var startWithWindowsToggle = WpfTheme.CreateToggleSwitch(_systemIntegration.IsStartWithWindowsEnabled());
        startWithWindowsToggle.Click += (_, _) =>
        {
            var desired = startWithWindowsToggle.IsChecked == true;
            if (_systemIntegration.SetStartWithWindows(desired))
            {
                _settings.StartWithWindows = desired;
                SaveWithFeedback();
            }
            else
            {
                startWithWindowsToggle.IsChecked = _systemIntegration.IsStartWithWindowsEnabled();
            }
        };
        startupCard.Children.Add(CreateSettingRow(
            "Windows açıldığında DeskFreeze'i otomatik başlat",
            "Başlangıçta sessizce sistem tepsisinde açılır (Kayıt Defteri kullanmaz).",
            startWithWindowsToggle));

        var startMinToggle = WpfTheme.CreateToggleSwitch(_settings.StartMinimizedToTray);
        startMinToggle.Click += (_, _) =>
        {
            _settings.StartMinimizedToTray = startMinToggle.IsChecked == true;
            SaveWithFeedback();
        };
        startupCard.Children.Add(CreateSettingRow(
            "Uygulama açıldığında sadece arka planda (tepside) başlat",
            "Kapalıysa uygulama açılır açılmaz bu ana pencere doğrudan ekrana gelir.",
            startMinToggle));

        var closeToTrayToggle = WpfTheme.CreateToggleSwitch(_settings.MinimizeToTrayOnClose);
        closeToTrayToggle.Click += (_, _) =>
        {
            _settings.MinimizeToTrayOnClose = closeToTrayToggle.IsChecked == true;
            SaveWithFeedback();
        };
        startupCard.Children.Add(CreateSettingRow(
            "Pencereyi kapatınca arka planda çalışmaya devam et",
            "Pencereyi X ile kapattığınızda uygulama tepside çalışmayı sürdürür.",
            closeToTrayToggle));

        var notifToggle = WpfTheme.CreateToggleSwitch(_settings.ShowNotifications);
        notifToggle.Click += (_, _) =>
        {
            _settings.ShowNotifications = notifToggle.IsChecked == true;
            SaveWithFeedback();
        };
        startupCard.Children.Add(CreateSettingRow(
            "Dondurma ve geri yükleme bildirimlerini göster",
            "Hızlı dondurma ve geri yükleme tamamlandığında sistem tepsisi bildirimi gösterir.",
            notifToggle));

        var restoreSummaryToggle = WpfTheme.CreateToggleSwitch(_settings.ShowRestoreSummary);
        restoreSummaryToggle.Click += (_, _) =>
        {
            _settings.ShowRestoreSummary = restoreSummaryToggle.IsChecked == true;
            SaveWithFeedback();
        };
        startupCard.Children.Add(CreateSettingRow(
            "Geri yükleme sonrası özet penceresini göster",
            "Kapalıyken not veya atlanan öğe olsa bile özet penceresi açılmaz; geri yükleme sessizce tamamlanır.",
            restoreSummaryToggle));

        var isLight = string.Equals(_settings.Theme, AppSettings.ThemeLight, StringComparison.OrdinalIgnoreCase);
        var darkBtn = WpfTheme.CreateButton("Karanlık", primary: !isLight, paddingH: 12, paddingV: 5);
        darkBtn.FontSize = 12;
        darkBtn.Margin = new Thickness(0, 0, 6, 0);
        darkBtn.Click += (_, _) =>
        {
            if (!string.Equals(_settings.Theme, AppSettings.ThemeDark, StringComparison.OrdinalIgnoreCase))
            {
                _settings.Theme = AppSettings.ThemeDark;
                SaveWithFeedback();
            }
        };

        var lightBtn = WpfTheme.CreateButton("Açık", primary: isLight, paddingH: 12, paddingV: 5);
        lightBtn.FontSize = 12;
        lightBtn.Click += (_, _) =>
        {
            if (!string.Equals(_settings.Theme, AppSettings.ThemeLight, StringComparison.OrdinalIgnoreCase))
            {
                _settings.Theme = AppSettings.ThemeLight;
                SaveWithFeedback();
            }
        };

        var themeButtons = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        themeButtons.Children.Add(darkBtn);
        themeButtons.Children.Add(lightBtn);
        startupCard.Children.Add(CreateSettingRow(
            "Görünüm teması",
            "Karanlık Mod veya Açık Mod seçimi yeniden başlatmadan anında tüm pencerelere uygulanır.",
            themeButtons));

        var captureTabsToggle = WpfTheme.CreateToggleSwitch(_settings.CaptureBrowserTabs);
        captureTabsToggle.Click += (_, _) =>
        {
            _settings.CaptureBrowserTabs = captureTabsToggle.IsChecked == true;
            SaveWithFeedback();
        };
        startupCard.Children.Add(CreateSettingRow(
            "Açık tarayıcı sekmelerini otomatik yakala",
            "Kapatıldığında tarayıcı oturum veya sekme okuma işlemi yapılmaz; yalnızca elle eklediğiniz URL'ler kaydedilir.",
            captureTabsToggle,
            isLast: true));

        stack.Children.Add(CreateSettingsCard("Başlangıç ve Davranış", startupCard));

        // Card 2: Kısayollar ve Sistem
        var shortcutsCard = new StackPanel();
        var desktopPresent = _systemIntegration.IsDesktopShortcutPresent();
        _desktopStatusText = new TextBlock
        {
            Text = desktopPresent ? "Masaüstünde kısayol mevcut" : "Masaüstünde kısayol yok",
            FontSize = 11.5,
            Foreground = desktopPresent ? WpfTheme.Success : WpfTheme.TextSecondary
        };
        var desktopToggle = WpfTheme.CreateToggleSwitch(desktopPresent);
        desktopToggle.Click += (_, _) =>
        {
            var desired = desktopToggle.IsChecked == true;
            if (_systemIntegration.SetDesktopShortcut(desired))
            {
                var nowPresent = _systemIntegration.IsDesktopShortcutPresent();
                desktopToggle.IsChecked = nowPresent;
                UpdateDesktopStatus(nowPresent);
                ShowSavedIndicator();
            }
            else
            {
                desktopToggle.IsChecked = _systemIntegration.IsDesktopShortcutPresent();
            }
        };
        shortcutsCard.Children.Add(CreateSettingRowWithCustomSub("Masaüstü kısayolu", _desktopStatusText, desktopToggle));

        _quickHotkeyText = new TextBlock
        {
            Text = _settings.QuickFreezeHotkey,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.Accent,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        var changeQuickHkBtn = WpfTheme.CreateButton("Değiştir", paddingH: 12, paddingV: 5);
        changeQuickHkBtn.FontSize = 12;
        changeQuickHkBtn.Click += (_, _) => _onEditQuickFreezeHotkey();

        var quickHkRight = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        quickHkRight.Children.Add(_quickHotkeyText);
        quickHkRight.Children.Add(changeQuickHkBtn);

        shortcutsCard.Children.Add(CreateSettingRow(
            "Hızlı Dondur Kısayolu",
            "Arka plandayken tek tuşla anında snapshot alır.",
            quickHkRight));

        shortcutsCard.Children.Add(new TextBlock
        {
            Text = "Atanan Snapshot Kısayolları",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.TextSecondary,
            Margin = new Thickness(0, 10, 0, 6)
        });

        _assignedHotkeysPanel = new StackPanel();
        shortcutsCard.Children.Add(_assignedHotkeysPanel);
        stack.Children.Add(CreateSettingsCard("Kısayollar ve Sistem", shortcutsCard));

        // Card 3: Veri ve Klasörler
        var dataCard = new StackPanel();
        var dataButtons = new WrapPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };

        var openSnapDirBtn = WpfTheme.CreateButton("Snapshot Klasörünü Aç", paddingH: 12, paddingV: 6);
        openSnapDirBtn.Margin = new Thickness(0, 0, 8, 6);
        openSnapDirBtn.Click += (_, _) => _onOpenSnapshotsFolder();

        var openLogBtn = WpfTheme.CreateButton("Hata Günlüğünü (Log) Aç", paddingH: 12, paddingV: 6);
        openLogBtn.Margin = new Thickness(0, 0, 8, 6);
        openLogBtn.Click += (_, _) => OpenLogFile();

        var clearLogBtn = WpfTheme.CreateButton("Logları Temizle", danger: true, paddingH: 12, paddingV: 6);
        clearLogBtn.Margin = new Thickness(0, 0, 0, 6);
        clearLogBtn.Click += (_, _) =>
        {
            Program.ClearLog();
            ShowSavedIndicator();
        };

        dataButtons.Children.Add(openSnapDirBtn);
        dataButtons.Children.Add(openLogBtn);
        dataButtons.Children.Add(clearLogBtn);
        dataCard.Children.Add(dataButtons);

        dataCard.Children.Add(new TextBlock
        {
            Text = $"Sürüm: v{SystemIntegrationService.GetAppVersion()}",
            FontSize = 12,
            Foreground = WpfTheme.TextSecondary
        });
        dataCard.Children.Add(new TextBlock
        {
            Text = $"Uygulama Yolu: {_systemIntegration.ExecutablePath}",
            FontSize = 11.5,
            Foreground = WpfTheme.TextSecondary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = _systemIntegration.ExecutablePath,
            Margin = new Thickness(0, 2, 0, 0)
        });
        stack.Children.Add(CreateSettingsCard("Veri ve Klasörler", dataCard));

        // Card 4: Gizlilik ve Şeffaflık
        var privacyText = new TextBlock
        {
            Text = "DeskFreeze tamamen yerel ve çevrimdışı çalışır. Snapshot'lar ve ayarlar yalnızca bilgisayarınızda %AppData%\\DeskFreeze klasöründe saklanır; hiçbir veri internete gönderilmez.",
            FontSize = 12.5,
            Foreground = WpfTheme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20
        };
        stack.Children.Add(CreateSettingsCard("Gizlilik ve Şeffaflık", privacyText));

        Content = stack;
    }

    public void RefreshSummary(IReadOnlyList<WorkspaceSnapshot> snapshots)
    {
        UpdateDesktopStatus(_systemIntegration.IsDesktopShortcutPresent());
        _quickHotkeyText.Text = _settings.QuickFreezeHotkey;
        RenderAssignedHotkeys(snapshots);
    }

    public void UpdateQuickHotkeyDisplay(string hotkey)
    {
        _quickHotkeyText.Text = hotkey;
    }

    private int _savedIndicatorVersion;

    public void ShowSavedIndicator()
    {
        var version = ++_savedIndicatorVersion;
        _savedIndicator.Visibility = Visibility.Visible;
        _ = Task.Delay(2000).ContinueWith(_ =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (version == _savedIndicatorVersion)
                {
                    _savedIndicator.Visibility = Visibility.Hidden;
                }
            });
        });
    }

    private void SaveWithFeedback()
    {
        _onSettingsChanged(_settings);
        ShowSavedIndicator();
    }

    private void UpdateDesktopStatus(bool present)
    {
        _desktopStatusText.Text = present ? "Masaüstünde kısayol mevcut" : "Masaüstünde kısayol yok";
        _desktopStatusText.Foreground = present ? WpfTheme.Success : WpfTheme.TextSecondary;
    }

    private void RenderAssignedHotkeys(IReadOnlyList<WorkspaceSnapshot> snapshots)
    {
        _assignedHotkeysPanel.Children.Clear();
        var withHotkeys = snapshots.Where(s => !string.IsNullOrWhiteSpace(s.Hotkey)).ToList();

        if (withHotkeys.Count == 0)
        {
            _assignedHotkeysPanel.Children.Add(new TextBlock
            {
                Text = "Henüz hiçbir snapshot'a özel kısayol atanmamış.",
                FontSize = 12,
                Foreground = WpfTheme.TextSecondary
            });
            return;
        }

        foreach (var snap in withHotkeys)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = snap.Name,
                FontSize = 12.5,
                Foreground = WpfTheme.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var hasSwitch = HotkeyParser.TryGetSwitchVariant(snap.Hotkey, out var switchVariant) && switchVariant is not null;
            var pillText = hasSwitch
                ? $"{snap.Hotkey} · Shift ile Temiz Geçiş"
                : snap.Hotkey!;
            var pill = WpfTheme.CreatePillBadge(pillText, WpfTheme.AccentPillBg, WpfTheme.Accent);
            if (hasSwitch)
            {
                pill.ToolTip = $"Normal Geri Yükleme: {snap.Hotkey}\nTemiz Geçiş: {switchVariant!.CanonicalText}";
            }
            Grid.SetColumn(pill, 1);
            row.Children.Add(pill);
            _assignedHotkeysPanel.Children.Add(row);
        }
    }

    private static void OpenLogFile()
    {
        try
        {
            var logPath = SystemIntegrationService.GetLogFilePath();
            if (!File.Exists(logPath))
            {
                var dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(logPath, string.Empty);
            }

            Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Program.LogError("SettingsView.OpenLogFile", ex);
        }
    }

    private static Border CreateSettingsCard(string title, UIElement content)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.TextPrimary,
            Margin = new Thickness(0, 0, 0, 12)
        });
        stack.Children.Add(content);

        return new Border
        {
            Background = WpfTheme.BgCard,
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 0, 0, 14),
            Child = stack
        };
    }

    private static Border CreateSettingRow(string title, string subtitle, UIElement rightControl, bool isLast = false)
    {
        var subBlock = new TextBlock
        {
            Text = subtitle,
            FontSize = 11.5,
            Foreground = WpfTheme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 12, 0)
        };
        return CreateSettingRowWithCustomSub(title, subBlock, rightControl, isLast);
    }

    private static Border CreateSettingRowWithCustomSub(string title, UIElement subtitleElement, UIElement rightControl, bool isLast = false)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            Foreground = WpfTheme.TextPrimary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 12, 0)
        });
        left.Children.Add(subtitleElement);

        Grid.SetColumn(left, 0);
        Grid.SetColumn(rightControl, 1);
        grid.Children.Add(left);
        grid.Children.Add(rightControl);

        return new Border
        {
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 8, 0, isLast ? 2 : 10),
            Child = grid
        };
    }
}
