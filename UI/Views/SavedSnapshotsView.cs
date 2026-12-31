using System.Windows;
using System.Windows.Controls;
using DeskFreeze.Models;
using DeskFreeze.Services;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DeskFreeze.UI.Views;

internal sealed class SavedSnapshotsView : Grid
{
    private readonly ISnapshotStorage _storage;
    private readonly Action<WorkspaceSnapshot, bool> _onRestore;
    private readonly Action<WorkspaceSnapshot> _onEdit;
    private readonly Action<WorkspaceSnapshot> _onAssignHotkey;
    private readonly Action<WorkspaceSnapshot> _onDelete;
    private readonly Action _onQuickFreeze;
    private readonly Action _onOpenFolder;
    private readonly Action<int> _onCountChanged;

    private readonly WpfTextBox _filterBox;
    private readonly StackPanel _listPanel;

    public SavedSnapshotsView(
        ISnapshotStorage storage,
        Action<WorkspaceSnapshot, bool> onRestore,
        Action<WorkspaceSnapshot> onEdit,
        Action<WorkspaceSnapshot> onAssignHotkey,
        Action<WorkspaceSnapshot> onDelete,
        Action onQuickFreeze,
        Action onOpenFolder,
        Action<int> onCountChanged)
    {
        _storage = storage;
        _onRestore = onRestore;
        _onEdit = onEdit;
        _onAssignHotkey = onAssignHotkey;
        _onDelete = onDelete;
        _onQuickFreeze = onQuickFreeze;
        _onOpenFolder = onOpenFolder;
        _onCountChanged = onCountChanged;

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new TextBlock
        {
            Text = "Kayıtlı Snapshotlar",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Foreground = WpfTheme.TextPrimary,
            Margin = new Thickness(0, 0, 0, 14)
        };

        var toolbar = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        var (filterBorder, filterBox) = WpfTheme.CreateRoundedTextBox("Kayıtlı snapshot ara...", minHeight: 36);
        _filterBox = filterBox;
        filterBorder.Margin = new Thickness(0, 0, 0, 8);
        filterBox.TextChanged += (_, _) => RenderList(_storage.LoadAll());

        var actionsWrap = new WrapPanel { Orientation = WpfOrientation.Horizontal };
        var quickBtn = WpfTheme.CreateButton("Hızlı Dondur", primary: true, paddingH: 14, paddingV: 7);
        quickBtn.Margin = new Thickness(0, 0, 8, 4);
        quickBtn.Click += (_, _) =>
        {
            _onQuickFreeze();
            Refresh();
        };

        var folderBtn = WpfTheme.CreateButton("Snapshot Klasörünü Aç", paddingH: 12, paddingV: 7);
        folderBtn.Margin = new Thickness(0, 0, 0, 4);
        folderBtn.Click += (_, _) => _onOpenFolder();

        actionsWrap.Children.Add(quickBtn);
        actionsWrap.Children.Add(folderBtn);
        toolbar.Children.Add(filterBorder);
        toolbar.Children.Add(actionsWrap);

        _listPanel = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _listPanel };

        SetRow(header, 0);
        SetRow(toolbar, 1);
        SetRow(scroll, 2);
        Children.Add(header);
        Children.Add(toolbar);
        Children.Add(scroll);
    }

    public IReadOnlyList<WorkspaceSnapshot> Refresh()
    {
        var all = _storage.LoadAll();
        _onCountChanged(all.Count);
        RenderList(all);
        return all;
    }

    private void RenderList(IReadOnlyList<WorkspaceSnapshot> snapshots)
    {
        _listPanel.Children.Clear();
        var filter = _filterBox.Text.Trim();
        var rendered = 0;

        foreach (var snap in snapshots)
        {
            if (!string.IsNullOrEmpty(filter) &&
                !snap.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !snap.Note.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            rendered++;
            _listPanel.Children.Add(CreateCard(snap));
        }

        if (rendered == 0)
        {
            _listPanel.Children.Add(new TextBlock
            {
                Text = "Kayıtlı snapshot bulunamadı. 'Hızlı Dondur' veya 'Dondur ve Kaydet' ile ilk kaydınızı oluşturun.",
                Foreground = WpfTheme.TextSecondary,
                FontSize = 13,
                Margin = new Thickness(4, 16, 4, 4),
                TextWrapping = TextWrapping.Wrap
            });
        }
    }

    private Border CreateCard(WorkspaceSnapshot snap)
    {
        var folderCount = Math.Max(snap.FolderWindows.Count, snap.Folders.Count);
        var summary = $"{snap.Apps.Count} uygulama · {folderCount} klasör · {snap.Urls.Count} site · {snap.Files.Count} dosya";

        var root = new StackPanel();

        // 1. Üst satır: Tam genişlikte başlık (sol) + kısayol rozeti (sağ)
        var headerRow = new Grid();
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameBlock = new TextBlock
        {
            Text = snap.Name,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = snap.Name,
            Margin = new Thickness(0, 0, 8, 0)
        };
        SetColumn(nameBlock, 0);
        headerRow.Children.Add(nameBlock);

        if (!string.IsNullOrWhiteSpace(snap.Hotkey))
        {
            var hasSwitchVariant = HotkeyParser.TryGetSwitchVariant(snap.Hotkey, out var switchVariant) && switchVariant is not null;
            var pillText = hasSwitchVariant
                ? $"{snap.Hotkey} · Shift ile Temiz Geçiş"
                : snap.Hotkey;
            var hkPill = WpfTheme.CreatePillBadge(pillText, WpfTheme.AccentPillBg, WpfTheme.Accent);
            if (hasSwitchVariant)
            {
                hkPill.ToolTip = $"Normal Geri Yükleme: {snap.Hotkey}\nTemiz Geçiş: {switchVariant!.CanonicalText}";
            }
            SetColumn(hkPill, 1);
            headerRow.Children.Add(hkPill);
        }

        root.Children.Add(headerRow);

        // 2. Özet satırı: Tam genişlikte ve sarılabilir (dar pencerede bile kesilmez)
        root.Children.Add(new TextBlock
        {
            Text = $"{snap.CreatedAt.ToLocalTime():dd.MM.yyyy HH:mm}  ·  {summary}",
            FontSize = 12,
            Foreground = WpfTheme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });

        // 3. İsteğe bağlı not kutusu
        if (!string.IsNullOrWhiteSpace(snap.Note))
        {
            root.Children.Add(new Border
            {
                Background = WpfTheme.BgMain,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 8, 0, 0),
                Child = new TextBlock
                {
                    Text = snap.Note,
                    FontSize = 12,
                    Foreground = WpfTheme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 40,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = snap.Note
                }
            });
        }

        // 4. Alt aksiyon satırı: 5 buton ferah ve sarılabilir biçimde
        var actions = new WrapPanel
        {
            Orientation = WpfOrientation.Horizontal,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var restoreBtn = WpfTheme.CreateButton("Geri Yükle", primary: true, paddingH: 12, paddingV: 6);
        restoreBtn.FontSize = 12;
        restoreBtn.Margin = new Thickness(0, 0, 6, 4);
        restoreBtn.ToolTip = "Açık pencerelere dokunmadan bu düzeni yükle";
        restoreBtn.Click += (_, _) => _onRestore(snap, false);

        var switchBtn = WpfTheme.CreateButton("Temiz Geçiş", paddingH: 10, paddingV: 6);
        switchBtn.FontSize = 12;
        switchBtn.Margin = new Thickness(0, 0, 6, 4);
        switchBtn.ToolTip = "Bu düzende olmayan açık pencereleri nazikçe kapatıp bu düzene geç";
        switchBtn.Click += (_, _) => _onRestore(snap, true);

        var editBtn = WpfTheme.CreateButton("Düzenle", paddingH: 10, paddingV: 6);
        editBtn.FontSize = 12;
        editBtn.Margin = new Thickness(0, 0, 6, 4);
        editBtn.Click += (_, _) => _onEdit(snap);

        var hkBtn = WpfTheme.CreateButton("Kısayol", paddingH: 10, paddingV: 6);
        hkBtn.FontSize = 12;
        hkBtn.Margin = new Thickness(0, 0, 6, 4);
        hkBtn.Click += (_, _) =>
        {
            _onAssignHotkey(snap);
            Refresh();
        };

        var delBtn = WpfTheme.CreateButton("Sil", danger: true, paddingH: 10, paddingV: 6);
        delBtn.FontSize = 12;
        delBtn.Margin = new Thickness(0, 0, 0, 4);
        delBtn.Click += (_, _) =>
        {
            _onDelete(snap);
            Refresh();
        };

        actions.Children.Add(restoreBtn);
        actions.Children.Add(switchBtn);
        actions.Children.Add(editBtn);
        actions.Children.Add(hkBtn);
        actions.Children.Add(delBtn);

        root.Children.Add(actions);

        var card = new Border
        {
            Background = WpfTheme.BgCard,
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 10),
            Margin = new Thickness(0, 0, 4, 10),
            Child = root
        };
        card.MouseEnter += (_, _) => card.Background = WpfTheme.BgCardHover;
        card.MouseLeave += (_, _) => card.Background = WpfTheme.BgCard;
        return card;
    }
}
