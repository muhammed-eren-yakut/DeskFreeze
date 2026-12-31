using DeskFreeze.Models;

namespace DeskFreeze.Services;

public interface ISnapshotStorage
{
    IReadOnlyList<WorkspaceSnapshot> LoadAll();
    WorkspaceSnapshot? Load(string id);
    void Save(WorkspaceSnapshot snapshot);
    bool Delete(string id);
}
