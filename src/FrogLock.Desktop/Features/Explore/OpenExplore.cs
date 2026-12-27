using FrogLock.Desktop.Features.Filters;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Features.Explore;

internal static class OpenExplore
{
    public static void AtHero(INavigator navigator, string hero)
    {
        navigator.NavigateTo(new ExploreRoute());
        if (navigator.Current is ExploreViewModel explore)
        {
            explore.SelectedSection = ExploreViewModel.Sections[0];
            explore.Search = "";
            explore.ShowHero(hero);
        }
    }

    public static void AtTrending(INavigator navigator)
    {
        navigator.NavigateTo(new ExploreRoute());
        (navigator.Current as ExploreViewModel)?.StartOver(BarSort.Trending);
    }
}
