using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using FrogLock.Core.Catalog;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Operations;

namespace FrogLock.Desktop.Controls;

public sealed record FailureNoticeModel(string Sentence, string Codes, string Advice, string Report);

public static class FailureNotices
{
    public static string Header { get; } = HeaderOf(
        typeof(FailureNotices).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
        RuntimeInformation.OSDescription);

    public static FailureNoticeModel? Of(Operation operation, DownloadJob? job)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (operation.Failure is not { } failure || !FailureReport.Covers(failure))
        {
            return null;
        }

        return new FailureNoticeModel(
            FailureTexts.Brief(failure),
            string.Join(" · ", SupportCode.Of(failure)),
            FailureTexts.Advice(failure) ?? "",
            WithoutProfile(string.Join(Environment.NewLine, FailureReport.Lines(failure, Header, FileOf(operation, job))),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify)));
    }

    internal static string WithoutProfile(string report, string profile)
    {
        var segments = profile.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape).ToArray();
        return segments.Length < 2
            ? report
            : Regex.Replace(report, string.Join(@"[\\/]+", segments) + "(?![A-Za-z0-9])", "%USERPROFILE%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static string HeaderOf(string? version, string system)
    {
        var parts = (version ?? "0.0.0").Split('+');
        var commit = parts.Length > 1 && parts[1].Length >= 8 ? $" ({parts[1][..8]})" : "";
        return $"FrogLock {parts[0]}{commit} · {system}";
    }

    private static ReportFile? FileOf(Operation operation, DownloadJob? job)
    {
        if (job is not null)
        {
            var source = job.Source;
            return new ReportFile(source.FileName, source.Size,
                string.Create(CultureInfo.InvariantCulture, $"{source.Item.Provider} {SectionOf(source.Item.Section)} {source.Item.Id} file {source.File.Id}"));
        }

        if (operation.Kind != OperationKind.Import)
        {
            return null;
        }

        try
        {
            return new ReportFile(Path.GetFileName(LocalModImport.Parse(operation.Input).SourcePath), null, null);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string SectionOf(CatalogSection section) => section switch
    {
        CatalogSection.Mod => "mod",
        CatalogSection.Sound => "sound",
        CatalogSection.Wip => "wip",
        _ => section.ToString(),
    };
}
