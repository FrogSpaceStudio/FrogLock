using System.Text.Json;
using System.Text.Json.Serialization;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;

namespace FrogLock.Core.Migration;

public sealed class RecycleOtherMods(IManagedTree tree, IInstallationLock installation)
{
    public async Task<RemovedOriginals> ExecuteAsync(ShownFiles shown, Capability apply, bool gameClosed, IProgress<OperationProgress> progress,
        Action<RemovedOriginals> soFar, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return await RemoveOriginals.EachAsync(tree, installation, shown.Files, file => file.Path, file => tree.RecycleShownAsync(file, cancellationToken),
            apply, gameClosed, progress, cancellationToken, soFar).ConfigureAwait(false);
    }
}

public sealed record ShownFiles(IReadOnlyList<ShownFile> Files)
{
    public string ToInput() => JsonSerializer.Serialize(this, ShownFilesJson.Default.ShownFiles);

    public static ShownFiles Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        try
        {
            return JsonSerializer.Deserialize(input, ShownFilesJson.Default.ShownFiles) ?? throw new FormatException("La lista de archivos está vacía.");
        }
        catch (JsonException exception)
        {
            throw new FormatException("La lista de archivos no se entiende.", exception);
        }
    }
}

[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(ShownFiles))]
internal sealed partial class ShownFilesJson : JsonSerializerContext;
