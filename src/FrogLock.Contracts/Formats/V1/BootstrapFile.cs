namespace FrogLock.Contracts.Formats.V1;

public sealed record BootstrapFile
{
    public const string CurrentSchema = "froglock-bootstrap/1.0";

    public required string Schema { get; init; }

    public required IReadOnlyList<string> Requires { get; init; }

    public required IReadOnlyDictionary<string, string> Settings { get; init; }
}
