using System.Text;
using FrogLock.Core.Common;

namespace FrogLock.Core.Library;

public sealed record VpkSet(Guid Id, IReadOnlyList<VpkSetMember> Members)
{
    public Sha256 Digest
    {
        get
        {
            var lines = new StringBuilder();
            foreach (var member in Members)
            {
                lines.Append(member.Part).Append(':').Append(member.Sha256.Hex).Append('\n');
            }

            return Sha256.FromHash(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(lines.ToString())));
        }
    }

    public long Size => Members.Sum(member => member.Size);
}

public sealed record VpkSetMember(IReadOnlyList<string> Label, int? Chunk, Sha256 Sha256, long Size)
{
    public string Part => Chunk is { } chunk ? chunk.ToString("000", System.Globalization.CultureInfo.InvariantCulture) : "dir";
}
