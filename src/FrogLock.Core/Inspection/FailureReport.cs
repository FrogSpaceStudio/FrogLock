using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed record ReportFile(string Name, long? Bytes, string? Origin);

public static partial class FailureReport
{
    public const int MaxNameLength = 120;

    public static bool Covers(Failure failure) => SupportCode.Of(failure).Count > 0;

    public static IReadOnlyList<string> Technical(Failure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        if (!Covers(failure))
        {
            return [];
        }

        var reasons = failure.Code == FailureCode.WorkerFailed ? CauseLine(failure.Cause!) : ReasonsLine(failure);
        return string.IsNullOrEmpty(failure.Detail) ? [reasons] : [reasons, OnOneLine(failure.Detail)];
    }

    public static IReadOnlyList<string> Lines(Failure failure, string header, ReportFile? file)
    {
        ArgumentNullException.ThrowIfNull(header);
        var technical = Technical(failure);
        if (technical.Count == 0)
        {
            return [];
        }

        List<string> lines = [header, .. technical];
        if (file is not null)
        {
            var name = Name(file.Name);
            lines.Add(file.Bytes is { } bytes ? string.Create(CultureInfo.InvariantCulture, $"{name} · {bytes} bytes") : name);
            if (file.Origin is { } origin)
            {
                lines.Add(origin);
            }
        }

        return lines;
    }

    private static string ReasonsLine(Failure failure)
    {
        var reasons = failure.Items.Select(item =>
        {
            var kind = (ProblemKind)(item.Number ?? 0);
            return $"{SupportCode.Of(kind)} {kind}{InParentheses(item.Detail)}";
        }).ToList();
        if (reasons.Count == 0)
        {
            reasons.Add($"{SupportCode.NoCompleteSet} NoCompleteSet");
        }

        var more = (failure.Limit ?? 0) - failure.Items.Count;
        var rest = more > 0 ? string.Create(CultureInfo.InvariantCulture, $"; +{more} more") : "";
        return $"{string.Join("; ", reasons)}{rest} · {(InspectionVerdict)(failure.Number ?? 0)}";
    }

    private static string CauseLine(Failure cause) => $"{SupportCode.Of(new Failure(FailureCode.WorkerFailed) { Cause = cause })[0]} {cause.Code}{InParentheses(cause.Detail)}";

    private static string InParentheses(string? text) => string.IsNullOrEmpty(text) ? "" : $" ({Name(text)})";

    private static string Name(string text)
    {
        var line = UserFolder().Replace(OnOneLine(text), @"$1Users\[user]");
        if (line.Length <= MaxNameLength)
        {
            return line;
        }

        var kept = MaxNameLength - 1;
        if (char.IsHighSurrogate(line[kept - 1]))
        {
            kept--;
        }

        return string.Concat(line.AsSpan(0, kept), "…");
    }

    [GeneratedRegex(@"\b([A-Z]:[\\/]+)Users[\\/]+[^\\/\r\n""'<>|:*?]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserFolder();

    private static string OnOneLine(string text)
    {
        var line = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            line.Append(char.GetUnicodeCategory(character)
                is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                ? '?'
                : character);
        }

        return line.ToString();
    }
}
