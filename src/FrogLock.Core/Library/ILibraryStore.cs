using FrogLock.Core.Catalog;
using FrogLock.Core.Common;

namespace FrogLock.Core.Library;

public interface ILibraryStore
{
    void Add(WriteTransaction batch, LibraryEntry entry);

    void Update(WriteTransaction batch, LibraryEntry entry);

    bool Rename(WriteTransaction batch, Guid entryId, string name);

    void Remove(WriteTransaction batch, Guid entryId);

    LibraryEntry? Find(Guid entryId);

    LibraryEntry? Find(WriteTransaction batch, Guid entryId);

    LibraryEntry? FindInstalled(ProviderItemId item);

    LibraryEntry? FindInstalled(WriteTransaction batch, ProviderItemId item);

    IReadOnlyList<LibraryEntry> Entries();
}
