using DeskFreeze.Services;
using Xunit;

namespace DeskFreeze.Tests;

public sealed class SystemIntegrationServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _startupDir;
    private readonly string _desktopDir;
    private readonly string _fakeExe;

    public SystemIntegrationServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"DeskFreezeSysInt_{Guid.NewGuid():N}");
        _startupDir = Path.Combine(_tempRoot, "Startup");
        _desktopDir = Path.Combine(_tempRoot, "Desktop");
        Directory.CreateDirectory(_startupDir);
        Directory.CreateDirectory(_desktopDir);
        _fakeExe = Path.Combine(_tempRoot, "DeskFreeze.exe");
        File.WriteAllText(_fakeExe, string.Empty);
    }

    [Fact]
    public void SetStartWithWindows_CreatesShortcutWithMinimizedArgument_AndDeletesWhenDisabled()
    {
        var svc = new SystemIntegrationService(
            startupDirectory: _startupDir,
            desktopDirectory: _desktopDir,
            executablePath: _fakeExe,
            errorLogger: (_, _) => { });

        Assert.False(svc.IsStartWithWindowsEnabled());

        Assert.True(svc.SetStartWithWindows(true));
        Assert.True(svc.IsStartWithWindowsEnabled());

        var info = SystemIntegrationService.ReadShortcutInfo(svc.StartupShortcutPath);
        Assert.NotNull(info);
        Assert.Equal(_fakeExe, info.Value.TargetPath, ignoreCase: true);
        Assert.Equal("--minimized", info.Value.Arguments);

        Assert.True(svc.SetStartWithWindows(false));
        Assert.False(svc.IsStartWithWindowsEnabled());
    }

    [Fact]
    public void SetDesktopShortcut_CreatesWithoutArguments_AndDeletesWhenDisabled()
    {
        var svc = new SystemIntegrationService(
            startupDirectory: _startupDir,
            desktopDirectory: _desktopDir,
            executablePath: _fakeExe,
            errorLogger: (_, _) => { });

        Assert.False(svc.IsDesktopShortcutPresent());

        Assert.True(svc.SetDesktopShortcut(true));
        Assert.True(svc.IsDesktopShortcutPresent());

        var info = SystemIntegrationService.ReadShortcutInfo(svc.DesktopShortcutPath);
        Assert.NotNull(info);
        Assert.Equal(_fakeExe, info.Value.TargetPath, ignoreCase: true);
        Assert.Equal(string.Empty, info.Value.Arguments);

        Assert.True(svc.SetDesktopShortcut(false));
        Assert.False(svc.IsDesktopShortcutPresent());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
