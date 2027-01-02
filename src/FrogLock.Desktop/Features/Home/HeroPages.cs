using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Filters;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Home;

public sealed partial class HeroTile(string name, ThumbnailSource? image, bool isPortrait) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    public partial ThumbnailSource? Image { get; private set; } = image;

    public bool IsPortrait { get; } = isPortrait;

    public string Initials => Formats.Initials(Name);

    internal void AskImageAgain() => Image = Image is { } known ? new(known.Request, known.Image, known.Spec) : null;
}

public sealed partial class HeroPages : ObservableObject
{
    private List<HeroTile> _heroes = [];
    private List<HeroTile> _found = [];
    private int _perPage = 7;

    private int _anchor;

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    public ObservableCollection<HeroTile> Shown { get; } = [];

    public string PageText => Localized.Format(Strings.Home_PageOf, Page + 1, Math.Max(1, (_found.Count + _perPage - 1) / _perPage));

    public int Count => _heroes.Count;

    public bool HasPages => Count > _perPage;

    public bool HasHeroes => _heroes.Count > 0;

    public bool HasNoMatch => _found.Count == 0 && HasHeroes;

    private int Page => _anchor / _perPage;

    private bool HasNext => (Page + 1) * _perPage < _found.Count;

    private bool HasPrevious => Page > 0;

    public void Offer(IReadOnlyList<HeroTile> heroes)
    {
        var before = Count;
        _heroes = [.. heroes.OrderBy(hero => hero.Name, StringComparer.CurrentCulture)];
        if (Count != before)
        {
            OnPropertyChanged(nameof(Count));
        }

        Show();
    }

    public void Fit(int perPage)
    {
        _perPage = Math.Max(1, perPage);
        Show();
    }

    public void ReturnToStart()
    {
        _anchor = 0;
        Search = "";
        Show();
    }

    [RelayCommand(CanExecute = nameof(HasNext))]
    private void Next() => Turn(Page + 1);

    [RelayCommand(CanExecute = nameof(HasPrevious))]
    private void Previous() => Turn(Page - 1);

    private void Turn(int page)
    {
        _anchor = page * _perPage;
        Show();
    }

    partial void OnSearchChanged(string value)
    {
        _anchor = 0;
        Show();
    }

    private void Show()
    {
        var typed = Search.Trim();
        _found = typed.Length == 0 ? _heroes : [.. _heroes.Where(hero => HeroName.Matches(hero.Name, typed))];
        _anchor = Math.Clamp(_anchor, 0, Math.Max(0, _found.Count - 1));
        List<HeroTile> page = [.. _found.Skip(Page * _perPage).Take(_perPage)];
        if (!Shown.SequenceEqual(page))
        {
            Shown.Clear();
            foreach (var hero in page)
            {
                Shown.Add(hero);
            }
        }

        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(HasPages));
        OnPropertyChanged(nameof(HasHeroes));
        OnPropertyChanged(nameof(HasNoMatch));
        NextCommand.NotifyCanExecuteChanged();
        PreviousCommand.NotifyCanExecuteChanged();
    }
}
