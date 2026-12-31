using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DeskFreeze.Models;
using DeskFreeze.Services;
using WpfCursors = System.Windows.Input.Cursors;
using WpfImage = System.Windows.Controls.Image;
using WpfKey = System.Windows.Input.Key;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace DeskFreeze.UI;

public sealed class TrayFlyoutWindow : Window
{
    private bool _isClosing;

    public TrayFlyoutWindow(
        IReadOnlyList<WorkspaceSnapshot> snapshots,
        string quickFreezeHotkey,
        Action onQuickFreeze,
        Action onOpenMainWindow,
        Action<WorkspaceSnapshot, bool> onRestoreSnapshot,
        Action onOpenSavedSnapshots,
        Action onOpenSettings,
        Action onOpenFolder,
        Action onExit)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 408;
        FontFamily = WpfTheme.UiFont;
        Foreground = WpfTheme.TextPrimary;
        WpfTheme.ApplyCrispRendering(this);
        WpfTheme.ApplyDarkControlResources(Resources);

        // Gölge yalnızca ayrı bir arka katmanda çizilir; metin ve ikon içeren ön katmanda Effect kullanılmaz (ClearType + yüksek DPI keskinliği)
        var shadowLayer = new Border
        {
            Background = WpfTheme.BgSidebar,
            CornerRadius = new CornerRadius(12),
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                Color = System.Windows.Media.Colors.Black,
                BlurRadius = 16,
                ShadowDepth = 3,
                Opacity = WpfTheme.IsDarkTheme ? 0.50 : 0.22
            }
        };

        var outer = new Border
        {
            Background = WpfTheme.BgSidebar,
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14)
        };

        var hostGrid = new Grid { Margin = new Thickness(12) };
        hostGrid.Children.Add(shadowLayer);
        hostGrid.Children.Add(outer);

        var root = new StackPanel();

        // 1. Header
        var brand = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12)
        };
        if (WpfTheme.AppLogo is not null)
        {
            brand.Children.Add(new WpfImage
            {
                Source = WpfTheme.AppLogo,
                Width = 22,
                Height = 22,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        brand.Children.Add(new TextBlock
        {
            Text = "DeskFreeze",
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Foreground = WpfTheme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(brand);

        // 2. Quick Action Cards (2 big buttons)
        var quickGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        quickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        quickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        quickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var quickFreezeCard = CreateActionCard(
            "Hızlı Dondur",
            quickFreezeHotkey,
            isPrimary: true,
            () => RunAndClose(onQuickFreeze));

        var openMainCard = CreateActionCard(
            "Ana Pencere",
            "Detaylı Dondur & Yönet",
            isPrimary: false,
            () => RunAndClose(onOpenMainWindow));

        Grid.SetColumn(quickFreezeCard, 0);
        Grid.SetColumn(openMainCard, 2);
        quickGrid.Children.Add(quickFreezeCard);
        quickGrid.Children.Add(openMainCard);
        root.Children.Add(quickGrid);

        // 3. Recent Snapshots (up to 5)
        var recentHeader = new Grid { Margin = new Thickness(2, 0, 2, 8) };
        recentHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        recentHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        recentHeader.Children.Add(new TextBlock
        {
            Text = "SON KAYITLILAR",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center
        });
        var countBlock = new TextBlock
        {
            Text = $"{snapshots.Count} kayıt",
            FontSize = 11,
            Foreground = WpfTheme.TextSecondary
        };
        Grid.SetColumn(countBlock, 1);
        recentHeader.Children.Add(countBlock);
        root.Children.Add(recentHeader);

        if (snapshots.Count == 0)
        {
            root.Children.Add(new Border
            {
                Background = WpfTheme.BgCard,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 12, 12, 12),
                Margin = new Thickness(0, 0, 0, 10),
                Child = new TextBlock
                {
                    Text = "Henüz kayıtlı snapshot yok.",
                    FontSize = 12.5,
                    Foreground = WpfTheme.TextSecondary,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center
                }
            });
        }
        else
        {
            var snapshotsList = new StackPanel();
            foreach (var snapshot in snapshots.Take(5))
            {
                snapshotsList.Children.Add(CreateSnapshotRow(
                    snapshot,
                    () => RunAndClose(() => onRestoreSnapshot(snapshot, false)),
                    () => RunAndClose(() => onRestoreSnapshot(snapshot, true))));
            }

            root.Children.Add(new ScrollViewer
            {
                MaxHeight = 390,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = snapshotsList
            });

            if (snapshots.Count > 5)
            {
                var manageAllLink = new TextBlock
                {
                    Text = $"Tümünü Yönet ({snapshots.Count}) →",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = WpfTheme.Accent,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    Cursor = WpfCursors.Hand,
                    Margin = new Thickness(0, 2, 2, 8)
                };
                manageAllLink.MouseLeftButtonUp += (_, _) => RunAndClose(onOpenSavedSnapshots);
                root.Children.Add(manageAllLink);
            }
        }

        // 4. Footer bar
        var footerBorder = new Border
        {
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 10, 0, 0),
            Margin = new Thickness(0, 4, 0, 0)
        };
        var footerGrid = new Grid();
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var settingsBtn = WpfTheme.CreateButton("Ayarlar", paddingH: 8, paddingV: 6);
        settingsBtn.FontSize = 12;
        settingsBtn.Click += (_, _) => RunAndClose(onOpenSettings);

        var folderBtn = WpfTheme.CreateButton("Klasörü Aç", paddingH: 8, paddingV: 6);
        folderBtn.FontSize = 12;
        folderBtn.Click += (_, _) => RunAndClose(onOpenFolder);

        var exitBtn = WpfTheme.CreateButton("Çıkış", danger: true, paddingH: 8, paddingV: 6);
        exitBtn.FontSize = 12;
        exitBtn.Click += (_, _) => RunAndClose(onExit);

        Grid.SetColumn(settingsBtn, 0);
        Grid.SetColumn(folderBtn, 2);
        Grid.SetColumn(exitBtn, 4);
        footerGrid.Children.Add(settingsBtn);
        footerGrid.Children.Add(folderBtn);
        footerGrid.Children.Add(exitBtn);
        footerBorder.Child = footerGrid;
        root.Children.Add(footerBorder);

        outer.Child = root;
        Content = hostGrid;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == WpfKey.Escape)
            {
                SafeClose();
            }
        };
        Deactivated += (_, _) => SafeClose();
        Loaded += (_, _) => PositionNearTray();
        SizeChanged += (_, _) => PositionNearTray();
    }

    private void PositionNearTray()
    {
        var cursor = System.Windows.Forms.Cursor.Position;
        var screen = System.Windows.Forms.Screen.FromPoint(cursor);
        var workArea = screen.WorkingArea;

        var source = PresentationSource.FromVisual(this);
        var scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        var scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        var workLeft = workArea.Left / scaleX;
        var workTop = workArea.Top / scaleY;
        var workRight = workArea.Right / scaleX;
        var workBottom = workArea.Bottom / scaleY;
        MaxHeight = Math.Max(320, (workBottom - workTop) - 24);
        var cursorX = cursor.X / scaleX;
        var cursorY = cursor.Y / scaleY;

        var left = cursorX - (ActualWidth / 2);
        var top = cursorY - ActualHeight - 4;

        if (left + ActualWidth > workRight)
        {
            left = workRight - ActualWidth;
        }
        if (left < workLeft)
        {
            left = workLeft;
        }

        if (top < workTop)
        {
            top = workTop;
        }
        if (top + ActualHeight > workBottom)
        {
            top = workBottom - ActualHeight;
        }

        Left = left;
        Top = top;
    }

    private static Border CreateActionCard(string title, string subtitle, bool isPrimary, Action onClick)
    {
        var bg = isPrimary ? WpfTheme.Accent : WpfTheme.BgCard;
        var hoverBg = isPrimary ? WpfTheme.AccentHover : WpfTheme.BgCardHover;
        var titleFg = isPrimary ? WpfTheme.AccentDarkText : WpfTheme.TextPrimary;
        var subFg = isPrimary ? WpfTheme.AccentDarkText : WpfTheme.TextSecondary;

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Foreground = titleFg
        });
        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 11,
            Foreground = subFg,
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var card = new Border
        {
            Background = bg,
            BorderBrush = isPrimary ? WpfTheme.Accent : WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Cursor = WpfCursors.Hand,
            Child = stack
        };
        card.MouseEnter += (_, _) => card.Background = hoverBg;
        card.MouseLeave += (_, _) => card.Background = bg;
        card.MouseLeftButtonUp += (_, _) => onClick();
        return card;
    }

    private static Border CreateSnapshotRow(WorkspaceSnapshot snapshot, Action onRestore, Action onSwitch)
    {
        var folderCount = Math.Max(snapshot.FolderWindows.Count, snapshot.Folders.Count);
        var summary = $"{snapshot.Apps.Count} uyg · {folderCount} klasör · {snapshot.Urls.Count} site";

        string? switchHotkeyText = null;
        if (!string.IsNullOrWhiteSpace(snapshot.Hotkey) &&
            HotkeyParser.TryGetSwitchVariant(snapshot.Hotkey, out var switchVariant) &&
            switchVariant is not null)
        {
            switchHotkeyText = switchVariant.CanonicalText;
        }

        var cardStack = new StackPanel();

        // Üst satır: Sol = Snapshot adı, Sağ = Kısayol rozeti (kesilmeden tam görünür)
        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameBlock = new TextBlock
        {
            Text = snapshot.Name,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.TextPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        Grid.SetColumn(nameBlock, 0);
        topRow.Children.Add(nameBlock);

        if (!string.IsNullOrWhiteSpace(snapshot.Hotkey))
        {
            var hkPill = WpfTheme.CreatePillBadge(snapshot.Hotkey, WpfTheme.AccentPillBg, WpfTheme.Accent);
            if (switchHotkeyText is not null)
            {
                hkPill.ToolTip = $"Normal: {snapshot.Hotkey}\nTemiz Geçiş: {switchHotkeyText}";
            }
            Grid.SetColumn(hkPill, 1);
            topRow.Children.Add(hkPill);
        }

        // Alt satır: Sol = Öğe özeti, Sağ = Temiz Geçiş ve Yükle butonları
        var bottomRow = new Grid { Margin = new Thickness(0, 7, 0, 0) };
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var summaryBlock = new TextBlock
        {
            Text = summary,
            FontSize = 11.5,
            Foreground = WpfTheme.TextSecondary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };

        var actions = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var switchBtn = WpfTheme.CreateButton("Temiz Geçiş", paddingH: 9, paddingV: 4);
        switchBtn.FontSize = 11.5;
        switchBtn.Margin = new Thickness(0, 0, 6, 0);
        switchBtn.ToolTip = switchHotkeyText is not null
            ? $"Diğer açık pencereleri nazikçe kapatıp geç ({switchHotkeyText})"
            : "Diğer açık pencereleri nazikçe kapatıp bu düzene geç";
        switchBtn.Click += (_, e) =>
        {
            e.Handled = true;
            onSwitch();
        };

        var restoreBtn = WpfTheme.CreateButton("Yükle", primary: true, paddingH: 10, paddingV: 4);
        restoreBtn.FontSize = 11.5;
        restoreBtn.ToolTip = !string.IsNullOrWhiteSpace(snapshot.Hotkey)
            ? $"Açık pencerelere dokunmadan geri yükle ({snapshot.Hotkey})"
            : "Açık pencerelere dokunmadan bu düzeni geri yükle";
        restoreBtn.Click += (_, e) =>
        {
            e.Handled = true;
            onRestore();
        };

        actions.Children.Add(switchBtn);
        actions.Children.Add(restoreBtn);

        Grid.SetColumn(summaryBlock, 0);
        Grid.SetColumn(actions, 1);
        bottomRow.Children.Add(summaryBlock);
        bottomRow.Children.Add(actions);

        cardStack.Children.Add(topRow);
        cardStack.Children.Add(bottomRow);

        var rowTooltip = switchHotkeyText is not null
            ? $"{snapshot.Name}\nNormal: {snapshot.Hotkey} · Temiz Geçiş: {switchHotkeyText}"
            : $"{snapshot.Name} — Tek tıkla geri yükle";

        var row = new Border
        {
            Background = WpfTheme.BgCard,
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(11, 9, 11, 9),
            Margin = new Thickness(0, 0, 0, 7),
            Cursor = WpfCursors.Hand,
            ToolTip = rowTooltip,
            Child = cardStack
        };
        row.MouseEnter += (_, _) => row.Background = WpfTheme.BgCardHover;
        row.MouseLeave += (_, _) => row.Background = WpfTheme.BgCard;
        row.MouseLeftButtonUp += (_, _) => onRestore();
        return row;
    }

    private void RunAndClose(Action action)
    {
        SafeClose();
        action();
    }

    private void SafeClose()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            Close();
        }
        catch
        {
            // Pencere zaten kapanıyorsa yoksay.
        }
    }
}
