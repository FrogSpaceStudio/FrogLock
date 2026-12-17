using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using FrogLock.Contracts.Json;
using FrogLock.Core.Launch;
using Dto = FrogLock.Contracts.Formats.V1;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal static class PendingRemountFile
{
    public const string RelativePath = WritableGameRoot.StateFolder + "/pending-remount.json";

    private const int MaxBytes = 64 << 10;

    public static PendingRemount? Read(WritableGameRoot root)
    {
        if (root.ReadAll(RelativePath, MaxBytes) is not { } bytes)
        {
            return null;
        }

        Dto.PendingRemountFile file;
        try
        {
            file = JsonSerializer.Deserialize(bytes, FormatsJsonContext.Default.PendingRemountFile)
                ?? throw new InvalidDataException($"«{RelativePath}» está vacío.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"«{RelativePath}» no se entiende: {exception.Message}", exception);
        }

        if (!FormatSchema.IsReadable(file.Schema, Dto.PendingRemountFile.CurrentSchema, file.Requires))
        {
            throw new InvalidDataException($"«{RelativePath}» ({file.Schema}): {FormatSchema.NewerVersion}");
        }

        if (file.Reason != Dto.PendingRemountFile.WithoutManagedAddons || !Guid.TryParse(file.RetiredBy, CultureInfo.InvariantCulture, out var retiredBy))
        {
            throw new InvalidDataException($"«{RelativePath}» no se entiende: motivo «{file.Reason}», operación «{file.RetiredBy}».");
        }

        return new PendingRemount(file.PlanHash, LaunchMode.WithoutManagedAddons, retiredBy, file.RetiredAt);
    }

    public static void Write(WritableGameRoot root, PendingRemount pending)
    {
        if (pending.Reason != LaunchMode.WithoutManagedAddons)
        {
            throw new ArgumentException($"En F0 solo se retira el bloque para jugar sin addons, no por {pending.Reason}.", nameof(pending));
        }

        root.Write(RelativePath, JsonSerializer.SerializeToUtf8Bytes(new Dto.PendingRemountFile
        {
            Schema = Dto.PendingRemountFile.CurrentSchema,
            Requires = [],
            PlanHash = pending.PlanHash,
            Reason = Dto.PendingRemountFile.WithoutManagedAddons,
            RetiredBy = pending.RetiredBy.ToString(),
            RetiredAt = pending.RetiredAt,
        }, FormatsJsonContext.Default.PendingRemountFile));
    }

    public static void Delete(WritableGameRoot root)
    {
        if (root.IdentityOf(RelativePath) is { } identity && !root.DeleteIfUnchanged(RelativePath, identity))
        {
            throw new IOException($"«{RelativePath}» cambió mientras se quitaba. Se conserva.");
        }
    }
}
