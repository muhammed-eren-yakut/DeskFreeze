using DeskFreeze.Models;
using DeskFreeze.Services;
using Xunit;

namespace DeskFreeze.Tests;

public sealed class SnapshotStorageTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SnapshotStorage _storage;

    public SnapshotStorageTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"DeskFreezeTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _storage = new SnapshotStorage(_tempDir, errorLogger: (_, _) => { });
    }

    [Fact]
    public void Save_Load_Delete_RoundTrip_Works_And_WritesUtf8WithoutBom()
    {
        var snapshot = new WorkspaceSnapshot
        {
            Id = "snap01",
            Name = "Sabah Çalışması",
            Note = "API testlerini bitir",
            CreatedAt = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero),
            Folders = [_tempDir],
            Files = [Path.Combine(_tempDir, "notes.txt")],
            Urls = ["https://example.com/docs"]
        };

        _storage.Save(snapshot);

        var filePath = Path.Combine(_tempDir, "snap01.json");
        Assert.True(File.Exists(filePath));
        var bytes = File.ReadAllBytes(filePath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

        var loaded = _storage.Load("snap01");
        Assert.NotNull(loaded);
        Assert.Equal("Sabah Çalışması", loaded.Name);
        Assert.Equal("API testlerini bitir", loaded.Note);
        Assert.Single(loaded.Folders);
        Assert.Single(loaded.Files);
        Assert.Single(loaded.Urls);

        Assert.Single(_storage.LoadAll());
        Assert.True(_storage.Delete("snap01"));
        Assert.Null(_storage.Load("snap01"));
        Assert.Empty(_storage.LoadAll());
    }

    [Fact]
    public void Save_NormalizesPaths_And_RemovesDuplicates()
    {
        var folderWithSlash = _tempDir + Path.DirectorySeparatorChar;
        var filePath = Path.Combine(_tempDir, "sample.txt");

        var snapshot = new WorkspaceSnapshot
        {
            Id = "dedup01",
            Name = "Dedup",
            Folders = [_tempDir, folderWithSlash, _tempDir.ToUpperInvariant(), "   "],
            Files = [filePath, filePath.ToUpperInvariant()],
            Urls = ["https://Example.com", "https://example.com", " "]
        };

        _storage.Save(snapshot);
        var loaded = _storage.Load("dedup01");

        Assert.NotNull(loaded);
        Assert.Single(loaded.Folders);
        Assert.Single(loaded.Files);
        Assert.Single(loaded.Urls);
    }

    [Fact]
    public void LoadAll_SkipsCorruptJsonFiles_WithoutThrowing()
    {
        var valid = new WorkspaceSnapshot
        {
            Id = "valid01",
            Name = "Geçerli"
        };
        _storage.Save(valid);

        File.WriteAllText(Path.Combine(_tempDir, "corrupt.json"), "{ invalid json !!!");
        File.WriteAllText(Path.Combine(_tempDir, "empty.json"), "");

        var all = _storage.LoadAll();

        Assert.Single(all);
        Assert.Equal("valid01", all[0].Id);
        Assert.Null(_storage.Load("corrupt"));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("CON")]
    [InlineData("con.txt")]
    [InlineData("NUL")]
    [InlineData("COM1")]
    [InlineData("LPT9")]
    [InlineData("trailing.")]
    [InlineData("trailing ")]
    public void UnsafeOrReservedIds_AreRejectedByLoadAndDelete_AndRegeneratedOnSave(string unsafeId)
    {
        Assert.Null(_storage.Load(unsafeId));
        Assert.False(_storage.Delete(unsafeId));

        var snapshot = new WorkspaceSnapshot
        {
            Id = unsafeId,
            Name = "SafeFallback"
        };

        _storage.Save(snapshot);

        Assert.NotEqual(unsafeId, snapshot.Id);
        Assert.NotNull(_storage.Load(snapshot.Id));
    }

    [Fact]
    public void TryReadFile_SynchronizesMismatchedFilenameAndId_AndRejectsUnsafeInnerId()
    {
        var mismatchedPath = Path.Combine(_tempDir, "actual_id.json");
        File.WriteAllText(mismatchedPath, """
            {
              "Id": "different_id",
              "Name": "RenamedFile"
            }
            """);

        var unsafeInnerPath = Path.Combine(_tempDir, "safe_file.json");
        File.WriteAllText(unsafeInnerPath, """
            {
              "Id": "../evil",
              "Name": "BadInnerId"
            }
            """);

        var all = _storage.LoadAll();

        Assert.Single(all);
        Assert.Equal("actual_id", all[0].Id);
        Assert.True(_storage.Delete(all[0].Id));
        Assert.False(File.Exists(mismatchedPath));
        Assert.Null(_storage.Load("safe_file"));
    }

    [Fact]
    public void LoadAll_ReturnsSnapshotsOrderedByCreatedAtDescending()
    {
        _storage.Save(new WorkspaceSnapshot
        {
            Id = "oldest",
            Name = "Oldest",
            CreatedAt = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero)
        });
        _storage.Save(new WorkspaceSnapshot
        {
            Id = "newest",
            Name = "Newest",
            CreatedAt = new DateTimeOffset(2026, 12, 30, 18, 0, 0, TimeSpan.Zero)
        });
        _storage.Save(new WorkspaceSnapshot
        {
            Id = "middle",
            Name = "Middle",
            CreatedAt = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero)
        });

        var all = _storage.LoadAll();

        Assert.Equal(["newest", "middle", "oldest"], all.Select(s => s.Id).ToArray());
    }

    [Fact]
    public void SaveAndLoad_PreservesAppsAndFolderWindows()
    {
        var fakeExe = Path.Combine(_tempDir, "editor.exe");
        var snapshot = new WorkspaceSnapshot
        {
            Id = "full_ctx",
            Name = "Tam Bağlam",
            Hotkey = "ctrl + alt + 1",
            Apps =
            [
                new AppWindowState
                {
                    ProcessName = "editor",
                    ExecutablePath = fakeExe,
                    Arguments = "--workspace",
                    WindowTitle = "DeskFreeze - Editor",
                    X = 100,
                    Y = 50,
                    Width = 1280,
                    Height = 800,
                    WindowState = SavedWindowState.Maximized
                }
            ],
            FolderWindows =
            [
                new FolderWindowState
                {
                    Path = _tempDir + Path.DirectorySeparatorChar,
                    X = 20,
                    Y = 30,
                    Width = 900,
                    Height = 600,
                    WindowState = SavedWindowState.Normal
                }
            ]
        };

        _storage.Save(snapshot);
        var loaded = _storage.Load("full_ctx");

        Assert.NotNull(loaded);
        Assert.Single(loaded.Apps);
        Assert.Equal("editor", loaded.Apps[0].ProcessName);
        Assert.Equal(fakeExe, loaded.Apps[0].ExecutablePath);
        Assert.Equal("--workspace", loaded.Apps[0].Arguments);
        Assert.Equal("DeskFreeze - Editor", loaded.Apps[0].WindowTitle);
        Assert.Equal(100, loaded.Apps[0].X);
        Assert.Equal(1280, loaded.Apps[0].Width);
        Assert.Equal(SavedWindowState.Maximized, loaded.Apps[0].WindowState);

        Assert.Single(loaded.FolderWindows);
        Assert.Equal(_tempDir, loaded.FolderWindows[0].Path);
        Assert.Equal(900, loaded.FolderWindows[0].Width);
        Assert.Equal(SavedWindowState.Normal, loaded.FolderWindows[0].WindowState);
        Assert.Equal("Ctrl+Alt+1", loaded.Hotkey);
    }

    [Fact]
    public void Load_LegacySnapshotJson_WithoutAppsOrFolderWindows_Succeeds()
    {
        var legacyPath = Path.Combine(_tempDir, "legacy01.json");
        File.WriteAllText(legacyPath, $$"""
            {
              "Id": "legacy01",
              "Name": "Eski Format",
              "Note": "Geriye dönük uyumluluk",
              "CreatedAt": "2026-10-01T09:00:00+00:00",
              "Folders": ["{{_tempDir.Replace("\\", "\\\\")}}"],
              "Files": [],
              "Urls": ["https://example.com"]
            }
            """);

        var loaded = _storage.Load("legacy01");

        Assert.NotNull(loaded);
        Assert.Equal("Eski Format", loaded.Name);
        Assert.Single(loaded.Folders);
        Assert.Single(loaded.Urls);
        Assert.Empty(loaded.Apps);
        Assert.Empty(loaded.FolderWindows);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
