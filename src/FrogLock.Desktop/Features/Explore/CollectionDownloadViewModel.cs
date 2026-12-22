using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Explore;

public sealed record CollectionDownloadRoute(CatalogItem Collection, IReadOnlyList<CatalogItem> Items) : Route;

public sealed record FileOption(DownloadableFile File, string Text);

public sealed partial class VersionChoice : ObservableObject
{
    public VersionChoice(CollectionMod mod)
    {
        ArgumentNullException.ThrowIfNull(mod);
        Mod = mod;
        Options = [.. mod.Options.Select(file => new FileOption(file, Describe(file)))];
        Selected = Options[0];
    }

    public CollectionMod Mod { get; }

    public string Name => Mod.Item.Name;

    public IReadOnlyList<FileOption> Options { get; }

    [ObservableProperty]
    public partial FileOption Selected { get; set; }

    public string AccessibleName => Localized.Format(Strings.CollectionDownload_VersionOf, Name);

    private static string Describe(DownloadableFile file)
    {
        var name = file.Description ?? file.Name;
        return file.Downloads is { } downloads
            ? Localized.Format(Strings.CollectionDownload_FileWithDownloads, name, Formats.Size(file.Size), Formats.Count(downloads))
            : Localized.Format(Strings.CollectionDownload_File, name, Formats.Size(file.Size));
    }
}

public sealed partial class CollectionDownloadViewModel(CollectionDownloadRoute route, CollectionInstalls installs, Overlays overlays) : ScreenViewModel
{
    private CollectionPlan? _plan;

    public string Title => Localized.Format(Strings.CollectionDownload_Title, route.Collection.Name);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial bool IsReading { get; private set; } = true;

    [ObservableProperty]
    public partial string Summary { get; private set; } = Strings.CollectionDownload_Reading;

    [ObservableProperty]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    [ObservableProperty]
    public partial string? Stale { get; private set; }

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<VersionChoice> Versions { get; private set; } = [];

    [ObservableProperty]
    public partial bool ShowsVersions { get; private set; }

    public bool OffersVersions => Versions.Count > 0 && !ShowsVersions;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string ConfirmText { get; private set; } = Strings.Collection_Download;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal Task Starting { get; private set; } = Task.CompletedTask;

    protected override void OnActivated(CancellationToken loads)
    {
        if (_plan is null)
        {
            Loading = LoadAsync(loads);
        }
    }

    [RelayCommand]
    private void ChooseVersions()
    {
        ShowsVersions = true;
        OnPropertyChanged(nameof(OffersVersions));
    }

    [RelayCommand]
    private void Cancel() => overlays.Close();

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private Task ConfirmAsync() => Starting = StartAsync();

    private bool CanConfirm() => !IsReading && _plan is { } plan && plan.Wanted.Any();

    private async Task StartAsync()
    {
        if (_plan is not { } plan)
        {
            return;
        }

        var chosen = Versions.ToDictionary(choice => choice.Mod.Item.Id, choice => choice.Selected.File);
        overlays.Close();
        await installs.ExecuteAsync(route.Collection, plan, chosen, CancellationToken.None);
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsReading = true;
        Failure = null;
        try
        {
            var plan = await installs.PlanAsync(route.Items, cancellationToken);
            _plan = plan;
            Show(plan);
        }
        catch (OperationCanceledException)
        {
        }
        catch (CatalogUnavailableException exception)
        {
            Failure = FailureTexts.Catalog(exception.Failure);
        }
        finally
        {
            IsReading = false;
        }
    }

    private void Show(CollectionPlan plan)
    {
        var wanted = plan.Wanted.Count();
        Summary = Localized.Format(Strings.CollectionDownload_Summary, Formats.Count(wanted), route.Collection.Name, Formats.Size(plan.Bytes()));
        Versions = [.. plan.Mods.Where(mod => mod.State == CollectionModState.Choose).Select(mod => new VersionChoice(mod))];
        OnPropertyChanged(nameof(OffersVersions));
        var notes = new List<string>();
        if (Versions.Count > 0)
        {
            notes.Add(Localized.Format(Strings.CollectionDownload_Recommended, Formats.Count(Versions.Count)));
        }

        Note(plan.Mods.Count(mod => mod.State == CollectionModState.InLibrary), Strings.CollectionDownload_AlreadyHave);
        Note(plan.Mods.Count(mod => mod.State == CollectionModState.NothingToOpen), Strings.CollectionDownload_CannotOpen);
        Note(plan.Mods.Count(mod => mod.State == CollectionModState.Unreadable), Strings.CollectionDownload_Unreadable);
        Notes = notes;
        Stale = plan.StaleCount > 0 ? Localized.Format(Strings.CollectionDownload_Stale, Formats.Count(plan.StaleCount)) : null;
        var toDownload = plan.ToDownload.Count();
        ConfirmText = toDownload <= 1 ? Strings.Collection_Download : Localized.Format(Strings.CollectionDownload_Confirm, Formats.Count(toDownload));

        void Note(int count, string text)
        {
            if (count > 0)
            {
                notes.Add(Localized.Format(text, Formats.Count(count)));
            }
        }
    }
}
