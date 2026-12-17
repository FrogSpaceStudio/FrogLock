using System.Runtime.Versioning;
using System.Text.Json;
using FrogLock.Contracts.Json;
using FrogLock.Infrastructure.Deployment;
using FrogLock.Infrastructure.FileSystem;
using Dto = FrogLock.Contracts.Formats.V1;

namespace FrogLock.Infrastructure.Settings;

internal static class BootstrapFile
{
    public const string Name = "bootstrap.json";

    private const int MaxBytes = 64 << 10;

    private static readonly Dictionary<string, string> _none = [];

    public static BootstrapRead Read(string path)
    {
        byte[] bytes;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > MaxBytes)
            {
                return new BootstrapRead(BootstrapState.Unreadable, _none);
            }

            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new BootstrapRead(BootstrapState.Missing, _none);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new BootstrapRead(BootstrapState.Unreadable, _none);
        }

        Dto.BootstrapFile? file;
        try
        {
            file = JsonSerializer.Deserialize(bytes, FormatsJsonContext.Default.BootstrapFile);
        }
        catch (JsonException)
        {
            return new BootstrapRead(BootstrapState.Unreadable, _none);
        }

        if (file is null || !FormatSchema.IsSameFormat(file.Schema, Dto.BootstrapFile.CurrentSchema))
        {
            return new BootstrapRead(BootstrapState.Unreadable, _none);
        }

        return FormatSchema.IsReadable(file.Schema, Dto.BootstrapFile.CurrentSchema, file.Requires)
            ? new BootstrapRead(BootstrapState.Readable, file.Settings)
            : new BootstrapRead(BootstrapState.Newer, _none);
    }

    [SupportedOSPlatform("windows")]
    public static void Write(string path, IReadOnlyDictionary<string, string> settings, Action<string>? onStep)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        DurableFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(new Dto.BootstrapFile
        {
            Schema = Dto.BootstrapFile.CurrentSchema,
            Requires = [],
            Settings = settings,
        }, FormatsJsonContext.Default.BootstrapFile), onStep);
    }
}

internal enum BootstrapState
{
    Missing,
    Readable,
    Unreadable,
    Newer,
}

internal sealed record BootstrapRead(BootstrapState State, IReadOnlyDictionary<string, string> Settings);
