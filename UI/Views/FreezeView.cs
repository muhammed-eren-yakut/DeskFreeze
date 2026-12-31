using System.Windows;
using System.Windows.Controls;
using DeskFreeze.Models;
using DeskFreeze.Services;
using WpfButton = System.Windows.Controls.Button;
using WpfCursors = System.Windows.Input.Cursors;
using WpfImage = System.Windows.Controls.Image;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DeskFreeze.UI.Views;

internal sealed class FreezeView : Grid
{
    private readonly Window _ownerWindow;
    private readonly Func<CaptureResult> _recaptureFunc;
    private readonly Func<string, string?, string?> _hotkeyConflictChecker;
    private readonly Action<WorkspaceSnapshot> _onSaveSnapshot;
    private readonly Action _onCloseRequested;
    private readonly Action<int, int, int, int> _onCountsChanged;

    private readonly Border _editBanner;
    private readonly TextBlock _editBannerText;
    private readonly WpfTextBox _nameTextBox;
    private readonly WpfTextBox _noteTextBox;
    private readonly WpfTextBox _appsFilterBox;
    private readonly WpfTextBox _foldersFilterBox;
    private readonly WpfTextBox _urlsFilterBox;
    private readonly WpfTextBox _manualUrlBox;

    private readonly StackPanel _appsListPanel;
    private readonly StackPanel _foldersListPanel;
    private readonly StackPanel _urlsListPanel;
    private readonly StackPanel _filesListPanel;

    private readonly Grid _appsSection;
    private readonly Grid _foldersSection;
    private readonly Grid _urlsSection;
    private readonly Grid _notesSection;

    private readonly TextBlock _summaryText;
    private readonly WpfButton _snapshotHotkeyButton;
    private readonly WpfButton _clearSnapshotHotkeyButton;
    private readonly WpfButton _saveButton;

    private List<AppWindowState> _capturedApps = [];
    private List<FolderWindowState> _capturedFolders = [];
    private List<BrowserWindowState> _capturedBrowserWindows = [];
    private List<BrowserTabInfo> _tabs = [];
    private HashSet<int> _selectedAppIndices = [];
    private HashSet<int> _selectedFolderIndices = [];
    private HashSet<string> _selectedTabUrls = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _capturedTabUrls = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _files = [];
    private string? _snapshotHotkey;
    private string? _editingSnapshotId;
    private DateTimeOffset? _editingCreatedAt;
    private bool _isRecapturing;

    public bool IsEditing => _editingSnapshotId is not null;

    public FreezeView(
        Window ownerWindow,
        CaptureResult initialCapture,
        Func<CaptureResult> recaptureFunc,
        Func<string, string?, string?> hotkeyConflictChecker,
        Action<WorkspaceSnapshot> onSaveSnapshot,
        Action onCloseRequested,
        Action<int, int, int, int> onCountsChanged)
    {
        _ownerWindow = ownerWindow;
        _recaptureFunc = recaptureFunc;
        _hotkeyConflictChecker = hotkeyConflictChecker;
        _onSaveSnapshot = onSaveSnapshot;
        _onCloseRequested = onCloseRequested;
        _onCountsChanged = onCountsChanged;

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Edit banner
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Name + Recapture
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Restore hotkey
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Section host
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

        // Edit mode banner
        _editBannerText = new TextBlock
        {
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.Accent,
            VerticalAlignment = VerticalAlignment.Center
        };
        var cancelEditBtn = WpfTheme.CreateButton("Düzenlemeyi İptal Et", paddingH: 10, paddingV: 4);
        cancelEditBtn.FontSize = 11.5;
        cancelEditBtn.Click += (_, _) => ExitEditMode();

        var editGrid = new Grid();
        editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(_editBannerText, 0);
        SetColumn(cancelEditBtn, 1);
        editGrid.Children.Add(_editBannerText);
        editGrid.Children.Add(cancelEditBtn);

        _editBanner = new Border
        {
            Background = WpfTheme.AccentPillBg,
            BorderBrush = WpfTheme.Accent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed,
            Child = editGrid
        };

        // Top bar
        var topBar = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var (nameBoxBorder, nameBox) = WpfTheme.CreateRoundedTextBox(
            "Snapshot adı...",
            $"Snapshot {DateTime.Now:yyyy-MM-dd HH:mm}",
            minHeight: 38);
        _nameTextBox = nameBox;
        nameBoxBorder.Margin = new Thickness(0, 0, 10, 0);

        var recaptureBtn = WpfTheme.CreateButton("Yeniden Yakala (F5)", paddingH: 14, paddingV: 8);
        recaptureBtn.ToolTip = "Açık uygulama, klasör ve tarayıcı sekmelerini yeniden tara (F5 veya Ctrl+R)";
        recaptureBtn.Click += OnRecaptureClick;

        SetColumn(nameBoxBorder, 0);
        SetColumn(recaptureBtn, 1);
        topBar.Children.Add(nameBoxBorder);
        topBar.Children.Add(recaptureBtn);

        // Hotkey row
        var hotkeyRow = new WrapPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        hotkeyRow.Children.Add(new TextBlock
        {
            Text = "Geri Yükleme Kısayolu:",
            FontSize = 12,
            Foreground = WpfTheme.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 4, 8, 4)
        });

        _snapshotHotkeyButton = WpfTheme.CreateButton("Kısayol Ata (İsteğe Bağlı)", paddingH: 10, paddingV: 4);
        _snapshotHotkeyButton.FontSize = 12;
        _snapshotHotkeyButton.Click += OnAssignSnapshotHotkeyClick;

        _clearSnapshotHotkeyButton = WpfTheme.CreateButton("Temizle", danger: true, paddingH: 10, paddingV: 4);
        _clearSnapshotHotkeyButton.FontSize = 12;
        _clearSnapshotHotkeyButton.Margin = new Thickness(6, 0, 0, 0);
        _clearSnapshotHotkeyButton.Visibility = Visibility.Collapsed;
        _clearSnapshotHotkeyButton.Click += (_, _) =>
        {
            _snapshotHotkey = null;
            UpdateSnapshotHotkeyUi();
        };

        hotkeyRow.Children.Add(_snapshotHotkeyButton);
        hotkeyRow.Children.Add(_clearSnapshotHotkeyButton);

        // Subsections
        (_appsSection, _appsFilterBox, _appsListPanel) = BuildAppsSection();
        (_foldersSection, _foldersFilterBox, _foldersListPanel) = BuildFoldersSection();
        (_urlsSection, _urlsFilterBox, _manualUrlBox, _urlsListPanel) = BuildUrlsSection();
        (_notesSection, _noteTextBox, _filesListPanel) = BuildNotesFilesSection();

        var sectionHost = new Grid();
        sectionHost.Children.Add(_appsSection);
        sectionHost.Children.Add(_foldersSection);
        sectionHost.Children.Add(_urlsSection);
        sectionHost.Children.Add(_notesSection);

        // Footer bar
        var footerBorder = new Border
        {
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 14, 0, 0),
            Margin = new Thickness(0, 12, 0, 0)
        };
        var footerGrid = new Grid();
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _summaryText = new TextBlock
        {
            FontSize = 13,
            Foreground = WpfTheme.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 12, 0)
        };

        var footerButtons = new StackPanel { Orientation = WpfOrientation.Horizontal };
        var hideBtn = WpfTheme.CreateButton("Kapat", paddingH: 16, paddingV: 8);
        hideBtn.IsCancel = true;
        hideBtn.Margin = new Thickness(0, 0, 10, 0);
        hideBtn.Click += (_, _) => _onCloseRequested();

        _saveButton = WpfTheme.CreateButton("Dondur ve Kaydet", primary: true, paddingH: 18, paddingV: 8);
        _saveButton.IsDefault = true;
        _saveButton.Click += OnSaveClick;

        footerButtons.Children.Add(hideBtn);
        footerButtons.Children.Add(_saveButton);

        SetColumn(_summaryText, 0);
        SetColumn(footerButtons, 1);
        footerGrid.Children.Add(_summaryText);
        footerGrid.Children.Add(footerButtons);
        footerBorder.Child = footerGrid;

        SetRow(_editBanner, 0);
        SetRow(topBar, 1);
        SetRow(hotkeyRow, 2);
        SetRow(sectionHost, 3);
        SetRow(footerBorder, 4);

        Children.Add(_editBanner);
        Children.Add(topBar);
        Children.Add(hotkeyRow);
        Children.Add(sectionHost);
        Children.Add(footerBorder);

        ApplyCaptureResult(initialCapture);
        ShowSubSection(0);
    }

    public void ShowSubSection(int index)
    {
        _appsSection.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        _foldersSection.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        _urlsSection.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        _notesSection.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void RefreshLiveCaptureIfNotEditing()
    {
        if (_editingSnapshotId is not null)
        {
            return;
        }

        ApplyCaptureResult(_recaptureFunc());
    }

    public void LoadSnapshotForEditing(WorkspaceSnapshot snap)
    {
        _editingSnapshotId = snap.Id;
        _editingCreatedAt = snap.CreatedAt;
        _nameTextBox.Text = snap.Name;
        _noteTextBox.Text = snap.Note;
        _snapshotHotkey = snap.Hotkey;
        UpdateSnapshotHotkeyUi();

        _capturedApps = snap.Apps.ToList();
        _capturedFolders = snap.FolderWindows.Count > 0
            ? snap.FolderWindows.ToList()
            : snap.Folders.Select(f => new FolderWindowState { Path = f }).ToList();
        _capturedBrowserWindows = snap.BrowserWindows?.ToList() ?? [];
        _selectedAppIndices = Enumerable.Range(0, _capturedApps.Count).ToHashSet();
        _selectedFolderIndices = Enumerable.Range(0, _capturedFolders.Count).ToHashSet();

        _tabs = snap.Urls.Select(u => new BrowserTabInfo(u, ExtractHost(u), "Kayıtlı")).ToList();
        _capturedTabUrls = new HashSet<string>(_tabs.Select(t => t.Url), StringComparer.OrdinalIgnoreCase);
        _selectedTabUrls = new HashSet<string>(_tabs.Select(t => t.Url), StringComparer.OrdinalIgnoreCase);
        _files = snap.Files.ToList();

        _editBannerText.Text = $"Düzenleniyor: {snap.Name}";
        _editBanner.Visibility = Visibility.Visible;
        _saveButton.Content = "Değişiklikleri Kaydet";

        RenderAllLists();
        UpdateCountsAndSummary();
    }

    public void NotifySnapshotDeleted(string deletedSnapshotId)
    {
        if (!string.IsNullOrWhiteSpace(_editingSnapshotId) &&
            string.Equals(_editingSnapshotId, deletedSnapshotId, StringComparison.OrdinalIgnoreCase))
        {
            ExitEditMode();
        }
    }

    public bool IsEditingSnapshot(string snapshotId) =>
        !string.IsNullOrWhiteSpace(_editingSnapshotId) &&
        string.Equals(_editingSnapshotId, snapshotId, StringComparison.OrdinalIgnoreCase);

    public void ClearTransientData()
    {
        _capturedApps.Clear();
        _capturedFolders.Clear();
        _capturedBrowserWindows.Clear();
        _tabs.Clear();
        _files.Clear();
    }

    private void ExitEditMode()
    {
        _editingSnapshotId = null;
        _editingCreatedAt = null;
        _editBanner.Visibility = Visibility.Collapsed;
        _saveButton.Content = "Dondur ve Kaydet";
        _nameTextBox.Text = $"Snapshot {DateTime.Now:yyyy-MM-dd HH:mm}";
        _noteTextBox.Text = string.Empty;
        _snapshotHotkey = null;
        _files.Clear();
        UpdateSnapshotHotkeyUi();
        ApplyCaptureResult(_recaptureFunc());
    }

    private void ApplyCaptureResult(CaptureResult capture)
    {
        _capturedApps = capture.Apps.ToList();
        _capturedFolders = capture.FolderWindows.ToList();
        _capturedBrowserWindows = capture.BrowserWindows?.ToList() ?? [];
        _selectedAppIndices = Enumerable.Range(0, _capturedApps.Count).ToHashSet();
        _selectedFolderIndices = Enumerable.Range(0, _capturedFolders.Count).ToHashSet();

        var manualTabs = _tabs.Where(t => !_capturedTabUrls.Contains(t.Url)).ToList();
        var freshTabs = capture.BrowserTabs is { Count: > 0 }
            ? capture.BrowserTabs.ToList()
            : capture.Urls.Select(u => new BrowserTabInfo(u, ExtractHost(u), "Web")).ToList();

        _capturedTabUrls = new HashSet<string>(freshTabs.Select(t => t.Url), StringComparer.OrdinalIgnoreCase);

        var merged = new List<BrowserTabInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tab in freshTabs.Concat(manualTabs))
        {
            if (seen.Add(tab.Url))
            {
                merged.Add(tab);
                _selectedTabUrls.Add(tab.Url);
            }
        }

        _tabs = merged;
        RenderAllLists();
        UpdateCountsAndSummary();
    }

    private void RenderAllLists()
    {
        RenderAppsList();
        RenderFoldersList();
        RenderUrlsList();
        RenderFilesList();
    }

    private (Grid Section, WpfTextBox FilterBox, StackPanel ListPanel) BuildAppsSection()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var toolbar = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var (filterBorder, filterBox) = WpfTheme.CreateRoundedTextBox("Uygulama veya pencere başlığı ara...", minHeight: 34);
        filterBorder.Margin = new Thickness(0, 0, 0, 8);
        filterBox.TextChanged += (_, _) => RenderAppsList();

        var actionsWrap = new WrapPanel { Orientation = WpfOrientation.Horizontal };
        var allBtn = WpfTheme.CreateButton("Tümünü Seç", paddingH: 12, paddingV: 6);
        allBtn.Margin = new Thickness(0, 0, 6, 4);
        allBtn.Click += (_, _) => SetAllAppsChecked(true);

        var noneBtn = WpfTheme.CreateButton("Hiçbirini Seçme", paddingH: 12, paddingV: 6);
        noneBtn.Margin = new Thickness(0, 0, 0, 4);
        noneBtn.Click += (_, _) => SetAllAppsChecked(false);

        actionsWrap.Children.Add(allBtn);
        actionsWrap.Children.Add(noneBtn);
        toolbar.Children.Add(filterBorder);
        toolbar.Children.Add(actionsWrap);

        var listPanel = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel };

        SetRow(toolbar, 0);
        SetRow(scroll, 1);
        grid.Children.Add(toolbar);
        grid.Children.Add(scroll);
        return (grid, filterBox, listPanel);
    }

    private (Grid Section, WpfTextBox FilterBox, StackPanel ListPanel) BuildFoldersSection()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var toolbar = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var (filterBorder, filterBox) = WpfTheme.CreateRoundedTextBox("Klasör yolu ara...", minHeight: 34);
        filterBorder.Margin = new Thickness(0, 0, 0, 8);
        filterBox.TextChanged += (_, _) => RenderFoldersList();

        var actionsWrap = new WrapPanel { Orientation = WpfOrientation.Horizontal };
        var allBtn = WpfTheme.CreateButton("Tümünü Seç", paddingH: 12, paddingV: 6);
        allBtn.Margin = new Thickness(0, 0, 6, 4);
        allBtn.Click += (_, _) => SetAllFoldersChecked(true);

        var noneBtn = WpfTheme.CreateButton("Hiçbirini Seçme", paddingH: 12, paddingV: 6);
        noneBtn.Margin = new Thickness(0, 0, 0, 4);
        noneBtn.Click += (_, _) => SetAllFoldersChecked(false);

        actionsWrap.Children.Add(allBtn);
        actionsWrap.Children.Add(noneBtn);
        toolbar.Children.Add(filterBorder);
        toolbar.Children.Add(actionsWrap);

        var listPanel = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel };

        SetRow(toolbar, 0);
        SetRow(scroll, 1);
        grid.Children.Add(toolbar);
        grid.Children.Add(scroll);
        return (grid, filterBox, listPanel);
    }

    private (Grid Section, WpfTextBox FilterBox, WpfTextBox ManualUrlBox, StackPanel ListPanel) BuildUrlsSection()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var toolbar = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var (filterBorder, filterBox) = WpfTheme.CreateRoundedTextBox("Site veya başlık ara...", minHeight: 34);
        filterBorder.Margin = new Thickness(0, 0, 0, 8);
        filterBox.TextChanged += (_, _) => RenderUrlsList();

        var actionsWrap = new WrapPanel { Orientation = WpfOrientation.Horizontal };
        var pasteBtn = WpfTheme.CreateButton("Panodan Ekle", paddingH: 12, paddingV: 6);
        pasteBtn.Margin = new Thickness(0, 0, 6, 4);
        pasteBtn.Click += OnPasteUrlsClick;

        var allBtn = WpfTheme.CreateButton("Tümünü Seç", paddingH: 12, paddingV: 6);
        allBtn.Margin = new Thickness(0, 0, 6, 4);
        allBtn.Click += (_, _) => SetAllUrlsChecked(true);

        var noneBtn = WpfTheme.CreateButton("Hiçbirini Seçme", paddingH: 12, paddingV: 6);
        noneBtn.Margin = new Thickness(0, 0, 6, 4);
        noneBtn.Click += (_, _) => SetAllUrlsChecked(false);

        var clearBtn = WpfTheme.CreateButton("Temizle", danger: true, paddingH: 12, paddingV: 6);
        clearBtn.Margin = new Thickness(0, 0, 0, 4);
        clearBtn.Click += (_, _) => ClearAllUrls();

        actionsWrap.Children.Add(pasteBtn);
        actionsWrap.Children.Add(allBtn);
        actionsWrap.Children.Add(noneBtn);
        actionsWrap.Children.Add(clearBtn);
        toolbar.Children.Add(filterBorder);
        toolbar.Children.Add(actionsWrap);

        var addRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var (manualBorder, manualBox) = WpfTheme.CreateRoundedTextBox("Yeni adres ekle (https://...)", minHeight: 34);
        manualBorder.Margin = new Thickness(0, 0, 8, 0);

        var addBtn = WpfTheme.CreateButton("Ekle", paddingH: 14, paddingV: 6);
        addBtn.Click += (_, _) => AddManualUrl();

        SetColumn(manualBorder, 0);
        SetColumn(addBtn, 1);
        addRow.Children.Add(manualBorder);
        addRow.Children.Add(addBtn);

        var listPanel = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel };

        SetRow(toolbar, 0);
        SetRow(addRow, 1);
        SetRow(scroll, 2);
        grid.Children.Add(toolbar);
        grid.Children.Add(addRow);
        grid.Children.Add(scroll);
        return (grid, filterBox, manualBox, listPanel);
    }

    private (Grid Section, WpfTextBox NoteBox, StackPanel FilesPanel) BuildNotesFilesSection()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(130) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var noteHeader = new TextBlock
        {
            Text = "Nerede kaldım? Notu",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.TextPrimary,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var (noteBorder, noteBox) = WpfTheme.CreateRoundedTextBox(
            "Kaldığın yer, sonraki adım veya hatırlatma...",
            multiline: true,
            minHeight: 110);

        var filesHeader = new Grid { Margin = new Thickness(0, 16, 0, 10) };
        filesHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filesHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        filesHeader.Children.Add(new TextBlock
        {
            Text = "Ek Dosyalar",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center
        });

        var addFilesBtn = WpfTheme.CreateButton("Dosya Ekle...", paddingH: 12, paddingV: 6);
        addFilesBtn.Click += OnAddFilesClick;
        SetColumn(addFilesBtn, 1);
        filesHeader.Children.Add(addFilesBtn);

        var filesPanel = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = filesPanel };

        SetRow(noteHeader, 0);
        SetRow(noteBorder, 1);
        SetRow(filesHeader, 2);
        SetRow(scroll, 3);

        grid.Children.Add(noteHeader);
        grid.Children.Add(noteBorder);
        grid.Children.Add(filesHeader);
        grid.Children.Add(scroll);
        return (grid, noteBox, filesPanel);
    }

    private void RenderAppsList()
    {
        _appsListPanel.Children.Clear();
        var filter = _appsFilterBox.Text.Trim();
        var rendered = 0;

        for (var i = 0; i < _capturedApps.Count; i++)
        {
            var app = _capturedApps[i];
            if (!string.IsNullOrEmpty(filter) &&
                !app.ProcessName.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !app.WindowTitle.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            rendered++;
            var idx = i;
            var cb = WpfTheme.CreateModernCheckBox(_selectedAppIndices.Contains(idx));
            cb.Checked += (_, _) => { _selectedAppIndices.Add(idx); UpdateCountsAndSummary(); };
            cb.Unchecked += (_, _) => { _selectedAppIndices.Remove(idx); UpdateCountsAndSummary(); };

            var iconSource = WpfTheme.ExtractFileIcon(app.IconPath) ?? WpfTheme.ExtractFileIcon(app.ExecutablePath);
            UIElement iconVisual = iconSource is not null
                ? new WpfImage
                {
                    Source = iconSource,
                    Width = 20,
                    Height = 20,
                    Margin = new Thickness(10, 0, 12, 0),
                    VerticalAlignment = VerticalAlignment.Center
                }
                : CreateGlyphBox("▪", WpfTheme.Accent);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = app.ProcessName,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = WpfTheme.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = app.WindowTitle,
                FontSize = 11.5,
                Foreground = WpfTheme.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var badges = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            badges.Children.Add(WpfTheme.CreatePillBadge(LocalizeWindowState(app.WindowState)));
            var sizeBadge = WpfTheme.CreatePillBadge($"{app.Width}×{app.Height}");
            sizeBadge.Margin = new Thickness(6, 0, 0, 0);
            badges.Children.Add(sizeBadge);

            _appsListPanel.Children.Add(CreateCardRow(cb, iconVisual, titleStack, badges));
        }

        if (rendered == 0)
        {
            _appsListPanel.Children.Add(CreateEmptyHint("Gösterilecek açık uygulama bulunamadı."));
        }
    }

    private void RenderFoldersList()
    {
        _foldersListPanel.Children.Clear();
        var filter = _foldersFilterBox.Text.Trim();
        var rendered = 0;

        for (var i = 0; i < _capturedFolders.Count; i++)
        {
            var folder = _capturedFolders[i];
            if (!string.IsNullOrEmpty(filter) &&
                !folder.Path.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            rendered++;
            var idx = i;
            var cb = WpfTheme.CreateModernCheckBox(_selectedFolderIndices.Contains(idx));
            cb.Checked += (_, _) => { _selectedFolderIndices.Add(idx); UpdateCountsAndSummary(); };
            cb.Unchecked += (_, _) => { _selectedFolderIndices.Remove(idx); UpdateCountsAndSummary(); };

            var folderName = Path.GetFileName(folder.Path);
            if (string.IsNullOrWhiteSpace(folderName))
            {
                folderName = folder.Path;
            }

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = folderName,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = WpfTheme.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = folder.Path,
                FontSize = 11.5,
                Foreground = WpfTheme.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var badges = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            badges.Children.Add(WpfTheme.CreatePillBadge(LocalizeWindowState(folder.WindowState)));
            if (folder.Width > 0 && folder.Height > 0)
            {
                var sizeBadge = WpfTheme.CreatePillBadge($"{folder.Width}×{folder.Height}");
                sizeBadge.Margin = new Thickness(6, 0, 0, 0);
                badges.Children.Add(sizeBadge);
            }

            _foldersListPanel.Children.Add(CreateCardRow(cb, CreateGlyphBox("📁", WpfTheme.Accent), titleStack, badges));
        }

        if (rendered == 0)
        {
            _foldersListPanel.Children.Add(CreateEmptyHint("Gösterilecek açık klasör bulunamadı."));
        }
    }

    private void RenderUrlsList()
    {
        _urlsListPanel.Children.Clear();
        var filter = _urlsFilterBox.Text.Trim();
        var rendered = 0;

        foreach (var tab in _tabs)
        {
            if (!string.IsNullOrEmpty(filter) &&
                !tab.Title.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !tab.Url.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            rendered++;
            var url = tab.Url;
            var cb = WpfTheme.CreateModernCheckBox(_selectedTabUrls.Contains(url));
            cb.Checked += (_, _) => { _selectedTabUrls.Add(url); UpdateCountsAndSummary(); };
            cb.Unchecked += (_, _) => { _selectedTabUrls.Remove(url); UpdateCountsAndSummary(); };

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(tab.Title) ? ExtractHost(url) : tab.Title,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = WpfTheme.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = FormatDisplayUrl(url),
                FontSize = 11.5,
                Foreground = WpfTheme.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = url
            });

            var badge = WpfTheme.CreatePillBadge(string.IsNullOrWhiteSpace(tab.Browser) ? ExtractHost(url) : tab.Browser);
            badge.Margin = new Thickness(10, 0, 0, 0);

            _urlsListPanel.Children.Add(CreateCardRow(cb, CreateGlyphBox("🌐", WpfTheme.Accent), titleStack, badge));
        }

        if (rendered == 0)
        {
            _urlsListPanel.Children.Add(CreateEmptyHint("Açık web sekmesi bulunamadı. Yukarıdan adres ekleyebilir veya panodan yapıştırabilirsiniz."));
        }
    }

    private void RenderFilesList()
    {
        _filesListPanel.Children.Clear();
        if (_files.Count == 0)
        {
            _filesListPanel.Children.Add(CreateEmptyHint("Henüz ek dosya seçilmedi."));
            return;
        }

        foreach (var filePath in _files.ToList())
        {
            var removeBtn = WpfTheme.CreateButton("Kaldır", danger: true, paddingH: 10, paddingV: 4);
            removeBtn.FontSize = 11.5;
            removeBtn.Click += (_, _) =>
            {
                _files.Remove(filePath);
                RenderFilesList();
                UpdateCountsAndSummary();
            };

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = Path.GetFileName(filePath),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = WpfTheme.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = filePath,
                FontSize = 11.5,
                Foreground = WpfTheme.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            _filesListPanel.Children.Add(CreateCardRow(new Border { Width = 2 }, CreateGlyphBox("📄", WpfTheme.TextSecondary), titleStack, removeBtn));
        }
    }

    private void SetAllAppsChecked(bool isChecked)
    {
        _selectedAppIndices = isChecked ? Enumerable.Range(0, _capturedApps.Count).ToHashSet() : [];
        RenderAppsList();
        UpdateCountsAndSummary();
    }

    private void SetAllFoldersChecked(bool isChecked)
    {
        _selectedFolderIndices = isChecked ? Enumerable.Range(0, _capturedFolders.Count).ToHashSet() : [];
        RenderFoldersList();
        UpdateCountsAndSummary();
    }

    private void SetAllUrlsChecked(bool isChecked)
    {
        _selectedTabUrls = isChecked
            ? new HashSet<string>(_tabs.Select(t => t.Url), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        RenderUrlsList();
        UpdateCountsAndSummary();
    }

    private void ClearAllUrls()
    {
        _tabs.Clear();
        _selectedTabUrls.Clear();
        RenderUrlsList();
        UpdateCountsAndSummary();
    }

    private void AddManualUrl()
    {
        var normalized = WindowCaptureService.NormalizeCapturedBrowserUrl(_manualUrlBox.Text.Trim());
        if (normalized is null)
        {
            ModernDialog.ShowWarning("Geçersiz Adres", "Lütfen geçerli bir http:// veya https:// adresi girin.", _ownerWindow);
            return;
        }

        if (!_tabs.Any(t => t.Url.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
        {
            _tabs.Insert(0, new BrowserTabInfo(normalized, ExtractHost(normalized), "Manuel"));
        }

        _selectedTabUrls.Add(normalized);
        _manualUrlBox.Text = string.Empty;
        RenderUrlsList();
        UpdateCountsAndSummary();
    }

    private void OnPasteUrlsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!System.Windows.Clipboard.ContainsText())
            {
                return;
            }

            var lines = System.Windows.Clipboard.GetText()
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var added = 0;
            foreach (var line in lines)
            {
                var normalized = WindowCaptureService.NormalizeCapturedBrowserUrl(line);
                if (normalized is null)
                {
                    continue;
                }

                if (!_tabs.Any(t => t.Url.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
                {
                    _tabs.Add(new BrowserTabInfo(normalized, ExtractHost(normalized), "Pano"));
                    added++;
                }

                _selectedTabUrls.Add(normalized);
            }

            if (added > 0)
            {
                RenderUrlsList();
                UpdateCountsAndSummary();
            }
        }
        catch (Exception ex)
        {
            Program.LogError("FreezeView.OnPasteUrlsClick", ex);
        }
    }

    private void OnAddFilesClick(object sender, RoutedEventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Snapshot'a Dosya Ekle",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        var existing = new HashSet<string>(_files, StringComparer.OrdinalIgnoreCase);
        foreach (var file in dialog.FileNames)
        {
            if (existing.Add(file))
            {
                _files.Add(file);
            }
        }

        RenderFilesList();
        UpdateCountsAndSummary();
    }

    private void OnAssignSnapshotHotkeyClick(object sender, RoutedEventArgs e)
    {
        var dialog = new HotkeyDialog(
            "Geri Yükleme Kısayolu Ata",
            "Bu snapshot'ı geri yüklemek için tuş kombinasyonuna basın. Shift+ aynı kısayol otomatik olarak Temiz Geçiş için ayrılır.",
            _snapshotHotkey,
            allowClear: !string.IsNullOrWhiteSpace(_snapshotHotkey),
            conflictChecker: candidate => _hotkeyConflictChecker(candidate, _editingSnapshotId),
            allowShift: false)
        {
            Owner = _ownerWindow
        };

        if (dialog.ShowDialog() == true)
        {
            _snapshotHotkey = dialog.WasCleared ? null : dialog.SelectedHotkey;
            UpdateSnapshotHotkeyUi();
        }
    }

    private void UpdateSnapshotHotkeyUi()
    {
        if (string.IsNullOrWhiteSpace(_snapshotHotkey))
        {
            _snapshotHotkeyButton.Content = "Kısayol Ata (İsteğe Bağlı)";
            _snapshotHotkeyButton.ToolTip = null;
            _clearSnapshotHotkeyButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            var hasSwitch = HotkeyParser.TryGetSwitchVariant(_snapshotHotkey, out var switchVariant) && switchVariant is not null;
            _snapshotHotkeyButton.Content = hasSwitch
                ? $"{_snapshotHotkey} · Shift ile Temiz Geçiş"
                : _snapshotHotkey;
            _snapshotHotkeyButton.ToolTip = hasSwitch
                ? $"Normal: {_snapshotHotkey}\nTemiz Geçiş: {switchVariant!.CanonicalText}"
                : null;
            _clearSnapshotHotkeyButton.Visibility = Visibility.Visible;
        }
    }

    public void TriggerRecapture()
    {
        if (_isRecapturing)
        {
            return;
        }

        _isRecapturing = true;
        _ownerWindow.Cursor = WpfCursors.Wait;
        try
        {
            ApplyCaptureResult(_recaptureFunc());
        }
        finally
        {
            _ownerWindow.Cursor = WpfCursors.Arrow;
            _isRecapturing = false;
        }
    }

    private void OnRecaptureClick(object sender, RoutedEventArgs e) => TriggerRecapture();

    private void UpdateCountsAndSummary()
    {
        var appsCount = _selectedAppIndices.Count;
        var foldersCount = _selectedFolderIndices.Count;
        var urlsCount = _tabs.Count(t => _selectedTabUrls.Contains(t.Url));
        var filesCount = _files.Count;

        _summaryText.Text = $"{appsCount} uygulama · {foldersCount} klasör · {urlsCount} site · {filesCount} dosya seçili";
        _onCountsChanged(appsCount, foldersCount, urlsCount, filesCount);
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var name = _nameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ModernDialog.ShowWarning("Eksik Bilgi", "Lütfen bir snapshot adı girin.", _ownerWindow);
            _nameTextBox.Focus();
            return;
        }

        var selectedApps = _selectedAppIndices
            .OrderBy(i => i)
            .Where(i => i >= 0 && i < _capturedApps.Count)
            .Select(i => _capturedApps[i])
            .ToList();

        var selectedFolders = _selectedFolderIndices
            .OrderBy(i => i)
            .Where(i => i >= 0 && i < _capturedFolders.Count)
            .Select(i => _capturedFolders[i])
            .ToList();

        var selectedUrls = _tabs
            .Where(t => _selectedTabUrls.Contains(t.Url))
            .Select(t => t.Url)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var snapshot = new WorkspaceSnapshot
        {
            Id = _editingSnapshotId ?? Guid.NewGuid().ToString("N"),
            Name = name,
            Note = _noteTextBox.Text.Trim(),
            CreatedAt = _editingCreatedAt ?? DateTimeOffset.UtcNow,
            Apps = selectedApps,
            FolderWindows = selectedFolders,
            Folders = selectedFolders.Select(f => f.Path).ToList(),
            Files = [.. _files],
            Urls = selectedUrls,
            BrowserWindows = selectedUrls.Count > 0 ? [.. _capturedBrowserWindows] : [],
            Hotkey = _snapshotHotkey
        };

        _editingSnapshotId = null;
        _editingCreatedAt = null;
        _editBanner.Visibility = Visibility.Collapsed;
        _saveButton.Content = "Dondur ve Kaydet";
        _nameTextBox.Text = $"Snapshot {DateTime.Now:yyyy-MM-dd HH:mm}";
        _noteTextBox.Text = string.Empty;
        _snapshotHotkey = null;
        UpdateSnapshotHotkeyUi();

        _onSaveSnapshot(snapshot);
    }

    private static Border CreateCardRow(UIElement leftControl, UIElement iconVisual, UIElement centerContent, UIElement rightVisual)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        SetColumn(leftControl, 0);
        SetColumn(iconVisual, 1);
        SetColumn(centerContent, 2);
        SetColumn(rightVisual, 3);

        grid.Children.Add(leftControl);
        grid.Children.Add(iconVisual);
        grid.Children.Add(centerContent);
        grid.Children.Add(rightVisual);

        var card = new Border
        {
            Background = WpfTheme.BgCard,
            BorderBrush = WpfTheme.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 4, 8),
            Child = grid
        };
        card.MouseEnter += (_, _) => card.Background = WpfTheme.BgCardHover;
        card.MouseLeave += (_, _) => card.Background = WpfTheme.BgCard;
        return card;
    }

    private static UIElement CreateGlyphBox(string glyph, System.Windows.Media.Brush foreground) => new TextBlock
    {
        Text = glyph,
        FontSize = 15,
        Foreground = foreground,
        Width = 22,
        TextAlignment = TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(10, 0, 10, 0)
    };

    private static TextBlock CreateEmptyHint(string text) => new()
    {
        Text = text,
        Foreground = WpfTheme.TextSecondary,
        FontSize = 13,
        Margin = new Thickness(4, 16, 4, 4),
        TextWrapping = TextWrapping.Wrap
    };

    private static string LocalizeWindowState(SavedWindowState state) => state switch
    {
        SavedWindowState.Maximized => "Tam Ekran",
        SavedWindowState.Minimized => "Simge Durumunda",
        _ => "Normal"
    };

    private static string ExtractHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host) ? uri.Host : url;

    private static string FormatDisplayUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return url;
        }

        var compact = uri.Host + (uri.PathAndQuery == "/" ? string.Empty : uri.PathAndQuery);
        return compact.Length > 84 ? compact[..83] + "…" : compact;
    }
}
