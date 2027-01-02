using System.Security.Cryptography;
using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;
using FrogLock.PackageWorker.Archives;
using FrogLock.PackageWorker.Limits;
using FrogLock.PackageWorker.Vpk;

namespace FrogLock.PackageWorker.Jobs;

internal sealed class InspectJob
{
    public const int PolicyVersion = 2;

    public const string ResultFileName = "result.json";

    private const int CopyBufferBytes = 81920;

    private readonly ExtractionBudget _budget;
    private readonly string _output;
    private readonly bool _keepVpks;
    private readonly byte[] _buffer = new byte[CopyBufferBytes];
    private readonly List<string> _spools = [];
    private readonly List<VpkDirectoryFile> _directories = [];
    private readonly List<VpkMember> _chunks = [];
    private readonly List<PackageFinding> _findings = [];
    private readonly List<NotAnalyzedEntry> _notAnalyzed = [];

    private InspectJob(ExtractionBudget budget, string output, bool keepVpks)
    {
        _budget = budget;
        _output = output;
        _keepVpks = keepVpks;
    }

    public static WorkerResult Run(InspectRequest request) => Execute(request, keepVpks: false);

    internal static WorkerResult Execute(PackageRequest request, bool keepVpks)
    {
        if (ExtractionBudget.TryCreate(request.Limits, out var error) is not { } budget)
        {
            return Failed(error);
        }

        FileStream input;
        try
        {
            input = new FileStream(request.InputFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failed("input-unreadable");
        }

        var job = new InspectJob(budget, request.OutputDirectory, keepVpks);
        try
        {
            using (input)
            {
                job.WriteReport(job.Inspect(input, request.InputFile));
            }

            return new WorkerResult { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Completed };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            job.AbandonSpools();
            return Failed("io-error");
        }
    }

    internal static VpkSetReport SetReport(VpkSet set, Func<VpkMember, string?> output) => new()
    {
        Directory = FileReport(set.Directory.File, output),
        Chunks = set.Chunks.Select(chunk => new VpkChunkReport { Index = chunk.Index, File = FileReport(chunk.File, output) }).ToList(),
        MissingChunks = set.Missing,
        Entries = set.Directory.Listing.Entries,
    };

    private PackageReport Inspect(FileStream input, string inputPath)
    {
        var head = new byte[MemberKinds.HeadBytes];
        var kind = MemberKinds.Detect(head.AsSpan(0, input.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)), "");
        var format = kind switch
        {
            MemberKind.Zip => PackageFormat.Zip,
            MemberKind.SevenZip => PackageFormat.SevenZip,
            MemberKind.Rar => PackageFormat.Rar,
            MemberKind.Vpk => PackageFormat.Vpk,
            _ => PackageFormat.Unknown,
        };
        input.Position = 0;

        try
        {
            _budget.CountInput(input.Length);
            switch (kind)
            {
                case MemberKind.Zip or MemberKind.SevenZip or MemberKind.Rar:
                    WalkArchive(kind, input, [], nesting: 0);
                    break;
                case MemberKind.Vpk:
                    ReadLooseVpk(input, inputPath);
                    break;
                default:
                    throw PackageStopException.Rejected(ProblemKind.UnknownFormat, []);
            }

            var (sets, orphans) = ChunkGrouping.Group(_directories, _chunks);
            _notAnalyzed.AddRange(orphans.Select(orphan => new NotAnalyzedEntry { Label = orphan.Label, Reason = NotAnalyzedReason.OrphanChunk }));
            var setReports = _keepVpks
                ? ExtractJob.KeepCompleteSets(sets, _output)
                : sets.Select(set => SetReport(set, _ => null)).ToList();
            DeleteSpools();
            return new PackageReport
            {
                PolicyVersion = PolicyVersion,
                Format = format,
                Verdict = PackageVerdict.Completed,
                Reader = kind == MemberKind.Rar ? RarEntryReader.Library : null,
                Problems = [],
                Sets = setReports,
                Findings = _findings,
                NotAnalyzed = _notAnalyzed,
            };
        }
        catch (PackageStopException stop)
        {
            DeleteSpools();
            return Stopped(format, stop.Verdict, stop.Problems);
        }
    }

    private void ReadLooseVpk(FileStream input, string inputPath)
    {
        IReadOnlyList<string> label = [];
        _budget.CountOutput(label);
        using var source = _budget.Meter(input, input.Length, label);
        var member = Consume([], source, label, spool: _keepVpks);
        var listing = VpkLister.List(new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read), label, _budget);
        AddDirectory(member, listing);
    }

    private void WalkArchive(MemberKind format, Stream archive, IReadOnlyList<string> container, int nesting)
    {
        var members = format switch
        {
            MemberKind.Zip => ZipEntryReader.Read(archive, container, _budget),
            MemberKind.SevenZip => SevenZipEntryReader.Read(archive, container, _budget),
            MemberKind.Rar => RarEntryReader.Read(archive, container, _budget),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "No es un comprimido que el worker lea."),
        };

        foreach (var member in members)
        {
            using var source = _budget.Meter(member.Content, member.CompressedBytes, member.Label);
            ReadMember(source, member.Label, nesting);
        }
    }

    private void ReadMember(Stream source, IReadOnlyList<string> label, int nesting)
    {
        var head = new byte[MemberKinds.HeadBytes];
        var headLength = source.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        var name = label[^1];
        var kind = MemberKinds.Detect(head.AsSpan(0, headLength), name);

        if (kind == MemberKind.Vpk)
        {
            _budget.CountOutput(label);
            var member = Consume(head.AsSpan(0, headLength), source, label, spool: true);
            var listing = VpkLister.List(new FileStream(member.Spool!, FileMode.Open, FileAccess.Read, FileShare.Read), label, _budget);
            if (!_keepVpks)
            {
                Delete(member.Spool!);
                member = member with { Spool = null };
            }

            AddDirectory(member, listing);
            return;
        }

        if (ChunkGrouping.IsChunkName(name))
        {
            _budget.CountOutput(label);
            _chunks.Add(Consume(head.AsSpan(0, headLength), source, label, spool: _keepVpks));
            return;
        }

        switch (kind)
        {
            case MemberKind.Zip or MemberKind.SevenZip:
                ReadNestedArchive(kind, head.AsSpan(0, headLength), source, label, nesting + 1);
                break;
            case MemberKind.UnsupportedArchive or MemberKind.Rar:
                Consume(head.AsSpan(0, headLength), source, label, spool: false);
                _notAnalyzed.Add(new NotAnalyzedEntry { Label = label, Reason = NotAnalyzedReason.UnsupportedArchive });
                break;
            default:
                var bytes = Consume(head.AsSpan(0, headLength), source, label, spool: false).Bytes;
                _findings.Add(new PackageFinding { Label = label, Kind = Finding(kind), Bytes = bytes });
                break;
        }
    }

    private void ReadNestedArchive(MemberKind format, ReadOnlySpan<byte> head, Stream source, IReadOnlyList<string> label, int nesting)
    {
        if (nesting > _budget.Limits.MaxNestedArchives)
        {
            throw PackageStopException.Rejected(ProblemKind.NestingTooDeep, label);
        }

        var spool = Consume(head, source, label, spool: true).Spool!;
        try
        {
            using var archive = new FileStream(spool, FileMode.Open, FileAccess.Read, FileShare.Read);
            WalkArchive(format, archive, label, nesting);
        }
        finally
        {
            Delete(spool);
        }
    }

    private void AddDirectory(VpkMember member, VpkListing listing)
    {
        _directories.Add(new VpkDirectoryFile(member, listing));
        _findings.AddRange(listing.Findings.Select(finding =>
            new PackageFinding { Label = [.. member.Label, finding.Path], Kind = finding.Kind, Bytes = finding.Bytes }));
    }

    private VpkMember Consume(ReadOnlySpan<byte> head, Stream rest, IReadOnlyList<string> label, bool spool)
    {
        string? path = null;
        FileStream? destination = null;
        if (spool)
        {
            path = Path.Combine(_output, $"spool-{_spools.Count + 1:D5}");
            destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            _spools.Add(path);
        }

        using (destination)
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            destination?.Write(head);
            hash.AppendData(head);
            long bytes = head.Length;
            int read;
            while ((read = rest.Read(_buffer, 0, _buffer.Length)) > 0)
            {
                destination?.Write(_buffer, 0, read);
                hash.AppendData(_buffer, 0, read);
                bytes += read;
            }

            return new VpkMember(label, bytes, Convert.ToHexStringLower(hash.GetHashAndReset()), path);
        }
    }

    private void WriteReport(PackageReport report)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(report, IpcJsonContext.Default.PackageReport);
        if (bytes.Length > IpcProtocol.MaxPackageReportBytes)
        {
            foreach (var output in report.Sets.SelectMany(Outputs))
            {
                Delete(Path.Combine(_output, output));
            }

            var tooLarge = PackageStopException.Problem(ProblemKind.ReportTooLarge, []);
            bytes = JsonSerializer.SerializeToUtf8Bytes(Stopped(report.Format, PackageVerdict.Incomplete, [tooLarge]), IpcJsonContext.Default.PackageReport);
        }

        using var file = new FileStream(Path.Combine(_output, ResultFileName), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
    }

    private void DeleteSpools()
    {
        foreach (var spool in _spools)
        {
            Delete(spool);
        }

        _spools.Clear();
    }

    private void AbandonSpools()
    {
        foreach (var spool in _spools)
        {
            try
            {
                Delete(spool);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static IEnumerable<string> Outputs(VpkSetReport set) =>
        set.Chunks.Select(chunk => chunk.File.Output).Prepend(set.Directory.Output).OfType<string>();

    private static void Delete(string path) => File.Delete(path);

    private static VpkFileReport FileReport(VpkMember member, Func<VpkMember, string?> output) => new()
    {
        Label = member.Label,
        Bytes = member.Bytes,
        Sha256 = member.Sha256,
        Output = output(member),
    };

    private static FindingKind Finding(MemberKind kind) => kind switch
    {
        MemberKind.Script => FindingKind.Script,
        MemberKind.Binary => FindingKind.Binary,
        _ => FindingKind.Other,
    };

    private static PackageReport Stopped(PackageFormat format, PackageVerdict verdict, IReadOnlyList<PackageProblem> problems) => new()
    {
        PolicyVersion = PolicyVersion,
        Format = format,
        Verdict = verdict,
        Problems = problems,
        Sets = [],
        Findings = [],
        NotAnalyzed = [],
    };

    private static WorkerResult Failed(string error) =>
        new() { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Failed, Error = error };
}
