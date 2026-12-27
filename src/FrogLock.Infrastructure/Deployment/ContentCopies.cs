using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal sealed record ContentCopies(string Folder, string Extension)
{
    private const int Kept = 10;

    public string PathOf(string sha256) => $"{Folder}/{sha256}{Extension}";

    public void Keep(WritableGameRoot root, ReadOnlySpan<byte> content)
    {
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        var copy = PathOf(sha256);
        if (root.IdentityOf(copy) is not null && root.Sha256Of(copy) != sha256)
        {
            throw new InvalidDataException($"«{copy}» no tiene la huella de su nombre y no se sobrescribe. Apártalo antes de aplicar.");
        }

        root.Write(copy, content);
        if (root.Sha256Of(copy) != sha256)
        {
            throw new InvalidDataException($"La copia «{copy}» no coincide al releerla: no se toca el original.");
        }

        var older = root.ListFiles(Folder)
            .Where(file => file.Path != copy && file.Path.EndsWith(Extension, StringComparison.Ordinal))
            .OrderByDescending(file => file.Identity.LastWriteUtc)
            .Skip(Kept - 1)
            .ToList();
        foreach (var file in older)
        {
            if (root.Sha256Of(file.Path) == file.Path[(Folder.Length + 1)..^Extension.Length])
            {
                root.DeleteIfUnchanged(file.Path, file.Identity);
            }
        }
    }
}
