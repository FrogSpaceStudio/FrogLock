using System.Globalization;

namespace FrogLock.Core.Library;

public sealed record LocalModImport(Guid EntryId, string SourcePath, bool Adopted = false)
{
    private const string AdoptedLine = "adopted";

    public string ToInput() => string.Create(CultureInfo.InvariantCulture, $"{EntryId:D}\n{SourcePath}{(Adopted ? "\n" + AdoptedLine : "")}");

    public string Origin => Adopted ? LibraryEntry.AdoptedPrefix + SourcePath : SourcePath;

    public static LocalModImport Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var lines = input.Split('\n');
        if (lines.Length is < 2 or > 3 || !Guid.TryParseExact(lines[0], "D", out var entryId) || !Path.IsPathFullyQualified(lines[1])
            || (lines.Length == 3 && lines[2] != AdoptedLine))
        {
            throw new FormatException("La entrada de la operación de importación no tiene un ID de entrada y una ruta absoluta.");
        }

        return new LocalModImport(entryId, lines[1], Adopted: lines.Length == 3);
    }
}
