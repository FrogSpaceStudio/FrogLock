using FrogLock.Contracts.Ipc.V1;

namespace FrogLock.PackageWorker.Jobs;

internal sealed class PackageStopException : Exception
{
    private PackageStopException(PackageVerdict verdict, IReadOnlyList<PackageProblem> problems)
        : base($"{verdict}: {string.Join(", ", problems.Select(problem => problem.Kind))}")
    {
        Verdict = verdict;
        Problems = problems;
    }

    public PackageVerdict Verdict { get; }

    public IReadOnlyList<PackageProblem> Problems { get; }

    public static PackageStopException Rejected(IReadOnlyList<PackageProblem> problems) => new(PackageVerdict.Rejected, problems);

    public static PackageStopException Rejected(ProblemKind kind, IReadOnlyList<string> label) => Rejected([Problem(kind, label)]);

    public static PackageStopException Incomplete(ProblemKind kind, IReadOnlyList<string> label) =>
        new(PackageVerdict.Incomplete, [Problem(kind, label)]);

    public static PackageProblem Problem(ProblemKind kind, IReadOnlyList<string> label) => new() { Kind = kind, Label = label };
}
