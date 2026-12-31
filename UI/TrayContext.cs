using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Forms.Integration;
using DeskFreeze.Models;
using DeskFreeze.Services;

namespace DeskFreeze.UI;

public sealed class TrayContext : ApplicationContext
{
    private const int QuickFreezeHotkeyId = 0xDF01;
    private const int SnapshotHotkeyBaseId = 0xDF10;

    private readonly ISnapshotStorage _storage;
    private readonly SettingsStorage _settingsStorage;
    private readonly SystemIntegrationService _systemIntegration;
    private readonly IRestoreService _restoreService;
    private readonly WindowCaptureService _captureService;
    private readonly string _snapshotsDirectory;
    private readonly NotifyIcon _notifyIcon;
    private readonly Control _uiInvoker;
    private readonly RegisteredWaitHandle? _showEventRegistration;
    private readonly HotkeyMessageWindow _hotkeyWindow;
    private AppSettings _settings;
    private SnapshotDialog? _mainWindow;
    private TrayFlyoutWindow? _activeFlyout;
    private DateTime _lastFlyoutClosedUtc = DateTime.MinValue;
    private int _isRestoring;
    private int _isFreezing;

    public TrayContext(
        ISnapshotStorage storage,
        SettingsStorage settingsStorage,
        SystemIntegrationService systemIntegration,
        IRestoreService restoreService,
        WindowCaptureService captureService,
        string snapshotsDirectory,
        EventWaitHandle? showWindowEvent = null,
        bool startMinimizedArg = false)
    {
        _storage = storage;
        _settingsStorage = settingsStorage;
        _systemIntegration = systemIntegration;
        _restoreService = restoreService;
        _captureService = captureService;
        _snapshotsDirectory = snapshotsDirectory;
        _settings = _settingsStorage.Load();
        WpfTheme.ApplyTheme(_settings.Theme);

        // Startup kısayolunun gerçek durumuyla senkronize et
        _settings.StartWithWindows = _systemIntegration.IsStartWithWindowsEnabled();

        _uiInvoker = new Control();
        _ = _uiInvoker.Handle;

        _notifyIcon = new NotifyIcon
        {
            Icon = AppIcon.Get(),
            Text = "DeskFreeze — Çalışma Bağlamı Dondurucu",
            Visible = true
        };
        _notifyIcon.MouseUp += OnNotifyIconMouseUp;

        _hotkeyWindow = new HotkeyMessageWindow();
        RegisterAllHotkeys(showWarningOnConflict: true);

        if (showWindowEvent is not null)
        {
            _showEventRegistration = ThreadPool.RegisterWaitForSingleObject(
                showWindowEvent,
                (_, timedOut) =>
                {
                    if (!timedOut)
                    {
                        InvokeOnUi(() => OpenMainWindow(SnapshotDialog.SectionApps));
                    }
                },
                state: null,
                millisecondsTimeOutInterval: Timeout.Infinite,
                executeOnlyOnce: false);
        }

        if (!startMinimizedArg && !_settings.StartMinimizedToTray)
        {
            InvokeOnUi(() => OpenMainWindow(SnapshotDialog.SectionApps));
        }
        else
        {
            ScheduleIdleMemoryTrim();
        }
    }

    private void OnNotifyIconMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            ToggleTrayFlyout();
        }
        else if (e.Button == MouseButtons.Left)
        {
            OpenMainWindow(SnapshotDialog.SectionApps);
        }
    }

    private void ToggleTrayFlyout()
    {
        if (_activeFlyout is not null)
        {
            try
            {
                _activeFlyout.Close();
            }
            catch
            {
                // Yoksay.
            }
            _activeFlyout = null;
            return;
        }

        if ((DateTime.UtcNow - _lastFlyoutClosedUtc).TotalMilliseconds < 250)
        {
            return;
        }

        var snapshots = _storage.LoadAll();
        var flyout = new TrayFlyoutWindow(
            snapshots,
            _settings.QuickFreezeHotkey,
            onQuickFreeze: PerformQuickFreeze,
            onOpenMainWindow: () => OpenMainWindow(SnapshotDialog.SectionApps),
            onRestoreSnapshot: RestoreSnapshot,
            onOpenSavedSnapshots: () => OpenMainWindow(SnapshotDialog.SectionSavedSnapshots),
            onOpenSettings: () => OpenMainWindow(SnapshotDialog.SectionSettings),
            onOpenFolder: OpenSnapshotsFolder,
            onExit: RequestExit);

        ElementHost.EnableModelessKeyboardInterop(flyout);
        _activeFlyout = flyout;
        flyout.Closed += (_, _) =>
        {
            _lastFlyoutClosedUtc = DateTime.UtcNow;
            if (ReferenceEquals(_activeFlyout, flyout))
            {
                _activeFlyout = null;
            }
            ScheduleIdleMemoryTrim();
        };
        flyout.Show();
        flyout.Activate();
    }

    private void OpenMainWindow(int sectionIndex)
    {
        if (_mainWindow is not null)
        {
            if (sectionIndex <= SnapshotDialog.SectionNotesFiles)
            {
                _mainWindow.RefreshLiveCaptureIfNotEditing();
            }
            _mainWindow.NavigateToSection(sectionIndex);
            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }

            _mainWindow.Topmost = true;
            _mainWindow.Topmost = false;
            _mainWindow.Activate();
            return;
        }

        var capture = _captureService.CaptureWorkspace(_settings.CaptureBrowserTabs);
        _lastCapture = capture;
        var window = CreateMainWindow(capture);

        window.NavigateToSection(sectionIndex);
        window.Show();
        window.Activate();
    }

    private CaptureResult? _lastCapture;

    private SnapshotDialog CreateMainWindow(CaptureResult capture)
    {
        var window = new SnapshotDialog(
            capture,
            () =>
            {
                var fresh = _captureService.CaptureWorkspace(_settings.CaptureBrowserTabs);
                _lastCapture = fresh;
                return fresh;
            },
            _storage,
            _systemIntegration,
            _settings,
            OnSettingsUpdated,
            (candidate, ignoreId) => CheckHotkeyConflict(candidate, ignoreSnapshotId: ignoreId),
            EditQuickFreezeHotkey,
            SaveSnapshotFromUi,
            RestoreSnapshot,
            AssignSnapshotHotkey,
            DeleteSnapshot,
            PerformQuickFreeze,
            OpenSnapshotsFolder,
            RequestExit);

        ElementHost.EnableModelessKeyboardInterop(window);
        _mainWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_mainWindow, window))
            {
                _mainWindow = null;
                ScheduleIdleMemoryTrim();
            }
        };
        return window;
    }

    private int _trimGeneration;

    private void ScheduleIdleMemoryTrim()
    {
        var gen = Interlocked.Increment(ref _trimGeneration);
        _ = Task.Delay(1500).ContinueWith(_ =>
        {
            if (gen == Volatile.Read(ref _trimGeneration) && _mainWindow is null && _activeFlyout is null)
            {
                NativeWindowInterop.TrimWorkingSet();
            }
        });
    }

    private void OnSettingsUpdated(AppSettings updated)
    {
        var themeChanged = !string.Equals(
            WpfTheme.IsDarkTheme ? AppSettings.ThemeDark : AppSettings.ThemeLight,
            updated.Theme,
            StringComparison.OrdinalIgnoreCase);

        _settings = updated;
        _settingsStorage.Save(_settings);

        if (themeChanged)
        {
            ApplyThemeLive(_settings.Theme);
        }
    }

    private void ApplyThemeLive(string theme)
    {
        WpfTheme.ApplyTheme(theme);

        if (_activeFlyout is not null)
        {
            try
            {
                _activeFlyout.Close();
            }
            catch
            {
                // Yoksay.
            }
            _activeFlyout = null;
        }

        if (_mainWindow is null)
        {
            return;
        }

        var oldWindow = _mainWindow;
        var section = oldWindow.CurrentSection;
        var left = oldWindow.Left;
        var top = oldWindow.Top;
        var width = oldWindow.Width;
        var height = oldWindow.Height;
        var state = oldWindow.WindowState;

        var capture = _lastCapture ?? new CaptureResult([], [], []);
        var replacement = CreateMainWindow(capture);
        replacement.WindowStartupLocation = WindowStartupLocation.Manual;
        replacement.Left = left;
        replacement.Top = top;
        replacement.Width = width;
        replacement.Height = height;
        replacement.WindowState = state;
        replacement.NavigateToSection(section);
        replacement.Show();
        replacement.Activate();

        oldWindow.AllowRealClose = true;
        oldWindow.Close();
    }

    private void SaveSnapshotFromUi(WorkspaceSnapshot snapshot)
    {
        try
        {
            _storage.Save(snapshot);
            RegisterAllHotkeys(showWarningOnConflict: false);
            ShowBalloon("DeskFreeze", $"'{snapshot.Name}' kaydedildi.", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Program.LogError("TrayContext.SaveSnapshotFromUi", ex);
            ModernDialog.ShowError("Kaydetme Hatası", $"Snapshot kaydedilemedi: {ex.Message}", _mainWindow);
        }
    }

    private void RegisterAllHotkeys(bool showWarningOnConflict)
    {
        _hotkeyWindow.UnregisterAll();

        if (HotkeyParser.TryParse(_settings.QuickFreezeHotkey, out var quickParsed, out _))
        {
            var registered = _hotkeyWindow.TryRegister(
                QuickFreezeHotkeyId,
                quickParsed!.Modifiers | NativeWindowInterop.MOD_NOREPEAT,
                (uint)quickParsed.Key,
                PerformQuickFreeze);

            if (!registered && showWarningOnConflict)
            {
                var err = Marshal.GetLastWin32Error();
                Program.LogError("TrayContext.RegisterHotKey", new InvalidOperationException($"{quickParsed.CanonicalText} kaydedilemedi (Win32={err})."));
                ShowBalloon(
                    "DeskFreeze — Kısayol Çakışması",
                    $"{quickParsed.CanonicalText} kısayolu başka bir uygulama tarafından kullanılıyor.",
                    ToolTipIcon.Warning);
            }
        }

        var nextId = SnapshotHotkeyBaseId;
        foreach (var snapshot in _storage.LoadAll())
        {
            if (string.IsNullOrWhiteSpace(snapshot.Hotkey) ||
                !HotkeyParser.TryParse(snapshot.Hotkey, out var snapParsed, out _, allowShift: true) ||
                snapParsed is null)
            {
                continue;
            }

            var targetId = snapshot.Id;
            var ok = _hotkeyWindow.TryRegister(
                nextId++,
                snapParsed.Modifiers | NativeWindowInterop.MOD_NOREPEAT,
                (uint)snapParsed.Key,
                () => RestoreSnapshotById(targetId, switchMode: false));

            if (!ok)
            {
                var err = Marshal.GetLastWin32Error();
                Program.LogError($"TrayContext.RegisterSnapshotHotkey({snapshot.Name})", new InvalidOperationException($"{snapParsed.CanonicalText} kaydedilemedi (Win32={err})."));
            }

            if (HotkeyParser.TryGetSwitchVariant(snapParsed, out var switchParsed) && switchParsed is not null)
            {
                var switchOk = _hotkeyWindow.TryRegister(
                    nextId++,
                    switchParsed.Modifiers | NativeWindowInterop.MOD_NOREPEAT,
                    (uint)switchParsed.Key,
                    () => RestoreSnapshotById(targetId, switchMode: true));

                if (!switchOk)
                {
                    var err = Marshal.GetLastWin32Error();
                    Program.LogError($"TrayContext.RegisterSnapshotSwitchHotkey({snapshot.Name})", new InvalidOperationException($"{switchParsed.CanonicalText} kaydedilemedi (Win32={err})."));
                }
            }
        }
    }

    private string? CheckHotkeyConflict(
        string candidateHotkey,
        string? ignoreSnapshotId = null,
        bool ignoreQuickFreeze = false,
        IReadOnlyList<(string Id, string Name, string? Hotkey)>? cachedSnapshots = null)
    {
        var existing = cachedSnapshots ?? _storage.LoadAll().Select(s => (s.Id, s.Name, s.Hotkey)).ToList();
        return HotkeyParser.CheckConflict(
            candidateHotkey,
            isSnapshotHotkey: !ignoreQuickFreeze,
            quickFreezeHotkey: _settings.QuickFreezeHotkey,
            existingSnapshots: existing,
            ignoreSnapshotId: ignoreSnapshotId,
            ignoreQuickFreeze: ignoreQuickFreeze);
    }

    private string? EditQuickFreezeHotkey()
    {
        var cachedSnapshots = _storage.LoadAll().Select(s => (s.Id, s.Name, s.Hotkey)).ToList();
        var dialog = new HotkeyDialog(
            "Hızlı Dondur Kısayolu",
            "Uygulama arka plandayken anında snapshot almak için yeni tuş kombinasyonuna basın.",
            _settings.QuickFreezeHotkey,
            allowClear: false,
            conflictChecker: candidate => CheckHotkeyConflict(candidate, ignoreQuickFreeze: true, cachedSnapshots: cachedSnapshots));

        if (_mainWindow is not null && _mainWindow.IsVisible)
        {
            dialog.Owner = _mainWindow;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.SelectedHotkey))
        {
            return null;
        }

        var newHotkey = dialog.SelectedHotkey;
        if (string.Equals(newHotkey, _settings.QuickFreezeHotkey, StringComparison.OrdinalIgnoreCase))
        {
            return _settings.QuickFreezeHotkey;
        }

        if (!HotkeyParser.TryParse(newHotkey, out var parsed, out _))
        {
            return null;
        }

        var previousHotkey = _settings.QuickFreezeHotkey;
        _hotkeyWindow.Unregister(QuickFreezeHotkeyId);

        var ok = _hotkeyWindow.TryRegister(
            QuickFreezeHotkeyId,
            parsed!.Modifiers | NativeWindowInterop.MOD_NOREPEAT,
            (uint)parsed.Key,
            PerformQuickFreeze);

        if (!ok)
        {
            if (HotkeyParser.TryParse(previousHotkey, out var prevParsed, out _))
            {
                _hotkeyWindow.TryRegister(
                    QuickFreezeHotkeyId,
                    prevParsed!.Modifiers | NativeWindowInterop.MOD_NOREPEAT,
                    (uint)prevParsed.Key,
                    PerformQuickFreeze);
            }

            ModernDialog.ShowWarning(
                "Kısayol Çakışması",
                $"'{newHotkey}' kısayolu başka bir uygulama tarafından kullanılıyor. Önceki kısayol ({previousHotkey}) korundu.",
                _mainWindow);
            return previousHotkey;
        }

        _settings.QuickFreezeHotkey = parsed.CanonicalText;
        _settingsStorage.Save(_settings);
        _mainWindow?.UpdateQuickFreezeHotkeyDisplay(_settings.QuickFreezeHotkey);

        ShowBalloon("DeskFreeze", $"Hızlı Dondur kısayolu '{_settings.QuickFreezeHotkey}' olarak güncellendi.", ToolTipIcon.Info);
        return _settings.QuickFreezeHotkey;
    }

    private void AssignSnapshotHotkey(WorkspaceSnapshot snapshot)
    {
        var cachedSnapshots = _storage.LoadAll().Select(s => (s.Id, s.Name, s.Hotkey)).ToList();
        var dialog = new HotkeyDialog(
            $"Kısayol Ata — {snapshot.Name}",
            "Bu snapshot'ı geri yüklemek için tuş kombinasyonuna basın. Shift+ aynı kısayol otomatik olarak Temiz Geçiş için ayrılır.",
            snapshot.Hotkey,
            allowClear: !string.IsNullOrWhiteSpace(snapshot.Hotkey),
            conflictChecker: candidate => CheckHotkeyConflict(candidate, ignoreSnapshotId: snapshot.Id, cachedSnapshots: cachedSnapshots),
            allowShift: false);

        if (_mainWindow is not null && _mainWindow.IsVisible)
        {
            dialog.Owner = _mainWindow;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var newHotkey = dialog.WasCleared ? null : dialog.SelectedHotkey;
        string? switchHotkeyText = null;
        if (!string.IsNullOrWhiteSpace(newHotkey) && HotkeyParser.TryParse(newHotkey, out var parsed, out _, allowShift: false) && parsed is not null)
        {
            var isSameAsCurrent = string.Equals(snapshot.Hotkey, parsed.CanonicalText, StringComparison.OrdinalIgnoreCase);
            if (!isSameAsCurrent)
            {
                const int probeId = 0xDF02;
                var canRegister = _hotkeyWindow.TryRegister(
                    probeId,
                    parsed.Modifiers | NativeWindowInterop.MOD_NOREPEAT,
                    (uint)parsed.Key,
                    () => { });
                _hotkeyWindow.Unregister(probeId);

                if (!canRegister)
                {
                    ModernDialog.ShowWarning(
                        "Kısayol Çakışması",
                        $"'{parsed.CanonicalText}' başka bir uygulama tarafından kullanılıyor.",
                        _mainWindow);
                    return;
                }

                if (HotkeyParser.TryGetSwitchVariant(parsed, out var switchParsed) && switchParsed is not null)
                {
                    const int switchProbeId = 0xDF03;
                    var canRegisterSwitch = _hotkeyWindow.TryRegister(
                        switchProbeId,
                        switchParsed.Modifiers | NativeWindowInterop.MOD_NOREPEAT,
                        (uint)switchParsed.Key,
                        () => { });
                    _hotkeyWindow.Unregister(switchProbeId);

                    if (!canRegisterSwitch)
                    {
                        ModernDialog.ShowWarning(
                            "Kısayol Çakışması",
                            $"Temiz geçiş kısayolu '{switchParsed.CanonicalText}' başka bir uygulama tarafından kullanılıyor.",
                            _mainWindow);
                        return;
                    }

                    switchHotkeyText = switchParsed.CanonicalText;
                }
            }
            else if (HotkeyParser.TryGetSwitchVariant(parsed, out var existingSwitch) && existingSwitch is not null)
            {
                switchHotkeyText = existingSwitch.CanonicalText;
            }

            newHotkey = parsed.CanonicalText;
        }

        try
        {
            snapshot.Hotkey = newHotkey;
            _storage.Save(snapshot);
            RegisterAllHotkeys(showWarningOnConflict: false);
            _mainWindow?.RefreshSavedSnapshots();

            var msg = string.IsNullOrWhiteSpace(newHotkey)
                ? $"'{snapshot.Name}' kısayolu temizlendi."
                : switchHotkeyText is not null
                    ? $"'{snapshot.Name}' kısayolu: {newHotkey} (Temiz Geçiş: {switchHotkeyText})"
                    : $"'{snapshot.Name}' için kısayol: {newHotkey}";
            ShowBalloon("DeskFreeze", msg, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Program.LogError($"TrayContext.AssignSnapshotHotkey({snapshot.Id})", ex);
            ModernDialog.ShowError("Kısayol Hatası", $"Kısayol kaydedilemedi: {ex.Message}", _mainWindow);
        }
    }

    private void PerformQuickFreeze()
    {
        if (Interlocked.CompareExchange(ref _isFreezing, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var capture = _captureService.CaptureWorkspace(_settings.CaptureBrowserTabs);
            var snapshot = new WorkspaceSnapshot
            {
                Name = $"Snapshot {DateTime.Now:yyyy-MM-dd HH:mm}",
                CreatedAt = DateTimeOffset.UtcNow,
                Apps = capture.Apps.ToList(),
                FolderWindows = capture.FolderWindows.ToList(),
                Folders = capture.FolderWindows.Select(f => f.Path).ToList(),
                Urls = capture.Urls.ToList(),
                BrowserWindows = capture.BrowserWindows?.ToList() ?? []
            };

            _storage.Save(snapshot);
            _mainWindow?.RefreshSavedSnapshots();

            ShowBalloon(
                "DeskFreeze — Hızlı Dondur",
                $"Snapshot kaydedildi: {snapshot.Apps.Count} uygulama, {snapshot.FolderWindows.Count} klasör, {snapshot.Urls.Count} site.",
                ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Program.LogError("TrayContext.PerformQuickFreeze", ex);
            ModernDialog.ShowError("Hızlı Dondurma Hatası", $"Hızlı dondurma başarısız: {ex.Message}", _mainWindow);
        }
        finally
        {
            Interlocked.Exchange(ref _isFreezing, 0);
        }
    }

    private void RestoreSnapshotById(string snapshotId, bool switchMode = false)
    {
        var snapshot = _storage.Load(snapshotId);
        if (snapshot is not null)
        {
            RestoreSnapshot(snapshot, switchMode);
        }
    }

    private void RestoreSnapshot(WorkspaceSnapshot snapshot, bool switchMode = false)
    {
        if (Interlocked.CompareExchange(ref _isRestoring, 1, 0) != 0)
        {
            ShowBalloon("DeskFreeze", "Geri yükleme zaten devam ediyor, lütfen bekleyin...", ToolTipIcon.Info);
            return;
        }

        var progressMsg = switchMode
            ? $"'{snapshot.Name}' düzenine temiz geçiş yapılıyor..."
            : $"'{snapshot.Name}' geri yükleniyor...";
        ShowBalloon("DeskFreeze", progressMsg, ToolTipIcon.Info);

        _ = Task.Run(() =>
        {
            try
            {
                var report = _restoreService.Restore(snapshot, switchMode);
                InvokeOnUi(() => ShowRestoreSummary(snapshot, report, switchMode));
            }
            catch (Exception ex)
            {
                Program.LogError($"TrayContext.RestoreSnapshot({snapshot.Id})", ex);
                InvokeOnUi(() => ModernDialog.ShowError(
                    "Geri Yükleme Hatası",
                    $"Geri yükleme sırasında hata oluştu: {ex.Message}",
                    _mainWindow));
            }
            finally
            {
                Interlocked.Exchange(ref _isRestoring, 0);
            }
        });
    }

    private void ShowRestoreSummary(WorkspaceSnapshot snapshot, RestoreReport report, bool switchMode = false)
    {
        var hasSkipped = report.Skipped.Count > 0;
        var hasCloseFailed = report.CloseFailedItems.Count > 0;
        var hasNote = !string.IsNullOrWhiteSpace(snapshot.Note);
        var alreadyOpenCount = report.AlreadyOpenItems.Count;
        var closedCount = report.ClosedItems.Count;

        var statsParts = new List<string>(5);
        if (switchMode || closedCount > 0)
        {
            statsParts.Add($"Kapatılan: {closedCount}");
        }
        if (hasCloseFailed)
        {
            statsParts.Add($"Kapatılamayan: {report.CloseFailedItems.Count}");
        }
        statsParts.Add($"Açılan: {report.Opened.Count}");
        statsParts.Add($"Zaten açık: {alreadyOpenCount}");
        statsParts.Add($"Atlanan: {report.Skipped.Count}");
        var statsLine = string.Join(" · ", statsParts);

        var actionVerb = switchMode ? "düzenine geçildi" : "geri yüklendi";
        var hasWarning = hasSkipped || hasCloseFailed;

        if (!_settings.ShowRestoreSummary)
        {
            ShowBalloon(
                "DeskFreeze",
                $"'{snapshot.Name}' {actionVerb} ({statsLine}).",
                hasWarning ? ToolTipIcon.Warning : ToolTipIcon.Info);
            return;
        }

        if (!hasWarning && !hasNote)
        {
            ShowBalloon("DeskFreeze", $"'{snapshot.Name}' {actionVerb} ({statsLine}).", ToolTipIcon.Info);
            return;
        }

        var message = new StringBuilder();
        message.AppendLine($"'{snapshot.Name}' {actionVerb}.");
        message.AppendLine(statsLine);

        if (hasNote)
        {
            message.AppendLine();
            message.AppendLine("Nerede kaldım? Notu:");
            message.AppendLine(snapshot.Note);
        }

        if (hasCloseFailed)
        {
            const int maxDisplay = 10;
            message.AppendLine();
            message.AppendLine("Kapatılamayan pencereler (kaydedilmemiş değişiklik olabilir):");
            var shown = Math.Min(report.CloseFailedItems.Count, maxDisplay);
            for (var i = 0; i < shown; i++)
            {
                message.AppendLine($"- {report.CloseFailedItems[i]}");
            }
        }

        if (hasSkipped)
        {
            const int maxSkippedDisplay = 15;
            message.AppendLine();
            message.AppendLine("Atlanan öğeler:");
            var shown = Math.Min(report.Skipped.Count, maxSkippedDisplay);
            for (var i = 0; i < shown; i++)
            {
                message.AppendLine($"- {report.Skipped[i]}");
            }

            if (report.Skipped.Count > maxSkippedDisplay)
            {
                message.AppendLine($"... ve {report.Skipped.Count - maxSkippedDisplay} öğe daha");
            }
        }

        if (hasWarning)
        {
            ModernDialog.ShowWarning("Geri Yükleme Özeti", message.ToString().TrimEnd(), _mainWindow);
        }
        else
        {
            ModernDialog.ShowInfo("Geri Yükleme Özeti", message.ToString().TrimEnd(), _mainWindow);
        }
    }

    private void DeleteSnapshot(WorkspaceSnapshot snapshot)
    {
        var confirmed = ModernDialog.Confirm(
            "Snapshot'ı Sil",
            $"'{snapshot.Name}' kalıcı olarak silinsin mi?\nBu işlem geri alınamaz.",
            confirmText: "Evet, Sil",
            cancelText: "İptal",
            isDanger: true,
            owner: _mainWindow);

        if (!confirmed)
        {
            return;
        }

        try
        {
            _storage.Delete(snapshot.Id);
            RegisterAllHotkeys(showWarningOnConflict: false);
            _mainWindow?.NotifySnapshotDeleted(snapshot.Id);
        }
        catch (Exception ex)
        {
            Program.LogError($"TrayContext.DeleteSnapshot({snapshot.Id})", ex);
            ModernDialog.ShowError("Silme Hatası", $"Snapshot silinemedi: {ex.Message}", _mainWindow);
        }
    }

    private void OpenSnapshotsFolder()
    {
        try
        {
            Directory.CreateDirectory(_snapshotsDirectory);
            Process.Start(new ProcessStartInfo(_snapshotsDirectory)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Program.LogError("TrayContext.OpenSnapshotsFolder", ex);
            ModernDialog.ShowError("Klasör Açılamadı", $"Klasör açılamadı: {ex.Message}", _mainWindow);
        }
    }

    private void ShowBalloon(string title, string message, ToolTipIcon icon)
    {
        if (!_settings.ShowNotifications)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(3000, title, message, icon);
    }

    private void InvokeOnUi(Action action)
    {
        if (_uiInvoker.IsDisposed || !_uiInvoker.IsHandleCreated)
        {
            return;
        }

        if (_uiInvoker.InvokeRequired)
        {
            _uiInvoker.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }

    private void RequestExit()
    {
        if (_activeFlyout is not null)
        {
            try
            {
                _activeFlyout.Close();
            }
            catch
            {
                // Yoksay.
            }
            _activeFlyout = null;
        }

        if (_mainWindow is not null)
        {
            _mainWindow.AllowRealClose = true;
            _mainWindow.Close();
            _mainWindow = null;
        }

        _notifyIcon.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _showEventRegistration?.Unregister(waitObject: null);
            _hotkeyWindow.Dispose();

            if (_activeFlyout is not null)
            {
                try
                {
                    _activeFlyout.Close();
                }
                catch
                {
                    // Yoksay.
                }
                _activeFlyout = null;
            }

            if (_mainWindow is not null)
            {
                _mainWindow.AllowRealClose = true;
                _mainWindow.Close();
                _mainWindow = null;
            }

            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _uiInvoker.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class HotkeyMessageWindow : NativeWindow, IDisposable
    {
        private readonly Dictionary<int, Action> _handlers = [];
        private bool _disposed;

        public HotkeyMessageWindow()
        {
            CreateHandle(new CreateParams());
        }

        public bool TryRegister(int id, uint modifiers, uint virtualKey, Action handler)
        {
            if (Handle == IntPtr.Zero)
            {
                return false;
            }

            Unregister(id);
            if (!NativeWindowInterop.RegisterHotKey(Handle, id, modifiers, virtualKey))
            {
                return false;
            }

            _handlers[id] = handler;
            return true;
        }

        public void Unregister(int id)
        {
            if (_handlers.Remove(id) && Handle != IntPtr.Zero)
            {
                _ = NativeWindowInterop.UnregisterHotKey(Handle, id);
            }
        }

        public void UnregisterAll()
        {
            foreach (var id in _handlers.Keys.ToArray())
            {
                if (Handle != IntPtr.Zero)
                {
                    _ = NativeWindowInterop.UnregisterHotKey(Handle, id);
                }
            }

            _handlers.Clear();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeWindowInterop.WM_HOTKEY &&
                _handlers.TryGetValue(m.WParam.ToInt32(), out var handler))
            {
                handler();
                return;
            }

            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            UnregisterAll();

            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }
}
