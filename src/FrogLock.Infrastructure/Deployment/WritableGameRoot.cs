using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Installations;
using FrogLock.Core.Store;
using FrogLock.Infrastructure.FileSystem;
using FrogLock.Infrastructure.Installations;
using Microsoft.Win32.SafeHandles;
using Identity = FrogLock.Core.Deployment.FileIdentity;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal sealed class WritableGameRoot
{
    public const string GameInfo = "gameinfo.gi";
    public const string StateFolder = "froglock_state";

    private const int BufferSize = 1 << 20;

    private static readonly FrozenSet<string> _owned =
        new[] { StateFolder }.Concat(SlotAllocator.ManagedFolders)
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly EnumerationOptions _everyEntry = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    private static readonly ConcurrentDictionary<string, Lock> _turns = new(StringComparer.OrdinalIgnoreCase);

    private readonly string? _realInstallation;

    private readonly WriteScope? _onlyScope;

    private readonly IReadOnlyList<string> _userSteamRoots;

    private readonly IReadOnlyList<string> _alsoSteamRoots;

    private readonly Lock _turn;

    public WritableGameRoot(string managedRoot, RealInstallationWrites? realWrites = null)
        : this(managedRoot, realWrites, SteamLocatorWindows.RegisteredSteamRoots(), [], requireGameInfo: true, InTheApp)
    {
    }

    internal WritableGameRoot(string managedRoot, IEnumerable<string> alsoSteamRoots)
        : this(managedRoot, null, SteamLocatorWindows.RegisteredSteamRoots(), alsoSteamRoots, requireGameInfo: true, InTheApp)
    {
    }

    internal WritableGameRoot(string managedRoot, RealInstallationWrites? realWrites, IEnumerable<string> alsoSteamRoots)
        : this(managedRoot, realWrites, SteamLocatorWindows.RegisteredSteamRoots(), alsoSteamRoots, requireGameInfo: true, InTheApp)
    {
    }

    internal WritableGameRoot(string managedRoot, RealInstallationWrites? realWrites, IEnumerable<string> userSteamRoots, bool inTheApp)
        : this(managedRoot, realWrites, userSteamRoots, [], requireGameInfo: true, inTheApp)
    {
    }

    private WritableGameRoot(string managedRoot, RealInstallationWrites? realWrites, IEnumerable<string> userSteamRoots, IEnumerable<string> alsoSteamRoots,
        bool requireGameInfo, bool inTheApp)
    {
        Path = System.IO.Path.GetFullPath(managedRoot);
        if (requireGameInfo)
        {
            CheckGameFolder(Path);
        }

        _userSteamRoots = [.. userSteamRoots];
        _alsoSteamRoots = [.. alsoSteamRoots];
        (_realInstallation, _onlyScope) = AccessAt(Path, realWrites, inTheApp);
        _turn = _turns.GetOrAdd(TurnKey(Path), static _ => new Lock());
    }

    public string Path { get; }

    private static string TurnKey(string root)
    {
        try
        {
            using var handle = Native.FileSystem.Open(root, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, FileMode.Open, Native.FileSystem.BackupSemantics);
            var information = Native.FileSystem.Query(handle);
            return $"{information.VolumeSerialNumber:X8}:{information.FileIndex:X16}";
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
        {
            return System.IO.Path.TrimEndingDirectorySeparator(root);
        }
    }

    public static WritableGameRoot ForLock(string managedRoot, RealInstallationWrites? realWrites = null) =>
        new(managedRoot, realWrites, SteamLocatorWindows.RegisteredSteamRoots(), [], requireGameInfo: false, InTheApp);

    internal static bool InTheApp { get; } = Assembly.GetEntryAssembly()?.GetName().Name == AppAssembly;

    internal const string AppAssembly = "FrogLock.Desktop";

    private (string? Block, WriteScope? OnlyScope) AccessAt(string folder, RealInstallationWrites? realWrites, bool inTheApp)
    {
        if (Reason(folder, [.. _userSteamRoots, .. _alsoSteamRoots]) is not { } block)
        {
            return (null, null);
        }

        if (realWrites is null)
        {
            return (block, null);
        }

        return !inTheApp && SteamLibraries.Of(_userSteamRoots).Locate(folder).Listing != SteamListing.Unlisted
            ? ($"No se escribió nada en «{folder}»: es una instalación de Steam de este equipo, y fuera de la app FrogLock (un test, una herramienta) no se escribe ahí aunque el jugador lo haya permitido.", null)
            : (null, realWrites.Scope);
    }

    internal static string? WriteBlockAt(string folder, IEnumerable<string> alsoSteamRoots) =>
        Reason(folder, [.. SteamLocatorWindows.RegisteredSteamRoots(), .. alsoSteamRoots]);

    private static string? Reason(string folder, IEnumerable<string> steamRoots) =>
        SteamLibraries.Of(steamRoots).Locate(folder) switch
        {
            (SteamListing.Unlisted, _) => null,
            (SteamListing.Listed, var library) =>
                $"No se escribió nada en «{folder}»: está en la biblioteca de Steam «{library}», y FrogLock no tiene tu permiso para escribir en tus instalaciones de Deadlock.",
            (_, var unreadable) =>
                $"No se escribió nada en «{folder}»: no se pudo leer la lista de bibliotecas de Steam, así que puede ser una instalación de Steam. Detalle: {unreadable}",
        };

    private static void CheckGameFolder(string root)
    {
        try
        {
            SafePath.Open(root, GameInfo, FileMode.Open, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, 0).Dispose();
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == Native.FileSystem.ErrorFileNotFound)
        {
            if (!HasStateFolder(root))
            {
                throw;
            }
        }
    }

    private static bool HasStateFolder(string root)
    {
        try
        {
            SafePath.Open(root, StateFolder, FileMode.Open, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, Native.FileSystem.BackupSemantics).Dispose();
            return true;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
        {
            return false;
        }
    }

    public static bool IsOwned(string relativePath)
    {
        var separator = relativePath.IndexOfAny(['/', '\\']);
        return separator > 0 && _owned.Contains(relativePath[..separator]);
    }

    public Identity? IdentityOf(string relativePath)
    {
        try
        {
            using var handle = SafePath.Open(Path, relativePath, FileMode.Open, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll,
                Native.FileSystem.BackupSemantics);
            return IdentityOf(handle);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
        {
            return null;
        }
    }

    public byte[]? ReadAll(string relativePath, int maxBytes)
    {
        lock (_turn)
        {
            return ReadAllInTurn(relativePath, maxBytes);
        }
    }

    private byte[]? ReadAllInTurn(string relativePath, int maxBytes)
    {
        SafeFileHandle handle;
        try
        {
            handle = SafePath.OpenFile(Path, relativePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
        {
            return null;
        }

        using (handle)
        {
            using var stream = new FileStream(handle, FileAccess.Read, 0);
            if (stream.Length > maxBytes)
            {
                throw new InvalidDataException($"«{relativePath}» ocupa {stream.Length} bytes y el tope es {maxBytes}.");
            }

            var content = new byte[stream.Length];
            stream.ReadExactly(content);
            return content;
        }
    }

    public ConfigFileContent ReadConfigFile(ConfigFile file)
    {
        lock (_turn)
        {
            SafeFileHandle handle;
            try
            {
                handle = SafePath.OpenFile(Path, file.Current.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
            {
                return new ConfigFileContent(Exists: false, IsReadOnly: false, IsLink: false, TooLarge: false, default);
            }
            catch (UnsafePathException)
            {
                return new ConfigFileContent(Exists: true, IsReadOnly: false, IsLink: true, TooLarge: false, default);
            }

            using (handle)
            {
                var isReadOnly = IsReadOnly(handle);
                using var stream = new FileStream(handle, FileAccess.Read, 0);
                if (stream.Length > file.MaxBytes)
                {
                    return new ConfigFileContent(Exists: true, isReadOnly, IsLink: false, TooLarge: true, default);
                }

                var content = new byte[stream.Length];
                stream.ReadExactly(content);
                return new ConfigFileContent(Exists: true, isReadOnly, IsLink: false, TooLarge: false, content);
            }
        }
    }

    public string Sha256Of(string relativePath)
    {
        using var handle = SafePath.OpenFile(Path, relativePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var stream = new FileStream(handle, FileAccess.Read, BufferSize);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public IReadOnlyList<ObservedFile> ListFiles(string relativeDirectory)
    {
        string directory;
        try
        {
            using var handle = SafePath.Open(Path, relativeDirectory, FileMode.Open, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll,
                Native.FileSystem.BackupSemantics);
            directory = Native.FileSystem.FinalPath(handle);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
        {
            return [];
        }

        var files = new List<ObservedFile>();
        List(directory, relativeDirectory.TrimEnd('/'), files);
        return files;
    }

    public Identity CopyIn(string source, string relativePath, out string sha256)
    {
        CheckWritable(relativePath);
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
        SafePath.ContainedPath(Path, relativePath, createParents: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            using var output = new FileStream(SafePath.OpenFile(Path, relativePath, FileMode.CreateNew, FileAccess.Write, FileShare.None), FileAccess.Write, 0);
            var buffer = new byte[BufferSize];
            int read;
            while ((read = input.Read(buffer)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                output.Write(buffer, 0, read);
            }

            output.Flush(flushToDisk: true);
        }
        catch (IOException exception) when ((exception.HResult & 0xFFFF) is Native.FileSystem.ErrorDiskFull or Native.FileSystem.ErrorHandleDiskFull)
        {
            if (IdentityOf(relativePath) is { } partial)
            {
                DeleteIfUnchanged(relativePath, partial);
            }

            throw new NotEnoughSpaceException(Math.Max(1, input.Length - Native.FileSystem.AvailableBytes(Path)), Path);
        }

        sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
        return IdentityOf(relativePath) ?? throw new FileNotFoundException("La copia desapareció al cerrarla.", relativePath);
    }

    public (string Sha256, bool Reused) CopyOut(string relativePath, string destination, Identity expected)
    {
        CheckPermission(WriteScope.Mods);
        var target = System.IO.Path.GetFullPath(destination);
        CheckOutsideInstallation(target);
        if (Reason(System.IO.Path.GetDirectoryName(target) ?? target, [.. _userSteamRoots, .. _alsoSteamRoots]) is { } destinationReason)
        {
            throw new RealInstallationWriteException(destinationReason);
        }

        using var source = SafePath.OpenFile(Path, relativePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        CheckUnchanged(source, relativePath, expected);
        using var input = new FileStream(source, FileAccess.Read, BufferSize);
        if (File.Exists(target))
        {
            var existing = HashOf(target);
            var current = Convert.ToHexStringLower(SHA256.HashData(input));
            CheckUnchanged(source, relativePath, expected);
            return existing == current ? (current, true) : throw new Core.Deployment.ForeignContent.DestinationOccupiedException(target);
        }

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        var temporary = target + DurableFile.TemporarySuffix;
        File.Delete(temporary);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using (var output = new FileStream(temporary, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 0,
            PreallocationSize = input.Length,
        }))
        {
            var buffer = new byte[BufferSize];
            int read;
            while ((read = input.Read(buffer)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                output.Write(buffer, 0, read);
            }

            output.Flush(flushToDisk: true);
        }

        try
        {
            CheckUnchanged(source, relativePath, expected);
            DurableFile.Move(temporary, target);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }

        return (Convert.ToHexStringLower(hash.GetHashAndReset()), false);
    }

    public Task<RecycledOriginal> RecycleOriginalAsync(string relativePath, Func<Sha256, Task<bool>> isStored, CancellationToken cancellationToken) =>
        RecycleAsync(relativePath, async stream => await isStored(Sha256.FromHash(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false));

    public Task<RecycledOriginal> RecycleShownAsync(ShownFile file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RecycleAsync(file.Path, stream =>
        {
            var now = IdentityOf(stream.SafeFileHandle);
            return Task.FromResult(now.Size == file.Size && now.LastWriteUtc == file.ModifiedAt);
        });
    }

    private async Task<RecycledOriginal> RecycleAsync(string relativePath, Func<FileStream, Task<bool>> accepts)
    {
        CheckPermission(WriteScope.Mods);
        if (!relativePath.Contains('/', StringComparison.Ordinal) || relativePath.StartsWith("froglock_", StringComparison.OrdinalIgnoreCase)
            || !relativePath.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"«{relativePath}» no es un VPK de otro gestor.", nameof(relativePath));
        }

        try
        {
            using var handle = SafePath.OpenFile(Path, relativePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var stream = new FileStream(handle, FileAccess.Read, BufferSize);
            await using (stream.ConfigureAwait(false))
            {
                var size = stream.Length;
                var recycled = await accepts(stream).ConfigureAwait(false)
                    && Native.RecycleBin.Send(SafePath.ContainedPath(Path, relativePath, createParents: false)) is not null;
                return new RecycledOriginal(recycled ? OriginalFate.Recycled : OriginalFate.Kept, size);
            }
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
        {
            return new RecycledOriginal(OriginalFate.Gone, 0);
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return new RecycledOriginal(OriginalFate.Kept, 0);
        }
    }

    public void Write(string relativePath, ReadOnlySpan<byte> content)
    {
        CheckWritable(relativePath);
        var path = SafePath.ContainedPath(Path, relativePath, createParents: true);
        lock (_turn)
        {
            DurableFile.Write(path, content);
        }
    }

    public FileStream OpenAppend(string relativePath)
    {
        CheckWritable(relativePath);
        var stream = new FileStream(SafePath.OpenFile(Path, relativePath, FileMode.Open, FileAccess.Write, FileShare.Read), FileAccess.Write, 0);
        stream.Seek(0, SeekOrigin.End);
        return stream;
    }

    public void Move(string from, string to, Identity? expected)
    {
        CheckWritable(from);
        CheckWritable(to);
        using (var source = SafePath.Open(Path, from, FileMode.Open, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, 0))
        {
            if (expected is { } identity && IdentityOf(source) != identity)
            {
                throw new IOException($"«{from}» ya no es el archivo registrado: cambió fuera de FrogLock. No se mueve.");
            }
        }

        DurableFile.Move(SafePath.ContainedPath(Path, from, createParents: false), SafePath.ContainedPath(Path, to, createParents: true));
    }

    public bool DeleteIfUnchanged(string relativePath, Identity identity)
    {
        CheckWritable(relativePath);
        SafeFileHandle handle;
        try
        {
            handle = SafePath.Open(Path, relativePath, FileMode.Open, Native.FileSystem.Delete | Native.FileSystem.ReadAttributes,
                Native.FileSystem.ShareReadDelete, 0);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
        {
            return true;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == Native.FileSystem.ErrorSharingViolation)
        {
            return false;
        }
        catch (UnsafePathException)
        {
            return false;
        }

        using (handle)
        {
            if (IdentityOf(handle) != identity)
            {
                return false;
            }

            Native.FileSystem.MarkForDeletion(handle);
            return true;
        }
    }

    public void RemoveEmptyFolders(string relativeDirectory)
    {
        CheckWritable(relativeDirectory + "/");
        string directory;
        try
        {
            using var handle = SafePath.Open(Path, relativeDirectory, FileMode.Open, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll,
                Native.FileSystem.BackupSemantics);
            directory = Native.FileSystem.FinalPath(handle);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
        {
            return;
        }

        RemoveEmpty(new DirectoryInfo(directory));
    }

    public void ReplaceGameInfo(string replacement, string backup)
    {
        CheckPermission(WriteScope.Mods);
        Replace(GameInfo, replacement, backup);
    }

    public void ReplaceConfigFile(ConfigFile file, string replacement, string backup)
    {
        CheckPermission(WriteScope.Config);
        Replace(file.Current.Path, replacement, backup);
    }

    private void Replace(string target, string replacement, string backup)
    {
        CheckWritable(replacement);
        CheckWritable(backup);
        if (IdentityOf(backup) is not null)
        {
            throw new IOException($"«{backup}» ya existe: no se sustituye «{target}» encima de otra copia.");
        }

        SafePath.Open(Path, target, FileMode.Open, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, 0).Dispose();
        var current = SafePath.ContainedPath(Path, target, createParents: false);
        var displaced = SafePath.ContainedPath(Path, backup, createParents: true);
        lock (_turn)
        {
            try
            {
                AtomicReplace.Replace(current, SafePath.ContainedPath(Path, replacement, createParents: false), displaced);
            }
            catch (Win32Exception exception) when (exception.NativeErrorCode == Native.FileSystem.ErrorUnableToMoveReplacement2)
            {
                Native.FileSystem.MoveWriteThrough(displaced, current, replaceExisting: false);
                throw new IOException($"No se pudo poner el nuevo «{target}» y se devolvió el anterior: {exception.Message}", exception);
            }
        }
    }

    public void PlaceConfigFile(ConfigFile file, string from)
    {
        CheckPermission(WriteScope.Config);
        CheckWritable(from);
        DurableFile.Move(SafePath.ContainedPath(Path, from, createParents: false), SafePath.ContainedPath(Path, file.Current.Path, createParents: true));
    }

    public void PutAutoexecBack(string displaced, string sha256)
    {
        CheckPermission(WriteScope.Config);
        CheckWritable(displaced);
        lock (_turn)
        {
            FileStream? current;
            try
            {
                current = new FileStream(
                    SafePath.Open(Path, ConfigFile.Autoexec.Current.Path, FileMode.Open, Native.FileSystem.GenericRead | Native.FileSystem.Delete, Native.FileSystem.ShareReadDelete, 0),
                    FileAccess.Read, BufferSize);
            }
            catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorFileNotFound or Native.FileSystem.ErrorPathNotFound)
            {
                current = null;
            }
            catch (UnsafePathException)
            {
                return;
            }

            using (current)
            {
                if (current is not null && (IsReadOnly(current.SafeFileHandle) || Convert.ToHexStringLower(SHA256.HashData(current)) != sha256))
                {
                    return;
                }

                using var held = SafePath.Open(Path, displaced, FileMode.Open, Native.FileSystem.Delete | Native.FileSystem.ReadAttributes, Native.FileSystem.ShareReadDelete, 0);
                var from = SafePath.ContainedPath(Path, displaced, createParents: false);
                var to = SafePath.ContainedPath(Path, ConfigFile.Autoexec.Current.Path, createParents: true);
                if (current is not null)
                {
                    Native.FileSystem.DeleteFreeingName(current.SafeFileHandle);
                    current.Dispose();
                }

                try
                {
                    DurableFile.Move(from, to);
                }
                catch (Win32Exception exception) when (exception.NativeErrorCode == Native.FileSystem.ErrorAlreadyExists)
                {
                }
            }
        }
    }

    public SafeFileHandle? TryOpenExclusive(string relativePath)
    {
        CheckWritable(relativePath);
        SafePath.ContainedPath(Path, relativePath, createParents: true);
        try
        {
            return SafePath.OpenFile(Path, relativePath, FileMode.OpenOrCreate, FileAccess.Read, FileShare.None);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == Native.FileSystem.ErrorSharingViolation)
        {
            return null;
        }
    }

    public void RestoreGameInfo(string from)
    {
        CheckPermission(WriteScope.Mods);
        CheckWritable(from);
        DurableFile.Move(SafePath.ContainedPath(Path, from, createParents: false), SafePath.ContainedPath(Path, GameInfo, createParents: false));
    }

    private void CheckPermission(WriteScope? needed)
    {
        if (_realInstallation is { } reason)
        {
            throw new RealInstallationWriteException(reason);
        }

        if (needed is not null && _onlyScope is not null && needed != _onlyScope)
        {
            throw new RealInstallationWriteException($"No se escribió nada en «{Path}»: el permiso de {_onlyScope} del jugador no abre lo de {needed}.");
        }
    }

    private void CheckWritable(string relativePath)
    {
        CheckPermission(relativePath.StartsWith(StateFolder + "/", StringComparison.OrdinalIgnoreCase) ? null : WriteScope.Mods);
        if (!IsOwned(relativePath))
        {
            throw new ArgumentException($"«{relativePath}» no es una ruta de FrogLock: solo se escribe en froglock_global, froglock_addonsNN y froglock_state.", nameof(relativePath));
        }
    }

    private void CheckOutsideInstallation(string target)
    {
        var installation = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(Path)) ?? Path;
        var existing = System.IO.Path.GetDirectoryName(target);
        while (existing is not null && !Directory.Exists(existing))
        {
            existing = System.IO.Path.GetDirectoryName(existing);
        }

        var finalInstallation = FinalPathOf(installation);
        var candidates = new[] { (target, installation), (existing is null ? target : System.IO.Path.Join(FinalPathOf(existing), System.IO.Path.GetRelativePath(existing, target)), finalInstallation) };
        foreach (var (path, root) in candidates)
        {
            var prefix = System.IO.Path.TrimEndingDirectorySeparator(root) + System.IO.Path.DirectorySeparatorChar;
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || string.Equals(path, root, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"«{target}» está dentro de la instalación de Deadlock. Elige una carpeta fuera de ella.", nameof(target));
            }
        }
    }

    private static string FinalPathOf(string directory)
    {
        using var handle = Native.FileSystem.Open(directory, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, FileMode.Open, Native.FileSystem.BackupSemantics);
        return Native.FileSystem.FinalPath(handle);
    }

    private static void CheckUnchanged(SafeFileHandle source, string relativePath, Identity expected)
    {
        if (IdentityOf(source) != expected)
        {
            throw new IOException($"«{relativePath}» cambió desde que se revisó: no se copia ni se mueve.");
        }
    }

    private static string HashOf(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static bool IsReadOnly(SafeFileHandle handle) => ((FileAttributes)Native.FileSystem.Query(handle).Attributes & FileAttributes.ReadOnly) != 0;

    private static Identity IdentityOf(SafeFileHandle handle)
    {
        var information = Native.FileSystem.Query(handle);
        return new Identity(information.VolumeSerialNumber, information.FileIndex, information.Size, information.LastWriteUtc);
    }

    private static void List(string directory, string relativeDirectory, List<ObservedFile> files)
    {
        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", _everyEntry))
        {
            var relative = relativeDirectory + "/" + entry.Name;
            if ((entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory)
            {
                List(entry.FullName, relative, files);
            }
            else
            {
                var identity = FileSystem.FileIdentity.Of(entry.FullName);
                files.Add(new ObservedFile(relative, new Identity(identity.VolumeSerial, identity.FileId, identity.Size, identity.LastWriteUtc)));
            }
        }
    }

    private static void RemoveEmpty(DirectoryInfo directory)
    {
        foreach (var child in directory.EnumerateDirectories("*", _everyEntry))
        {
            if ((child.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                RemoveEmpty(child);
            }
        }

        try
        {
            directory.Delete(recursive: false);
        }
        catch (IOException)
        {
        }
    }
}

internal sealed class RealInstallationWriteException(string reason) : UnauthorizedAccessException(reason);
