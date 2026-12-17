using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Jobs;

namespace FrogLock.PackageWorker.Archives;

internal readonly record struct EntryHeader(string Name, bool IsDirectory, ProblemKind? Problem);

internal static class EntryAdmission
{
    private const int UnixTypeMask = 0xF000;
    private const int UnixSymbolicLink = 0xA000;
    private const int DosDevice = 0x40;
    private const int DosReparsePoint = 0x400;

    private static readonly int[] _unixDevices = [0x1000, 0x2000, 0x6000, 0xC000];

    public static List<T> Admit<T>(IEnumerable<T> entries, Func<T, EntryHeader> header, IReadOnlyList<string> container, JobLimits limits)
    {
        var problems = new List<PackageProblem>();
        var files = new List<T>();
        var exactNames = new HashSet<string>(StringComparer.Ordinal);
        var collisionKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            var (name, isDirectory, problem) = header(entry);
            if ((EntryNamePolicy.Check(name, limits) ?? problem) is { } kind)
            {
                problems.Add(PackageStopException.Problem(kind, [.. container, name]));
                continue;
            }

            if (isDirectory)
            {
                continue;
            }

            if (!exactNames.Add(name))
            {
                problems.Add(PackageStopException.Problem(ProblemKind.Duplicate, [.. container, name]));
            }
            else if (!collisionKeys.Add(EntryNamePolicy.CollisionKey(name)))
            {
                problems.Add(PackageStopException.Problem(ProblemKind.Collision, [.. container, name]));
            }
            else
            {
                files.Add(entry);
            }
        }

        return problems.Count == 0 ? files : throw PackageStopException.Rejected(problems);
    }

    public static ProblemKind? FileType(int attributes)
    {
        var unixType = (attributes >>> 16) & UnixTypeMask;
        var dos = attributes & 0xFFFF;
        if (unixType == UnixSymbolicLink || (dos & DosReparsePoint) != 0)
        {
            return ProblemKind.Link;
        }

        return _unixDevices.Contains(unixType) || (dos & DosDevice) != 0 ? ProblemKind.Device : null;
    }
}
