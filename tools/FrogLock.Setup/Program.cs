using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using FrogLock.Setup.Localization;
using FrogLock.Setup.Wizard;

namespace FrogLock.Setup;

internal static class Program
{
    private const string CopyPrefix = PackageSource.TempPrefix;

    [STAThread]
    public static int Main(string[] args)
    {
        var language = Texts.For(CultureInfo.CurrentUICulture);
        CultureInfo.CurrentUICulture = language.Culture;
        var quiet = args.Contains("--quiet");
        try
        {
            var options = SetupOptions.Parse(args);
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || !Environment.Is64BitOperatingSystem)
            {
                throw new SetupRefusedException(Refusal.NeedsWindows11);
            }

            return Run(options, language);
        }
        catch (SetupRefusedException refused) when (quiet)
        {
            WriteError(refused.Message);
            return 1;
        }
        catch (SetupRefusedException refused)
        {
            var installation = Installation.ForCurrentUser(Installation.RecordedRoot());
            return ShowWindow(new SetupContext(installation, null, Version(), Installation.DataRoot, StartupFailure: refused), language);
        }
        catch (Exception exception) when (quiet && exception is IOException or UnauthorizedAccessException or COMException)
        {
            WriteError(new Texts(language.Culture).Format("Interrupted", exception.Message));
            return 1;
        }
    }

    private static int Run(SetupOptions options, Language language)
    {
        if (options.After is { } parent)
        {
            WaitForExit(parent);
        }

        var installation = Installation.ForCurrentUser(options.Target ?? Installation.RecordedRoot());
        var self = Environment.ProcessPath!;
        if (installation.Contains(self))
        {
            RelaunchFromCopy(self, options);
            return 0;
        }

        DeleteStaleCopies(self);
        var copy = IsCopy(self) ? Path.GetDirectoryName(self) : null;
        var folder = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        using var package = PackageSource.Of(self, folder);
        if (options.Quiet)
        {
            if (options.Uninstall)
            {
                return QuietUninstall(installation, language);
            }

            try
            {
                return QuietInstall(package?.Prepare() ?? folder, installation, language);
            }
            finally
            {
                if (options.Launch && File.Exists(installation.Executable))
                {
                    Launch(installation.Executable);
                }
            }
        }

        return ShowWindow(new SetupContext(installation, package, Version(), Installation.DataRoot, options.Uninstall, copy), language);
    }

    private static int ShowWindow(SetupContext context, Language language)
    {
        var model = new SetupViewModel(context, language, Launch);
        AppBuilder.Configure(() => new SetupApp { Model = model })
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime([]);
        return context.StartupFailure is null ? 0 : 1;
    }

    private static int QuietInstall(string package, Installation installation, Language language)
    {
        var texts = new Texts(language.Culture);
        var version = Version();
        WriteLine(texts.Format("QuietInstalling", version, installation.Root));
        Installer.Install(package, installation, version);
        WriteLine(texts.Format("QuietInstalled", version, installation.Root));
        return 0;
    }

    private static int QuietUninstall(Installation installation, Language language)
    {
        var texts = new Texts(language.Culture);
        var kept = Installer.Uninstall(installation);
        WriteLine(texts.Format("QuietUninstalled", Installation.DataRoot));
        if (kept is [var first, ..])
        {
            WriteLine(texts.Format("DoneKept", kept.Count, first));
        }

        return 0;
    }

    private static void RelaunchFromCopy(string self, SetupOptions options)
    {
        DeleteStaleCopies(self);
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), CopyPrefix + Guid.NewGuid().ToString("N")));
        var copy = Path.Combine(folder.FullName, Installation.SetupExecutable);
        File.Copy(self, copy);
        var start = new ProcessStartInfo(copy) { UseShellExecute = false };
        foreach (var argument in options.WithParent(Environment.ProcessId))
        {
            start.ArgumentList.Add(argument);
        }

        using var finisher = Process.Start(start);
    }

    private static bool IsCopy(string self) =>
        Path.GetDirectoryName(self) is { } folder
        && Path.GetFileName(folder).StartsWith(CopyPrefix, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetDirectoryName(folder), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase);

    private static void DeleteStaleCopies(string self)
    {
        var own = Path.GetDirectoryName(self);
        foreach (var entry in Directory.EnumerateFileSystemEntries(Path.GetTempPath(), CopyPrefix + "*"))
        {
            if (string.Equals(entry, own, StringComparison.OrdinalIgnoreCase) || string.Equals(entry, self, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (Directory.Exists(entry))
                {
                    Directory.Delete(entry, recursive: true);
                }
                else
                {
                    File.Delete(entry);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static void WaitForExit(int parent)
    {
        try
        {
            using var process = Process.GetProcessById(parent);
            process.WaitForExit(TimeSpan.FromSeconds(60));
        }
        catch (ArgumentException)
        {
        }
    }

    private static void Launch(string executable) =>
        Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(executable) })?.Dispose();

    private static string Version() =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    private static void WriteLine(string text)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        output.WriteLine(text);
    }

    private static void WriteError(string text)
    {
        using var error = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false));
        error.WriteLine(text);
    }
}

internal sealed record SetupOptions(bool Quiet, bool Uninstall, string? Target, int? After, bool Launch = false)
{
    public static SetupOptions Parse(string[] args)
    {
        bool quiet = false, uninstall = false, launch = false;
        string? target = null;
        int? after = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--quiet":
                    quiet = true;
                    break;
                case "--uninstall":
                    uninstall = true;
                    break;
                case "--launch":
                    launch = true;
                    break;
                case "--target" when i + 1 < args.Length && Path.IsPathFullyQualified(args[i + 1]):
                    target = args[++i];
                    break;
                case "--after" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var pid):
                    after = pid;
                    i++;
                    break;
                default:
                    throw new SetupRefusedException(Refusal.Usage);
            }
        }

        return new(quiet, uninstall, target, after, launch);
    }

    public IEnumerable<string> WithParent(int parent)
    {
        if (Quiet)
        {
            yield return "--quiet";
        }

        if (Uninstall)
        {
            yield return "--uninstall";
        }

        if (Launch)
        {
            yield return "--launch";
        }

        if (Target is not null)
        {
            yield return "--target";
            yield return Target;
        }

        yield return "--after";
        yield return parent.ToString(CultureInfo.InvariantCulture);
    }
}
