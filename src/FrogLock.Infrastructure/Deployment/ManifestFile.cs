using System.Runtime.Versioning;
using System.Text.Json;
using FrogLock.Contracts.Json;
using FrogLock.Core.Deployment;
using Dto = FrogLock.Contracts.Formats.V1;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal static class ManifestFile
{
    public const string RelativePath = WritableGameRoot.StateFolder + "/manifest.json";

    private const int MaxBytes = 64 << 20;

    public static ManagedManifest? Read(WritableGameRoot root)
    {
        if (root.ReadAll(RelativePath, MaxBytes) is not { } bytes)
        {
            return null;
        }

        Dto.ManifestFile manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(bytes, FormatsJsonContext.Default.ManifestFile)
                ?? throw new InvalidDataException($"«{RelativePath}» está vacío.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"«{RelativePath}» no se entiende: {exception.Message}", exception);
        }

        if (!FormatSchema.IsReadable(manifest.Schema, Dto.ManifestFile.CurrentSchema, manifest.Requires))
        {
            throw new InvalidDataException($"«{RelativePath}» ({manifest.Schema}): {FormatSchema.NewerVersion}");
        }

        return new ManagedManifest(manifest.OperationId, [.. manifest.Files.Select(Entry)]);
    }

    public static void Write(WritableGameRoot root, ManagedManifest manifest) =>
        root.Write(RelativePath, JsonSerializer.SerializeToUtf8Bytes(new Dto.ManifestFile
        {
            Schema = Dto.ManifestFile.CurrentSchema,
            Requires = [],
            OperationId = manifest.OperationId,
            Files = [.. manifest.Files.Select(Entry)],
        }, FormatsJsonContext.Default.ManifestFile));

    internal static Dto.ManifestFileEntry Entry(ManifestEntry entry) => new()
    {
        Path = entry.Path,
        Sha256 = entry.Sha256,
        Size = entry.Identity.Size,
        Volume = entry.Identity.Volume,
        FileId = entry.Identity.FileId,
        LastWriteUtc = entry.Identity.LastWriteUtc,
    };

    internal static ManifestEntry Entry(Dto.ManifestFileEntry file) =>
        new(file.Path, file.Sha256, new FileIdentity(file.Volume, file.FileId, file.Size, file.LastWriteUtc));
}
