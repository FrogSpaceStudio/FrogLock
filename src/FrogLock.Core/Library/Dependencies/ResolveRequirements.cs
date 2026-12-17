using FrogLock.Core.Catalog;

namespace FrogLock.Core.Library.Dependencies;

public enum RequirementState
{
    Installed,

    Missing,

    Unknown,
}

public sealed record ModRequirement(DeclaredRequirement Declared, RequirementState State, Guid? EntryId);

public sealed class ResolveRequirements(ILibraryStore library)
{
    public IReadOnlyList<ModRequirement> Execute(IReadOnlyList<DeclaredRequirement> declared)
    {
        ArgumentNullException.ThrowIfNull(declared);
        return [.. declared.Select(requirement => requirement.Item is not { } item
            ? new ModRequirement(requirement, RequirementState.Unknown, null)
            : library.FindInstalled(item) is { } entry
                ? new ModRequirement(requirement, RequirementState.Installed, entry.Id)
                : new ModRequirement(requirement, RequirementState.Missing, null))];
    }
}
