using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using FrogLock.Core.Common;
using FrogLock.Core.Installations;
using FrogLock.Core.Operations;
using FrogLock.Core.Settings;
using FrogLock.Core.Store;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Features.Config;
using FrogLock.Desktop.Features.Launch;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Shell;
using FrogLock.Infrastructure.Catalog.GameBanana;
using FrogLock.Infrastructure.Inspection;
using FrogLock.Infrastructure.Installations;
using FrogLock.Infrastructure.Native;
using FrogLock.Infrastructure.Persistence;
using FrogLock.Infrastructure.Platform;
using FrogLock.Infrastructure.Settings;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Composition;

[SupportedOSPlatform("windows")]
internal static partial class Startup
{
    private const string QuitArgument = "--quit";

    private static readonly TimeSpan _forwardTimeout = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan _settle = TimeSpan.FromSeconds(5);

    public static int Run(string[] args)
    {
        var paths = PathOption(args, "--data-root") is { } root ? AppPaths.StartingAt(root) : AppPaths.ForCurrentUser();
        Directory.CreateDirectory(paths.Root);
        Localized.Use(SettingsRegistry.Language.Parse(BootstrapFile.Read(paths.Bootstrap).Settings.GetValueOrDefault(SettingsRegistry.Language.Key)));
        using var logging = LoggerFactory.Create(builder =>
            builder.AddProvider(new FileLoggerProvider(paths.Logs, Redactor.ForCurrentUser(), TimeProvider.System)));
        var logger = logging.CreateLogger("FrogLock.Startup");

        Action<IReadOnlyList<string>>? received = null;
        using var instance = SingleInstance.TryAcquire(paths.Root, arguments => Dispatcher.UIThread.Post(() => received?.Invoke(arguments)), logger);
        if (instance is null)
        {
            BackgroundProcess.YieldForeground();
            var forwarded = SingleInstance.ForwardAsync(paths.Root, args, _forwardTimeout, CancellationToken.None).GetAwaiter().GetResult();
            SecondInstanceLog(logger, forwarded);
            return forwarded ? 0 : 1;
        }

        if (args.Contains(QuitArgument))
        {
            return 0;
        }

        var database = OpenLibrary(paths, logger, out var startupFailure);
        var loginStartup = PathOption(args, "--data-root") is null && Environment.ProcessPath is { } executable ? new LoginStartupWindows(executable) : null;
        using var provider = Compose(paths, logging, database, instance.PipeName, startupFailure, catalogFixtures: CatalogFixtures(args, logger),
            loginStartup: loginStartup);
        UseSampleLatency(provider, args);
        using var shutdown = new CancellationTokenSource();
        var shell = provider.GetRequiredService<ShellViewModel>();

        bool KeepsRunning() => provider.GetService<CurrentSettings>()?.Get(SettingsRegistry.Closing) == CloseBehavior.KeepInBackground;

        return AppBuilder.Configure(() => new App(desktop =>
            {
                TrayIcon? tray = null;
                WindowHost? host = null;
                void ReleaseWhenSettled() => DispatcherTimer.RunOnce(() =>
                {
                    if (host is { IsOpen: false })
                    {
                        ReleaseMemory();
                    }
                }, _settle, DispatcherPriority.Background);

                void Hidden(bool hidden)
                {
                    tray!.IsVisible = hidden;
                    if (hidden)
                    {
                        ReleaseWhenSettled();
                    }
                }

                host = CreateHost(shell, KeepsRunning,
                    start: () => StartInBackground(provider, shell, logger, shutdown.Token),
                    opened: () => CheckForAppUpdate(shell, logger, shutdown.Token),
                    Hidden,
                    quit: () => desktop.Shutdown());
                tray = CreateTrayIcon(host.Show, () => desktop.Shutdown());
                shell.BackgroundWorkFinished += ReleaseWhenSettled;
                received = arguments =>
                {
                    if (arguments.Contains(QuitArgument))
                    {
                        desktop.Shutdown();
                    }
                    else if (!arguments.Contains(LoginStartupWindows.BackgroundArgument))
                    {
                        host.Show();
                    }
                };
                desktop.Exit += (_, _) =>
                {
                    shutdown.Cancel();
                    shell.Isolation?.CheckCommand.Cancel();
                    tray.Dispose();
                };
                if (args.Contains(LoginStartupWindows.BackgroundArgument) && KeepsRunning())
                {
                    Hidden(true);
                }
                else
                {
                    host.Show();
                }
            }, () => provider.GetService<CurrentSettings>() is { } settings ? Theme.Appearance.Of(settings) : Theme.Appearance.Default))
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    internal static WindowHost CreateHost(ShellViewModel shell, Func<bool> keepsRunning, Action start, Action opened, Action<bool> hidden, Action quit)
    {
        var started = false;
        return new WindowHost(
            create: () =>
            {
                hidden(false);
                var window = new ShellWindow { DataContext = shell };
                window.Opened += (_, _) =>
                {
                    if (!started)
                    {
                        started = true;
                        start();
                    }

                    opened();
                };
                return window;
            },
            keepsRunning,
            entered: () =>
            {
                hidden(true);
                shell.EnterBackground();
            },
            leaving: shell.LeaveBackground,
            quit);
    }

    private static TrayIcon CreateTrayIcon(Action open, Action quit)
    {
        var openItem = new NativeMenuItem(Strings.Shell_TrayOpen);
        openItem.Click += (_, _) => open();
        var quitItem = new NativeMenuItem(Strings.Shell_TrayQuit);
        quitItem.Click += (_, _) => quit();
        var tray = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://FrogLock.Desktop/Assets/Brand/froglock.ico"))),
            ToolTipText = "FrogLock",
            Menu = new NativeMenu { openItem, quitItem },
            IsVisible = false,
        };
        tray.Clicked += (_, _) => open();
        TrayIcon.SetIcons(Application.Current!, [tray]);
        return tray;
    }

    private static void ReleaseMemory()
    {
        SqliteConnection.ClearAllPools();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        BackgroundProcess.TrimWorkingSet();
    }

    internal static ServiceProvider Compose(AppPaths paths, ILoggerFactory logging, SqliteConnectionFactory? database, string singleInstancePipe,
        string? startupFailure, string containerName = WorkerSupervisorOptions.DefaultContainerName, Action<IServiceCollection>? replace = null,
        string? catalogFixtures = null, ILoginStartup? loginStartup = null)
    {
        var services = new ServiceCollection()
            .AddPlatform(paths, logging)
            .AddShell(startupFailure);
        if (database is not null)
        {
            services.AddPersistence(database)
                .AddSettings(paths, sample: catalogFixtures is not null)
                .AddCatalog(paths, catalogFixtures)
                .AddOperations()
                .AddStore(paths)
                .AddDownloads(paths)
                .AddInspection(paths, singleInstancePipe, containerName)
                .AddLibrary()
                .AddOverlaps(paths)
                .AddInstallations()
                .AddProfiles()
                .AddDeployment()
                .AddLaunch()
                .AddConfig()
                .AddTools()
                .AddMigration()
                .AddAppUpdate()
                .AddStats(sample: catalogFixtures is not null)
                .AddVideos(paths, sample: catalogFixtures is not null);
        }

        if (loginStartup is not null)
        {
            services.AddSingleton(loginStartup);
        }

        replace?.Invoke(services);
        return services.BuildServiceProvider();
    }

    internal static string? PathOption(string[] args, string name)
    {
        var at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length && Path.IsPathFullyQualified(args[at + 1]) ? Path.GetFullPath(args[at + 1]) : null;
    }

    private static string? CatalogFixtures(string[] args, ILogger logger)
    {
        if (PathOption(args, "--catalog-fixtures") is not { } folder)
        {
            return null;
        }

        if (SyntheticGameBanana.IsFixtureFolder(folder))
        {
            return folder;
        }

        CatalogFixturesIgnoredLog(logger, folder);
        return null;
    }

    internal static void UseSampleLatency(IServiceProvider provider, string[] args)
    {
        var at = Array.IndexOf(args, "--catalog-latency");
        if (at >= 0 && at + 1 < args.Length
            && int.TryParse(args[at + 1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var milliseconds)
            && milliseconds <= 5000 && provider.GetService<SyntheticGameBanana>() is { } sample)
        {
            sample.Latency = TimeSpan.FromMilliseconds(milliseconds);
        }
    }

    internal static SqliteConnectionFactory? OpenLibrary(AppPaths paths, ILogger logger, out string? failure)
    {
        try
        {
            var database = new SqliteConnectionFactory(Path.Combine(paths.Root, "library.db"));
            new MigrationRunner(database, TimeProvider.System).Run();
            failure = null;
            return database;
        }
        catch (Exception exception) when (exception is SqliteException or NotSupportedException
            or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LibraryUnavailableLog(logger, exception);
            var reason = exception is SqliteException sqlite
                ? new Failure(FailureCode.LibraryDatabaseError) { Detail = $"SQLite {sqlite.SqliteErrorCode}/{sqlite.SqliteExtendedErrorCode}" }
                : FailureTexts.FailureOf(exception);
            failure = Localized.Format(Strings.Startup_CouldNotOpenTheLibrary, FailureTexts.Of(reason), paths.Logs);
            return null;
        }
    }

    private static void StartInBackground(IServiceProvider provider, ShellViewModel shell, ILogger logger, CancellationToken shutdown)
    {
        shell.Start();
        provider.GetService<RemountOnClose>()?.Start();
        Observe(StartShellAsync(provider, shell, shutdown), logger, "instalación elegida, recuperación y estado del juego");
        if (shell.Isolation is not { } isolation)
        {
            return;
        }

        Observe(RecoverThenCheckAsync(provider, isolation, logger, shutdown), logger, "recuperación de trabajos y autotest de aislamiento");
    }

    private static async Task StartShellAsync(IServiceProvider provider, ShellViewModel shell, CancellationToken shutdown)
    {
        await TakeSetupConsentAsync(provider, shutdown);
        await shell.StartAsync(shutdown);
    }

    internal static async Task TakeSetupConsentAsync(IServiceProvider provider, CancellationToken shutdown)
    {
        var folder = Path.GetDirectoryName(provider.GetRequiredService<AppPaths>().Bootstrap)!;
        if (provider.GetService<DecideRealInstallationWrites>() is { } decide && SetupConsentFile.AllowsWrites(folder))
        {
            await decide.ExecuteAsync(granted: true, shutdown);
            SetupConsentFile.Delete(folder);
        }
    }

    internal static async Task RecoverThenCheckAsync(IServiceProvider provider, IsolationState isolation, ILogger logger, CancellationToken shutdown)
    {
        var ready = provider.GetRequiredService<ApplyWhenReady>();
        try
        {
            await Task.Run(provider.GetRequiredService<WorkerSupervisor>().SweepJobs, shutdown);
            await CollectGarbageAsync(provider, logger, shutdown);
            await provider.GetRequiredService<OperationQueue>().StartAsync(shutdown);
            provider.GetService<RemountOnClose>()?.CheckNow();
        }
        catch (Exception)
        {
            ready.StartFailed();
            throw;
        }

        ready.Start();
        provider.GetRequiredService<AutoexecState>().Start();
        provider.GetRequiredService<ConVarsState>().Start();
        await isolation.CheckCommand.ExecuteAsync(null);
        provider.GetRequiredService<OperationQueue>().IsolationChecked();
        provider.GetRequiredService<OverlapState>().Start(shutdown);
    }

    private static async Task CollectGarbageAsync(IServiceProvider provider, ILogger logger, CancellationToken shutdown)
    {
        try
        {
            var collect = provider.GetRequiredService<CollectGarbage>();
            var report = await Task.Run(() => collect.ExecuteAsync(shutdown), shutdown);
            CollectedLog(logger, report.Deleted.Count, report.MissingContent.Count);
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            BackgroundFailedLog(logger, exception, "recolector del almacén");
        }
    }

    private static async void Observe(Task task, ILogger logger, string what)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            BackgroundFailedLog(logger, exception, what);
        }
    }

    private static void CheckForAppUpdate(ShellViewModel shell, ILogger logger, CancellationToken shutdown)
    {
        if (shell.AppUpdate is { } updates)
        {
            Observe(updates.CheckAsync(shutdown), logger, "comprobar si hay una versión nueva de FrogLock");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Ya hay una instancia con esta raíz de datos; argumentos reenviados: {Forwarded}")]
    private static partial void SecondInstanceLog(ILogger logger, bool forwarded);

    [LoggerMessage(Level = LogLevel.Warning, Message = "--catalog-fixtures {Folder} no tiene mod-index.json: se ignora")]
    private static partial void CatalogFixturesIgnoredLog(ILogger logger, string folder);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo abrir library.db")]
    private static partial void LibraryUnavailableLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recolector del almacén: {Deleted} artefactos borrados, {Missing} filas sin contenido")]
    private static partial void CollectedLog(ILogger logger, int deleted, int missing);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló en segundo plano: {What}")]
    private static partial void BackgroundFailedLog(ILogger logger, Exception exception, string what);
}
