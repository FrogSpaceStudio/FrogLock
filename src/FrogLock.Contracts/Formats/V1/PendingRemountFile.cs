namespace FrogLock.Contracts.Formats.V1;

public sealed record PendingRemountFile
{
    public const string CurrentSchema = "froglock-pending-remount/1.0";

    public const string WithoutManagedAddons = "withoutManagedAddons";

    public required string Schema { get; init; }

    public required IReadOnlyList<string> Requires { get; init; }

    public required string PlanHash { get; init; }

    public required string Reason { get; init; }

    public required string RetiredBy { get; init; }

    public required DateTimeOffset RetiredAt { get; init; }
}
