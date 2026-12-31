using DeskFreeze.Models;

namespace DeskFreeze.Services;

public sealed record RestoreReport(
    IReadOnlyList<string> Opened,
    IReadOnlyList<string> Skipped,
    IReadOnlyList<string>? AlreadyOpen = null,
    IReadOnlyList<string>? Closed = null,
    IReadOnlyList<string>? CloseFailed = null)
{
    public IReadOnlyList<string> AlreadyOpenItems => AlreadyOpen ?? [];
    public IReadOnlyList<string> ClosedItems => Closed ?? [];
    public IReadOnlyList<string> CloseFailedItems => CloseFailed ?? [];
}

public interface IRestoreService
{
    RestoreReport Restore(WorkspaceSnapshot snapshot, bool switchMode = false);
}
