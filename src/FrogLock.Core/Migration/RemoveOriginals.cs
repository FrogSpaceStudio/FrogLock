using System.Text.Json;
using System.Text.Json.Serialization;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Library;
using FrogLock.Core.Store;

namespace FrogLock.Core.Migration;

public sealed class RemoveOriginals(IManagedTree tree, IInstallationLock installation, ILibraryStore library, IBlobStore blobs)
{
    public async Task<RemovedOriginals> ExecuteAsync(OriginalFiles originals, Capability apply, bool gameClosed, IProgress<OperationProgress> progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(originals);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(progress);
        using var lease = apply.IsAvailable && gameClosed ? installation.TryAcquire(tree.ManagedRoot) : null;
        if (lease is null)
        {
            throw new FailureException(new Failure(FailureCode.OriginalsNotRemoved));
        }

        var known = library.Entries().SelectMany(entry => entry.Artifacts).ToHashSet();
        async Task<bool> IsStoredAsync(Sha256 content) =>
            known.Contains(content) && await blobs.VerifyAsync(content, cancellationToken).ConfigureAwait(false) == BlobCondition.Intact;

        var (removed, bytes) = (0, 0L);
        var kept = new List<string>();
        for (var index = 0; index < originals.Paths.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new OperationProgress(index, originals.Paths.Count));
            var path = originals.Paths[index];
            var original = await tree.RecycleOriginalAsync(path, IsStoredAsync, cancellationToken).ConfigureAwait(false);
            switch (original.Fate)
            {
                case OriginalFate.Recycled:
                    removed++;
                    bytes += original.Size;
                    break;
                case OriginalFate.Kept:
                    kept.Add(path);
                    break;
            }
        }

        progress.Report(new OperationProgress(originals.Paths.Count, originals.Paths.Count));
        return new RemovedOriginals(removed, bytes, kept);
    }
}

public sealed record OriginalFiles(IReadOnlyList<string> Paths)
{
    public static IReadOnlyList<GameModFile> Of(ImportPreview preview, ImportOrder order, ImportOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(outcome);
        var ids = order.Mods.Select(mod => mod.Id).Except(outcome.Failed.Select(failure => failure.Mod)).ToHashSet();
        return [.. preview.Mods.Where(mod => ids.Contains(mod.Id)).SelectMany(mod => mod.Files.Concat(mod.Copies)).DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase)];
    }

    public string ToInput() => JsonSerializer.Serialize(this, OriginalFilesJson.Default.OriginalFiles);

    public static OriginalFiles Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        try
        {
            return JsonSerializer.Deserialize(input, OriginalFilesJson.Default.OriginalFiles) ?? throw new FormatException("La lista de originales está vacía.");
        }
        catch (JsonException exception)
        {
            throw new FormatException("La lista de originales no se entiende.", exception);
        }
    }
}

public sealed record RemovedOriginals(int Files, long Bytes, IReadOnlyList<string> Kept);

[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(OriginalFiles))]
internal sealed partial class OriginalFilesJson : JsonSerializerContext;
