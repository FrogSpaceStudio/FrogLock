using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Installations;
using FrogLock.Core.Launch;
using FrogLock.Infrastructure.FileSystem;
using FileIdentity = FrogLock.Core.Deployment.FileIdentity;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal sealed class ManagedTree : IManagedTree, IConfigFiles, IPendingRemountStore
{
    private const int GameInfoReadLimit = 16 << 20;

    private static readonly ContentCopies _autoexecCopies = new(WritableGameRoot.StateFolder + "/autoexec", ".cfg");

    private readonly WritableGameRoot _root;
    private readonly Func<Sha256, string> _blobPath;
    private readonly Func<string, long> _availableBytes;

    public ManagedTree(string managedRoot, Func<Sha256, string> blobPath, RealInstallationWrites? realWrites = null)
        : this(managedRoot, blobPath, DiskSpace.AvailableBytes, realWrites)
    {
    }

    internal ManagedTree(string managedRoot, Func<Sha256, string> blobPath, Func<string, long> availableBytes, RealInstallationWrites? realWrites = null)
    {
        _root = new WritableGameRoot(managedRoot, realWrites);
        _blobPath = blobPath;
        _availableBytes = availableBytes;
    }

    public string ManagedRoot => _root.Path;

    public BaseState Observe(string build)
    {
        try
        {
            var manifest = ManifestFile.Read(_root);
            var files = SlotAllocator.ManagedFolders.SelectMany(_root.ListFiles).ToList();
            var gameInfo = _root.ReadAll(WritableGameRoot.GameInfo, GameInfoReadLimit)
                ?? throw new FileNotFoundException("La instalación no tiene gameinfo.gi.", Path.Join(_root.Path, WritableGameRoot.GameInfo));
            return new BaseState(manifest, files, gameInfo, build);
        }
        catch (Win32Exception exception)
        {
            throw new IOException(exception.Message, unchecked((int)0x80070000) | exception.NativeErrorCode);
        }
    }

    public long AvailableBytes() => _availableBytes(_root.Path);

    public FileIdentity Prepare(Guid operation, FileStep preparation)
    {
        if (preparation is not { Kind: StepKind.Prepare, From.Area: PathArea.Store, To.Area: PathArea.Staging })
        {
            throw new ArgumentException($"{preparation} no es un paso de preparar.", nameof(preparation));
        }

        var copy = Resolve(operation, preparation.To);
        var identity = _root.CopyIn(_blobPath(Sha256.Parse(preparation.From.Path)), copy, out var sha256);
        if (sha256 != preparation.Sha256 || identity.Size != preparation.Size)
        {
            _root.DeleteIfUnchanged(copy, identity);
            throw new InvalidDataException(
                $"El almacén no devolvió el contenido de {preparation.From.Path}: la copia tiene la huella {sha256} y {identity.Size} bytes. Verifica el almacén.");
        }

        return identity;
    }

    public void KeepGameInfoCopy(ReadOnlyMemory<byte> content) => GameInfoFile.Copies.Keep(_root, content.Span);

    public FileIdentity StageGameInfo(Guid operation, StepPath path, ReadOnlyMemory<byte> content)
    {
        if (path.Area != PathArea.Staging)
        {
            throw new ArgumentException($"{path} no está en staging.", nameof(path));
        }

        var staged = Resolve(operation, path);
        _root.Write(staged, content.Span);
        return _root.IdentityOf(staged)!.Value;
    }

    public string Sha256Of(Guid operation, StepPath path) => _root.Sha256Of(Resolve(operation, path));

    public FileIdentity? IdentityOf(Guid operation, StepPath path) => _root.IdentityOf(Resolve(operation, path));

    public IReadOnlyList<ObservedFile> List(Guid operation, PathArea area)
    {
        if (area == PathArea.Game)
        {
            return [.. SlotAllocator.ManagedFolders.SelectMany(_root.ListFiles)];
        }

        var folder = OperationFolder(area, operation);
        return [.. _root.ListFiles(folder).Select(file => file with { Path = file.Path[(folder.Length + 1)..] })];
    }

    public IReadOnlyList<ObservedFile> ListOutside(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (folder.Split('/', '\\')[0].StartsWith("froglock_", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"«{folder}» es una carpeta de FrogLock: se lee con Observe y List.", nameof(folder));
        }

        return _root.ListFiles(folder);
    }

    public CopiedOut CopyOut(StepPath from, string destinationFolder, FileIdentity expected)
    {
        if (from.Area != PathArea.Game)
        {
            throw new ArgumentException($"{from} no es un archivo del juego.", nameof(from));
        }

        if (!Path.IsPathFullyQualified(destinationFolder))
        {
            throw new ArgumentException($"«{destinationFolder}» no es una carpeta absoluta.", nameof(destinationFolder));
        }

        var destination = Path.GetFullPath(Path.Join(destinationFolder, from.Path));
        try
        {
            var (sha256, reused) = _root.CopyOut(from.Path, destination, expected);
            return new CopiedOut(destination, sha256, reused);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == Native.FileSystem.ErrorAlreadyExists)
        {
            throw new DestinationOccupiedException(destination);
        }
        catch (Win32Exception exception)
        {
            throw new IOException(exception.Message, exception);
        }
    }

    public Task<RecycledOriginal> RecycleOriginalAsync(string path, Func<Sha256, Task<bool>> isStored, CancellationToken cancellationToken) =>
        _root.RecycleOriginalAsync(path, isStored, cancellationToken);

    public Task<RecycledOriginal> RecycleShownAsync(ShownFile file, CancellationToken cancellationToken) => _root.RecycleShownAsync(file, cancellationToken);

    public ManagedManifest? ReadManifest() => ManifestFile.Read(_root);

    public byte[]? Read(Guid operation, StepPath path) => _root.ReadAll(Resolve(operation, path), GameInfoReadLimit);

    public byte[]? ReadGameInfoCopy(string sha256)
    {
        if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigitLower))
        {
            return null;
        }

        return _root.ReadAll(GameInfoFile.Copies.PathOf(sha256), GameInfoReadLimit) is { } copy && Convert.ToHexStringLower(SHA256.HashData(copy)) == sha256
            ? copy
            : null;
    }

    public void Move(Guid operation, FileStep move) =>
        _root.Move(Resolve(operation, move.From), Resolve(operation, move.To), move.Identity);

    public DisplacedGameInfo ReplaceGameInfo(Guid operation, StepPath replacement, StepPath backup, StepPath setAside, string expectedSha256) =>
        GameInfoFile.Replace(_root, Resolve(operation, replacement), Resolve(operation, backup), Resolve(operation, setAside), expectedSha256);

    public void RestoreGameInfo(Guid operation, StepPath from) => _root.RestoreGameInfo(Resolve(operation, from));

    public void ReplaceManifest(ManagedManifest manifest) => ManifestFile.Write(_root, manifest);

    public bool DeleteIfUnchanged(Guid operation, StepPath path, FileIdentity identity) =>
        _root.DeleteIfUnchanged(Resolve(operation, path), identity);

    public void RemoveEmptyFolders(Guid operation)
    {
        _root.RemoveEmptyFolders(OperationFolder(PathArea.Staging, operation));
        _root.RemoveEmptyFolders(OperationFolder(PathArea.Trash, operation));
        _root.RemoveEmptyFolders(OperationFolder(PathArea.Recovered, operation));
    }

    public ConfigFileContent Read(ConfigFile file) => _root.ReadConfigFile(file);

    public string? Sha256Of(ConfigFile file) => Sha256OrNull(file.Current.Path);

    public void KeepCopy(ConfigFile file, ReadOnlyMemory<byte> content) =>
        (file == ConfigFile.GameInfo ? GameInfoFile.Copies : _autoexecCopies).Keep(_root, content.Span);

    public void Stage(ConfigFile file, Guid operation, ReadOnlyMemory<byte> content) => _root.Write(Resolve(operation, file.Staged), content.Span);

    public void Replace(ConfigFile file, Guid operation, bool exists, ConVarSetting? takeOver)
    {
        var staged = Resolve(operation, file.Staged);
        if (file == ConfigFile.GameInfo)
        {
            GameInfoFile.ReplaceConVars(_root, staged, Resolve(operation, file.Displaced), takeOver);
        }
        else if (exists)
        {
            _root.ReplaceConfigFile(file, staged, Resolve(operation, file.Displaced));
        }
        else
        {
            _root.PlaceConfigFile(file, staged);
        }
    }

    public string? DisplacedSha256(ConfigFile file, Guid operation) => Sha256OrNull(Resolve(operation, file.Displaced));

    public void PutBack(ConfigFile file, Guid operation, string sha256)
    {
        var displaced = Resolve(operation, file.Displaced);
        if (file == ConfigFile.GameInfo)
        {
            GameInfoFile.PutBack(_root, displaced, Resolve(operation, GameInfoFiles.Displaced), sha256);
        }
        else
        {
            _root.PutAutoexecBack(displaced, sha256);
        }
    }

    PendingRemount? IPendingRemountStore.Read() => PendingRemountFile.Read(_root);

    void IPendingRemountStore.Save(PendingRemount pending) => PendingRemountFile.Write(_root, pending);

    void IPendingRemountStore.Clear() => PendingRemountFile.Delete(_root);

    private string? Sha256OrNull(string path)
    {
        try
        {
            return _root.Sha256Of(path);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
        {
            return null;
        }
        catch (UnsafePathException)
        {
            return "";
        }
    }

    internal static string OperationFolder(PathArea area, Guid operation) => area switch
    {
        PathArea.Staging => $"{WritableGameRoot.StateFolder}/staging/{operation:D}",
        PathArea.Trash => $"{WritableGameRoot.StateFolder}/trash/{operation:D}",
        PathArea.Recovered => $"{WritableGameRoot.StateFolder}/recovered/{operation:D}",
        _ => throw new ArgumentOutOfRangeException(nameof(area), area, "Solo staging, trash y recovered son de una operación."),
    };

    internal static string Resolve(Guid operation, StepPath path) =>
        path.Area == PathArea.Game ? path.Path : $"{OperationFolder(path.Area, operation)}/{path.Path}";
}
