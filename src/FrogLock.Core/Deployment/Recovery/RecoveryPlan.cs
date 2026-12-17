using FrogLock.Core.Deployment.GameInfo;

namespace FrogLock.Core.Deployment.Recovery;

internal sealed class RecoveryPlan
{
    private RecoveryPlan(Guid operation, OperationBegun begun, StepsRegistered registered)
    {
        Operation = operation;
        Begun = begun;
        Registered = registered;
    }

    public Guid Operation { get; }

    public OperationBegun Begun { get; }

    public StepsRegistered Registered { get; }

    public InterruptedOperation View { get; private set; } = null!;

    public GameInfoAction? UndoGameInfo { get; private set; }

    public IReadOnlyList<FileStep> UndoMoves { get; private set; } = [];

    public IReadOnlyList<FileStep> CompleteMoves { get; private set; } = [];

    public GameInfoAction? CompleteGameInfo { get; private set; }

    public ManagedManifest CompleteManifest { get; private set; } = null!;

    public IReadOnlyList<string> Missing { get; private set; } = [];

    public IReadOnlyDictionary<StepPath, FileIdentity> Unexpected { get; private set; } = new Dictionary<StepPath, FileIdentity>();

    public static RecoveryPlan Assess(Guid operation, IReadOnlyList<JournalEvent> events, IManagedTree tree, string build)
    {
        var plan = new RecoveryPlan(operation, (OperationBegun)events[0], events.OfType<StepsRegistered>().Single());
        new Observation(plan, tree, build).Run(events);
        return plan;
    }

    public static RecoveryDirection? ChosenIn(IReadOnlyList<JournalEvent> events)
    {
        RecoveryDirection? chosen = null;
        foreach (var journalEvent in events)
        {
            chosen = journalEvent switch
            {
                RecoveryStarted started => started.Direction,
                OperationStopped { Reason: StopReason.CancelRequested } => RecoveryDirection.RollBack,
                _ => chosen,
            };
        }

        return chosen;
    }

    private enum RouteState
    {
        Located,
        Missing,
        ChangedOutside,
        SetAsideByUser,
    }

    private sealed class Route(FileIdentity identity)
    {
        public FileIdentity Identity { get; } = identity;

        public List<StepPath> Locations { get; } = [];

        public List<(int Index, FileStep Step)> Moves { get; } = [];

        public string? Sha256 => Moves.Select(move => move.Step.Sha256).FirstOrDefault(sha => sha is not null);

        public RouteState State { get; set; }

        public int Position { get; set; }

        public StepPath? ChangedAt { get; set; }

        public StepPath Start => Locations[0];

        public StepPath End => Locations[^1];

        public StepPath? Here => State == RouteState.Located ? Locations[Position] : null;

        public bool IsSameFile(FileIdentity other) => other.Volume == Identity.Volume && other.FileId == Identity.FileId;
    }

    private sealed class Problems
    {
        private readonly List<RecoveryProblem> _list = [];
        private readonly HashSet<StepPath> _locations = [];

        public IReadOnlyList<RecoveryProblem> List => _list;

        public void Add(RecoveryProblem problem)
        {
            if (problem is UnexpectedFile unexpected ? _locations.Add(unexpected.Location) : !_list.Contains(problem))
            {
                _list.Add(problem);
            }
        }
    }

    private sealed class Observation(RecoveryPlan plan, IManagedTree tree, string build)
    {
        private readonly Dictionary<StepPath, FileIdentity?> _seen = [];
        private readonly List<Route> _routes = [];
        private readonly Dictionary<StepPath, Route?> _occupant = [];
        private readonly Dictionary<StepPath, FileIdentity> _unexpected = [];
        private readonly Problems _undo = new();
        private readonly Problems _complete = new();

        private Guid Operation => plan.Operation;

        public void Run(IReadOnlyList<JournalEvent> events)
        {
            BuildRoutes();
            var reconciled = tree.List(Operation, PathArea.Recovered)
                .Where(file => Reconcile.OriginOf(file.Path) is not null)
                .Select(file => (file.Identity.Volume, file.Identity.FileId))
                .ToHashSet();
            Locate(reconciled);
            Occupy();

            plan.UndoMoves = Simulate(forward: false, _undo);
            plan.CompleteMoves = Simulate(forward: true, _complete);
            plan.CompleteManifest = CheckFinalTree(reconciled);
            if (build != plan.Begun.Build)
            {
                _complete.Add(new BuildChanged(plan.Begun.Build, build));
            }

            AssessGameInfo();
            plan.Missing = [.. _routes.Where(route => route.State == RouteState.Missing && route.Start.Area == PathArea.Game).Select(route => route.Start.Path)];
            plan.Unexpected = _unexpected;
            plan.View = new InterruptedOperation(
                Operation,
                events.OfType<OperationStopped>().LastOrDefault()?.Reason,
                ChosenIn(events),
                new RecoveryChoice(_undo.List),
                new RecoveryChoice(_complete.List),
                [.. _routes.Select(View)],
                RecoveredFolder(Operation));
        }

        private void BuildRoutes()
        {
            var byIdentity = new Dictionary<FileIdentity, Route>();
            var steps = plan.Registered.Steps;
            for (var index = 0; index < steps.Count; index++)
            {
                if (steps[index] is not { Kind: not StepKind.Prepare, Identity: { } identity } step)
                {
                    continue;
                }

                if (!byIdentity.TryGetValue(identity, out var route))
                {
                    byIdentity[identity] = route = new Route(identity);
                    route.Locations.Add(step.From);
                    _routes.Add(route);
                }

                route.Moves.Add((index, step));
                route.Locations.Add(step.To);
            }
        }

        private void Locate(HashSet<(ulong Volume, ulong FileId)> reconciled)
        {
            foreach (var route in _routes)
            {
                var found = Enumerable.Range(0, route.Locations.Count).Where(index => At(route.Locations[index]) == route.Identity).ToList();
                if (found.Count == 1)
                {
                    route.State = RouteState.Located;
                    route.Position = found[0];
                    continue;
                }

                if (found.Count > 1)
                {
                    route.State = RouteState.ChangedOutside;
                    route.ChangedAt = route.Locations[found[1]];
                    continue;
                }

                if (reconciled.Contains((route.Identity.Volume, route.Identity.FileId)))
                {
                    route.State = RouteState.SetAsideByUser;
                    continue;
                }

                var changed = route.Locations.Where(location => At(location) is { } there && route.IsSameFile(there)).ToList();
                route.State = changed.Count > 0 ? RouteState.ChangedOutside : RouteState.Missing;
                route.ChangedAt = changed.Count > 0 ? changed[0] : null;
            }

            foreach (var route in _routes.Where(route => route.State == RouteState.ChangedOutside))
            {
                var problem = new UnexpectedFile(route.ChangedAt!.Value, ChangedOutside: true);
                _undo.Add(problem);
                _complete.Add(problem);
            }

            foreach (var route in _routes.Where(route => route.State == RouteState.Missing && route.End.Area == PathArea.Game))
            {
                _complete.Add(new FileMissing(route.End.Path));
            }
        }

        private void Occupy()
        {
            foreach (var location in _routes.SelectMany(route => route.Locations).Distinct())
            {
                if (At(location) is not { } identity)
                {
                    continue;
                }

                var owner = _routes.FirstOrDefault(route => route.Here == location);
                _occupant[location] = owner;
                if (owner is null)
                {
                    _unexpected[location] = identity;
                }
            }
        }

        private List<FileStep> Simulate(bool forward, Problems problems)
        {
            var occupant = new Dictionary<StepPath, Route?>(_occupant);
            var pending = _routes.Where(route => route.State == RouteState.Located)
                .SelectMany(route => Enumerable.Range(0, route.Moves.Count)
                    .Where(k => forward ? k >= route.Position : k < route.Position)
                    .Select(k => (route.Moves[k].Index, Route: route, K: k)));
            pending = forward ? pending.OrderBy(move => move.Index) : pending.OrderByDescending(move => move.Index);

            var moves = new List<FileStep>();
            var stuck = new HashSet<Route>();
            foreach (var (_, route, k) in pending)
            {
                if (stuck.Contains(route))
                {
                    continue;
                }

                var (from, to) = forward ? (route.Locations[k], route.Locations[k + 1]) : (route.Locations[k + 1], route.Locations[k]);
                if (occupant.TryGetValue(to, out var there))
                {
                    if (there is null || !stuck.Contains(there))
                    {
                        problems.Add(new UnexpectedFile(to, there is null && _unexpected.TryGetValue(to, out var identity) && _routes.Any(r => r.IsSameFile(identity))));
                    }

                    stuck.Add(route);
                    continue;
                }

                occupant.Remove(from);
                occupant[to] = route;
                moves.Add(new FileStep(route.Moves[k].Step.Kind, from, to, route.Sha256, route.Identity.Size, route.Identity));
            }

            return moves;
        }

        private ManagedManifest CheckFinalTree(HashSet<(ulong Volume, ulong FileId)> reconciled)
        {
            var predicted = tree.List(Operation, PathArea.Game).ToDictionary(file => file.Path, file => file.Identity, StringComparer.Ordinal);
            var located = _routes.Where(route => route.State == RouteState.Located).ToList();
            foreach (var route in located.Where(route => route.Here!.Value.Area == PathArea.Game))
            {
                predicted.Remove(route.Here!.Value.Path);
            }

            foreach (var route in located.Where(route => route.End.Area == PathArea.Game))
            {
                predicted.TryAdd(route.End.Path, route.Identity);
            }

            var target = plan.Registered.Manifest.Files.Where(entry => !reconciled.Contains((entry.Identity.Volume, entry.Identity.FileId))).ToList();
            foreach (var entry in target)
            {
                if (!predicted.TryGetValue(entry.Path, out var identity))
                {
                    _complete.Add(new FileMissing(entry.Path));
                }
                else if (identity != entry.Identity)
                {
                    Unexpected(new StepPath(PathArea.Game, entry.Path), identity, identity.Volume == entry.Identity.Volume && identity.FileId == entry.Identity.FileId);
                }
            }

            var listed = target.Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
            foreach (var (path, identity) in predicted.Where(file => !listed.Contains(file.Key)).OrderBy(file => file.Key, StringComparer.Ordinal))
            {
                Unexpected(new StepPath(PathArea.Game, path), identity, changedOutside: false);
            }

            return new ManagedManifest(plan.Registered.Manifest.OperationId, target);
        }

        private void Unexpected(StepPath location, FileIdentity identity, bool changedOutside)
        {
            _unexpected.TryAdd(location, identity);
            _complete.Add(new UnexpectedFile(location, changedOutside));
        }

        private void AssessGameInfo()
        {
            if (plan.Registered.GameInfo is not { } change)
            {
                return;
            }

            var current = tree.Read(Operation, GameInfoFiles.Current);
            var currentSha = current is null ? null : CanonicalHash.Of(current);
            var staged = ShaAt(GameInfoFiles.Staged);
            var displaced = ShaAt(GameInfoFiles.Displaced);
            var setAside = ShaAt(GameInfoFiles.SetAside);

            if (currentSha == change.ExpectedSha256)
            {
                if (displaced is not null && displaced != change.ExpectedSha256)
                {
                    _complete.Add(new GameInfoProblem(GameInfoIssue.ChangedOutside));
                }
                else if (staged == change.Sha256 && displaced is null)
                {
                    plan.CompleteGameInfo = new GameInfoAction(GameInfoFiles.Staged, null, change.ExpectedSha256, null);
                }
                else
                {
                    _complete.Add(new GameInfoProblem(GameInfoIssue.StagedMissing));
                }

                return;
            }

            if (currentSha is null)
            {
                if (displaced is not null)
                {
                    plan.UndoGameInfo = new GameInfoAction(GameInfoFiles.Displaced, null, null, null);
                }
                else if (tree.ReadGameInfoCopy(change.ExpectedSha256) is { } copy)
                {
                    plan.UndoGameInfo = new GameInfoAction(GameInfoFiles.Restored, copy, null, null);
                }
                else
                {
                    _undo.Add(new GameInfoProblem(GameInfoIssue.CopyMissing));
                }

                if (staged == change.Sha256)
                {
                    plan.CompleteGameInfo = new GameInfoAction(GameInfoFiles.Staged, null, null, null);
                }
                else
                {
                    _complete.Add(new GameInfoProblem(GameInfoIssue.StagedMissing));
                }

                return;
            }

            var replacedAnother = setAside is not null || (displaced is not null && displaced != change.ExpectedSha256);
            if (replacedAnother)
            {
                _complete.Add(new GameInfoProblem(GameInfoIssue.ReplacedAnotherVersion));
            }
            else if (currentSha != change.Sha256)
            {
                _complete.Add(new GameInfoProblem(GameInfoIssue.ChangedOutside));
            }

            if (currentSha == change.Sha256 && build == plan.Begun.Build)
            {
                if (displaced is not null)
                {
                    plan.UndoGameInfo = new GameInfoAction(GameInfoFiles.Displaced, null, currentSha, null);
                }
                else if (setAside is not null)
                {
                    plan.UndoGameInfo = new GameInfoAction(GameInfoFiles.SetAside, null, currentSha, null);
                }
                else if (tree.ReadGameInfoCopy(change.ExpectedSha256) is { } copy)
                {
                    plan.UndoGameInfo = new GameInfoAction(GameInfoFiles.Restored, copy, currentSha, null);
                }
                else
                {
                    _undo.Add(new GameInfoProblem(GameInfoIssue.CopyMissing));
                }

                return;
            }

            if (!GameInfoDocument.TryParse(current!, out var document, out _))
            {
                _undo.Add(new GameInfoProblem(GameInfoIssue.Unreadable));
            }
            else if (tree.ReadGameInfoCopy(change.ExpectedSha256) is not { } copy
                || !GameInfoDocument.TryParse(copy, out var before, out _) || !GameInfoPatcher.TryReadBlock(before, out var folders))
            {
                _undo.Add(new GameInfoProblem(GameInfoIssue.CopyMissing));
            }
            else if (!GameInfoPatcher.Shipped.TryApply(document, folders, out var patch, out _))
            {
                _undo.Add(new GameInfoProblem(GameInfoIssue.Unreadable));
            }
            else if (patch.Changed)
            {
                plan.UndoGameInfo = new GameInfoAction(GameInfoFiles.Restored, patch.Bytes, currentSha, currentSha == change.Sha256 ? null : current);
            }
        }

        private string? ShaAt(StepPath path) => tree.IdentityOf(Operation, path) is null ? null : tree.Sha256Of(Operation, path);

        private FileIdentity? At(StepPath location)
        {
            if (!_seen.TryGetValue(location, out var identity))
            {
                _seen[location] = identity = tree.IdentityOf(Operation, location);
            }

            return identity;
        }

        private static RecoveryFile View(Route route)
        {
            var position = route.State switch
            {
                RouteState.Missing => FilePosition.Missing,
                RouteState.ChangedOutside => FilePosition.ChangedOutside,
                RouteState.SetAsideByUser => FilePosition.SetAside,
                _ when route.Position == 0 => FilePosition.NotMoved,
                _ when route.Position == route.Locations.Count - 1 => FilePosition.Moved,
                _ => FilePosition.Halfway,
            };
            return new RecoveryFile(
                route.Moves[0].Step.Kind,
                route.Start.Area == PathArea.Game ? route.Start.Path : null,
                route.End.Area == PathArea.Game ? route.End.Path : null,
                position,
                route.Here ?? route.ChangedAt);
        }
    }

    public static string RecoveredFolder(Guid operation) => $"froglock_state/recovered/{operation:D}";
}

internal sealed record GameInfoAction(StepPath Source, byte[]? Stage, string? CurrentSha256, byte[]? KeepCopy);
