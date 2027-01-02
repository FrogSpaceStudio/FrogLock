using System.Security.Cryptography;
using System.Text.RegularExpressions;
using FrogLock.Core.Common;
using FrogLock.Core.Migration;

namespace FrogLock.Infrastructure.OtherManagers;

internal sealed partial class GameModFiles : IGameModFiles
{
    private const int MaxFiles = 20_000;

    private const int MaxDepth = 3;

    private const int BufferBytes = 1 << 20;

    public IReadOnlyList<GameModFile> List(string gameRoot, IReadOnlyList<string> folders)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameRoot);
        ArgumentNullException.ThrowIfNull(folders);
        var citadel = new DirectoryInfo(Path.Join(gameRoot, "game", "citadel"));
        if (!citadel.Exists)
        {
            return [];
        }

        var mounted = folders.Select(folder => folder.Split('/')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, RecurseSubdirectories = true, MaxRecursionDepth = MaxDepth };
        return [.. citadel.EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(folder => !folder.Name.StartsWith("froglock_", StringComparison.OrdinalIgnoreCase) && (mounted.Contains(folder.Name) || KnownFolder().IsMatch(folder.Name)))
            .SelectMany(folder => folder.EnumerateFiles("*.vpk", options))
            .Select(file => new GameModFile(Path.GetRelativePath(citadel.FullName, file.FullName).Replace('\\', '/'), file.FullName, file.Length) { ModifiedAt = file.LastWriteTimeUtc })
            .Take(MaxFiles).OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<Sha256> HashAsync(GameModFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var stream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            return Sha256.FromHash(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }
    }

    [GeneratedRegex("^(addons[0-9]{0,2}|grimoire|hideout_addons[0-9]{0,2}|hideout_off)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex KnownFolder();
}
