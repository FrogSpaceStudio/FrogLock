namespace FrogLock.Core.Catalog;

public enum CatalogKind
{
    Other,
    Skin,
    Hud,
    Model,
    Animation,
    Gameplay,
    Map,
    Fixes,
    Abilities,
    Events,
    Music,
    ItemSounds,
    Killsound,
    StreakMusic,
    Movement,
    SoundPack,
    Voice,
    Weapons,
}

public sealed record CatalogTag(CatalogKind Kind, string? Hero, Uri? HeroIcon = null)
{
    private static readonly Dictionary<string, CatalogKind> _roots = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Skins"] = CatalogKind.Skin,
        ["HUD"] = CatalogKind.Hud,
        ["Model Replacement"] = CatalogKind.Model,
        ["Animations"] = CatalogKind.Animation,
        ["Gameplay Modifications"] = CatalogKind.Gameplay,
        ["Maps"] = CatalogKind.Map,
        ["Quality of Life/Fixes"] = CatalogKind.Fixes,
        ["Other/Misc"] = CatalogKind.Other,
        ["Abilities"] = CatalogKind.Abilities,
        ["Gameplay Events"] = CatalogKind.Events,
        ["In-Game Music"] = CatalogKind.Music,
        ["Item Sounds"] = CatalogKind.ItemSounds,
        ["Killsounds"] = CatalogKind.Killsound,
        ["Killstreak Music"] = CatalogKind.StreakMusic,
        ["Movement"] = CatalogKind.Movement,
        ["Sound Packs"] = CatalogKind.SoundPack,
        ["VOs"] = CatalogKind.Voice,
        ["Weapons"] = CatalogKind.Weapons,
    };

    public static bool IsRoot(CatalogCategory category, CatalogKind kind)
    {
        ArgumentNullException.ThrowIfNull(category);
        return category.ParentId is null && _roots.TryGetValue(category.Name, out var known) && known == kind;
    }

    public static bool IsRoot(CatalogCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);
        return category.ParentId is null && _roots.ContainsKey(category.Name);
    }

    public static CatalogTag Of(CatalogItem item, IReadOnlyCollection<CatalogCategory> tree, CatalogCategory? parent = null, CatalogCategory? leaf = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(tree);
        var root = item.Root ?? item.Category;
        var kind = root is not null && _roots.TryGetValue(root.Name, out var known) ? known : CatalogKind.Other;
        if (kind != CatalogKind.Skin || item.Root is not { } skins || item.Category is not { } listed)
        {
            return new CatalogTag(kind, null);
        }

        if (parent is not null)
        {
            var hero = parent.Id != skins.Id ? parent : leaf?.Id == listed.Id ? leaf : listed;
            return new CatalogTag(kind, hero.Name, hero.Icon);
        }

        return HeroOf(listed, skins, tree) is { } found ? new CatalogTag(kind, found.Name, found.Icon) : new CatalogTag(kind, null);
    }

    private static CatalogCategory? HeroOf(CatalogCategory leaf, CatalogCategory root, IReadOnlyCollection<CatalogCategory> tree)
    {
        var byId = tree.GroupBy(category => category.Id).ToDictionary(group => group.Key, group => group.First());
        if (!byId.TryGetValue(leaf.Id, out var current))
        {
            current = leaf;
        }

        for (var steps = 0; steps <= byId.Count; steps++)
        {
            if (current.ParentId == root.Id)
            {
                return current;
            }

            if (current.ParentId is not { } up || !byId.TryGetValue(up, out current))
            {
                return null;
            }
        }

        return null;
    }
}
