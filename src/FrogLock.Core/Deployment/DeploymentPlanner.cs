using FrogLock.Core.Deployment.Drift;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Deployment.GameInfo;

namespace FrogLock.Core.Deployment;

public sealed class DeploymentPlanner(GameInfoPatcher patcher, Func<bool>? loadsAlone = null)
{
    private const string Version = "froglock-plan/2";

    private const string MountsVersion = "froglock-mounts/1";

    private const string MoveOutVersion = "froglock-move-out/1";

    private const string RenumberFolder = "renumber/";

    private bool LoadsAlone => loadsAlone?.Invoke() == true;

    public DeploymentPlan Plan(DesiredState desired, BaseState observed)
    {
        ArgumentNullException.ThrowIfNull(desired);
        var planHash = PlanHash(desired, observed);
        List<PlanBlocker> overflow = [.. Enum.GetValues<Layer>()
            .Where(layer => desired.SetsOf(layer).Count > SlotAllocator.CapacityOf(layer))
            .Select(layer => new CapacityExceeded(layer, desired.SetsOf(layer).Count))];
        if (overflow.Count > 0)
        {
            return new DeploymentPlan(planHash, [], null, overflow, false, [], 0);
        }

        var manifest = (observed.Manifest?.Files ?? []).OrderBy(entry => entry.Path, StringComparer.Ordinal).ToList();
        var blockers = ForeignBlockers(observed);

        var onDisk = observed.Files.ToDictionary(file => file.Path, StringComparer.Ordinal);
        var published = new SortedDictionary<int, List<Published>>();
        var unslotted = new List<Published>();
        foreach (var entry in manifest)
        {
            var file = onDisk.GetValueOrDefault(entry.Path);
            if (Slot.TryParse(entry.Path, out var slot, out var part))
            {
                if (!published.TryGetValue(slot.Order, out var files))
                {
                    published[slot.Order] = files = [];
                }

                files.Add(new Published(part, entry, file));
            }
            else
            {
                unslotted.Add(new Published(default, entry, file));
            }
        }

        var targets = Enum.GetValues<Layer>()
            .SelectMany(layer => desired.SetsOf(layer).Select((set, position) => new Target(SlotAllocator.SlotOf(layer, position), set)))
            .ToList();
        var intact = published.Where(slot => slot.Value.All(file => file.Intact))
            .ToDictionary(slot => slot.Key, slot => KeyOf(slot.Value.Select(file => (file.Part, file.Entry.Sha256))));
        var kept = targets.Where(target => intact.TryGetValue(target.Slot.Order, out var key) && key == target.Key)
            .Select(target => target.Slot.Order).ToHashSet();
        var spare = intact.Where(slot => !kept.Contains(slot.Key)).OrderBy(slot => slot.Key)
            .GroupBy(slot => slot.Value, slot => slot.Key)
            .ToDictionary(group => group.Key, group => new Queue<int>(group));

        var moves = new List<(int From, Target To)>();
        var adds = new List<Target>();
        foreach (var target in targets.Where(target => !kept.Contains(target.Slot.Order)))
        {
            if (spare.TryGetValue(target.Key, out var sources) && sources.Count > 0)
            {
                moves.Add((sources.Dequeue(), target));
            }
            else
            {
                adds.Add(target);
            }
        }

        blockers.AddRange(moves.Select(move => move.To).Concat(adds).OrderBy(target => target.Slot.Order)
            .Where(target => !target.Set.Approved).Select(target => new ApprovalRequired(target.Set.SetId)));
        blockers.AddRange(adds.SelectMany(target => Ordered(target.Set.Files)
            .Where(file => !file.InStore).Select(file => new MissingFromStore(target.Set.SetId, file.Sha256))));

        var moved = moves.Select(move => move.From).ToHashSet();
        var leaving = published.Where(slot => !kept.Contains(slot.Key) && !moved.Contains(slot.Key))
            .SelectMany(slot => slot.Value).Concat(unslotted);
        var steps = new List<FileStep>();
        foreach (var target in adds)
        {
            foreach (var file in Ordered(target.Set.Files))
            {
                var path = target.Slot.PathOf(file.Part);
                steps.Add(new FileStep(StepKind.Prepare, new(PathArea.Store, file.Sha256), new(PathArea.Staging, path), file.Sha256, file.Size, null));
            }
        }

        foreach (var file in leaving)
        {
            if (file.Observed?.Identity is { } identity)
            {
                var path = file.Entry.Path;
                steps.Add(file.Intact
                    ? new FileStep(StepKind.Retire, Game(path), new(PathArea.Trash, path), file.Entry.Sha256, identity.Size, identity)
                    : new FileStep(StepKind.SetAside, Game(path), new(PathArea.Recovered, path), null, identity.Size, identity));
            }
        }

        foreach (var file in moves.OrderBy(move => move.From).SelectMany(move => published[move.From]))
        {
            steps.Add(new FileStep(StepKind.RenumberOut, Game(file.Entry.Path), new(PathArea.Staging, RenumberFolder + file.Entry.Path),
                file.Entry.Sha256, file.Entry.Identity.Size, file.Entry.Identity));
        }

        foreach (var (from, to) in moves)
        {
            foreach (var file in published[from])
            {
                steps.Add(new FileStep(StepKind.RenumberIn, new(PathArea.Staging, RenumberFolder + file.Entry.Path), Game(to.Slot.PathOf(file.Part)),
                    file.Entry.Sha256, file.Entry.Identity.Size, file.Entry.Identity));
            }
        }

        foreach (var target in adds)
        {
            foreach (var file in Ordered(target.Set.Files))
            {
                var path = target.Slot.PathOf(file.Part);
                steps.Add(new FileStep(StepKind.Place, new(PathArea.Staging, path), Game(path), file.Sha256, file.Size, null));
            }
        }

        return Finish(planHash, observed, steps, targets.Select(target => target.Slot.FolderName).Distinct().ToList(), blockers);
    }

    public DeploymentPlan PlanMounts(BaseState observed, bool mounted)
    {
        ArgumentNullException.ThrowIfNull(observed);
        var planHash = PlanHash(MountsVersion, observed, hash => AddLoadsAlone(hash.Add(mounted)));
        var blockers = ForeignBlockers(observed);
        blockers.AddRange(DetectDrift.Of(observed).Select(file => new UnresolvedDrift(file.Path, file.Drift)));
        return Finish(planHash, observed, [], mounted ? FoldersOf(observed.Manifest) : [], blockers);
    }

    public DeploymentPlan PlanRemount(BaseState observed, DeploymentPlan unmount, Guid operation)
    {
        ArgumentNullException.ThrowIfNull(observed);
        ArgumentNullException.ThrowIfNull(unmount);
        if (unmount.Steps.Count > 0 || !unmount.CanApply)
        {
            throw new ArgumentException("Solo se repone lo que retira un plan de montajes aplicable, que no mueve archivos.", nameof(unmount));
        }

        var after = observed with
        {
            Manifest = new ManagedManifest(operation.ToString(), observed.Manifest?.Files ?? []),
            GameInfo = unmount.GameInfo?.Bytes ?? observed.GameInfo,
        };
        return PlanMounts(after, mounted: true);
    }

    public static DeploymentPlan PlanMoveOut(BaseState observed)
    {
        ArgumentNullException.ThrowIfNull(observed);
        var planHash = PlanHash(MoveOutVersion, observed, _ => { });
        var changed = DetectDrift.Of(observed).Where(file => file.Drift == FileDrift.ChangedOutside).Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var steps = ScanForeignContent.Execute(observed).Concat(observed.Files.Where(file => changed.Contains(file.Path)))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => new FileStep(StepKind.SetAside, Game(file.Path), new(PathArea.Recovered, file.Path), null, file.Identity.Size, file.Identity))
            .ToList();
        List<PlanBlocker> blockers = GameInfoDocument.TryParse(observed.GameInfo, out _, out var rejection) ? [] : [new GameInfoRejected(rejection)];
        return new DeploymentPlan(planHash, steps, null, blockers, false, [], 0);
    }

    internal static List<string> FoldersOf(ManagedManifest? manifest) =>
        [.. (manifest?.Files ?? []).Select(entry => Slot.TryParse(entry.Path, out var slot, out _) ? slot : (Slot?)null)
            .OfType<Slot>().OrderBy(slot => slot.Order).Select(slot => slot.FolderName).Distinct()];

    private static List<PlanBlocker> ForeignBlockers(BaseState observed) =>
        [.. ScanForeignContent.Execute(observed).Select(file => new ForeignFile(file.Path))];

    private DeploymentPlan Finish(string planHash, BaseState observed, List<FileStep> steps, List<string> folders, List<PlanBlocker> blockers)
    {
        GameInfoStep? gameInfo = null;
        GameInfoPatch? patch = null;
        if (!GameInfoDocument.TryParse(observed.GameInfo, out var document, out var rejection)
            || !patcher.TryApply(document, folders, LoadsAlone, out patch, out rejection))
        {
            blockers.Add(new GameInfoRejected(rejection));
        }
        else if (patch.Changed)
        {
            gameInfo = new GameInfoStep(CanonicalHash.Of(observed.GameInfo.Span), patch.Bytes, CanonicalHash.Of(patch.Bytes));
        }

        return new DeploymentPlan(
            planHash,
            steps,
            gameInfo,
            blockers.Distinct().ToList(),
            patch?.UnverifiedShape ?? false,
            patch?.EntriesBeforeBlock ?? [],
            steps.Where(step => step.Kind == StepKind.Prepare).Sum(step => step.Size) + (gameInfo?.Bytes.Length ?? 0))
        {
            EntriesAfterBlock = patch?.EntriesAfterBlock ?? [],
            Unmounted = patch?.Unmounted ?? [],
        };
    }

    private static StepPath Game(string path) => new(PathArea.Game, path);

    private static IOrderedEnumerable<DesiredFile> Ordered(IEnumerable<DesiredFile> files) => files.OrderBy(file => file.Part.Order);

    private static string KeyOf(IEnumerable<(VpkPart Part, string Sha256)> files) =>
        string.Join('|', files.OrderBy(file => file.Part.Order).Select(file => file.Part.Suffix + ":" + file.Sha256));

    private string PlanHash(DesiredState desired, BaseState observed) => PlanHash(Version, observed, hash =>
    {
        AddLoadsAlone(hash);
        foreach (var layer in Enum.GetValues<Layer>())
        {
            var sets = desired.SetsOf(layer);
            hash.Add((int)layer).Add(sets.Count);
            foreach (var set in sets)
            {
                hash.Add(set.SetId).Add(set.Approved).Add(set.Files.Count);
                foreach (var file in Ordered(set.Files))
                {
                    hash.Add(file.Part.Order).Add(file.Sha256).Add(file.Size).Add(file.InStore);
                }
            }
        }
    });

    private static string PlanHash(string version, BaseState observed, Action<CanonicalHash> intent)
    {
        using var hash = new CanonicalHash();
        intent(hash.Add(version));
        var manifest = observed.Manifest?.Files ?? [];
        hash.AddOptional(observed.Manifest?.OperationId).Add(manifest.Count);
        foreach (var entry in manifest.OrderBy(entry => entry.Path, StringComparer.Ordinal))
        {
            Add(hash.Add(entry.Path).Add(entry.Sha256), entry.Identity);
        }

        hash.Add(observed.Files.Count);
        foreach (var file in observed.Files.OrderBy(file => file.Path, StringComparer.Ordinal))
        {
            Add(hash.Add(file.Path), file.Identity);
            hash.Add(file.ContentChanged);
        }

        return hash.Add(CanonicalHash.Of(observed.GameInfo.Span)).Add(observed.Build).Finish();
    }

    private void AddLoadsAlone(CanonicalHash hash)
    {
        if (LoadsAlone)
        {
            hash.Add("alone");
        }
    }

    private static void Add(CanonicalHash hash, FileIdentity identity) =>
        hash.Add(unchecked((long)identity.Volume)).Add(unchecked((long)identity.FileId)).Add(identity.Size).Add(identity.LastWriteUtc.Ticks);

    private sealed record Target(Slot Slot, DesiredSet Set)
    {
        public string Key { get; } = KeyOf(Set.Files.Select(file => (file.Part, file.Sha256)));
    }

    private sealed record Published(VpkPart Part, ManifestEntry Entry, ObservedFile? Observed)
    {
        public bool Intact => Observed is { ContentChanged: false } file && file.Identity == Entry.Identity;
    }
}
