using FrogLock.Core.Deployment.ConVars;

namespace FrogLock.Core.Personalization.Performance;

public sealed record PerformanceContents(
    IReadOnlyList<ConVarSetting> Written,
    IReadOnlyList<ConVarSetting> Optional,
    IReadOnlyList<NotWritten> NotWritten)
{
    public const string DarkensTheMap = "r_lightmap_size";

    public static PerformanceContents Of(PerformanceConfig config)
    {
        var written = new List<ConVarSetting>();
        var optional = new List<ConVarSetting>();
        var notWritten = new List<NotWritten>();
        foreach (var value in config.Values)
        {
            var fact = PerformanceCatalog.Find(value.Name)
                ?? throw new ArgumentException($"{config.Id} sets {value.Name}, which is not in the catalogue.", nameof(config));
            if (ReasonFor(fact) is { } reason)
            {
                notWritten.Add(new NotWritten(value, reason));
            }
            else
            {
                (fact.Class == ConVarClass.Performance ? written : optional).Add(value);
            }
        }

        return new PerformanceContents(written, optional, notWritten);
    }

    private static NotWrittenReason? ReasonFor(ConVarFact fact) => fact switch
    {
        { Name: DarkensTheMap } => NotWrittenReason.DarkensTheMap,
        { Status: ConVarStatus.Ignored } => NotWrittenReason.Ignored,
        { Status: ConVarStatus.Gone } => NotWrittenReason.Gone,
        { Class: ConVarClass.Development } => NotWrittenReason.Development,
        _ => null,
    };
}

public sealed record NotWritten(ConVarSetting Setting, NotWrittenReason Reason);

public enum NotWrittenReason
{
    Ignored,

    Gone,

    Development,

    DarkensTheMap,
}
