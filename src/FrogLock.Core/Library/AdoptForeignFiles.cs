using FrogLock.Core.Operations;

namespace FrogLock.Core.Library;

public sealed class AdoptForeignFiles(OperationQueue queue)
{
    public async Task<IReadOnlyList<LocalModImport>> ExecuteAsync(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (var file in files)
        {
            if (!Path.IsPathFullyQualified(file) || RefusalOf(Path.GetFileName(file), []) is not null)
            {
                throw new ArgumentException($"«{file}» no es un VPK que se pueda adoptar.", nameof(files));
            }
        }

        var imports = files.Select(file => new LocalModImport(Guid.CreateVersion7(), file, Adopted: true)).ToList();
        foreach (var import in imports)
        {
            await queue.EnqueueAsync(OperationKind.Import, null, import.ToInput(), cancellationToken).ConfigureAwait(false);
        }

        return imports;
    }

    public static string? RefusalOf(string fileName, IEnumerable<string> siblings)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(siblings);
        if (!fileName.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
        {
            return "Solo se adoptan archivos VPK.";
        }

        if (IsChunk(fileName))
        {
            return "Es un trozo de un VPK: se adopta con su archivo _dir.vpk, y eso aún no está disponible.";
        }

        const string directory = "_dir.vpk";
        if (fileName.EndsWith(directory, StringComparison.OrdinalIgnoreCase))
        {
            var stem = fileName[..^directory.Length];
            if (siblings.Any(sibling => IsChunk(sibling) && sibling.StartsWith(stem + "_", StringComparison.OrdinalIgnoreCase)))
            {
                return "Tiene trozos (_000.vpk…): adoptar un VPK con trozos aún no está disponible.";
            }
        }

        return null;
    }

    internal static bool IsChunk(string fileName) =>
        fileName.Length > 8
        && fileName.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase)
        && fileName[^8] == '_'
        && fileName[^7..^4].All(char.IsAsciiDigit);
}
