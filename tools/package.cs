#:property PublishAot=false
#:package Microsoft.Data.Sqlite
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

var repository = FindRoot(Environment.CurrentDirectory);
if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
{
    Console.Error.WriteLine("FALLA: el paquete de Windows se construye y se comprueba en Windows 11.");
    return 1;
}

if (Option(args, "--smoke") is { } smokeFolder)
{
    if (!Directory.Exists(smokeFolder))
    {
        Console.Error.WriteLine($"FALLA: no existe la carpeta {smokeFolder}.");
        return 1;
    }

    return Smoke.Run(repository, Path.GetFullPath(smokeFolder)).All(check => check.Pass) ? 0 : 1;
}

if (Option(args, "--signed") is { } signedFolder)
{
    return Release.UseSigned(repository, Path.GetFullPath(signedFolder));
}

if (Option(args, "--draft-release") is { } draftTag)
{
    try
    {
        return Release.Draft(repository, draftTag);
    }
    catch (InvalidOperationException failure)
    {
        Console.Error.WriteLine("FALLA: " + failure.Message);
        return 1;
    }
}

if (Option(args, "--expect-tag") is { } expectedTag && $"v{Release.Version(repository)}" != expectedTag)
{
    Console.Error.WriteLine($"FALLA: la etiqueta {expectedTag} no es la versión de Directory.Build.props, v{Release.Version(repository)}.");
    return 1;
}

var thumbprint = Option(args, "--sign");
var timestamp = Option(args, "--timestamp");
if ((thumbprint is null) != (timestamp is null))
{
    Console.Error.WriteLine("FALLA: --sign y --timestamp van juntos.");
    return 1;
}

try
{
    return Build(repository, thumbprint, timestamp);
}
catch (InvalidOperationException failure)
{
    Console.Error.WriteLine("FALLA: " + failure.Message);
    return 1;
}

static int Build(string repository, string? thumbprint, string? timestamp)
{
    var version = Release.Version(repository);
    var commit = Tool.Capture(repository, "git", "rev-parse", "HEAD").Trim();
    var clean = Tool.Capture(repository, "git", "status", "--porcelain").Trim().Length == 0;
    var name = $"FrogLock-{version}-win-x64";
    var output = Path.Combine(repository, "artifacts", "package");
    var package = Path.Combine(output, name);
    var setup = Path.Combine(output, "setup");
    Console.WriteLine($"==> {name} desde {commit[..12]}{(clean ? "" : " con cambios sin confirmar")}");

    Files.DeleteDirectory(output);
    foreach (var project in Directory.EnumerateDirectories(Path.Combine(repository, "src"))
        .Concat(Directory.EnumerateDirectories(Path.Combine(repository, "third_party")))
        .Append(Path.Combine(repository, "tools", "FrogLock.Setup")))
    {
        Files.DeleteDirectory(Path.Combine(project, "bin"));
        Files.DeleteDirectory(Path.Combine(project, "obj"));
    }

    string[] publish = ["-c", "Release", "-r", "win-x64", "--self-contained", "-p:ContinuousIntegrationBuild=true", "-p:DebugType=none"];
    Tool.Step(repository, "Publicar la app y el worker (carpeta self-contained, ReadyToRun, sin single-file ni trimming)",
        ["publish", "src/FrogLock.Desktop/FrogLock.Desktop.csproj", .. publish, "-p:PublishReadyToRun=true", "-o", package]);
    Tool.Step(repository, "Publicar el instalador", ["publish", "tools/FrogLock.Setup/FrogLock.Setup.csproj", .. publish, "-o", setup]);
    File.Copy(Path.Combine(setup, "FrogLock.Setup.exe"), Path.Combine(package, "FrogLock.Setup.exe"));
    Files.DeleteDirectory(setup);
    foreach (var notice in Smoke.Notices)
    {
        File.Copy(Path.Combine(repository, notice), Path.Combine(package, notice));
    }

    var signing = thumbprint is null
        ? "Sin ejecutar: no hay certificado de firma de código (--sign <huella> --timestamp <url>). El paquete sale sin firmar y SmartScreen avisará al abrirlo."
        : Signing.Sign(package, thumbprint, timestamp!);
    Console.WriteLine($"==> Firma: {signing}");

    var files = Checksums.Write(package);
    var smoke = Smoke.Run(repository, package);
    if (!smoke.All(check => check.Pass))
    {
        Console.Error.WriteLine("FALLA: la batería de humo no pasa sobre el paquete. No se comprime.");
        return 1;
    }

    var zip = Path.Combine(output, name + ".zip");
    var committed = DateTimeOffset.Parse(Tool.Capture(repository, "git", "log", "-1", "--format=%cI").Trim(), CultureInfo.InvariantCulture);
    using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
    {
        foreach (var file in Files.Relative(package))
        {
            var entry = archive.CreateEntry($"{name}/{file}", CompressionLevel.Optimal);
            entry.LastWriteTime = committed;
            using var target = entry.Open();
            using var source = File.OpenRead(Path.Combine(package, file));
            source.CopyTo(target);
        }
    }

    var zipHash = Checksums.Hash(zip);
    File.WriteAllText(zip + ".sha256", $"{zipHash}  {Path.GetFileName(zip)}\n");

    var setupExe = Path.Combine(output, name + "-Setup.exe");
    Bundle.Write(Path.Combine(package, "FrogLock.Setup.exe"), zip, setupExe);
    if (thumbprint is not null)
    {
        Signing.SignFiles([setupExe], thumbprint, timestamp!);
    }

    var bundled = Bundle.Check(setupExe, zip, zipHash);
    Console.WriteLine($"    {(bundled.Pass ? "Pasa" : "FALLA")} · {bundled.Name}: {bundled.Detail}");
    smoke.Add(bundled);
    if (!bundled.Pass)
    {
        Console.Error.WriteLine("FALLA: el Setup.exe no lleva el paquete o no arranca.");
        return 1;
    }

    var setupHash = Checksums.Hash(setupExe);
    File.WriteAllText(setupExe + ".sha256", $"{setupHash}  {Path.GetFileName(setupExe)}\n");
    Release.WriteNotes(output, version, commit, zipHash, setupHash, thumbprint is null ? Release.Signature.None : Release.Signature.Own);
    var runtime = Smoke.RuntimeVersion(Path.Combine(package, "FrogLock.Desktop.runtimeconfig.json"));
    Sbom.Write(Path.Combine(output, name + ".spdx.json"), repository, package, name, version, commit);
    var release = new JsonObject
    {
        ["name"] = name,
        ["version"] = version,
        ["commit"] = commit,
        ["workingTreeClean"] = clean,
        ["builtAtUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
        ["toolchain"] = new JsonObject
        {
            ["sdk"] = Tool.Capture(repository, "dotnet", "--version").Trim(),
            ["runtime"] = runtime,
            ["os"] = RuntimeInformation.OSDescription,
        },
        ["signing"] = signing,
        ["files"] = files.Count,
        ["bytes"] = files.Sum(file => new FileInfo(Path.Combine(package, file)).Length),
        ["zip"] = new JsonObject { ["file"] = Path.GetFileName(zip), ["sha256"] = zipHash, ["bytes"] = new FileInfo(zip).Length },
        ["setup"] = new JsonObject { ["file"] = Path.GetFileName(setupExe), ["sha256"] = setupHash, ["bytes"] = new FileInfo(setupExe).Length },
        ["smoke"] = new JsonArray(smoke.Select(check => (JsonNode)new JsonObject { ["check"] = check.Name, ["pass"] = check.Pass, ["detail"] = check.Detail }).ToArray()),
    };
    File.WriteAllText(Path.Combine(output, name + ".release.json"), release.ToJsonString(Files.Json) + "\n");
    Console.WriteLine($"OK: {Path.GetRelativePath(repository, zip)} ({new FileInfo(zip).Length / 1_048_576.0:F1} MiB, SHA-256 {zipHash}).");
    Console.WriteLine($"OK: {Path.GetRelativePath(repository, setupExe)} ({new FileInfo(setupExe).Length / 1_048_576.0:F1} MiB, SHA-256 {setupHash}).");
    return 0;
}

static string? Option(string[] args, string name)
{
    var at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}

static string FindRoot(string from)
{
    for (var directory = new DirectoryInfo(from); directory is not null; directory = directory.Parent)
    {
        if (File.Exists(Path.Combine(directory.FullName, "FrogLock.slnx")))
        {
            return directory.FullName;
        }
    }

    throw new InvalidOperationException("FrogLock.slnx not found above " + from);
}

internal static class Tool
{
    public static void Step(string workingDirectory, string name, string[] arguments)
    {
        Console.WriteLine($"==> {name}: dotnet {string.Join(' ', arguments)}");
        using var process = Process.Start(Start(workingDirectory, "dotnet", arguments)) ?? throw new InvalidOperationException("dotnet did not start");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"«{name}» terminó con código {process.ExitCode}.");
        }
    }

    public static void Run(string workingDirectory, string program, string[] arguments)
    {
        using var process = Process.Start(Start(workingDirectory, program, arguments)) ?? throw new InvalidOperationException(program + " did not start");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{program} {string.Join(' ', arguments)} terminó con código {process.ExitCode}.");
        }
    }

    public static string Capture(string workingDirectory, string program, params string[] arguments)
    {
        var start = Start(workingDirectory, program, arguments);
        start.RedirectStandardOutput = true;
        using var process = Process.Start(start) ?? throw new InvalidOperationException(program + " did not start");
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? text : throw new InvalidOperationException($"{program} {string.Join(' ', arguments)} terminó con código {process.ExitCode}.");
    }

    private static ProcessStartInfo Start(string workingDirectory, string program, string[] arguments)
    {
        var start = new ProcessStartInfo(program) { WorkingDirectory = workingDirectory, UseShellExecute = false };
        start.Environment["AVALONIA_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }
}

internal static class Files
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");

    public static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    public static List<string> Relative(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];
}

internal static class Checksums
{
    public const string FileName = "SHA256SUMS";

    public static List<string> Write(string folder)
    {
        var files = Files.Relative(folder).Where(file => file != FileName).ToList();
        File.WriteAllText(Path.Combine(folder, FileName), string.Concat(files.Select(file => $"{Hash(Path.Combine(folder, file))}  {file}\n")));
        return files;
    }

    public static string? Mismatch(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
        {
            return $"falta {FileName}";
        }

        var lines = File.ReadLines(path).Where(line => line.Length > 0).ToList();
        if (lines.FirstOrDefault(line => line.Length < 67 || line[64..66] != "  ") is { } unreadable)
        {
            return $"línea ilegible en {FileName}: «{unreadable}»";
        }

        var listed = lines.ToDictionary(line => line[66..], line => line[..64], StringComparer.Ordinal);
        foreach (var file in Files.Relative(folder).Where(file => file != FileName))
        {
            if (!listed.Remove(file, out var expected))
            {
                return $"{file} no figura en {FileName}";
            }

            if (Hash(Path.Combine(folder, file)) != expected)
            {
                return $"{file} no coincide con su huella";
            }
        }

        return listed.Keys.FirstOrDefault() is { } missing ? $"falta {missing}" : null;
    }

    public static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
    }
}

internal static class Smoke
{
    public static readonly string[] Notices = ["LICENSE", "NOTICE", "THIRD-PARTY-LICENSES.md"];

    private static readonly Version _minimumRuntime = new(10, 0, 14);
    private static readonly Version _minimumSqlite = new(3, 51, 3);
    private static readonly TimeSpan _windowTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _isolationTimeout = TimeSpan.FromSeconds(120);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr LibVersion();

    public static List<(string Name, bool Pass, string Detail)> Run(string repository, string folder)
    {
        Console.WriteLine($"==> Batería de humo sobre {folder}");
        var checks = new List<(string Name, bool Pass, string Detail)>();
        void Record(string name, bool pass, string detail)
        {
            checks.Add((name, pass, detail));
            Console.WriteLine($"    {(pass ? "Pasa" : "FALLA")} · {name}: {detail}");
        }

        var missing = Notices.Where(notice => !File.Exists(Path.Combine(folder, notice))
            || !File.ReadAllBytes(Path.Combine(folder, notice)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(repository, notice)))).ToList();
        Record("Licencias y avisos", missing.Count == 0, missing.Count == 0 ? string.Join(", ", Notices) + ", iguales a los del repositorio" : "faltan o difieren: " + string.Join(", ", missing));

        var app = RuntimeVersion(Path.Combine(folder, "FrogLock.Desktop.runtimeconfig.json"));
        var worker = RuntimeVersion(Path.Combine(folder, "worker", "FrogLock.PackageWorker.runtimeconfig.json"));
        var folderForm = File.Exists(Path.Combine(folder, "FrogLock.Desktop.dll")) && File.Exists(Path.Combine(folder, "System.Private.CoreLib.dll"))
            && File.Exists(Path.Combine(folder, "worker", "FrogLock.PackageWorker.dll")) && File.Exists(Path.Combine(folder, "worker", "System.Private.CoreLib.dll"));
        var withoutReadyToRun = Directory.EnumerateFiles(folder, "FrogLock.*.dll", SearchOption.AllDirectories)
            .Where(file => !file.EndsWith(".resources.dll", StringComparison.Ordinal) && !ReadyToRun(file))
            .Select(file => Path.GetRelativePath(folder, file)).Order(StringComparer.Ordinal).ToList();
        Record("Carpeta self-contained", folderForm && withoutReadyToRun.Count == 0 && AtLeast(app, _minimumRuntime) && AtLeast(worker, _minimumRuntime),
            (folderForm ? "ensamblados sueltos en la app y en worker\\" : "faltan ensamblados sueltos o el runtime en la app o en worker\\")
            + (withoutReadyToRun.Count == 0 ? "; los propios, con ReadyToRun" : "; sin ReadyToRun: " + string.Join(", ", withoutReadyToRun))
            + $"; runtime {app ?? "?"} y {worker ?? "?"} (mínimo {_minimumRuntime})");

        var mismatch = Checksums.Mismatch(folder);
        Record("Sumas", mismatch is null, mismatch ?? $"{Files.Relative(folder).Count - 1} archivos coinciden con {Checksums.FileName}");

        var traces = BuildMachinePaths(repository, folder);
        Record("Sin rutas del equipo que compila", traces.Count == 0, traces is [var first, ..]
            ? $"{traces.Count} archivos nombran la carpeta del usuario o la del repositorio, por ejemplo {first}"
            : "ningún archivo nombra la carpeta del usuario ni la del repositorio");

        var sqlite = SqliteVersion(Path.Combine(folder, "e_sqlite3.dll"));
        Record("SQLite de la carpeta", AtLeast(sqlite, _minimumSqlite), $"e_sqlite3.dll da {sqlite ?? "?"} (mínimo {_minimumSqlite})");

        RunSetup(Path.Combine(folder, "FrogLock.Setup.exe"), "Instalador", Record);
        RunApp(folder, Record);
        return checks;
    }

    public static void RunSetup(string setup, string check, Action<string, bool, string> record)
    {
        var start = new ProcessStartInfo(setup) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8 };
        start.ArgumentList.Add("--quiet");
        start.ArgumentList.Add("--sin-esta-opcion");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("FrogLock.Setup.exe did not start");
        var error = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        var finished = process.WaitForExit(_windowTimeout);
        var usage = finished ? error.Result.Trim() : "";
        var size = new FileInfo(setup).Length / (1024.0 * 1024.0);
        record(check, finished && process.ExitCode == 1 && usage.Contains("--uninstall", StringComparison.Ordinal),
            finished
                ? $"{Path.GetFileName(setup)} ({size.ToString("0.0", CultureInfo.InvariantCulture)} MiB) arranca sin ventana y rechaza un argumento desconocido con código {process.ExitCode}: «{usage}»"
                : $"{Path.GetFileName(setup)} no terminó en {_windowTimeout.TotalSeconds} s");
        if (!finished)
        {
            process.Kill();
        }
    }

    public static string? RuntimeVersion(string runtimeConfig) =>
        File.Exists(runtimeConfig)
            ? JsonNode.Parse(File.ReadAllText(runtimeConfig))?["runtimeOptions"]?["includedFrameworks"]?[0]?["version"]?.GetValue<string>()
            : null;

    private static bool AtLeast(string? version, Version minimum) => Version.TryParse(version, out var parsed) && parsed >= minimum;

    private static bool ReadyToRun(string assembly)
    {
        using var reader = new PEReader(File.OpenRead(assembly));
        return reader.PEHeaders.CorHeader?.ManagedNativeHeaderDirectory.Size > 0;
    }

    private static List<string> BuildMachinePaths(string repository, string folder)
    {
        var needles = new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), repository }
            .SelectMany(path => new[] { Encoding.ASCII.GetBytes(path), Encoding.Unicode.GetBytes(path) })
            .ToList();
        return [.. Files.Relative(folder).Where(file =>
        {
            var bytes = File.ReadAllBytes(Path.Combine(folder, file));
            return needles.Any(needle => bytes.AsSpan().IndexOf(needle) >= 0);
        })];
    }

    private static string? SqliteVersion(string library)
    {
        if (!File.Exists(library))
        {
            return null;
        }

        var handle = NativeLibrary.Load(library);
        try
        {
            var version = Marshal.GetDelegateForFunctionPointer<LibVersion>(NativeLibrary.GetExport(handle, "sqlite3_libversion"));
            return Marshal.PtrToStringUTF8(version());
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    private static void RunApp(string folder, Action<string, bool, string> record)
    {
        var executable = Path.Combine(folder, "FrogLock.Desktop.exe");
        if (!File.Exists(executable))
        {
            record("Ventana", false, "no hay FrogLock.Desktop.exe en la carpeta");
            return;
        }

        var data = Directory.CreateTempSubdirectory("froglock-smoke-").FullName;
        var catalog = Directory.CreateDirectory(Path.Combine(data, "empty-catalog")).FullName;
        File.WriteAllText(Path.Combine(catalog, "mod-index.json"), """{"_aRecords":[]}""");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = folder };
        start.ArgumentList.Add("--data-root");
        start.ArgumentList.Add(data);
        start.ArgumentList.Add("--catalog-fixtures");
        start.ArgumentList.Add(catalog);
        foreach (var variable in start.Environment.Keys.Where(key => key.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(variable);
        }

        var clock = Stopwatch.StartNew();
        using var app = Process.Start(start) ?? throw new InvalidOperationException("FrogLock.Desktop.exe did not start");
        try
        {
            while (clock.Elapsed < _windowTimeout && !app.HasExited && app.MainWindowHandle == IntPtr.Zero)
            {
                Thread.Sleep(100);
                app.Refresh();
            }

            var window = !app.HasExited && app.MainWindowHandle != IntPtr.Zero;
            record("Ventana", window, window ? $"«{app.MainWindowTitle}» a los {clock.Elapsed.TotalSeconds.ToString("F1", Files.Spanish)} s del arranque" : "no apareció en " + _windowTimeout.TotalSeconds + " s");

            var isolation = window ? WaitForIsolation(Path.Combine(data, "library.db"), app) : null;
            record("library.db", isolation is not null, isolation is not null ? "abierta con sus migraciones por la app de la carpeta" : "la app no la abrió o no guardó el autotest");
            record("Autotest de aislamiento", isolation is { FailedCheck: null },
                isolation is null ? "sin resultado en " + _isolationTimeout.TotalSeconds + " s"
                : isolation.Value.FailedCheck is null ? $"disponible: {isolation.Value.Mechanism}, worker de la carpeta en el AppContainer"
                : $"no disponible en {isolation.Value.FailedCheck}: {isolation.Value.Reason}");

            app.CloseMainWindow();
            var background = !app.WaitForExit(TimeSpan.FromSeconds(3));
            record("Segundo plano", background, background ? "sigue en marcha tras cerrar la ventana" : $"terminó al cerrar la ventana, con código {app.ExitCode}");
            start.ArgumentList.Add("--quit");
            using (var quit = Process.Start(start))
            {
                quit?.WaitForExit(TimeSpan.FromSeconds(30));
            }

            var closed = app.WaitForExit(TimeSpan.FromSeconds(30));
            record("Cierre", closed && app.ExitCode == 0, closed ? $"código {app.ExitCode}" : "no terminó en 30 s tras pedirle que salga");
        }
        finally
        {
            if (!app.HasExited)
            {
                app.Kill(entireProcessTree: true);
                app.WaitForExit();
            }

            DeleteWithRetry(data);
        }
    }

    private static (string? FailedCheck, string Mechanism, string Reason)? WaitForIsolation(string database, Process app)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < _isolationTimeout && !app.HasExited)
        {
            if (File.Exists(database))
            {
                try
                {
                    using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT failed_check, mechanism, reason FROM isolation_check WHERE id = 1;";
                    using var reader = command.ExecuteReader();
                    if (reader.Read())
                    {
                        return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetString(1), reader.GetString(2));
                    }
                }
                catch (SqliteException)
                {
                }
            }

            Thread.Sleep(500);
        }

        return null;
    }

    private static void DeleteWithRetry(string folder)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Files.DeleteDirectory(folder);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(500);
            }
        }
    }
}

internal static class Signing
{
    public static string Sign(string package, string thumbprint, string timestamp)
    {
        var own = Directory.EnumerateFiles(package, "FrogLock.*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is ".exe" or ".dll").Order(StringComparer.Ordinal).ToList();
        SignFiles(own, thumbprint, timestamp);
        return $"Firmados y verificados {own.Count} binarios propios con el certificado {thumbprint}.";
    }

    public static void SignFiles(IReadOnlyList<string> files, string thumbprint, string timestamp)
    {
        var signtool = SignTool();
        Run(signtool, ["sign", "/sha1", thumbprint, "/fd", "SHA256", "/tr", timestamp, "/td", "SHA256", .. files]);
        Run(signtool, ["verify", "/pa", .. files]);
    }

    private static string SignTool()
    {
        var kits = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windows Kits", "10", "bin");
        var signtool = Directory.Exists(kits)
            ? Directory.EnumerateFiles(kits, "signtool.exe", SearchOption.AllDirectories).Where(path => path.Contains(@"\x64\", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).LastOrDefault()
            : null;
        if (signtool is null)
        {
            throw new InvalidOperationException("No se encontró signtool.exe del SDK de Windows: no se ha firmado nada.");
        }

        return signtool;
    }

    private static void Run(string signtool, string[] arguments)
    {
        var start = new ProcessStartInfo(signtool) { UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("signtool did not start");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"signtool {arguments[0]} terminó con código {process.ExitCode}.");
        }
    }
}

internal static class Sbom
{
    public static void Write(string path, string repository, string package, string name, string version, string commit)
    {
        var components = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var copies = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var deps in new[] { "FrogLock.Desktop.deps.json", @"worker\FrogLock.PackageWorker.deps.json" })
        {
            var libraries = JsonNode.Parse(File.ReadAllText(Path.Combine(package, deps)))?["libraries"]?.AsObject() ?? [];
            foreach (var (key, value) in libraries)
            {
                if (value?["type"]?.GetValue<string>() is "package" or "runtimepack" && key.Split('/') is [var id, var componentVersion])
                {
                    components[id.Replace("runtimepack.", "", StringComparison.Ordinal)] = componentVersion;
                }
                else if (value?["type"]?.GetValue<string>() == "project" && key.Split('/') is [var copy, var copyVersion]
                    && File.Exists(Path.Combine(repository, "third_party", copy, copy + ".csproj")))
                {
                    copies[copy] = copyVersion;
                }
            }
        }

        var nuget = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var packages = new JsonArray
        {
            new JsonObject
            {
                ["SPDXID"] = "SPDXRef-FrogLock",
                ["name"] = "FrogLock",
                ["versionInfo"] = version,
                ["downloadLocation"] = "NOASSERTION",
                ["filesAnalyzed"] = false,
                ["licenseDeclared"] = "GPL-3.0-or-later",
                ["sourceInfo"] = "commit " + commit,
            },
        };
        var relationships = new JsonArray
        {
            new JsonObject { ["spdxElementId"] = "SPDXRef-DOCUMENT", ["relationshipType"] = "DESCRIBES", ["relatedSpdxElement"] = "SPDXRef-FrogLock" },
        };
        var index = 0;
        foreach (var (id, componentVersion) in components)
        {
            var spdxId = $"SPDXRef-Package-{++index}";
            packages.Add(new JsonObject
            {
                ["SPDXID"] = spdxId,
                ["name"] = id,
                ["versionInfo"] = componentVersion,
                ["downloadLocation"] = $"https://www.nuget.org/packages/{id}/{componentVersion}",
                ["filesAnalyzed"] = false,
                ["licenseDeclared"] = License(nuget, id, componentVersion),
                ["externalRefs"] = new JsonArray(new JsonObject
                {
                    ["referenceCategory"] = "PACKAGE-MANAGER",
                    ["referenceType"] = "purl",
                    ["referenceLocator"] = $"pkg:nuget/{id}@{componentVersion}",
                }),
            });
            relationships.Add(new JsonObject { ["spdxElementId"] = "SPDXRef-FrogLock", ["relationshipType"] = "DEPENDS_ON", ["relatedSpdxElement"] = spdxId });
        }

        foreach (var (id, componentVersion) in copies)
        {
            var spdxId = $"SPDXRef-Package-{++index}";
            var project = System.Xml.Linq.XDocument.Load(Path.Combine(repository, "third_party", id, id + ".csproj"));
            string? Property(string property) => project.Descendants(property).FirstOrDefault()?.Value.Trim();
            packages.Add(new JsonObject
            {
                ["SPDXID"] = spdxId,
                ["name"] = id,
                ["versionInfo"] = componentVersion,
                ["downloadLocation"] = Property("PackageProjectUrl") ?? "NOASSERTION",
                ["filesAnalyzed"] = false,
                ["licenseDeclared"] = Property("PackageLicenseExpression") ?? "NOASSERTION",
                ["sourceInfo"] = $"third_party/{id}, copia recortada: third_party/{id}/CAMBIOS.md",
            });
            relationships.Add(new JsonObject { ["spdxElementId"] = "SPDXRef-FrogLock", ["relationshipType"] = "DEPENDS_ON", ["relatedSpdxElement"] = spdxId });
        }

        var document = new JsonObject
        {
            ["spdxVersion"] = "SPDX-2.3",
            ["dataLicense"] = "CC0-1.0",
            ["SPDXID"] = "SPDXRef-DOCUMENT",
            ["name"] = name,
            ["documentNamespace"] = $"https://spdx.org/spdxdocs/{name}-{commit}",
            ["creationInfo"] = new JsonObject
            {
                ["created"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ["creators"] = new JsonArray("Tool: FrogLock tools/package.cs"),
            },
            ["packages"] = packages,
            ["relationships"] = relationships,
        };
        File.WriteAllText(path, document.ToJsonString(Files.Json) + "\n");
    }

    private static string License(string nuget, string id, string version)
    {
        var lower = id.ToLowerInvariant();
        var nuspec = Path.Combine(nuget, lower, version.ToLowerInvariant(), lower + ".nuspec");
        if (!File.Exists(nuspec))
        {
            return "NOASSERTION";
        }

        var license = System.Xml.Linq.XDocument.Load(nuspec).Descendants().FirstOrDefault(element => element.Name.LocalName == "license");
        return license?.Attribute("type")?.Value == "expression" ? license.Value.Trim() : "NOASSERTION";
    }
}

internal static class Bundle
{
    private const string Marker = "FrogLockPackage1";

    public static void Write(string setup, string zip, string output)
    {
        using var target = File.Create(output);
        using (var source = File.OpenRead(setup))
        {
            source.CopyTo(target);
        }

        long length;
        byte[] hash;
        using (var source = File.OpenRead(zip))
        {
            length = source.Length;
            hash = System.Security.Cryptography.SHA256.HashData(source);
            source.Position = 0;
            source.CopyTo(target);
        }

        target.Write(BitConverter.GetBytes(length));
        target.Write(hash);
        target.Write(Encoding.ASCII.GetBytes(Marker));
    }

    public static (string Name, bool Pass, string Detail) Check(string output, string zip, string zipHash)
    {
        const string name = "Setup.exe con el paquete";
        var marker = Encoding.ASCII.GetBytes(Marker);
        using (var file = File.OpenRead(output))
        {
            var window = (int)Math.Min(1024 * 1024, file.Length);
            var tail = new byte[window];
            file.Seek(-window, SeekOrigin.End);
            file.ReadExactly(tail);
            var at = tail.AsSpan().LastIndexOf(marker);
            if (at < 40)
            {
                return (name, false, $"{Path.GetFileName(output)} no tiene el cierre {Marker}");
            }

            var length = BitConverter.ToInt64(tail, at - 40);
            var hash = Convert.ToHexStringLower(tail.AsSpan(at - 32, 32));
            var start = file.Length - window + at - 40 - length;
            var zipLength = new FileInfo(zip).Length;
            if (length != zipLength || hash != zipHash || start < 0)
            {
                return (name, false, $"el cierre dice {length} bytes y {hash}; el .zip tiene {zipLength} y {zipHash}");
            }

            file.Position = start;
            var buffer = new byte[1024 * 1024];
            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            for (var left = length; left > 0;)
            {
                var read = file.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                sha.AppendData(buffer, 0, read);
                left -= read;
            }

            if (Convert.ToHexStringLower(sha.GetHashAndReset()) != zipHash)
            {
                return (name, false, "los bytes que señala el cierre no son los del .zip");
            }
        }

        var started = (Pass: false, Detail: "");
        Smoke.RunSetup(output, name, (_, pass, detail) => started = (pass, detail));
        var size = new FileInfo(output).Length / 1_048_576.0;
        return (name, started.Pass, started.Pass
            ? $"{Path.GetFileName(output)} ({size.ToString("0.0", CultureInfo.InvariantCulture)} MiB) lleva el .zip entero con su huella y arranca sin ventana"
            : started.Detail);
    }
}

internal static class Release
{
    public enum Signature
    {
        None,
        Own,
        SignPath,
    }

    public static string Version(string repository) =>
        Tool.Capture(repository, "dotnet", "msbuild", "src/FrogLock.Desktop/FrogLock.Desktop.csproj", "-getProperty:Version").Trim();

    public static string Name(string version) => $"FrogLock-{version}-win-x64";

    public static void WriteNotes(string output, string version, string commit, string zipHash, string setupHash, Signature signature)
    {
        var name = Name(version);
        var signing = signature switch
        {
            Signature.SignPath => "The installer is signed. Free code signing provided by SignPath.io, certificate by SignPath Foundation, so Windows names SignPath Foundation as the publisher; FrogLock is developed by FrogSpace Studio. Windows SmartScreen may still warn about a new release until it gains reputation: choose **More info › Run anyway** if you trust this download.",
            Signature.Own => "The installer and FrogLock's own files are signed. Windows SmartScreen may still warn about a new release until it gains reputation: choose **More info › Run anyway** if you trust this download.",
            _ => "The installer is not signed yet, so Windows SmartScreen may warn you. Choose **More info › Run anyway** if you trust this download.",
        };
        var notes = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"## FrogLock {version}")
            .AppendLine()
            .AppendLine("An early alpha of FrogLock, a free and open-source mod manager for Deadlock, developed by FrogSpace Studio. Expect rough edges.")
            .AppendLine()
            .AppendLine("### Install")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"1. Download **`{name}-Setup.exe`**.")
            .AppendLine("2. Open it and choose **Install**. It installs for your Windows user only, without administrator rights.")
            .AppendLine("3. Open FrogLock from the Start menu.")
            .AppendLine()
            .AppendLine(signing)
            .AppendLine()
            .AppendLine("To update, run the newer Setup.exe: it keeps your library and settings. To uninstall, use **Settings › Apps** or the same installer.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Portable: extract **`{name}.zip`** and open `FrogLock.Desktop.exe`, or `FrogLock.Setup.exe` to install from it.")
            .AppendLine()
            .AppendLine("### Requirements")
            .AppendLine()
            .AppendLine("Windows 11 x64 and Deadlock installed through Steam.")
            .AppendLine()
            .AppendLine("### Checksums (SHA-256)")
            .AppendLine()
            .AppendLine("| File | SHA-256 |")
            .AppendLine("| --- | --- |")
            .AppendLine(CultureInfo.InvariantCulture, $"| `{name}-Setup.exe` | `{setupHash}` |")
            .AppendLine(CultureInfo.InvariantCulture, $"| `{name}.zip` | `{zipHash}` |")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Built from commit {commit[..Math.Min(7, commit.Length)]}. FrogLock is not affiliated with or endorsed by Valve.");
        File.WriteAllText(Path.Combine(output, "notes.md"), notes.ToString());
    }

    public static int UseSigned(string repository, string signedFolder)
    {
        var version = Version(repository);
        var name = Name(version);
        var output = Path.Combine(repository, "artifacts", "package");
        var setupExe = Path.Combine(output, name + "-Setup.exe");
        var zip = Path.Combine(output, name + ".zip");
        var signed = Directory.Exists(signedFolder)
            ? Directory.EnumerateFiles(signedFolder, name + "-Setup.exe", SearchOption.AllDirectories).FirstOrDefault()
            : null;
        if (signed is null || !File.Exists(zip))
        {
            Console.Error.WriteLine($"FALLA: no está {name}-Setup.exe en {signedFolder} o falta {name}.zip en {output}: construye primero el paquete.");
            return 1;
        }

        using (var pe = new PEReader(File.OpenRead(signed)))
        {
            if (pe.PEHeaders.PEHeader is not { CertificateTableDirectory.Size: > 0 })
            {
                Console.Error.WriteLine($"FALLA: {signed} no lleva firma de Authenticode.");
                return 1;
            }
        }

        var zipHash = Checksums.Hash(zip);
        var check = Bundle.Check(signed, zip, zipHash);
        Console.WriteLine($"    {(check.Pass ? "Pasa" : "FALLA")} · {check.Name} (firmado): {check.Detail}");
        if (!check.Pass)
        {
            return 1;
        }

        File.Copy(signed, setupExe, overwrite: true);
        var setupHash = Checksums.Hash(setupExe);
        File.WriteAllText(setupExe + ".sha256", $"{setupHash}  {Path.GetFileName(setupExe)}\n");
        var manifest = Path.Combine(output, name + ".release.json");
        var release = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
        release["signing"] = "Setup.exe firmado por SignPath (certificado de SignPath Foundation); los binarios del paquete, sin firmar.";
        release["setup"] = new JsonObject { ["file"] = Path.GetFileName(setupExe), ["sha256"] = setupHash, ["bytes"] = new FileInfo(setupExe).Length };
        File.WriteAllText(manifest, release.ToJsonString(Files.Json) + "\n");
        WriteNotes(output, version, (string?)release["commit"] ?? "", zipHash, setupHash, Signature.SignPath);
        Console.WriteLine($"OK: {Path.GetRelativePath(repository, setupExe)} firmado ({new FileInfo(setupExe).Length / 1_048_576.0:F1} MiB, SHA-256 {setupHash}).");
        return 0;
    }

    public static int Draft(string repository, string tag)
    {
        var version = Version(repository);
        if ($"v{version}" != tag)
        {
            Console.Error.WriteLine($"FALLA: la etiqueta {tag} no es la versión de Directory.Build.props, v{version}.");
            return 1;
        }

        var output = Path.Combine(repository, "artifacts", "package");
        var name = Name(version);
        string[] assets = [$"{name}-Setup.exe", $"{name}-Setup.exe.sha256", $"{name}.zip", $"{name}.zip.sha256"];
        var missing = assets.Append("notes.md").Where(file => !File.Exists(Path.Combine(output, file))).ToList();
        if (missing.Count > 0)
        {
            Console.Error.WriteLine($"FALLA: faltan en {output}: {string.Join(", ", missing)}. Construye primero el paquete.");
            return 1;
        }

        Tool.Run(output, "gh", ["release", "create", tag, "--draft", "--verify-tag", "--title", $"FrogLock {version}", "--notes-file", "notes.md", .. assets]);
        Console.WriteLine($"OK: release {tag} en borrador. Revísala y publícala en GitHub.");
        return 0;
    }
}
