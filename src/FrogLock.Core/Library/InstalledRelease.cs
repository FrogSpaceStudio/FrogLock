using FrogLock.Core.Catalog;
using FrogLock.Core.Common;

namespace FrogLock.Core.Library;

public sealed record InstalledRelease(ProviderItemId Item, string? Version, string OfferHash, DateTimeOffset InstalledAt, IReadOnlyList<InstalledFile> Files)
{
    public const string UnknownOffer = "0000000000000000000000000000000000000000000000000000000000000000";

    public bool CameFromAnotherManager => OfferHash == UnknownOffer;
}

public sealed record InstalledFile(ProviderFileId Id, string Name, long Size, string? Md5Hint, Sha256 Content);
