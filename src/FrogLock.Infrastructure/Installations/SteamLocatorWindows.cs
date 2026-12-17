using System.ComponentModel;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security;
using FrogLock.Core.Installations;
using FrogLock.Infrastructure.FileSystem;
using Microsoft.Win32;

namespace FrogLock.Infrastructure.Installations;

[SupportedOSPlatform("windows")]
internal sealed class SteamLocatorWindows(Func<IEnumerable<string>> steamRoots) : ISteamLocator
{
    public const string LibraryFoldersPath = @"steamapps\libraryfolders.vdf";

    public SteamLocatorWindows()
        : this(RegisteredSteamRoots)
    {
    }

    public InstallationScan Scan()
    {
        var installations = new List<GameInstallation>();
        var diagnostics = new List<ScanDiagnostic>();
        foreach (var library in Libraries(steamRoots(), diagnostics))
        {
            var manifestPath = AppManifestReader.PathIn(library);
            if (!File.Exists(manifestPath))
            {
                continue;
            }

            try
            {
                var manifest = AppManifestReader.Read(manifestPath);
                var root = Path.Combine(library, "steamapps", "common", manifest.InstallDir);
                if (!Directory.Exists(root))
                {
                    diagnostics.Add(new ScanDiagnostic(manifestPath, $"Su carpeta, «{root}», no existe."));
                    continue;
                }

                installations.Add(new GameInstallation(root, SteamKind.Native, library, manifest.BuildId, PhysicalId(root)));
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                diagnostics.Add(new ScanDiagnostic(manifestPath, Describe(exception)));
            }
        }

        return new InstallationScan(installations, diagnostics);
    }

    public SteamAppState ReadAppState(GameInstallation installation)
    {
        try
        {
            return AppManifestReader.Read(AppManifestReader.PathIn(installation.Library)).State;
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return SteamAppState.Unknown;
        }
    }

    internal static List<string> LibraryFolders(VdfObject document, string file, List<ScanDiagnostic> diagnostics)
    {
        var root = document.Object("libraryfolders") ?? throw new VdfException(VdfProblem.Malformed, 0, "no tiene el bloque libraryfolders");
        var libraries = new List<string>();
        foreach (var entry in root.Entries.Where(entry => entry.Key.Length > 0 && entry.Key.All(char.IsAsciiDigit)))
        {
            var path = entry.Node switch
            {
                VdfObject library => library.Text("path"),
                VdfText legacy => legacy.Value,
                _ => null,
            };
            if (path is not null && Path.IsPathFullyQualified(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0)
            {
                libraries.Add(path);
            }
            else
            {
                diagnostics.Add(new ScanDiagnostic(file, $"La biblioteca {entry.Key} no tiene una ruta absoluta."));
            }
        }

        return libraries;
    }

    internal static List<string> Libraries(IEnumerable<string> steams, List<ScanDiagnostic> diagnostics)
    {
        var libraries = new List<string>();
        foreach (var steam in steams.Where(Directory.Exists))
        {
            libraries.Add(steam);
            var file = Path.Combine(steam, LibraryFoldersPath);
            if (!File.Exists(file))
            {
                continue;
            }

            try
            {
                libraries.AddRange(LibraryFolders(VdfReader.ReadFile(file), file, diagnostics));
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                diagnostics.Add(new ScanDiagnostic(file, Describe(exception)));
            }
        }

        return libraries.DistinctBy(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static string PhysicalId(string root)
    {
        var identity = FileIdentity.Of(root);
        return string.Create(CultureInfo.InvariantCulture, $"{identity.VolumeSerial:X8}:{identity.FileId:X16}");
    }

    internal static IEnumerable<string> RegisteredSteamRoots()
    {
        (RegistryKey Hive, string Key, string Value)[] sources =
        [
            (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
        ];
        var roots = new List<string>();
        foreach (var (hive, key, value) in sources)
        {
            try
            {
                using var opened = hive.OpenSubKey(key);
                if (opened?.GetValue(value) is string path && Path.IsPathFullyQualified(path))
                {
                    roots.Add(Path.GetFullPath(path));
                }
            }
            catch (Exception exception) when (exception is SecurityException or IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }

        return roots;
    }

    internal static bool IsUnreadable(Exception exception) =>
        exception is VdfException or IOException or UnauthorizedAccessException or Win32Exception;

    private static string Describe(Exception exception) => exception switch
    {
        VdfException rejected => $"Se rechazó: {rejected.Message}.",
        _ => $"No se pudo leer: {exception.Message}",
    };
}
