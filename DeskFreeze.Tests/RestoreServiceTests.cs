using DeskFreeze.Models;
using DeskFreeze.Services;
using Xunit;

namespace DeskFreeze.Tests;

public sealed class RestoreServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _existingFile;

    public RestoreServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"DeskFreezeRestoreTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _existingFile = Path.Combine(_tempDir, "readme.txt");
        File.WriteAllText(_existingFile, "test");
    }

    [Fact]
    public void Restore_SkipsMissingPaths_And_InvalidUrls_WhileOpeningValidItems()
    {
        var launched = new List<string>();
        var service = new RestoreService(target => launched.Add(target), errorLogger: (_, _) => { });

        var missingFolder = Path.Combine(_tempDir, "missing-folder");
        var missingFile = Path.Combine(_tempDir, "missing.txt");

        var snapshot = new WorkspaceSnapshot
        {
            Name = "Karma",
            Folders = [_tempDir, missingFolder],
            Files = [_existingFile, missingFile],
            Urls =
            [
                "https://example.com",
                "http://localhost:5000",
                "javascript:alert(1)",
                "not-a-valid-uri",
                "ftp://example.com/file"
            ]
        };

        var report = service.Restore(snapshot);

        Assert.Equal(4, report.Opened.Count);
        Assert.Equal(4, launched.Count);
        Assert.Contains(_tempDir, report.Opened);
        Assert.Contains(_existingFile, report.Opened);
        Assert.Contains("https://example.com", report.Opened);
        Assert.Contains("http://localhost:5000", report.Opened);

        Assert.Equal(5, report.Skipped.Count);
        Assert.Contains(missingFolder, report.Skipped);
        Assert.Contains(missingFile, report.Skipped);
        Assert.Contains("javascript:alert(1)", report.Skipped);
        Assert.Contains("not-a-valid-uri", report.Skipped);
        Assert.Contains("ftp://example.com/file", report.Skipped);
    }

    [Fact]
    public void Restore_ContinuesWhenLauncherThrows_And_MarksFailedItemAsSkipped()
    {
        var service = new RestoreService(target =>
        {
            if (target.Contains("fail", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Simulated launch error");
            }
        }, errorLogger: (_, _) => { });

        var snapshot = new WorkspaceSnapshot
        {
            Name = "PartialFailure",
            Urls = ["https://fail.example.com", "https://ok.example.com"]
        };

        var report = service.Restore(snapshot);

        Assert.Single(report.Opened);
        Assert.Contains("https://ok.example.com", report.Opened);
        Assert.Single(report.Skipped);
        Assert.Contains("https://fail.example.com", report.Skipped);
    }

    [Fact]
    public void Restore_AppsAndFolderWindows_OpensValid_SkipsMissing_AndAvoidsDuplicateFolders()
    {
        var launched = new List<string>();
        var service = new RestoreService(target => launched.Add(target), errorLogger: (_, _) => { });

        var validExe = Path.Combine(_tempDir, "editor.exe");
        File.WriteAllText(validExe, string.Empty);
        var missingExe = Path.Combine(_tempDir, "missing-app.exe");
        var missingFolder = Path.Combine(_tempDir, "missing-dir");

        var snapshot = new WorkspaceSnapshot
        {
            Name = "FullRestore",
            FolderWindows =
            [
                new FolderWindowState { Path = _tempDir, X = 10, Y = 10, Width = 800, Height = 600 },
                new FolderWindowState { Path = missingFolder, X = 10, Y = 10, Width = 800, Height = 600 }
            ],
            Folders = [_tempDir],
            Apps =
            [
                new AppWindowState { ProcessName = "editor", ExecutablePath = validExe, Width = 900, Height = 700 },
                new AppWindowState { ProcessName = "ghost", ExecutablePath = missingExe, Width = 900, Height = 700 }
            ]
        };

        var report = service.Restore(snapshot);

        Assert.Equal(2, report.Opened.Count);
        Assert.Equal(2, launched.Count);
        Assert.Contains(_tempDir, report.Opened);
        Assert.Contains(validExe, report.Opened);

        Assert.Equal(2, report.Skipped.Count);
        Assert.Contains(missingFolder, report.Skipped);
        Assert.Contains(missingExe, report.Skipped);
    }

    [Fact]
    public void Restore_BlocksDangerousExtensionsAndUnsafeArguments()
    {
        var launched = new List<string>();
        var service = new RestoreService(target => launched.Add(target), errorLogger: (_, _) => { });

        var validExe = Path.Combine(_tempDir, "safe.exe");
        var batFile = Path.Combine(_tempDir, "script.bat");
        var ps1File = Path.Combine(_tempDir, "script.ps1");
        var vbsFile = Path.Combine(_tempDir, "macro.vbs");
        File.WriteAllText(validExe, string.Empty);
        File.WriteAllText(batFile, "echo hi");
        File.WriteAllText(ps1File, "Write-Host hi");
        File.WriteAllText(vbsFile, "MsgBox 1");

        var snapshot = new WorkspaceSnapshot
        {
            Name = "SecurityCheck",
            Apps =
            [
                new AppWindowState { ProcessName = "badbat", ExecutablePath = batFile },
                new AppWindowState { ProcessName = "badps1", ExecutablePath = ps1File },
                new AppWindowState { ProcessName = "inject", ExecutablePath = validExe, Arguments = "--flag & calc.exe" },
                new AppWindowState { ProcessName = "safe", ExecutablePath = validExe, Arguments = "--workspace C:\\proj" }
            ],
            Files =
            [
                _existingFile,
                batFile,
                ps1File,
                vbsFile
            ]
        };

        var report = service.Restore(snapshot);

        Assert.Equal(2, report.Opened.Count);
        Assert.Contains(validExe, report.Opened);
        Assert.Contains(_existingFile, report.Opened);

        Assert.Equal(6, report.Skipped.Count);
        Assert.Contains(batFile, report.Skipped);
        Assert.Contains(ps1File, report.Skipped);
        Assert.Contains(vbsFile, report.Skipped);
    }

    [Fact]
    public void Restore_SkipsReopeningAlreadyOpenItems_AndAllowsSafePwaArguments()
    {
        var launched = new List<string>();
        var openExe = Path.Combine(_tempDir, "already_open.exe");
        var closedExe = Path.Combine(_tempDir, "closed_pwa.exe");
        File.WriteAllText(openExe, string.Empty);
        File.WriteAllText(closedExe, string.Empty);

        var openFolder = Path.Combine(_tempDir, "OpenDir");
        var closedFolder = Path.Combine(_tempDir, "ClosedDir");
        Directory.CreateDirectory(openFolder);
        Directory.CreateDirectory(closedFolder);

        var liveState = new CaptureResult(
            Apps: [new AppWindowState { ProcessName = "already_open", ExecutablePath = openExe }],
            FolderWindows: [new FolderWindowState { Path = openFolder }],
            Urls: ["https://www.youtube.com/"]);

        var service = new RestoreService(
            launcher: target => launched.Add(target),
            errorLogger: (_, _) => { },
            currentStateProvider: () => liveState);

        var snapshot = new WorkspaceSnapshot
        {
            Name = "SmartRestore",
            FolderWindows =
            [
                new FolderWindowState { Path = openFolder },
                new FolderWindowState { Path = closedFolder }
            ],
            Apps =
            [
                new AppWindowState { ProcessName = "already_open", ExecutablePath = openExe },
                new AppWindowState
                {
                    ProcessName = "YouTube",
                    ExecutablePath = closedExe,
                    Arguments = "--profile-directory=Default --app-id=agimnkijcaahngcdmfeangaknmldooml"
                }
            ],
            Urls =
            [
                "http://youtube.com",
                "https://github.com/deskfreeze"
            ]
        };

        var report = service.Restore(snapshot);

        Assert.Equal(3, report.Opened.Count);
        Assert.Contains(closedFolder, report.Opened);
        Assert.Contains(closedExe, report.Opened);
        Assert.Contains("https://github.com/deskfreeze", report.Opened);

        Assert.Equal(3, report.AlreadyOpenItems.Count);
        Assert.Contains(openFolder, report.AlreadyOpenItems);
        Assert.Contains(openExe, report.AlreadyOpenItems);
        Assert.Contains("http://youtube.com", report.AlreadyOpenItems);
        Assert.DoesNotContain(openFolder, launched);
        Assert.DoesNotContain(openExe, launched);
        Assert.DoesNotContain("http://youtube.com", launched);
        Assert.Empty(report.Skipped);
    }

    [Fact]
    public void ClampToVisibleWorkArea_PreservesVisibleRect_AndPullsDisconnectedMonitorIntoBounds()
    {
        var primary = new System.Drawing.Rectangle(0, 0, 1920, 1040);

        // Görünür alandaki pencereye dokunulmamalı
        var visible = NativeWindowInterop.ClampToVisibleWorkArea(250, 170, 860, 560, [primary]);
        Assert.Equal((250, 170, 860, 560), visible);

        // Bağlantısı kesilmiş 2. monitör koordinatı (x=2300) birincil ekrana çekilmeli
        var offRight = NativeWindowInterop.ClampToVisibleWorkArea(2300, 120, 900, 600, [primary]);
        Assert.Equal((1020, 120, 900, 600), offRight);

        // Ekrandan büyük pencere çalışma alanına sığdırılmalı
        var oversized = NativeWindowInterop.ClampToVisibleWorkArea(-2500, -100, 2400, 1400, [primary]);
        Assert.Equal((0, 0, 1920, 1040), oversized);
    }

    [Fact]
    public void SettingsStorage_FallsBackGracefullyOnCorruptJsonAndInvalidHotkey()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        var storage = new SettingsStorage(path, errorLogger: (_, _) => { });

        File.WriteAllText(path, "{ bozuk-json");
        var corruptResult = storage.Load();
        Assert.Equal(AppSettings.DefaultQuickFreezeHotkey, corruptResult.QuickFreezeHotkey);

        File.WriteAllText(path, "{\"QuickFreezeHotkey\":\"InvalidKey\"}");
        var invalidHotkeyResult = storage.Load();
        Assert.Equal(AppSettings.DefaultQuickFreezeHotkey, invalidHotkeyResult.QuickFreezeHotkey);
    }

    [Fact]
    public void SettingsStorage_PreservesBackwardCompatibilityAndPersistsThemeAndRestoreSummary()
    {
        var path = Path.Combine(_tempDir, "settings_v2.json");
        var storage = new SettingsStorage(path, errorLogger: (_, _) => { });

        // Eski sürüm settings.json (ShowRestoreSummary ve Theme alanları yok)
        File.WriteAllText(path, "{\"QuickFreezeHotkey\":\"Ctrl+Alt+Shift+D\",\"ShowNotifications\":false}");
        var legacy = storage.Load();
        Assert.False(legacy.ShowNotifications);
        Assert.True(legacy.ShowRestoreSummary);
        Assert.Equal(AppSettings.ThemeDark, legacy.Theme);

        // Yeni ayarları kaydet ve geri yükle
        legacy.ShowRestoreSummary = false;
        legacy.Theme = AppSettings.ThemeLight;
        storage.Save(legacy);

        var reloaded = storage.Load();
        Assert.False(reloaded.ShowNotifications);
        Assert.False(reloaded.ShowRestoreSummary);
        Assert.Equal(AppSettings.ThemeLight, reloaded.Theme);

        // Geçersiz tema adı Dark'a düşmeli
        File.WriteAllText(path, "{\"Theme\":\"UnknownTheme\"}");
        Assert.Equal(AppSettings.ThemeDark, storage.Load().Theme);
    }

    [Fact]
    public void WpfTheme_ApplyTheme_SwitchesBetweenDarkAndLightPalettes()
    {
        try
        {
            DeskFreeze.UI.WpfTheme.ApplyTheme(AppSettings.ThemeLight);
            Assert.False(DeskFreeze.UI.WpfTheme.IsDarkTheme);
            var lightBg = DeskFreeze.UI.WpfTheme.BgMain;

            DeskFreeze.UI.WpfTheme.ApplyTheme(AppSettings.ThemeDark);
            Assert.True(DeskFreeze.UI.WpfTheme.IsDarkTheme);
            var darkBg = DeskFreeze.UI.WpfTheme.BgMain;

            Assert.NotEqual(lightBg, darkBg);
        }
        finally
        {
            DeskFreeze.UI.WpfTheme.ApplyTheme(AppSettings.ThemeDark);
        }
    }

    [Fact]
    public void OrderHandlesFrontToBack_SortsByZOrder_ExcludesMinimized_AndHandlesLegacyNulls()
    {
        var items = new (IntPtr Handle, int? ZOrder, SavedWindowState State)[]
        {
            ((IntPtr)100, 3, SavedWindowState.Normal),
            ((IntPtr)200, 0, SavedWindowState.Normal),
            ((IntPtr)300, 1, SavedWindowState.Maximized),
            ((IntPtr)400, 2, SavedWindowState.Minimized), // Simge durumunda olanlar öne çekilmemeli
            ((IntPtr)500, null, SavedWindowState.Normal), // Eski snapshot (ZOrder yok)
            (IntPtr.Zero, 0, SavedWindowState.Normal)
        };

        var ordered = NativeWindowInterop.OrderHandlesFrontToBack(items);

        Assert.Equal([(IntPtr)200, (IntPtr)300, (IntPtr)100, (IntPtr)500], ordered);
    }

    [Fact]
    public void SnapshotStorage_PersistsZOrderAndBrowserWindows_AndLoadsLegacyJsonWithoutZOrder()
    {
        var snapDir = Path.Combine(_tempDir, "snaps_zorder");
        var storage = new SnapshotStorage(snapDir, errorLogger: (_, _) => { });

        var snap = new WorkspaceSnapshot
        {
            Id = "zorder_test_1",
            Name = "ZOrder Snapshot",
            Apps =
            [
                new AppWindowState { ProcessName = "Notepad", ExecutablePath = @"C:\Windows\notepad.exe", X = 0, Y = 0, Width = 800, Height = 600, ZOrder = 0 }
            ],
            FolderWindows =
            [
                new FolderWindowState { Path = _tempDir, X = 800, Y = 0, Width = 800, Height = 600, ZOrder = 1 }
            ],
            BrowserWindows =
            [
                new BrowserWindowState { ProcessName = "brave", ExecutablePath = @"C:\brave.exe", X = 100, Y = 100, Width = 900, Height = 650, ZOrder = 2 }
            ]
        };

        storage.Save(snap);
        var loaded = storage.Load(snap.Id);

        Assert.NotNull(loaded);
        Assert.Equal(0, loaded!.Apps[0].ZOrder);
        Assert.Equal(1, loaded.FolderWindows[0].ZOrder);
        Assert.Single(loaded.BrowserWindows);
        Assert.Equal(2, loaded.BrowserWindows[0].ZOrder);
        Assert.Equal(900, loaded.BrowserWindows[0].Width);

        // Eski JSON (ZOrder ve BrowserWindows alanları yok) hatasız okunmalı
        var legacyPath = Path.Combine(snapDir, "legacy_snap.json");
        File.WriteAllText(legacyPath, "{\"Id\":\"legacy_snap\",\"Name\":\"Legacy\",\"Apps\":[{\"ProcessName\":\"Notepad\",\"ExecutablePath\":\"C:\\\\Windows\\\\notepad.exe\",\"X\":10,\"Y\":20,\"Width\":500,\"Height\":400}]}");
        var legacy = storage.Load("legacy_snap");

        Assert.NotNull(legacy);
        Assert.Single(legacy!.Apps);
        Assert.Null(legacy.Apps[0].ZOrder);
        Assert.Empty(legacy.BrowserWindows);
    }

    [Fact]
    public void SelectWindowsToClose_SeparatesExtraWindowsAndProtectsTargetAppsPwasAndFolders()
    {
        var keepFolder = Path.Combine(_tempDir, "KeepFolder");
        var extraFolder = Path.Combine(_tempDir, "ExtraFolder");

        var targetSnapshot = new WorkspaceSnapshot
        {
            Name = "Hedef Düzen",
            Apps =
            [
                new AppWindowState
                {
                    ProcessName = "notepad",
                    ExecutablePath = @"C:\Windows\System32\notepad.exe"
                },
                new AppWindowState
                {
                    ProcessName = "YouTube",
                    ExecutablePath = @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe",
                    Arguments = "--profile-directory=Default --app-id=agimnkijcaahngcdmfeangaknmldooml"
                }
            ],
            FolderWindows =
            [
                new FolderWindowState { Path = keepFolder }
            ],
            Urls = ["https://github.com"]
        };

        var openWindows = new List<OpenWindowCandidate>
        {
            new((IntPtr)1, OpenWindowKind.App, "Notepad", @"C:\Windows\System32\notepad.exe", "notepad"),
            new((IntPtr)2, OpenWindowKind.App, "Calculator", @"C:\Windows\System32\calc.exe", "calc"),
            new((IntPtr)3, OpenWindowKind.Pwa, "YouTube", @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", "brave", AppUserModelId: "Brave._crx_agimnkijcaahngcdmfeangaknmldooml"),
            new((IntPtr)4, OpenWindowKind.Pwa, "YouTube Music", @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", "brave", AppUserModelId: "Brave._crx_cinhimbnkkaeohfgghhklpknlkffjgod"),
            new((IntPtr)5, OpenWindowKind.ExplorerFolder, "KeepFolder", FolderPath: keepFolder),
            new((IntPtr)6, OpenWindowKind.ExplorerFolder, "ExtraFolder", FolderPath: extraFolder),
            new((IntPtr)7, OpenWindowKind.NormalBrowser, "Brave - Eski Sekmeler", @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", "brave")
        };

        var toClose = RestoreService.SelectWindowsToClose(targetSnapshot, openWindows);

        Assert.Equal(4, toClose.Count);
        Assert.Contains(toClose, w => w.Handle == (IntPtr)2); // Fazla uygulama (Calculator)
        Assert.Contains(toClose, w => w.Handle == (IntPtr)4); // Hedefte olmayan PWA (YouTube Music)
        Assert.Contains(toClose, w => w.Handle == (IntPtr)6); // Fazla klasör
        Assert.Contains(toClose, w => w.Handle == (IntPtr)7); // Normal tarayıcı penceresi

        // Hedef snapshot'taki uygulama, PWA ve klasör korunmalı
        Assert.DoesNotContain(toClose, w => w.Handle == (IntPtr)1);
        Assert.DoesNotContain(toClose, w => w.Handle == (IntPtr)3);
        Assert.DoesNotContain(toClose, w => w.Handle == (IntPtr)5);
    }

    [Fact]
    public void Restore_SwitchMode_GentlyClosesExtraWindows_HandlesUnclosedWindow_AndRestoresTarget()
    {
        var launched = new List<string>();
        var closeRequested = new List<IntPtr>();
        var aliveHandles = new HashSet<IntPtr> { (IntPtr)10, (IntPtr)11, (IntPtr)12, (IntPtr)13 };

        var keepPwaExe = Path.Combine(_tempDir, "brave.exe");
        File.WriteAllText(keepPwaExe, string.Empty);

        var openWindows = new List<OpenWindowCandidate>
        {
            new((IntPtr)10, OpenWindowKind.App, "Fazla Uygulama", @"C:\extra.exe", "extra"),
            new((IntPtr)11, OpenWindowKind.App, "Kaydedilmemiş Not", @"C:\unsaved.exe", "unsaved"),
            new((IntPtr)12, OpenWindowKind.NormalBrowser, "Eski Tarayıcı", keepPwaExe, "brave"),
            new((IntPtr)13, OpenWindowKind.Pwa, "YouTube", keepPwaExe, "brave", AppUserModelId: "Brave._crx_agimnkijcaahngcdmfeangaknmldooml")
        };

        var liveStateAfterClose = new CaptureResult(
            Apps:
            [
                new AppWindowState
                {
                    ProcessName = "YouTube",
                    ExecutablePath = keepPwaExe,
                    Arguments = "--profile-directory=Default --app-id=agimnkijcaahngcdmfeangaknmldooml"
                }
            ],
            FolderWindows: [],
            Urls: []);

        var service = new RestoreService(
            launcher: target => launched.Add(target),
            errorLogger: (_, _) => { },
            currentStateProvider: () => liveStateAfterClose,
            openWindowsProvider: () => openWindows,
            windowCloser: h =>
            {
                closeRequested.Add(h);
                // Handle 11 kaydedilmemiş belge gibi kapanmayı reddeder
                if (h != (IntPtr)11)
                {
                    aliveHandles.Remove(h);
                }
                return true;
            },
            isWindowAlive: h => aliveHandles.Contains(h),
            switchCloseTimeout: TimeSpan.FromMilliseconds(50));

        var snapshot = new WorkspaceSnapshot
        {
            Name = "Temiz Geçiş Hedefi",
            Apps =
            [
                new AppWindowState
                {
                    ProcessName = "YouTube",
                    ExecutablePath = keepPwaExe,
                    Arguments = "--profile-directory=Default --app-id=agimnkijcaahngcdmfeangaknmldooml"
                }
            ],
            Urls = ["https://example.com/new-workspace"]
        };

        var report = service.Restore(snapshot, switchMode: true);

        Assert.Contains((IntPtr)10, closeRequested);
        Assert.Contains((IntPtr)11, closeRequested);
        Assert.Contains((IntPtr)12, closeRequested);
        Assert.DoesNotContain((IntPtr)13, closeRequested); // PWA korunmalı

        Assert.Equal(2, report.ClosedItems.Count);
        Assert.Contains("Fazla Uygulama", report.ClosedItems);
        Assert.Contains("Eski Tarayıcı", report.ClosedItems);

        Assert.Single(report.CloseFailedItems);
        Assert.Contains("Kaydedilmemiş Not", report.CloseFailedItems);

        Assert.Single(report.AlreadyOpenItems);
        Assert.Single(report.Opened);
        Assert.Contains("https://example.com/new-workspace", report.Opened);
        Assert.Empty(report.Skipped);
    }

    [Fact]
    public void SelectWindowsToClose_MultipleInstancesOfSameApp_KeepsTargetCountAndClosesExcess()
    {
        var targetSnapshot = new WorkspaceSnapshot
        {
            Name = "Tek Notepad",
            Apps =
            [
                new AppWindowState { ProcessName = "notepad", ExecutablePath = @"C:\Windows\System32\notepad.exe" }
            ]
        };

        var openWindows = new List<OpenWindowCandidate>
        {
            new((IntPtr)101, OpenWindowKind.App, "Notepad 1", @"C:\Windows\System32\notepad.exe", "notepad"),
            new((IntPtr)102, OpenWindowKind.App, "Notepad 2", @"C:\Windows\System32\notepad.exe", "notepad"),
            new((IntPtr)103, OpenWindowKind.App, "Notepad 3", @"C:\Windows\System32\notepad.exe", "notepad")
        };

        var toClose = WorkspaceSwitchCloser.SelectWindowsToClose(targetSnapshot, openWindows);

        Assert.Equal(2, toClose.Count);
        Assert.DoesNotContain(toClose, w => w.Handle == (IntPtr)101);
        Assert.Contains(toClose, w => w.Handle == (IntPtr)102);
        Assert.Contains(toClose, w => w.Handle == (IntPtr)103);
    }

    [Fact]
    public void Restore_SwitchMode_WithZeroTargetUrls_ClosesNormalBrowserWithoutReopening()
    {
        var launched = new List<string>();
        var closeRequested = new List<IntPtr>();
        var alive = new HashSet<IntPtr> { (IntPtr)201 };

        var service = new RestoreService(
            launcher: target => launched.Add(target),
            errorLogger: (_, _) => { },
            currentStateProvider: () => new CaptureResult([], [], []),
            openWindowsProvider: () =>
            [
                new OpenWindowCandidate((IntPtr)201, OpenWindowKind.NormalBrowser, "Brave", @"C:\brave.exe", "brave")
            ],
            windowCloser: h =>
            {
                closeRequested.Add(h);
                alive.Remove(h);
                return true;
            },
            isWindowAlive: h => alive.Contains(h),
            switchCloseTimeout: TimeSpan.FromMilliseconds(50));

        var snapshot = new WorkspaceSnapshot { Name = "Sadece Odak", Urls = [] };
        var report = service.Restore(snapshot, switchMode: true);

        Assert.Single(closeRequested);
        Assert.Contains((IntPtr)201, closeRequested);
        Assert.Single(report.ClosedItems);
        Assert.Empty(report.CloseFailedItems);
        Assert.Empty(report.Opened);
        Assert.Empty(launched);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
