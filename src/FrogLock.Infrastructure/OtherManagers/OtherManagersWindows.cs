using System.Runtime.Versioning;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Migration;
using FrogLock.Infrastructure.Inspection;

namespace FrogLock.Infrastructure.OtherManagers;

[SupportedOSPlatform("windows")]
internal sealed class OtherManagersWindows(WorkerSupervisor supervisor, string roaming, string local) : IOtherManagers
{
    private const string DmmManifest = ".dmm.json";

    public static OtherManagersWindows OfThisUser(WorkerSupervisor supervisor) => new(supervisor,
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify));

    public IReadOnlyList<ModManager> Present(string gameRoot) => [.. Enum.GetValues<ModManager>().Where(manager => InputsOf(manager, gameRoot).Count > 0)];

    public async Task<ManagerLibrary> ReadAsync(ModManager manager, string gameRoot, CancellationToken cancellationToken)
    {
        ManagerReport report;
        try
        {
            report = await supervisor.ReadManagerAsync(FormatOf(manager), gameRoot, InputsOf(manager, gameRoot), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ManagerNotReadException(manager);
        }

        return report.Verdict != ManagerVerdict.Completed ? throw new ManagerNotReadException(manager)
            : new ManagerLibrary(manager, [.. report.Mods.Select(Mod)], [.. report.Profiles.Select(profile => new ClaimedProfile(profile.Name, profile.Active, profile.Mods))]);
    }

    private List<(string Role, string File)> InputsOf(ModManager manager, string gameRoot)
    {
        IEnumerable<(string Role, string File)> inputs = manager switch
        {
            ModManager.DeadlockModManager =>
            [
                (ManagerRoles.State, Path.Join(roaming, "dev.stormix.deadlock-mod-manager", "state.json")),
                .. ManifestsIn(Path.Join(gameRoot, "game", "citadel", "addons")),
            ],
            ModManager.Grimoire =>
            [
                (ManagerRoles.State, Path.Join(roaming, "grimoire", "mod-metadata.json")),
                (ManagerRoles.Profiles, Path.Join(roaming, "grimoire", "profiles.json")),
            ],
            ModManager.Hideout => [(ManagerRoles.State, Path.Join(local, "gg.hideouthq.Hideout", "library.json"))],
            _ => [],
        };
        return [.. inputs.Where(input => Path.IsPathFullyQualified(input.File) && File.Exists(input.File)).Take(ManagerLimits.MaxInputs)];
    }

    private static IEnumerable<(string Role, string File)> ManifestsIn(string addons)
    {
        yield return (ManagerRoles.ManifestPrefix + "addons", Path.Join(addons, DmmManifest));
        if (!Directory.Exists(addons))
        {
            yield break;
        }

        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive };
        foreach (var folder in Directory.EnumerateDirectories(addons, "profile_*", options).Order(StringComparer.OrdinalIgnoreCase))
        {
            yield return ($"{ManagerRoles.ManifestPrefix}addons/{Path.GetFileName(folder)}", Path.Join(folder, DmmManifest));
        }
    }

    private static ManagerFormat FormatOf(ModManager manager) => manager switch
    {
        ModManager.DeadlockModManager => ManagerFormat.DeadlockModManager,
        ModManager.Grimoire => ManagerFormat.Grimoire,
        ModManager.Hideout => ManagerFormat.Hideout,
        _ => throw new ArgumentOutOfRangeException(nameof(manager), manager, "Gestor sin lector."),
    };

    private static ClaimedMod Mod(ManagerMod mod)
    {
        var item = mod is { Section: { } section, SubmissionId: { } id }
            ? new ProviderItemId(CatalogProvider.GameBanana, section == ManagerSection.Sound ? CatalogSection.Sound : CatalogSection.Mod, id) : null;
        return new ClaimedMod(mod.Key, mod.Name, item, item is not null && mod.FileId is { } file ? new ProviderFileId(CatalogProvider.GameBanana, file) : null,
            [.. mod.Files.Select(vpk => new ClaimedFile(vpk.Paths, Sha256.TryParse(vpk.Sha256, out var sha) ? sha : null, vpk.Bytes))]);
    }}
