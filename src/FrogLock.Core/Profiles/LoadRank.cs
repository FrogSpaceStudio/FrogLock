using FrogLock.Core.Catalog;

namespace FrogLock.Core.Profiles;

public enum LoadGroup
{
    Interface,

    Sounds,

    HeroSkins,

    Animations,

    Models,

    Maps,

    EveryHeroSkins,
}

public sealed record CollectionPlace(ProviderItemId Collection, int Position);

public sealed record LoadRank(LoadGroup Group, int? Files = null, CollectionPlace? Listed = null)
{
    public static LoadGroup GroupOf(CatalogSection section, CatalogKind? kind, bool everyHero = false) => (section, kind) switch
    {
        (CatalogSection.Sound, _) => LoadGroup.Sounds,
        (_, CatalogKind.Hud or CatalogKind.Fixes or CatalogKind.Other or CatalogKind.Gameplay) => LoadGroup.Interface,
        (_, CatalogKind.Animation) => LoadGroup.Animations,
        (_, CatalogKind.Model) => LoadGroup.Models,
        (_, CatalogKind.Map) => LoadGroup.Maps,
        (_, CatalogKind.Skin) when everyHero => LoadGroup.EveryHeroSkins,
        _ => LoadGroup.HeroSkins,
    };

    public bool GoesBefore(LoadRank other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Group != other.Group)
        {
            return Group < other.Group;
        }

        if (Files is { } mine && other.Files is { } theirs && mine != theirs)
        {
            return mine < theirs;
        }

        return Listed is { } here && other.Listed is { } there && here.Collection == there.Collection && here.Position < there.Position;
    }
}

public sealed record LoadRanks(IReadOnlyDictionary<Guid, LoadRank> Entries)
{
    public ActivateEntry Activate(Guid entryId) => new(entryId, Entries.TryGetValue(entryId, out var rank)
        ? Entries.Where(other => rank.GoesBefore(other.Value)).Select(other => other.Key).ToHashSet()
        : null);
}
