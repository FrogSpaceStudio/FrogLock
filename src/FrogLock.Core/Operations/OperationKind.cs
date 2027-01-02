namespace FrogLock.Core.Operations;

public sealed class OperationKind
{
    private readonly string _lane;

    private OperationKind(string name, string lane, bool perInstallation, bool isIdempotent, int concurrency = 1)
    {
        Name = name;
        _lane = lane;
        IsPerInstallation = perInstallation;
        IsIdempotent = isIdempotent;
        Concurrency = concurrency;
    }

    public static OperationKind Import { get; } = new("import", "inspection", perInstallation: false, isIdempotent: true);

    public static OperationKind Migration { get; } = new("migration", "inspection", perInstallation: false, isIdempotent: true);

    public static OperationKind Deployment { get; } = new("deployment", "deployment", perInstallation: true, isIdempotent: false);

    public static OperationKind Download { get; } = new("download", "downloads", perInstallation: false, isIdempotent: true, concurrency: 4);

    public static OperationKind MoveOut { get; } = new("move-out", "deployment", perInstallation: true, isIdempotent: false);

    public static OperationKind RemoveOriginals { get; } = new("remove-originals", "deployment", perInstallation: true, isIdempotent: false);

    public static OperationKind RecycleMods { get; } = new("recycle-mods", "deployment", perInstallation: true, isIdempotent: false);

    public static OperationKind Launch { get; } = new("launch", "deployment", perInstallation: true, isIdempotent: false);

    public static OperationKind Remount { get; } = new("remount", "deployment", perInstallation: true, isIdempotent: false);

    public static OperationKind Autoexec { get; } = new("autoexec", "deployment", perInstallation: true, isIdempotent: true);

    public static OperationKind ConVars { get; } = new("convars", "deployment", perInstallation: true, isIdempotent: true);

    public static OperationKind FreeSpace { get; } = new("free-space", "inspection", perInstallation: false, isIdempotent: true);

    private static readonly OperationKind[] _all = [Import, Migration, Deployment, Download, MoveOut, RemoveOriginals, Launch, Remount, Autoexec, ConVars, FreeSpace, RecycleMods];

    public string Name { get; }

    public bool IsPerInstallation { get; }

    public bool IsIdempotent { get; }

    public bool WritesGame => _lane == "deployment";

    public bool OpensThirdPartyBytes => _lane is "inspection" or "downloads";

    public int Concurrency { get; }

    public static OperationKind Parse(string name) =>
        Array.Find(_all, kind => kind.Name == name) ?? throw new FormatException($"«{name}» no es una clase de operación conocida.");

    internal string LaneOf(string? installationId) => IsPerInstallation ? $"{_lane}:{installationId}" : _lane;

    public override string ToString() => Name;
}
