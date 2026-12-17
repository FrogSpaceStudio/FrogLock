using FrogLock.Core.Store;

namespace FrogLock.Core.Inspection;

public sealed record ExtractedSet(IReadOnlyList<ExtractedFile> Files);

public sealed record ExtractedFile(IReadOnlyList<string> Label, int? Chunk, StoredBlob Blob);
