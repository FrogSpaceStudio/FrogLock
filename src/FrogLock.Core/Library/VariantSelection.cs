namespace FrogLock.Core.Library;

public sealed record VariantSelection(IReadOnlyList<VpkSet> Sets)
{
    public static VariantSelection? Automatic(IReadOnlyList<VpkSet> sets) => sets is [var only] ? new VariantSelection([only]) : null;
}
