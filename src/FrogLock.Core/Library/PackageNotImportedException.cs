using System.Globalization;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;

namespace FrogLock.Core.Library;

public sealed class PackageNotImportedException : FailureException
{
    public const int NamedReasons = 3;

    public PackageNotImportedException(string name, InspectionReport report)
        : this(name, report, fromProvider: false)
    {
    }

    private PackageNotImportedException(string name, InspectionReport report, bool fromProvider)
        : base(FailureOf(name, report, fromProvider))
    {
        Name = name;
        Report = report;
        FromProvider = fromProvider;
    }

    public string Name { get; }

    public InspectionReport Report { get; }

    public bool FromProvider { get; }

    internal static PackageNotImportedException Downloaded(string name, InspectionReport report) => new(name, report, fromProvider: true);

    private static Failure FailureOf(string name, InspectionReport report, bool fromProvider)
    {
        ArgumentNullException.ThrowIfNull(report);
        var reasons = report.Problems
            .Select(problem => (problem.Kind, Entry: string.Join(" › ", problem.Label)))
            .Distinct()
            .ToList();
        return new Failure(fromProvider ? FailureCode.PackageNotInstalled : FailureCode.PackageNotImported)
        {
            Subject = name,
            Number = (long)report.Verdict,
            Items = [.. reasons.Take(NamedReasons).Select(reason => new Failure(FailureCode.InspectionProblem) { Number = (long)reason.Kind, Detail = reason.Entry })],
            Limit = reasons.Count,
            Detail = string.Create(CultureInfo.InvariantCulture, $"inspector {report.Inspector.Policy}/{report.Inspector.Inspector} · sha256 {report.Artifact.Hex}")
                + (report.Reader is { } reader ? $" · {reader}" : ""),
        };
    }
}
