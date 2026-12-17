using System.ComponentModel;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace FrogLock.Infrastructure.FileSystem;

[SupportedOSPlatform("windows")]
internal static class SafePath
{
    public static void CreateDirectory(string root, string relativeDirectory)
    {
        var (current, components) = Resolve(root, relativeDirectory);
        foreach (var component in components)
        {
            current = Path.Join(current, component);
            CheckDirectory(current, create: true);
        }
    }

    public static SafeFileHandle OpenFile(string root, string relativePath, FileMode mode, FileAccess access, FileShare share) =>
        Open(root, relativePath, mode, DesiredAccess(access), (uint)share, Native.FileSystem.OpenReparsePoint);

    public static SafeFileHandle Open(string root, string relativePath, FileMode mode, uint access, uint share, uint flags)
    {
        var leaf = ContainedPath(root, relativePath, createParents: false);
        var handle = Native.FileSystem.Open(leaf, access, share, mode, flags | Native.FileSystem.OpenReparsePoint);
        try
        {
            Confirm(handle, leaf);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public static string ContainedPath(string root, string relativePath, bool createParents)
    {
        var (current, components) = Resolve(root, relativePath);
        foreach (var component in components[..^1])
        {
            current = Path.Join(current, component);
            CheckDirectory(current, createParents);
        }

        return Path.Join(current, components[^1]);
    }

    private static void CheckDirectory(string path, bool create)
    {
        const uint flags = Native.FileSystem.OpenReparsePoint | Native.FileSystem.BackupSemantics;
        SafeFileHandle handle;
        try
        {
            handle = Native.FileSystem.Open(path, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, FileMode.Open, flags);
        }
        catch (Win32Exception exception) when (create && exception.NativeErrorCode == Native.FileSystem.ErrorFileNotFound)
        {
            Directory.CreateDirectory(path);
            handle = Native.FileSystem.Open(path, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, FileMode.Open, flags);
        }

        using (handle)
        {
            Confirm(handle, path);
        }
    }

    private static void Confirm(SafeFileHandle handle, string expected)
    {
        if ((Native.FileSystem.Query(handle).Attributes & Native.FileSystem.AttributeReparsePoint) != 0)
        {
            throw new UnsafePathException(expected, "es un punto de reanálisis (junction o enlace simbólico)");
        }

        var final = Native.FileSystem.FinalPath(handle);
        if (!string.Equals(final, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnsafePathException(expected, $"termina en «{final}»");
        }
    }

    private static (string Root, string[] Components) Resolve(string root, string relativePath)
    {
        var components = relativePath.Split(['/', '\\']);
        if (Path.IsPathRooted(relativePath) || components.Any(IsInvalidComponent))
        {
            throw new ArgumentException($"«{relativePath}» no es una ruta relativa bajo la raíz.", nameof(relativePath));
        }

        using var handle = Native.FileSystem.Open(root, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, FileMode.Open, Native.FileSystem.BackupSemantics);
        return (Native.FileSystem.FinalPath(handle), components);
    }

    private static bool IsInvalidComponent(string component) =>
        component.Length == 0 || component is "." or ".." || component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
        || component.EndsWith('.') || component.EndsWith(' ');

    private static uint DesiredAccess(FileAccess access) =>
        ((access & FileAccess.Read) != 0 ? Native.FileSystem.GenericRead : 0) | ((access & FileAccess.Write) != 0 ? Native.FileSystem.GenericWrite : 0);
}

internal sealed class UnsafePathException(string path, string reason) : IOException($"«{path}» {reason}.")
{
    public string Path { get; } = path;
}
