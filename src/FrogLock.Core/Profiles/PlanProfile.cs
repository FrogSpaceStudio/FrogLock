using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Library;

namespace FrogLock.Core.Profiles;

public sealed class PlanProfile(IProfileStore profiles, ILibraryStore library, CheckApproval approval, DeploymentPlanner planner)
{
    public ProfilePlan Execute(string installationId, BaseState observed, Profile? target = null)
    {
        var profile = target ?? profiles.Current() ?? throw new InvalidOperationException(
            "Sin instalación no hay perfil que aplicar. Elige la carpeta de Deadlock y vuelve a intentarlo.");
        var chosen = new ChosenLayers(profiles.GlobalLayer(), profiles.Draft(profile.Id));
        var entries = library.Entries();
        var global = ProfileRevision.Freeze(chosen.EntriesOf(Layer.Global), entries);
        var items = ProfileRevision.Freeze(chosen.EntriesOf(Layer.Profile), entries);
        var approved = approval.Execute(global.Concat(items).Select(item => item.Package));
        var desired = new DesiredState([.. global.Select(item => Desired(item, approved))], [.. items.Select(item => Desired(item, approved))]);
        return new ProfilePlan(profile.Id, installationId, items, desired, planner.Plan(desired, observed), observed) { Global = global };
    }

    private static DesiredSet Desired(RevisionItem item, IReadOnlySet<Sha256> approved) => new(
        item.Set.Id.ToString(),
        approved.Contains(item.Package),
        [.. item.Set.Members.Select(member => new DesiredFile(
            member.Chunk is { } chunk ? VpkPart.ChunkAt(chunk) : VpkPart.Directory, member.Sha256.Hex, member.Size, InStore: true))]);
}

public sealed record ProfilePlan(Guid ProfileId, string InstallationId, IReadOnlyList<RevisionItem> Items, DesiredState Desired, DeploymentPlan Plan, BaseState Base)
{
    public IReadOnlyList<RevisionItem> Global { get; init; } = [];

    public IReadOnlyList<RevisionItem> LoadOrder => [.. Global, .. Items];

    public string ContentHash => ProfileRevision.HashOf(Items);
}
