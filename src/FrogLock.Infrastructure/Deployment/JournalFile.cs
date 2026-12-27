using System.Buffers.Binary;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FrogLock.Contracts.Formats.V1;
using FrogLock.Contracts.Json;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Installations;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal sealed class JournalFile : IDeploymentJournal
{
    public const string Folder = WritableGameRoot.StateFolder + "/journal";

    public const int KeptClosed = 20;

    internal const int FrameHeader = sizeof(uint) + sizeof(ulong) + SHA256.HashSizeInBytes;

    internal const int MaxPayload = 16 << 20;

    private const string Extension = ".journal";
    private const int MaxSchemaLine = 64;

    private const int MaxFileBytes = 256 << 20;

    private static readonly byte[] _schemaLine = Encoding.ASCII.GetBytes(JournalRecord.CurrentSchema + "\n");

    private readonly WritableGameRoot _root;

    public JournalFile(string managedRoot, RealInstallationWrites? realWrites = null) => _root = new WritableGameRoot(managedRoot, realWrites);

    public static string PathOf(Guid operation) => $"{Folder}/{operation:D}{Extension}";

    public IReadOnlyList<JournalEntry> Scan() => [.. Journals().Select(journal => new JournalEntry(journal.Operation, journal.Status))];

    public IJournalWriter Begin(OperationBegun begun)
    {
        ArgumentNullException.ThrowIfNull(begun);
        var journals = Journals();
        if (journals.Any(journal => journal.Status != JournalStatus.Closed))
        {
            throw new InvalidOperationException(
                "Hay un journal sin cerrar, o de una versión más nueva de FrogLock, en froglock_state/journal: no se escribe otro hasta recuperarlo.");
        }

        foreach (var old in journals.OrderByDescending(journal => journal.Path, StringComparer.Ordinal).Skip(KeptClosed))
        {
            _root.DeleteIfUnchanged(old.Path, old.Identity);
        }

        var path = PathOf(begun.OperationId);
        if (_root.IdentityOf(path) is not null)
        {
            throw new InvalidOperationException($"«{path}» ya existe.");
        }

        _root.Write(path, [.. _schemaLine, .. Frame(0, ToRecord(begun))]);
        return new Writer(_root.OpenAppend(path), nextSequence: 1);
    }

    public IReadOnlyList<JournalEvent> Read(Guid operation) =>
        _root.ReadAll(PathOf(operation), MaxFileBytes) is { } bytes ? Parse(bytes).Events : [];

    public IJournalWriter Reopen(Guid operation)
    {
        var path = PathOf(operation);
        var bytes = _root.ReadAll(path, MaxFileBytes) ?? throw new InvalidOperationException($"«{path}» no existe.");
        var (status, events, valid) = Parse(bytes);
        if (status != JournalStatus.Open || events.Count == 0)
        {
            throw new InvalidOperationException($"«{path}» no es un journal abierto que esta versión pueda continuar ({status}, {events.Count} registros).");
        }

        var stream = _root.OpenAppend(path);
        try
        {
            if (valid < stream.Length)
            {
                stream.SetLength(valid);
                stream.Flush(flushToDisk: true);
            }

            stream.Seek(0, SeekOrigin.End);
            return new Writer(stream, (ulong)events.Count);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    internal static (JournalStatus Status, List<JournalEvent> Events, int ValidLength) Parse(ReadOnlySpan<byte> bytes)
    {
        var events = new List<JournalEvent>();
        var newline = bytes[..Math.Min(bytes.Length, MaxSchemaLine)].IndexOf((byte)'\n');
        if (newline < 0)
        {
            return (JournalStatus.Open, events, 0);
        }

        var schema = Encoding.ASCII.GetString(bytes[..newline]);
        if (!FormatSchema.IsReadable(schema, JournalRecord.CurrentSchema, []))
        {
            return (FormatSchema.IsSameFormat(schema, JournalRecord.CurrentSchema) ? JournalStatus.NewerVersion : JournalStatus.Open, events, 0);
        }

        var valid = newline + 1;
        var rest = bytes[valid..];
        while (rest.Length >= FrameHeader)
        {
            var length = BinaryPrimitives.ReadUInt32LittleEndian(rest);
            if (length > MaxPayload || rest.Length - FrameHeader < length
                || BinaryPrimitives.ReadUInt64LittleEndian(rest[sizeof(uint)..]) != (ulong)events.Count)
            {
                break;
            }

            var payload = rest.Slice(FrameHeader, (int)length);
            if (!Checksum(rest[..(sizeof(uint) + sizeof(ulong))], payload).SequenceEqual(rest.Slice(sizeof(uint) + sizeof(ulong), SHA256.HashSizeInBytes)))
            {
                break;
            }

            JournalRecord? record;
            try
            {
                record = JsonSerializer.Deserialize(payload, FormatsJsonContext.Default.JournalRecord);
            }
            catch (JsonException)
            {
                break;
            }

            if (record is JournalBegin { Requires.Count: > 0 })
            {
                return (JournalStatus.NewerVersion, events, valid);
            }

            var begun = events.FirstOrDefault() as OperationBegun;
            if (record is null || (begun is null) != record is JournalBegin || ToEvent(record, begun?.OperationId) is not { } journalEvent)
            {
                break;
            }

            events.Add(journalEvent);
            rest = rest[(FrameHeader + (int)length)..];
            valid += FrameHeader + (int)length;
        }

        return (events.LastOrDefault() is OperationClosed ? JournalStatus.Closed : JournalStatus.Open, events, valid);
    }

    internal static byte[] Frame(ulong sequence, JournalRecord record)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(record, FormatsJsonContext.Default.JournalRecord);
        var frame = new byte[FrameHeader + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)payload.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(frame.AsSpan(sizeof(uint)), sequence);
        Checksum(frame.AsSpan(0, sizeof(uint) + sizeof(ulong)), payload).CopyTo(frame.AsSpan(sizeof(uint) + sizeof(ulong)));
        payload.CopyTo(frame.AsSpan(FrameHeader));
        return frame;
    }

    private static byte[] Checksum(ReadOnlySpan<byte> lengthAndSequence, ReadOnlySpan<byte> payload)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(lengthAndSequence);
        hash.AppendData(payload);
        return hash.GetHashAndReset();
    }

    private List<(Guid? Operation, string Path, Core.Deployment.FileIdentity Identity, JournalStatus Status)> Journals() =>
    [
        .. _root.ListFiles(Folder)
            .Where(file => file.Path.EndsWith(Extension, StringComparison.Ordinal) && file.Path.LastIndexOf('/') == Folder.Length)
            .Select(file =>
            {
                var name = file.Path[(Folder.Length + 1)..^Extension.Length];
                var status = _root.ReadAll(file.Path, MaxFileBytes) is { } bytes ? Parse(bytes).Status : JournalStatus.Open;
                return (Guid.TryParseExact(name, "D", out var operation) ? operation : (Guid?)null, file.Path, file.Identity, status);
            }),
    ];

    private static JournalRecord ToRecord(JournalEvent journalEvent) => journalEvent switch
    {
        OperationBegun begun => new JournalBegin
        {
            Requires = [],
            OperationId = begun.OperationId.ToString("D"),
            InstallationId = begun.InstallationId,
            PlanHash = begun.PlanHash,
            Build = begun.Build,
            At = begun.At,
        },
        StepsRegistered registered => new JournalRegistered
        {
            Steps = [.. registered.Steps.Select(step => new JournalStep
            {
                Kind = Names<StepKind>.Of(step.Kind),
                From = new JournalPath { Area = Names<PathArea>.Of(step.From.Area), Path = step.From.Path },
                To = new JournalPath { Area = Names<PathArea>.Of(step.To.Area), Path = step.To.Path },
                Sha256 = step.Sha256,
                Size = step.Size,
                Identity = step.Identity is { } identity
                    ? new JournalIdentity { Volume = identity.Volume, FileId = identity.FileId, Size = identity.Size, LastWriteUtc = identity.LastWriteUtc }
                    : null,
            })],
            GameInfo = registered.GameInfo is { } gameInfo ? new JournalGameInfo { ExpectedSha256 = gameInfo.ExpectedSha256, Sha256 = gameInfo.Sha256 } : null,
            Manifest = [.. registered.Manifest.Files.Select(ManifestFile.Entry)],
            GameClosedDeclared = registered.GameClosedDeclared,
        },
        ConfigFileRegistered { File: var file } registered when file == ConfigFile.Autoexec =>
            new JournalAutoexecRegistered { ExpectedSha256 = registered.ExpectedSha256, Sha256 = registered.Sha256 },
        ConfigFileRegistered { File: var file, ExpectedSha256: { } expected } registered when file == ConfigFile.GameInfo =>
            new JournalConVarsRegistered { ExpectedSha256 = expected, Sha256 = registered.Sha256 },
        StepDone done => new JournalStepDone { Index = done.Index },
        OperationStopped stopped => new JournalStopped { Reason = Names<StopReason>.Of(stopped.Reason), Detail = stopped.Detail },
        RecoveryStarted started => new JournalRecoveryStarted { Direction = Names<RecoveryDirection>.Of(started.Direction) },
        OperationClosed closed => new JournalClosed { Outcome = Names<CloseOutcome>.Of(closed.Outcome), At = closed.At },
        _ => throw new ArgumentOutOfRangeException(nameof(journalEvent), journalEvent, null),
    };

    private static JournalEvent? ToEvent(JournalRecord record, Guid? operation)
    {
        switch (record)
        {
            case JournalBegin begun when Guid.TryParseExact(begun.OperationId, "D", out var id):
                return new OperationBegun(id, begun.InstallationId, begun.PlanHash, begun.Build, begun.At);
            case JournalRegistered registered when operation is { } id:
                var steps = new List<FileStep>();
                foreach (var step in registered.Steps)
                {
                    if (!Names<StepKind>.TryParse(step.Kind, out var kind) || !Names<PathArea>.TryParse(step.From.Area, out var from)
                        || !Names<PathArea>.TryParse(step.To.Area, out var to))
                    {
                        return null;
                    }

                    steps.Add(new FileStep(kind, new StepPath(from, step.From.Path), new StepPath(to, step.To.Path), step.Sha256, step.Size,
                        step.Identity is { } identity ? new Core.Deployment.FileIdentity(identity.Volume, identity.FileId, identity.Size, identity.LastWriteUtc) : null));
                }

                return new StepsRegistered(
                    steps,
                    registered.GameInfo is { } gameInfo ? new GameInfoChange(gameInfo.ExpectedSha256, gameInfo.Sha256) : null,
                    new ManagedManifest(id.ToString("D"), [.. registered.Manifest.Select(ManifestFile.Entry)]),
                    registered.GameClosedDeclared);
            case JournalAutoexecRegistered registered:
                return new ConfigFileRegistered(ConfigFile.Autoexec, registered.ExpectedSha256, registered.Sha256);
            case JournalConVarsRegistered registered:
                return new ConfigFileRegistered(ConfigFile.GameInfo, registered.ExpectedSha256, registered.Sha256);
            case JournalStepDone done:
                return new StepDone(done.Index);
            case JournalStopped stopped when Names<StopReason>.TryParse(stopped.Reason, out var reason):
                return new OperationStopped(reason, stopped.Detail);
            case JournalRecoveryStarted started when Names<RecoveryDirection>.TryParse(started.Direction, out var direction):
                return new RecoveryStarted(direction);
            case JournalClosed closed when Names<CloseOutcome>.TryParse(closed.Outcome, out var outcome):
                return new OperationClosed(outcome, closed.At);
            default:
                return null;
        }
    }

    private static class Names<T>
        where T : struct, Enum
    {
        private static readonly Dictionary<T, string> _names = Enum.GetValues<T>().ToDictionary(value => value, value => JsonNamingPolicy.CamelCase.ConvertName(value.ToString()));
        private static readonly Dictionary<string, T> _values = _names.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

        public static string Of(T value) => _names[value];

        public static bool TryParse(string name, out T value) => _values.TryGetValue(name, out value);
    }

    private sealed class Writer(FileStream stream, ulong nextSequence) : IJournalWriter
    {
        private ulong _sequence = nextSequence;
        private bool _closed;

        public void Append(JournalEvent journalEvent)
        {
            if (_closed)
            {
                throw new InvalidOperationException("El journal ya está cerrado: no se le añade nada.");
            }

            stream.Write(Frame(_sequence, ToRecord(journalEvent)));
            _sequence++;
            _closed = journalEvent is OperationClosed;
            if (journalEvent is not StepDone)
            {
                stream.Flush(flushToDisk: true);
            }
        }

        public void Dispose() => stream.Dispose();
    }
}
