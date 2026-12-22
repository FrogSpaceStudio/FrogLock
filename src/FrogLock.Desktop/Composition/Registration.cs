using System.Runtime.Versioning;
using System.Reflection;
using FrogLock.Core.AppUpdate;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.Drift;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Deployment.GameInfo;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Deployment.Recovery;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Installations;
using FrogLock.Core.Launch;
using FrogLock.Core.Migration;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Dependencies;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Core.Settings;
using FrogLock.Core.Stats;
using FrogLock.Core.Store;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Activity;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Features.FilePicker;
using FrogLock.Desktop.Features.Launch;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Features.Migration;
using FrogLock.Desktop.Features.ModDetail;
using FrogLock.Desktop.Features.Onboarding;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Features.Profiles;
using FrogLock.Desktop.Features.Recovery;
using FrogLock.Desktop.Features.Settings;
using FrogLock.Desktop.Features.Stats;
using FrogLock.Desktop.Features.Tools;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using FrogLock.Infrastructure.AppUpdate;
using FrogLock.Infrastructure.Catalog;
using FrogLock.Infrastructure.Catalog.GameBanana;
using FrogLock.Infrastructure.Deployment;
using FrogLock.Infrastructure.Downloads;
using FrogLock.Infrastructure.FileSystem;
using FrogLock.Infrastructure.Http;
using FrogLock.Infrastructure.Inspection;
using FrogLock.Infrastructure.Installations;
using FrogLock.Infrastructure.Launch;
using FrogLock.Infrastructure.Library;
using FrogLock.Infrastructure.Operations;
using FrogLock.Infrastructure.OtherManagers;
using FrogLock.Infrastructure.Persistence;
using FrogLock.Infrastructure.Platform;
using FrogLock.Infrastructure.Profiles;
using FrogLock.Infrastructure.Settings;
using FrogLock.Infrastructure.Stats;
using FrogLock.Infrastructure.Store;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Composition;

[SupportedOSPlatform("windows")]
internal static partial class Registration
{
    public static IServiceCollection AddPlatform(this IServiceCollection services, AppPaths paths, ILoggerFactory logging)
    {
        services.AddSingleton(paths);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(logging);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        return services;
    }

    public static IServiceCollection AddPersistence(this IServiceCollection services, SqliteConnectionFactory database)
    {
        services.AddSingleton(database);
        services.AddSingleton<SqliteWriteQueue>();
        services.AddSingleton<IWriteBatch>(provider => provider.GetRequiredService<SqliteWriteQueue>());
        return services;
    }

    public static IServiceCollection AddSettings(this IServiceCollection services, AppPaths paths, bool sample = false)
    {
        services.AddSingleton<ISettingsStore>(provider => new SqliteSettingsStore(provider.GetRequiredService<SqliteConnectionFactory>(), paths.Bootstrap, sample));
        services.AddSingleton(provider => new CurrentSettings(provider.GetRequiredService<ISettingsStore>().Load()));
        services.AddSingleton<UpdateSetting>();
        services.AddSingleton<RecordConsent>();
        services.AddSingleton(provider => new StorageReadings(
            paths.Root,
            provider.GetRequiredService<BlobStore>().Usage,
            provider.GetRequiredService<ICatalogProvider>() is CatalogCache catalog
                ? new RegenerableCache(() => catalog.SizeBytes, catalog.ClearAsync)
                : RegenerableCache.None,
            provider.GetRequiredService<IThumbnailCache>() is ThumbnailCache thumbnails
                ? new RegenerableCache(() => thumbnails.TotalBytes, _ => Task.Run(thumbnails.Clear))
                : RegenerableCache.None,
            provider.GetRequiredService<IVpkIndexStore>() is SqliteVpkIndexStore index
                ? new RegenerableCache(() => index.SizeBytes, async cancellationToken =>
                {
                    var freed = await index.ClearAsync(cancellationToken);
                    provider.GetRequiredService<AppState>().Refresh();
                    return freed;
                })
                : RegenerableCache.None));
        return services;
    }

    public static IServiceCollection AddCatalog(this IServiceCollection services, AppPaths paths, string? catalogFixtures)
    {
        var sample = catalogFixtures is not null;
        if (sample)
        {
            services.AddSingleton(_ => new SyntheticGameBanana(catalogFixtures!, SampleBytesPerSecond));
        }

        services.AddKeyedSingleton<HttpMessageHandler>(GameBananaTransport, (provider, _) => sample
            ? provider.GetRequiredService<SyntheticGameBanana>()
            : BoundedHttpClient.CreateTransport(HttpLimits.Default));

        services.AddSingleton(provider => RequestBudget.Conservative(provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new BoundedHttpClient(new HostAllowlist(GameBananaClient.Hosts), provider.GetRequiredService<RequestBudget>(),
            UserAgent.Of(typeof(Registration).Assembly), HttpLimits.Default, RetryPolicy.Default, provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<BoundedHttpClient>>(), provider.GetRequiredKeyedService<HttpMessageHandler>(GameBananaTransport)));
        services.AddSingleton(provider => new GameBananaClient(provider.GetRequiredService<BoundedHttpClient>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<GameBananaClient>>()));
        services.AddSingleton(provider => new CatalogCache(Path.Combine(paths.Root, sample ? "catalog.sample.db" : "catalog.db"),
            CatalogProvider.GameBanana, provider.GetRequiredService<GameBananaClient>(), provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<CatalogCache>>()));
        services.AddSingleton<ICatalogProvider>(provider => provider.GetRequiredService<CatalogCache>());
        services.AddSingleton<ILocalCatalog>(provider => provider.GetRequiredService<CatalogCache>());
        services.AddSingleton(provider => new CatalogAccess(sample ? CatalogConnection.Synthetic : CatalogConnection.GameBanana,
            provider.GetRequiredService<CurrentSettings>()));
        services.AddKeyedSingleton(ImagesClient, (provider, _) => new BoundedHttpClient(new HostAllowlist(GameBananaImages.Hosts),
            RequestBudget.Images(provider.GetRequiredService<TimeProvider>()), UserAgent.Of(typeof(Registration).Assembly), HttpLimits.Default,
            RetryPolicy.Default, provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<BoundedHttpClient>>(),
            provider.GetRequiredKeyedService<HttpMessageHandler>(GameBananaTransport)));
        services.AddSingleton<IImageSource>(provider => new GameBananaImages(provider.GetRequiredKeyedService<BoundedHttpClient>(ImagesClient),
            provider.GetRequiredService<ILogger<GameBananaImages>>()));

        services.AddSingleton<CatalogSnapshots>();
        services.AddSingleton<SearchCatalog>();
        services.AddSingleton<ComplementSearch>();
        services.AddSingleton<SyncCatalog>();
        services.AddSingleton<GetModDetail>();
        services.AddSingleton<GetCardFacts>();
        services.AddSingleton<ReadCollectionItems>();
        services.AddSingleton<GetCategories>();
        services.AddSingleton<GetCollectionCover>();
        services.AddSingleton<GetModUpdates>();
        return services;
    }

    internal const long SampleBytesPerSecond = 1 << 20;

    internal const string GameBananaTransport = "GameBanana";

    internal const string SteamPrivateFolders = "Steam.PrivateFolders";

    internal const string DownloadsClient = "GameBanana.Downloads";

    internal const string ImagesClient = "GameBanana.Images";

    public static IServiceCollection AddOperations(this IServiceCollection services)
    {
        services.AddSingleton<IOperationLog, SqliteOperationLog>();
        services.AddSingleton(provider => new OperationQueue(
            provider.GetRequiredService<IOperationLog>(),
            provider.GetRequiredService<IWriteBatch>(),
            provider.GetServices<QueuedWork>().ToDictionary(queued => queued.Kind,
                queued => WithFailure(queued.Kind, queued.Work, provider.GetRequiredService<ILogger<OperationQueue>>())),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<CancelOperation>();
        services.AddSingleton<RetryOperation>();
        services.AddSingleton<RemoveFailure>();
        return services;
    }

    private static OperationWork WithFailure(OperationKind kind, OperationWork work, ILogger logger) => async (operation, progress, cancellationToken) =>
    {
        try
        {
            await work(operation, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var failure = FailureTexts.FailureOf(exception);
            OperationFailedLog(logger, exception, kind.Name, failure.Code);
            if (exception is FailureException)
            {
                throw;
            }

            throw new FailureException(failure, exception);
        }
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "La operación {Kind} falló: {Code}")]
    private static partial void OperationFailedLog(ILogger logger, Exception exception, string kind, FailureCode code);

    public static IServiceCollection AddDownloads(this IServiceCollection services, AppPaths paths)
    {
        services.AddSingleton<IDownloadStore, SqliteDownloadStore>();
        services.AddKeyedSingleton(DownloadsClient, (provider, _) => new BoundedHttpClient(new HostAllowlist(GameBananaClient.FileHosts),
            provider.GetRequiredService<RequestBudget>(), UserAgent.Of(typeof(Registration).Assembly), HttpLimits.Default, RetryPolicy.Default,
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<BoundedHttpClient>>(),
            provider.GetRequiredKeyedService<HttpMessageHandler>(GameBananaTransport)));
        services.AddSingleton<IRangeDownloader>(provider =>
            new RangeDownloader(provider.GetRequiredKeyedService<BoundedHttpClient>(DownloadsClient), Path.Combine(paths.Root, "downloads", "partial")));
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<CurrentSettings>();
            return new DownloadOptions(() =>
                settings.Allows(DataFlow.GameBananaDownloads) ? null : new Failure(FailureCode.DownloadsConsentDenied));
        });
        services.AddSingleton<EnqueueDownload>();
        services.AddSingleton<VerifyDownload>();
        services.AddSingleton<CancelDownload>();
        services.AddSingleton<RunDownload>();
        services.AddSingleton<PauseDownload>();
        services.AddSingleton<ResumeDownload>();
        return services;
    }

    public static IServiceCollection AddStore(this IServiceCollection services, AppPaths paths)
    {
        services.AddSingleton(provider => new BlobStore(Path.Combine(paths.Root, "store"),
            provider.GetRequiredService<IWriteBatch>(), provider.GetRequiredService<SqliteConnectionFactory>()));
        services.AddSingleton<IBlobStore>(provider => provider.GetRequiredService<BlobStore>());
        services.AddSingleton<CollectGarbage>();
        return services;
    }

    public static IServiceCollection AddInspection(this IServiceCollection services, AppPaths paths, string singleInstancePipe,
        string containerName = WorkerSupervisorOptions.DefaultContainerName)
    {
        services.AddSingleton(provider => new WorkerSupervisor(
            new WorkerSupervisorOptions
            {
                WorkerDirectory = Path.Combine(AppContext.BaseDirectory, "worker"),
                JobsRoot = Path.Combine(paths.Root, "jobs"),
                SingleInstancePipe = singleInstancePipe,
                ContainerName = containerName,
                MediaContainerName = MediaContainer(containerName),
                ExtraProtectedDirectories = provider.GetRequiredKeyedService<IReadOnlyList<string>>(SteamPrivateFolders),
            },
            provider.GetRequiredService<BlobStore>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddKeyedSingleton<IReadOnlyList<string>>(SteamPrivateFolders, (_, _) => SteamLibraries.PrivateDataFoldersOfThisUser());
        services.AddSingleton<IPackageWorker>(provider => provider.GetRequiredService<WorkerSupervisor>());
        services.AddSingleton<IInspectionStore, SqliteInspectionStore>();
        services.AddSingleton<RunIsolationSelfTest>();
        services.AddSingleton<InspectArtifact>();
        services.AddSingleton<ExtractVpkSets>();
        services.AddSingleton<DecideTrust>();
        services.AddSingleton<IsolationState>();
        AddThumbnails(services, paths, MediaContainer(containerName));
        return services;
    }

    private static string MediaContainer(string containerName) =>
        containerName == WorkerSupervisorOptions.DefaultContainerName ? MediaWorkerOptions.DefaultContainerName : containerName + ".Media";

    private static void AddThumbnails(IServiceCollection services, AppPaths paths, string mediaContainer)
    {
        services.AddSingleton<IMediaWorker>(provider => new MediaWorkerClient(
            new MediaWorkerOptions { WorkerDirectory = Path.Combine(AppContext.BaseDirectory, "worker"), ContainerName = mediaContainer },
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<MediaWorkerClient>>()));
        services.AddSingleton<IThumbnailCache>(provider => new ThumbnailCache(Path.Combine(paths.Root, "thumbnails"), ThumbnailCache.DefaultCapacityBytes,
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<ThumbnailCache>>()));
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<CurrentSettings>();
            return new ThumbnailOptions(() =>
                settings.Allows(DataFlow.GameBananaImages) ? null : new Failure(FailureCode.ImagesConsentDenied));
        });
        services.AddSingleton<RequestThumbnail>();
    }

    public static IServiceCollection AddLibrary(this IServiceCollection services)
    {
        services.AddSingleton<ILibraryStore, SqliteLibraryStore>();
        services.AddSingleton<ImportLocalMod>();
        services.AddSingleton<InstallFromProvider>();
        services.AddSingleton<SelectVariants>();
        services.AddSingleton<CheckForUpdates>();
        services.AddSingleton<AcceptUpdate>();
        services.AddSingleton<KeepCurrentFiles>();
        services.AddSingleton<ReinstallEntry>();
        services.AddSingleton<ResolveRequirements>();
        services.AddSingleton<UpdateChecks>();
        services.AddSingleton<ImportDownload>();
        services.AddSingleton(provider => new QueuedWork(OperationKind.Download, async (operation, progress, cancellationToken) =>
        {
            var job = DownloadJob.ParseInput(operation.Input);
            LibraryEntry entry;
            try
            {
                entry = await provider.GetRequiredService<ImportDownload>().ExecuteAsync(job, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                if (provider.GetRequiredService<IDownloadStore>().Find(job) is { } failed)
                {
                    await provider.GetRequiredService<CollectionInstalls>().FailedAsync(failed.Source.Item).ConfigureAwait(false);
                }

                throw;
            }

            await provider.GetRequiredService<ActivateDownloaded>().ExecuteAsync(entry.Id, cancellationToken).ConfigureAwait(false);
        }));
        services.AddSingleton(provider => new CheckApproval(
            provider.GetRequiredService<IInspectionStore>(), provider.GetRequiredService<IPackageWorker>().Inspector));
        services.AddSingleton<LibraryDetails>();
        services.AddSingleton<RemoveEntry>();
        services.AddSingleton(provider => new QueuedWork(OperationKind.Import, async (operation, progress, cancellationToken) =>
        {
            var import = LocalModImport.Parse(operation.Input);
            try
            {
                await provider.GetRequiredService<ImportLocalMod>().ExecuteAsync(import, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is (IOException or UnauthorizedAccessException) and not (NotEnoughSpaceException or ContentMismatchException))
            {
                throw new FailureException(new Failure(FailureCode.FileUnreadable)
                {
                    Subject = Path.GetFileName(import.SourcePath),
                    Cause = Failure.Of(exception),
                }, exception);
            }
        }));
        return services;
    }

    public static IServiceCollection AddOverlaps(this IServiceCollection services, AppPaths paths)
    {
        services.AddSingleton<IVpkIndexStore>(provider => new SqliteVpkIndexStore(Path.Combine(paths.Root, SqliteVpkIndexStore.FileName),
            provider.GetRequiredService<ILogger<SqliteVpkIndexStore>>()));
        services.AddSingleton<IVpkIndexer>(provider => provider.GetRequiredService<WorkerSupervisor>());
        services.AddSingleton<IndexVpkSets>();
        services.AddSingleton<ComputeOverlaps>();
        services.AddSingleton<OverlapState>();
        return services;
    }

    public static IServiceCollection AddInstallations(this IServiceCollection services)
    {
        services.AddSingleton<ISteamLocator>(_ => new SteamLocatorWindows());
        services.AddSingleton<IGameProcessProbe>(provider => new GameProcessProbeWindows(provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IGameFolderProbe, GameFolderProbeWindows>();
        services.AddSingleton<IFileSystemProbe, FileSystemProbe>();
        services.AddSingleton<IInstallationStore, SqliteInstallationStore>();
        services.AddSingleton<DetectInstallations>();
        services.AddSingleton<ProbeGameState>();
        services.AddSingleton(provider => new EvaluateCapabilities(provider.GetRequiredService<IGameFolderProbe>(),
            provider.GetRequiredService<IFileSystemProbe>(), provider.GetRequiredService<ProbeGameState>(), provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IInstallationStore>().RealInstallationWrites));
        services.AddSingleton<DecideRealInstallationWrites>();
        services.AddSingleton<SelectInstallation>();
        services.AddSingleton<InstallationState>();
        return services;
    }

    public static IServiceCollection AddProfiles(this IServiceCollection services)
    {
        services.AddSingleton<IProfileStore, SqliteProfileStore>();
        services.AddSingleton(provider => new CreateInitialProfile(
            provider.GetRequiredService<IProfileStore>(), provider.GetRequiredService<IWriteBatch>(), provider.GetRequiredService<TimeProvider>(), Strings.Profile_InitialName));
        services.AddSingleton<CreateProfile>();
        services.AddSingleton<StartCollectionProfile>();
        services.AddSingleton<DuplicateProfile>();
        services.AddSingleton<RenameProfile>();
        services.AddSingleton<ChooseProfile>();
        services.AddSingleton<DeleteProfile>();
        services.AddSingleton<RevertToRevision>();
        services.AddSingleton<ApplyModUpdate>();
        services.AddSingleton<CompareRevisions>();
        services.AddSingleton<ReadInGameProfile>();
        services.AddSingleton<EditDraft>();
        services.AddSingleton<SaveRevision>();
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<CurrentSettings>();
            return new DeploymentPlanner(GameInfoPatcher.Shipped, () => settings.Get(SettingsRegistry.LoadsAlone));
        });
        services.AddSingleton<PlanProfile>();
        services.AddSingleton<ReadEntryFacts>();
        services.AddSingleton<CheckMounts>();
        services.AddSingleton<AppState>();
        return services;
    }

    public static IServiceCollection AddDeployment(this IServiceCollection services)
    {
        services.AddSingleton<IReceiptStore, SqliteReceiptStore>();
        services.AddSingleton<Func<GameInstallation, InstallationPorts>>(provider => installation =>
        {
            var citadel = Path.Join(installation.Root, "game", "citadel");
            var store = provider.GetRequiredService<BlobStore>();
            var writes = provider.GetRequiredService<IWriteBatch>();
            var receipts = provider.GetRequiredService<IReceiptStore>();
            var time = provider.GetRequiredService<TimeProvider>();
            var realWrites = provider.GetRequiredService<IInstallationStore>().RealInstallationWrites();
            var tree = new ManagedTree(citadel, store.PathOf, realWrites);
            var journal = new JournalFile(citadel, realWrites);
            var installationLock = new InstallationLock(realWrites);
            var apply = new ApplyDeployment(tree, journal, installationLock, store, receipts, writes, time);
            var planner = provider.GetRequiredService<DeploymentPlanner>();
            var mounts = new ReapplyMounts(apply);
            return new InstallationPorts(
                tree,
                journal,
                new ApplyProfile(provider.GetRequiredService<PlanProfile>(), provider.GetRequiredService<SaveRevision>(), apply),
                new RecoverInterruptedOperation(tree, journal, installationLock, store, receipts, writes, time),
                new Reconcile(tree, journal, installationLock))
            {
                MoveOut = new MoveForeignFilesOut(tree, apply),
                RemoveOriginals = new RemoveOriginals(tree, installationLock, provider.GetRequiredService<ILibraryStore>(), store),
                Launch = new LaunchGame(provider.GetRequiredService<IGameLauncher>(), journal, new DetectDrift(tree, time), planner, mounts, tree, time),
                Remount = new CompleteRemount(tree, tree, planner, mounts),
                Remounts = tree,
            };
        });
        services.AddSingleton<ReviewedPlans>();
        services.AddSingleton<ApplyWhenGameCloses>();
        services.AddSingleton<ApplyReviewedPlan>();
        services.AddSingleton<ApplyChosen>();
        services.AddSingleton<ApplyWaiting>();
        services.AddSingleton<ApplyWhenReady>();
        services.AddSingleton(provider => new LibraryImages(provider.GetRequiredService<ILocalCatalog>(), provider.GetRequiredService<TimeProvider>(),
            provider.GetService<RequestThumbnail>(), provider.GetService<GetCardFacts>(), provider.GetService<GetModDetail>()));
        services.AddSingleton<ReadLoadRanks>();
        services.AddSingleton<LibraryUpdates>();
        services.AddSingleton<CollectionInstalls>();
        services.AddSingleton<ActivateDownloaded>();
        services.AddSingleton<RecoveryState>();
        services.AddSingleton(provider => new QueuedWork(OperationKind.Deployment,
            provider.GetRequiredService<ApplyReviewedPlan>().ExecuteAsync));
        return services;
    }

    public static IServiceCollection AddLaunch(this IServiceCollection services)
    {
        services.AddSingleton<IGameLauncher, SteamLauncher>();
        services.AddSingleton<LaunchRequests>();
        services.AddSingleton<LaunchQuestions>();
        services.AddSingleton<LaunchWork>();
        services.AddSingleton<RemountWork>();
        services.AddSingleton<RemountOnClose>();
        services.AddSingleton(provider => new QueuedWork(OperationKind.Launch, provider.GetRequiredService<LaunchWork>().ExecuteAsync));
        services.AddSingleton(provider => new QueuedWork(OperationKind.Remount, provider.GetRequiredService<RemountWork>().ExecuteAsync));
        return services;
    }

    public static IServiceCollection AddTools(this IServiceCollection services)
    {
        services.AddSingleton<AdoptForeignFiles>();
        services.AddSingleton<PendingMoveOuts>();
        services.AddSingleton<MoveOutWork>();
        services.AddSingleton(provider => new QueuedWork(OperationKind.MoveOut, provider.GetRequiredService<MoveOutWork>().ExecuteAsync));
        services.AddSingleton<ForeignFilesViewModel>();
        services.AddSingleton(provider => new ToolsViewModel(provider.GetRequiredService<ForeignFilesViewModel>(),
            ActivatorUtilities.CreateInstance<ActivityViewModel>(provider, ActivityScope.Game)));
        return services;
    }

    public static IServiceCollection AddMigration(this IServiceCollection services)
    {
        services.AddSingleton<IOtherManagers>(provider => OtherManagersWindows.OfThisUser(provider.GetRequiredService<WorkerSupervisor>()));
        services.AddSingleton<IGameModFiles, GameModFiles>();
        services.AddSingleton<FindOtherMods>();
        services.AddSingleton<RunImport>();
        services.AddSingleton<MigrationState>();
        services.AddSingleton<RepeatSetup>();
        services.AddSingleton(provider => new QueuedWork(OperationKind.Migration, (operation, progress, cancellationToken) =>
            provider.GetRequiredService<MigrationState>().ExecuteAsync(operation, progress, cancellationToken)));
        services.AddSingleton(provider => new QueuedWork(OperationKind.RemoveOriginals, (operation, progress, cancellationToken) =>
            provider.GetRequiredService<MigrationState>().RemoveAsync(operation, progress, cancellationToken)));
        return services;
    }

    public static IServiceCollection AddAppUpdate(this IServiceCollection services)
    {
        services.AddSingleton(provider => new GitHubReleases(new BoundedHttpClient(new HostAllowlist(GitHubReleases.Hosts),
            RequestBudget.Conservative(provider.GetRequiredService<TimeProvider>()), UserAgent.Of(typeof(Registration).Assembly), HttpLimits.Default,
            RetryPolicy.Default, provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<BoundedHttpClient>>()),
            GitHubReleases.DefaultFolder));
        services.AddSingleton(provider => new CheckForAppUpdate(provider.GetRequiredService<GitHubReleases>(), TrustAnchors.Release,
            InstalledVersion(), provider.GetRequiredService<CurrentSettings>(), provider.GetRequiredService<UpdateSetting>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new InstallAppUpdate(provider.GetRequiredService<GitHubReleases>(), new QuietSetup(), provider.GetRequiredService<CurrentSettings>()));
        services.AddSingleton(provider => new AppUpdateState(provider.GetRequiredService<CheckForAppUpdate>(),
            provider.GetRequiredService<InstallAppUpdate>(), InstalledVersion(),
            () => provider.GetRequiredService<GameContextViewModel>().UpdateGate,
            () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown()),
            provider.GetRequiredService<ILogger<AppUpdateState>>()));
        return services;
    }

    private static AppVersion InstalledVersion() =>
        AppVersion.Parse(typeof(Registration).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
        ?? AppVersion.Parse("0.0.0")!;

    public static IServiceCollection AddStats(this IServiceCollection services, bool sample = false)
    {
        services.AddKeyedSingleton<HttpMessageHandler>(StatsTransport, (_, _) =>
            sample ? new NoConnection() : BoundedHttpClient.CreateTransport(DeadlockApiClient.Limits));
        services.AddSingleton<IStatsProvider>(provider =>
        {
            var time = provider.GetRequiredService<TimeProvider>();
            return new DeadlockApiClient(new BoundedHttpClient(new HostAllowlist(DeadlockApiClient.Hosts), DeadlockApiClient.Budget(time),
                UserAgent.Of(typeof(Registration).Assembly), DeadlockApiClient.Limits, RetryPolicy.Default, time, provider.GetRequiredService<ILogger<BoundedHttpClient>>(),
                provider.GetRequiredKeyedService<HttpMessageHandler>(StatsTransport)), time, provider.GetRequiredService<ILogger<DeadlockApiClient>>());
        });
        services.AddKeyedSingleton(StatsThumbnails, (provider, _) =>
        {
            var time = provider.GetRequiredService<TimeProvider>();
            var settings = provider.GetRequiredService<CurrentSettings>();
            var images = new DeadlockApiImages(new BoundedHttpClient(new HostAllowlist(DeadlockApiImages.Hosts), DeadlockApiImages.Budget(time),
                UserAgent.Of(typeof(Registration).Assembly), HttpLimits.Default, RetryPolicy.Default, time, provider.GetRequiredService<ILogger<BoundedHttpClient>>(),
                provider.GetRequiredKeyedService<HttpMessageHandler>(StatsTransport)), provider.GetRequiredService<ILogger<DeadlockApiImages>>());
            return new RequestThumbnail(images, provider.GetRequiredService<IMediaWorker>(), provider.GetRequiredService<IThumbnailCache>(),
                provider.GetRequiredService<IInspectionStore>(), provider.GetRequiredService<IWriteBatch>(),
                new ThumbnailOptions(() => settings.Allows(DataFlow.DeadlockApiStats) ? null : new Failure(FailureCode.ImagesConsentDenied)));
        });
        services.AddSingleton<FindLocalAccounts>();
        services.AddSingleton<NameAccounts>();
        services.AddSingleton<SearchPlayers>();
        services.AddSingleton<ChooseStatsAccount>();
        services.AddSingleton<ReadStatsOverview>();
        services.AddSingleton<ReadPopulation>();
        services.AddSingleton<ReadMatch>();
        services.AddSingleton<ReadHeroDetail>();
        services.AddSingleton<ReadPeers>();
        services.AddSingleton(provider => new StatsImages(provider.GetKeyedService<RequestThumbnail>(StatsThumbnails)));
        services.AddSingleton(provider => new StatsServices(provider.GetRequiredService<FindLocalAccounts>(), provider.GetRequiredService<NameAccounts>(), provider.GetRequiredService<SearchPlayers>(),
            provider.GetRequiredService<ChooseStatsAccount>(), provider.GetRequiredService<ReadStatsOverview>(), provider.GetRequiredService<ReadPopulation>(),
            provider.GetRequiredService<ReadHeroDetail>(), provider.GetRequiredService<ReadPeers>(), provider.GetRequiredService<RecordConsent>(),
            provider.GetRequiredService<CurrentSettings>(), provider.GetRequiredService<StatsImages>(), provider.GetRequiredService<INavigator>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<HeroMods>().CountAsync));
        services.AddSingleton<HeroMods>();
        services.AddSingleton<StatsViewModel>();
        return services;
    }

    internal const string StatsTransport = "DeadlockApi";

    internal const string StatsThumbnails = "DeadlockApi.Images";

    public static IServiceCollection AddShell(this IServiceCollection services, string? startupFailure)
    {
        services.AddSingleton(provider => new Overlays(route => route switch
        {
            OnboardingRoute => ActivatorUtilities.CreateInstance<OnboardingViewModel>(provider),
            WritePermissionRoute permission => ActivatorUtilities.CreateInstance<WritePermissionViewModel>(provider, permission),
            ImportModsRoute import => ActivatorUtilities.CreateInstance<ImportModsViewModel>(provider, import),
            PlanReviewRoute => provider.GetRequiredService<PlanReviewViewModel>(),
            RecoveryRoute => provider.GetRequiredService<RecoveryViewModel>(),
            ProfileSwitchRoute => provider.GetRequiredService<ProfileSwitchViewModel>(),
            LaunchConfirmRoute launch => new LaunchConfirmViewModel(launch, provider.GetRequiredService<Overlays>()),
            CollectionDownloadRoute collection => ActivatorUtilities.CreateInstance<CollectionDownloadViewModel>(provider, collection),
            FilePickerRoute picker => ActivatorUtilities.CreateInstance<FilePickerViewModel>(provider, picker),
            UpdateReviewRoute review => new UpdateReviewViewModel(review, provider.GetRequiredService<ILibraryStore>(),
                provider.GetRequiredService<IDownloadStore>(), provider.GetRequiredService<IInspectionStore>(),
                provider.GetRequiredService<IPackageWorker>(), provider.GetRequiredService<UpdateChecks>(),
                provider.GetRequiredService<InstallFromProvider>(), provider.GetRequiredService<DecideTrust>(),
                provider.GetRequiredService<ApplyModUpdate>(), provider.GetRequiredService<KeepCurrentFiles>(),
                provider.GetRequiredService<AppState>(), provider.GetRequiredService<Overlays>()),
            _ => throw new ArgumentOutOfRangeException(nameof(route), route, "Superpuesto sin pantalla registrada."),
        }));
        services.AddSingleton(provider => new GameContextViewModel(
            provider.GetService<InstallationState>(),
            provider.GetService<AppState>(),
            provider.GetService<RecoveryState>(),
            provider.GetRequiredService<Overlays>(),
            provider.GetService<ChooseProfile>(),
            provider.GetService<OperationQueue>(),
            provider.GetService<LaunchRequests>(),
            provider.GetService<ApplyChosen>()));
        services.AddSingleton<EntryFilesViewModel>();
        services.AddSingleton<LibraryViewModel>();
        services.AddSingleton<ExploreViewModel>();
        services.AddSingleton<ActivityViewModel>();
        services.AddSingleton<ProfilesViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddTransient<ProfileSwitchViewModel>();
        services.AddTransient<PlanReviewViewModel>();
        services.AddTransient<RecoveryViewModel>();
        services.AddSingleton<INavigator>(provider => new Navigator(route => route switch
        {
            LibraryRoute => provider.GetRequiredService<LibraryViewModel>(),
            ExploreRoute => provider.GetRequiredService<ExploreViewModel>(),
            CollectionRoute opened => ActivatorUtilities.CreateInstance<CollectionViewModel>(provider, opened.Item),
            ModDetailRoute detail => new ModDetailViewModel(detail.Item, provider.GetRequiredService<GetModDetail>(),
                provider.GetRequiredService<CatalogAccess>(), provider.GetRequiredService<INavigator>(),
                provider.GetRequiredService<InstallFromProvider>(), provider.GetRequiredService<CurrentSettings>(),
                provider.GetRequiredService<AppState>(), provider.GetService<IsolationState>(),
                provider.GetRequiredService<Overlays>(), provider.GetRequiredService<UpdateChecks>(), provider.GetRequiredService<ResolveRequirements>(),
                provider.GetService<RequestThumbnail>(), provider.GetRequiredService<GetCardFacts>(), provider.GetRequiredService<GetModUpdates>(),
                provider.GetRequiredService<OperationQueue>(), provider.GetRequiredService<CancelDownload>()),
            ProfilesRoute => provider.GetRequiredService<ProfilesViewModel>(),
            ActivityRoute => provider.GetRequiredService<ActivityViewModel>(),
            ToolsRoute => provider.GetRequiredService<ToolsViewModel>(),
            SettingsRoute => provider.GetRequiredService<SettingsViewModel>(),
            StatsRoute => provider.GetRequiredService<StatsViewModel>(),
            StatsMatchRoute match => new StatsMatchViewModel(match.MatchId, new SteamAccountId(match.Account), provider.GetRequiredService<ReadMatch>(),
                provider.GetRequiredService<StatsImages>(), provider.GetRequiredService<INavigator>()),
            _ => throw new ArgumentOutOfRangeException(nameof(route), route, "Destino sin pantalla registrada."),
        }));
        services.AddSingleton(provider => new ShellViewModel(
            provider.GetRequiredService<INavigator>(),
            provider.GetRequiredService<GameContextViewModel>(),
            provider.GetRequiredService<Overlays>(),
            provider.GetService<IsolationState>(),
            startupFailure,
            provider.GetService<CurrentSettings>(),
            provider.GetService<AppUpdateState>(),
            provider.GetService<MigrationState>(),
            provider.GetService<ApplyWhenReady>()));
        return services;
    }
}

internal sealed record QueuedWork(OperationKind Kind, OperationWork Work);
