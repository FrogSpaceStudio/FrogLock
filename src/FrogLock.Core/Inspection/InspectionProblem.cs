namespace FrogLock.Core.Inspection;

public sealed record InspectionProblem(ProblemKind Kind, IReadOnlyList<string> Label);

public enum ProblemKind
{
    UnknownFormat,
    CorruptArchive,
    CorruptVpk,
    InvalidName,
    Traversal,
    AbsolutePath,
    UncPath,
    ReservedName,
    AlternateDataStream,
    PathTooLong,
    PathTooDeep,
    Link,
    Device,
    Duplicate,
    Collision,
    Encrypted,
    NestingTooDeep,
    InputTooLarge,
    ExpandedTooLarge,
    TooManyEntries,
    TooManyOutputs,
    EntryRatio,
    GlobalRatio,
    ReportTooLarge,
    MultiVolume,
    DictionaryTooLarge,
    Unsupported,
    RarArchive,
    RarReaderMissing,
}
