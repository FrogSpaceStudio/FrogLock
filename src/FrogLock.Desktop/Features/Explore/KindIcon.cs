using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using FrogLock.Core.Catalog;

namespace FrogLock.Desktop.Features.Explore;

public static class KindIcon
{
    public static FuncValueConverter<CatalogTag?, Geometry?> Of { get; } = new(tag =>
        Application.Current?.TryGetResource(tag?.Kind switch
        {
            CatalogKind.Skin => "IconKindSkin",
            CatalogKind.Hud => "IconKindHud",
            CatalogKind.Model => "IconKindModel",
            CatalogKind.Animation => "IconKindAnimation",
            CatalogKind.Gameplay => "IconKindGameplay",
            CatalogKind.Map => "IconKindMap",
            CatalogKind.Fixes => "IconKindFixes",
            _ => "IconTag",
        }, null, out var icon) == true ? icon as Geometry : null);
}
