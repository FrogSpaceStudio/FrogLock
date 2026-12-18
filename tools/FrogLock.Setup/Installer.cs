using System.Globalization;
using Microsoft.Win32;

namespace FrogLock.Setup;

internal static class Installer
{
    public static void Install(string package, Installation installation, string version, Action<int, int>? progress = null)
    {
        var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(package));
        var root = installation.Root;
        if (installation.Is(source))
        {
            throw new SetupRefusedException(Refusal.AlreadyInTarget, root);
        }

        var files = Checksums.Read(source)
            ?? throw new SetupRefusedException(Refusal.MissingChecksums, Checksums.FileName, source);
        var staging = root + ".installing";
        var previous = root + ".previous";
        DeleteOwned(staging);
        DeleteOwned(previous);
        if (Directory.Exists(root) && Checksums.Unlisted(root) is [var foreign, ..] unlisted)
        {
            throw new SetupRefusedException(Refusal.ForeignFilesInTarget, root, unlisted.Count, foreign);
        }

        var bytes = CopyVerified(source, staging, files, progress);
        if (Directory.Exists(root))
        {
            try
            {
                Directory.Move(root, previous);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Directory.Delete(staging, recursive: true);
                throw new SetupRefusedException(Refusal.AppOpen, root);
            }
        }

        Directory.Move(staging, root);
        Shortcut.Create(installation.Shortcut, installation.Executable, root);
        Register(installation, version, bytes);
        try
        {
            DeleteOwned(previous);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static IReadOnlyList<string> Uninstall(Installation installation, Action<int, int>? progress = null)
    {
        var root = installation.Root;
        DeleteOwned(root + ".installing");
        DeleteOwned(root + ".previous");
        var kept = new List<string>();
        if (Directory.Exists(root))
        {
            var files = Checksums.Read(root)
                ?? throw new SetupRefusedException(Refusal.NotAnInstallation, root, Checksums.FileName);

            try
            {
                File.Delete(installation.Executable);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new SetupRefusedException(Refusal.AppOpenUninstall, installation.Executable);
            }

            var done = 0;
            var failed = files.Keys.Where(relative =>
            {
                var deleted = TryDelete(Path.Combine(root, relative));
                progress?.Invoke(++done, files.Count);
                return !deleted;
            }).ToList();
            if (failed is [var first, ..])
            {
                throw new SetupRefusedException(Refusal.FilesNotDeleted, failed.Count, root, first);
            }

            File.Delete(Path.Combine(root, Checksums.FileName));
            DeleteEmptyDirectories(root);
            if (Directory.Exists(root))
            {
                kept.AddRange(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
            }
        }

        if (Shortcut.Target(installation.Shortcut) is { } target && installation.Contains(target))
        {
            File.Delete(installation.Shortcut);
        }

        RemoveLoginStartup(installation);
        Unregister(installation);
        return kept;
    }

    private static void RemoveLoginStartup(Installation installation)
    {
        using var run = Registry.CurrentUser.OpenSubKey(installation.RunKey, writable: true);
        if (run?.GetValue(Installation.RunValue) is string command
            && command.StartsWith($"\"{installation.Executable}\"", StringComparison.OrdinalIgnoreCase))
        {
            run.DeleteValue(Installation.RunValue, throwOnMissingValue: false);
        }
    }

    private static long CopyVerified(string source, string staging, Dictionary<string, string> files, Action<int, int>? progress)
    {
        Directory.CreateDirectory(staging);
        try
        {
            File.Copy(Path.Combine(source, Checksums.FileName), Path.Combine(staging, Checksums.FileName));
            long bytes = 0;
            var copied = 0;
            foreach (var (relative, expected) in files)
            {
                var from = Path.Combine(source, relative);
                if (!File.Exists(from))
                {
                    throw new SetupRefusedException(Refusal.MissingFile, relative, source);
                }

                var to = Path.Combine(staging, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(from, to);
                if (Checksums.Hash(to) != expected)
                {
                    throw new SetupRefusedException(Refusal.ChecksumMismatch, relative, Checksums.FileName);
                }

                bytes += new FileInfo(to).Length;
                progress?.Invoke(++copied, files.Count);
            }

            return bytes;
        }
        catch
        {
            Directory.Delete(staging, recursive: true);
            throw;
        }
    }

    private static void DeleteOwned(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        if (Checksums.Unlisted(folder) is [var foreign, ..])
        {
            throw new SetupRefusedException(Refusal.ForeignFilesInLeftover, folder, foreign);
        }

        Directory.Delete(folder, recursive: true);
    }

    private static bool TryDelete(string file)
    {
        try
        {
            File.Delete(file);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void DeleteEmptyDirectories(string folder)
    {
        foreach (var child in Directory.EnumerateDirectories(folder))
        {
            DeleteEmptyDirectories(child);
        }

        if (!Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
        }
    }

    private static void Register(Installation installation, string version, long bytes)
    {
        using var key = Registry.CurrentUser.CreateSubKey(installation.UninstallKey);
        key.SetValue("DisplayName", "FrogLock");
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", Installation.Publisher);
        key.SetValue("InstallLocation", installation.Root);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        key.SetValue("DisplayIcon", installation.Executable);
        key.SetValue("UninstallString", $"\"{installation.Setup}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{installation.Setup}\" --uninstall --quiet");
        key.SetValue("EstimatedSize", (int)Math.Min(bytes / 1024, int.MaxValue), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void Unregister(Installation installation)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(installation.UninstallKey))
        {
            if (key is null || !installation.Is(key.GetValue("InstallLocation") as string))
            {
                return;
            }
        }

        Registry.CurrentUser.DeleteSubKeyTree(installation.UninstallKey, throwOnMissingSubKey: false);
    }
}
