using System.Text.Json;

namespace FrogLock.Infrastructure.Installations;

internal static class SetupConsentFile
{
    public const string Name = "setup-consent.json";

    private const long Limit = 4096;

    public static bool AllowsWrites(string folder)
    {
        try
        {
            var file = new FileInfo(Path.Combine(folder, Name));
            if (!file.Exists || file.Length > Limit)
            {
                return false;
            }

            using var document = JsonDocument.Parse(File.ReadAllBytes(file.FullName), new JsonDocumentOptions { MaxDepth = 4 });
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("allowsGameWrites", out var allows) && allows.ValueKind == JsonValueKind.True;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    public static void Delete(string folder) => File.Delete(Path.Combine(folder, Name));
}
