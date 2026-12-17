using System.Runtime.Versioning;
using System.Security.Cryptography;
using FrogLock.Core.Deployment;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal static class GameInfoFile
{
    public const string CopiesFolder = WritableGameRoot.StateFolder + "/gameinfo";

    public const int KeptCopies = 10;

    private const string CopyExtension = ".gi";

    public static string CopyOf(string sha256) => $"{CopiesFolder}/{sha256}{CopyExtension}";

    public static void KeepCopy(WritableGameRoot root, ReadOnlySpan<byte> content)
    {
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        var copy = CopyOf(sha256);
        if (root.IdentityOf(copy) is not null && root.Sha256Of(copy) != sha256)
        {
            throw new InvalidDataException($"«{copy}» no tiene la huella de su nombre y no se sobrescribe. Apártalo antes de aplicar.");
        }

        root.Write(copy, content);
        if (root.Sha256Of(copy) != sha256)
        {
            throw new InvalidDataException($"La copia «{copy}» no coincide al releerla: no se toca gameinfo.gi.");
        }

        var older = root.ListFiles(CopiesFolder)
            .Where(file => file.Path != copy && file.Path.EndsWith(CopyExtension, StringComparison.Ordinal))
            .OrderByDescending(file => file.Identity.LastWriteUtc)
            .Skip(KeptCopies - 1)
            .ToList();
        foreach (var file in older)
        {
            if (root.Sha256Of(file.Path) == file.Path[(CopiesFolder.Length + 1)..^CopyExtension.Length])
            {
                root.DeleteIfUnchanged(file.Path, file.Identity);
            }
        }
    }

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
}
