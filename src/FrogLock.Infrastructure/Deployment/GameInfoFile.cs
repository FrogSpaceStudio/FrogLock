using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Deployment.ConVars;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal static class GameInfoFile
{
    public static ContentCopies Copies { get; } = new(WritableGameRoot.StateFolder + "/gameinfo", ".gi");

    public static DisplacedGameInfo Replace(WritableGameRoot root, string staged, string displaced, string setAside, string expectedSha256)
    {
        root.ReplaceGameInfo(staged, displaced);
        var sha256 = root.Sha256Of(displaced);
        if (sha256 == expectedSha256)
        {
            return new DisplacedGameInfo(sha256, root.IdentityOf(displaced)!.Value, AsExpected: true);
        }

        root.Move(displaced, setAside, expected: null);
        return new DisplacedGameInfo(sha256, root.IdentityOf(setAside)!.Value, AsExpected: false);
    }

    public static void ReplaceConVars(WritableGameRoot root, string staged, string displaced, ConVarSetting? takeOver)
    {
        var current = Parse(root, WritableGameRoot.GameInfo);
        var next = Parse(root, staged);
        if (!ConVarsPatcher.Apply(current, next.Block?.Settings ?? [], takeOver).Bytes.AsSpan().SequenceEqual(next.Bytes.Span))
        {
            throw new InvalidDataException("El gameinfo.gi nuevo cambia algo más que el bloque de FrogLock en ConVars: no se escribe.");
        }

        root.ReplaceConfigFile(ConfigFile.GameInfo, staged, displaced);
    }

    public static void PutBack(WritableGameRoot root, string displaced, string undone, string sha256)
    {
        var current = root.ReadConfigFile(ConfigFile.GameInfo);
        if (!current.Exists)
        {
            try
            {
                root.PlaceConfigFile(ConfigFile.GameInfo, displaced);
            }
            catch (Win32Exception exception) when (exception.NativeErrorCode == Native.FileSystem.ErrorAlreadyExists)
            {
            }

            return;
        }

        if (current.IsLink || current.IsReadOnly || current.TooLarge || Convert.ToHexStringLower(SHA256.HashData(current.Bytes.Span)) != sha256)
        {
            return;
        }

        Swap(root, displaced, undone, sha256);
    }

    internal static void Swap(WritableGameRoot root, string displaced, string undone, string sha256)
    {
        root.ReplaceConfigFile(ConfigFile.GameInfo, displaced, undone);
        if (root.Sha256Of(undone) != sha256)
        {
            root.ReplaceConfigFile(ConfigFile.GameInfo, undone, displaced);
        }
    }

    private static ConVarsDocument Parse(WritableGameRoot root, string path)
    {
        var bytes = root.ReadAll(path, ConfigFile.GameInfo.MaxBytes) ?? throw new FileNotFoundException($"No está «{path}».", path);
        return ConVarsDocument.TryParse(bytes, out var document, out var rejection)
            ? document
            : throw new InvalidDataException($"«{path}» no se entiende: {rejection}.");
    }
}
