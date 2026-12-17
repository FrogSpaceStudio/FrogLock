using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Jobs;

namespace FrogLock.PackageWorker.Limits;

internal sealed class ExtractionBudget
{
    private long _expanded;
    private long _input;
    private int _entries;
    private int _outputs;

    private ExtractionBudget(JobLimits limits) => Limits = limits;

    public JobLimits Limits { get; }

    public static ExtractionBudget? TryCreate(JobLimits requested, out string error)
    {
        var defaults = JobLimits.Default;
        (long Requested, long Default)[] pairs =
        [
            (requested.MaxInputBytes, defaults.MaxInputBytes),
            (requested.MaxExpandedBytes, defaults.MaxExpandedBytes),
            (requested.MaxEntries, defaults.MaxEntries),
            (requested.MaxOutputFiles, defaults.MaxOutputFiles),
            (requested.MaxPathSegments, defaults.MaxPathSegments),
            (requested.MaxPathLength, defaults.MaxPathLength),
            (requested.MaxNestedArchives, defaults.MaxNestedArchives),
            (requested.MaxEntryRatio, defaults.MaxEntryRatio),
            (requested.EntryRatioFloorBytes, defaults.EntryRatioFloorBytes),
            (requested.MaxGlobalRatio, defaults.MaxGlobalRatio),
            (requested.GlobalRatioFloorBytes, defaults.GlobalRatioFloorBytes),
        ];

        if (pairs.Any(pair => pair.Requested < 0))
        {
            error = "invalid-limits";
            return null;
        }

        if (pairs.Any(pair => pair.Requested > pair.Default))
        {
            error = "limits-above-default";
            return null;
        }

        error = "";
        return new ExtractionBudget(requested);
    }

    public void CountInput(long bytes)
    {
        if (bytes > Limits.MaxInputBytes)
        {
            throw PackageStopException.Incomplete(ProblemKind.InputTooLarge, []);
        }

        _input = bytes;
    }

    public void CountEntries(int count, IReadOnlyList<string> label)
    {
        _entries += count;
        if (_entries > Limits.MaxEntries)
        {
            throw PackageStopException.Incomplete(ProblemKind.TooManyEntries, label);
        }
    }

    public void CountOutput(IReadOnlyList<string> label)
    {
        if (++_outputs > Limits.MaxOutputFiles)
        {
            throw PackageStopException.Incomplete(ProblemKind.TooManyOutputs, label);
        }
    }

    public Stream Meter(Stream source, long compressedBytes, IReadOnlyList<string> label) =>
        new MeteredStream(this, source, compressedBytes, label);

    private void Expand(MeteredStream entry, int bytes)
    {
        entry.Expanded += bytes;
        _expanded += bytes;
        if (_expanded > Limits.MaxExpandedBytes)
        {
            throw PackageStopException.Incomplete(ProblemKind.ExpandedTooLarge, entry.Label);
        }

        if (entry.Expanded > Limits.EntryRatioFloorBytes && entry.Expanded > Limits.MaxEntryRatio * Math.Max(entry.Compressed, 1))
        {
            throw PackageStopException.Incomplete(ProblemKind.EntryRatio, entry.Label);
        }

        if (_expanded > Limits.GlobalRatioFloorBytes && _expanded > Limits.MaxGlobalRatio * Math.Max(_input, 1))
        {
            throw PackageStopException.Incomplete(ProblemKind.GlobalRatio, entry.Label);
        }
    }

    private sealed class MeteredStream(ExtractionBudget budget, Stream source, long compressed, IReadOnlyList<string> label) : Stream
    {
        public long Compressed { get; } = compressed;

        public IReadOnlyList<string> Label { get; } = label;

        public long Expanded { get; set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = source.Read(buffer);
            budget.Expand(this, read);
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
