using System.ComponentModel;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Infrastructure.Inspection.Isolation.Windows;
using FrogLock.Infrastructure.Store;
using Microsoft.Win32.SafeHandles;

namespace FrogLock.Infrastructure.Inspection;

[SupportedOSPlatform("windows")]
internal static partial class WorkerOutputValidator
{
    public const string ResultFileName = "result.json";

    private const int ShownNameLength = 64;

    private static readonly byte[] _vpkSignature = [0x34, 0x12, 0xAA, 0x55];

    public static PackageReport ReadReport(WorkerRun run, string outputDirectory, int policyVersion, bool extraction)
    {
        var names = CheckRun(run, outputDirectory);
        var report = ReadResult(Path.Join(outputDirectory, ResultFileName), IpcJsonContext.Default.PackageReport);
        if (Violation(report, policyVersion, extraction) is { } violation)
        {
            throw Invalid(violation);
        }

        var declared = Outputs(report).Append(ResultFileName).ToHashSet(StringComparer.Ordinal);
        if (names.FirstOrDefault(name => !declared.Contains(name)) is { } extra)
        {
            throw Invalid($"out contiene «{extra}», que {ResultFileName} no declara");
        }

        if (declared.FirstOrDefault(name => !names.Contains(name)) is { } missing)
        {
            throw Invalid($"{ResultFileName} declara «{missing}» y no está en out");
        }

        return report;
    }

    public static VpkIndexReport ReadIndex(WorkerRun run, string outputDirectory, int policyVersion, long setBytes)
    {
        var names = CheckRun(run, outputDirectory);
        var report = ReadResult(Path.Join(outputDirectory, ResultFileName), IpcJsonContext.Default.VpkIndexReport);
        if (IndexViolation(report, policyVersion, setBytes) is { } violation)
        {
            throw Invalid(violation);
        }

        return names.FirstOrDefault(name => name != ResultFileName) is { } extra
            ? throw Invalid($"out contiene «{extra}», que {ResultFileName} no declara")
            : report;
    }

    public static ManagerReport ReadManager(WorkerRun run, string outputDirectory)
    {
        var names = CheckRun(run, outputDirectory);
        var report = ReadResult(Path.Join(outputDirectory, ResultFileName), IpcJsonContext.Default.ManagerReport);
        return ManagerViolation(report) is { } violation ? throw Invalid(violation)
            : names.FirstOrDefault(name => name != ResultFileName) is { } extra ? throw Invalid($"out contiene «{extra}», que {ResultFileName} no declara")
            : report;
    }

    private static string? ManagerViolation(ManagerReport report)
    {
        if (!Enum.IsDefined(report.Verdict) || report.Mods.Any(mod => mod.Section is { } section && !Enum.IsDefined(section)))
        {
            return "los datos del gestor traen un valor no definido";
        }

        if (report.Verdict != ManagerVerdict.Completed && report.Mods.Count + report.Profiles.Count > 0)
        {
            return "unos datos que no se entendieron listan mods";
        }

        if (report.Mods.Count > ManagerLimits.MaxMods || report.Profiles.Count > ManagerLimits.MaxProfiles
            || report.Mods.Any(mod => mod.Files.Count > ManagerLimits.MaxFilesPerMod || mod.Files.Any(file => file.Paths.Count > ManagerLimits.MaxPathsPerFile)))
        {
            return "los datos del gestor pasan de sus topes";
        }

        var keys = report.Mods.Select(mod => mod.Key).ToHashSet(StringComparer.Ordinal);
        if (keys.Count != report.Mods.Count || keys.Any(key => key.Length is 0 or > ManagerLimits.MaxPath)
            || report.Profiles.Any(profile => profile.Mods.Count > report.Mods.Count || !profile.Mods.All(keys.Contains)))
        {
            return "las claves de los mods del gestor no cuadran";
        }

        if (report.Mods.Select(mod => mod.Name).Concat(report.Profiles.Select(profile => profile.Name))
            .Any(name => name is not null && (name.Length is 0 or > ManagerLimits.MaxName || name.Any(char.IsControl))))
        {
            return "un nombre del gestor no se puede mostrar";
        }

        if (report.Mods.Any(mod => mod.SubmissionId is <= 0 || mod.FileId is <= 0 || (mod.Section is null) != (mod.SubmissionId is null)))
        {
            return "una publicación del gestor no es válida";
        }

        return report.Mods.SelectMany(mod => mod.Files).Any(file => file.Bytes is < 0 || (file.Sha256 is { } sha && !Sha256.TryParse(sha, out _))
            || !file.Paths.All(path => path.Length <= ManagerLimits.MaxPath && ManagerPath().IsMatch(path) && path.Split('/').All(segment => segment is not ("." or ".."))))
            ? "una ruta o una huella del gestor no es válida" : null;
    }

    private static HashSet<string> CheckRun(WorkerRun run, string outputDirectory)
    {
        switch (run.Exit.Kind)
        {
            case WorkerExitKind.KilledByTimeout:
                throw new WorkerFailedException(new Failure(FailureCode.WorkerTimedOut));
            case WorkerExitKind.KilledByMemoryLimit:
                throw new WorkerFailedException(new Failure(FailureCode.WorkerOutOfMemory));
            case WorkerExitKind.LaunchFailed or WorkerExitKind.LimitsNotVerified:
                throw new WorkerFailedException(new Failure(FailureCode.WorkerDidNotStart) { Detail = run.Exit.Detail });
        }

        if (run.Exit.ActiveProcesses != 0)
        {
            throw new WorkerFailedException(new Failure(FailureCode.WorkerLeftProcesses) { Number = run.Exit.ActiveProcesses });
        }

        var names = ListOutput(outputDirectory);
        var hasResult = names.Contains(ResultFileName);
        if (run.Result is not { } frame)
        {
            throw Invalid("stdout no trae un marco de resultado válido");
        }

        if (frame.Outcome == WorkerOutcome.Completed && run.Exit.Kind != WorkerExitKind.Completed)
        {
            throw Invalid(string.Create(CultureInfo.InvariantCulture, $"stdout dice Completed y el proceso terminó con código 0x{run.Exit.ExitCode:X8}: se contradicen"));
        }

        if (frame.Outcome != WorkerOutcome.Completed)
        {
            var said = $"stdout dice {frame.Outcome}{(frame.Error is { } error ? $" ({Shown(error)})" : "")}";
            throw hasResult
                ? Invalid($"{said} y out contiene {ResultFileName}: se contradicen")
                : new WorkerFailedException(new Failure(FailureCode.WorkerNoReport) { Detail = said });
        }

        return hasResult ? names : throw Invalid($"stdout dice Completed y out no contiene {ResultFileName}");
    }

    public static async Task<IReadOnlyList<ExtractedSet>> AcceptExtractionAsync(
        PackageReport report, string outputDirectory, InspectionReport inspected, BlobStore store, CancellationToken cancellationToken)
    {
        if (report.Verdict != PackageVerdict.Completed)
        {
            throw Invalid($"la extracción dio {report.Verdict} y la inspección de esos bytes, Completed");
        }

        if (report.Sets.Count != inspected.Sets.Count || !report.Sets.Zip(inspected.Sets).All(pair => SameSet(pair.First, pair.Second)))
        {
            throw Invalid("los conjuntos extraídos no son los que lista el informe de inspección de esos bytes");
        }

        var staged = new List<StagedBlob>();
        try
        {
            var sets = new List<ExtractedSet>();
            foreach (var (set, expected) in report.Sets.Zip(inspected.Sets).Where(pair => pair.Second.IsComplete))
            {
                var files = new List<ExtractedFile>();
                foreach (var ((chunk, file), inspectedFile) in PackageReports.Files(set).Zip(expected.Files))
                {
                    var blob = await StageAsync(outputDirectory, file, isDirectory: chunk is null, store, cancellationToken).ConfigureAwait(false);
                    staged.Add(blob);
                    files.Add(new ExtractedFile(inspectedFile.Label, chunk, blob.Blob));
                }

                sets.Add(new ExtractedSet(files));
            }

            foreach (var blob in staged)
            {
                await store.PlaceAsync(blob, cancellationToken).ConfigureAwait(false);
            }

            return sets;
        }
        finally
        {
            foreach (var blob in staged)
            {
                blob.Dispose();
            }
        }
    }

    private static HashSet<string> ListOutput(string outputDirectory)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in new DirectoryInfo(outputDirectory).EnumerateFileSystemInfos())
        {
            if (entry.Name != ResultFileName && !OutputName().IsMatch(entry.Name))
            {
                throw Invalid($"out contiene «{Shown(entry.Name)}», que no es un nombre permitido");
            }

            using var handle = Open(entry.FullName, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, Native.FileSystem.BackupSemantics);
            CheckRegular(handle, entry.Name);
            names.Add(entry.Name);
        }

        return names;
    }

    private static T ReadResult<T>(string path, JsonTypeInfo<T> type)
    {
        using var handle = Open(path, Native.FileSystem.GenericRead, (uint)FileShare.Read, 0);
        var size = CheckRegular(handle, ResultFileName).Size;
        if (size > IpcProtocol.MaxPackageReportBytes)
        {
            throw Invalid($"{ResultFileName} ocupa {size} bytes y el tope es {IpcProtocol.MaxPackageReportBytes}");
        }

        var bytes = new byte[size];
        using (var stream = new FileStream(handle, FileAccess.Read))
        {
            stream.ReadExactly(bytes);
        }

        try
        {
            return JsonSerializer.Deserialize(bytes, type) ?? throw Invalid($"{ResultFileName} está vacío");
        }
        catch (JsonException exception)
        {
            throw Invalid($"{ResultFileName} no cumple el esquema: {exception.Message}");
        }
    }

    private static string? Violation(PackageReport report, int policyVersion, bool extraction)
    {
        if (report.PolicyVersion != policyVersion)
        {
            return $"el informe declara la política {report.PolicyVersion} y este inspector aplica la {policyVersion}";
        }

        if (!Enum.IsDefined(report.Format) || !Enum.IsDefined(report.Verdict) || !report.Problems.All(problem => Enum.IsDefined(problem.Kind))
            || !report.Findings.All(finding => Enum.IsDefined(finding.Kind)) || !report.NotAnalyzed.All(entry => Enum.IsDefined(entry.Reason)))
        {
            return "el informe trae un valor no definido";
        }

        if ((report.Verdict == PackageVerdict.Completed) != (report.Problems.Count == 0))
        {
            return $"el veredicto {report.Verdict} no concuerda con sus {report.Problems.Count} motivos";
        }

        if (report.Verdict != PackageVerdict.Completed && report.Sets.Count + report.Findings.Count + report.NotAnalyzed.Count > 0)
        {
            return "un informe que no es completo describe contenido";
        }

        var namesReader = report is { Format: PackageFormat.Rar, Verdict: PackageVerdict.Completed };
        if (namesReader ? report.Reader is null || !ReaderName().IsMatch(report.Reader) : report.Reader is not null)
        {
            return "no dice bien con qué se leyó: solo un RAR completo lleva la versión de libarchive";
        }

        if (report.Findings.Any(finding => finding.Bytes < 0))
        {
            return "un hallazgo tiene un tamaño negativo";
        }

        foreach (var set in report.Sets)
        {
            var files = PackageReports.Files(set).ToList();
            var chunks = files.Where(file => file.Chunk is not null).Select(file => file.Chunk!.Value).ToList();
            if (set.Entries < 0 || files.Any(file => file.File.Bytes < 0 || !Sha256.TryParse(file.File.Sha256, out _))
                || chunks.Concat(set.MissingChunks).Any(index => index < 0) || chunks.Concat(set.MissingChunks).Distinct().Count() != chunks.Count + set.MissingChunks.Count)
            {
                return "un conjunto tiene tamaños, huellas o trozos que no son válidos";
            }

            var complete = set.MissingChunks.Count == 0;
            if (files.Any(file => file.File.Output is not null && !(extraction && complete)))
            {
                return "declara un archivo de salida que no se pidió";
            }

            if (extraction && complete && files.Any(file => file.File.Output is null))
            {
                return "falta el archivo de salida de un miembro de un conjunto completo";
            }
        }

        var outputs = Outputs(report).ToList();
        if (outputs.Count > JobLimits.Default.MaxOutputFiles)
        {
            return $"declara {outputs.Count} archivos de salida y el máximo es {JobLimits.Default.MaxOutputFiles}";
        }

        if (outputs.Any(output => !OutputName().IsMatch(output)))
        {
            return "declara un archivo de salida con un nombre no permitido";
        }

        return outputs.Distinct(StringComparer.Ordinal).Count() != outputs.Count ? "declara dos veces el mismo archivo de salida" : null;
    }

    private static string? IndexViolation(VpkIndexReport report, int policyVersion, long setBytes)
    {
        if (report.PolicyVersion != policyVersion)
        {
            return $"el índice declara la política {report.PolicyVersion} y este inspector aplica la {policyVersion}";
        }

        if (!Enum.IsDefined(report.Verdict) || !report.Problems.All(problem => Enum.IsDefined(problem.Kind)))
        {
            return "el índice trae un valor no definido";
        }

        if ((report.Verdict == PackageVerdict.Completed) != (report.Problems.Count == 0))
        {
            return $"el veredicto {report.Verdict} no concuerda con sus {report.Problems.Count} motivos";
        }

        if (report.Verdict != PackageVerdict.Completed && report.Entries.Count > 0)
        {
            return "un índice que no es completo lista rutas";
        }

        if (report.Problems.Any(problem => problem.Label.Count > 0))
        {
            return "un motivo del índice lleva una ruta";
        }

        var limits = JobLimits.Default;
        if (report.Entries.Count > limits.MaxEntries)
        {
            return $"el índice lista {report.Entries.Count} rutas y el máximo es {limits.MaxEntries}";
        }

        if (report.Entries.FirstOrDefault(entry => !IsIndexPath(entry.Path, limits)) is { } malformed)
        {
            return $"una ruta del índice no tiene una forma válida: «{Shown(malformed.Path)}»";
        }

        if (report.Entries.Any(entry => entry.Bytes < 0 || entry.Bytes > setBytes))
        {
            return $"una ruta del índice declara un tamaño que no cabe en los {setBytes} bytes de su conjunto";
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return report.Entries.FirstOrDefault(entry => !paths.Add(entry.Path)) is { } repeated
            ? $"el índice lista dos veces la ruta «{Shown(repeated.Path)}»"
            : null;
    }

    private static bool IsIndexPath(string path, JobLimits limits)
    {
        if (path.Length == 0 || path.Length > limits.MaxPathLength || path.Any(character => char.IsControl(character) || character is '\\' or ':'))
        {
            return false;
        }

        var segments = path.Split('/');
        return segments.Length <= limits.MaxPathSegments && segments.All(segment => segment.Length > 0 && segment is not ("." or ".."));
    }

    private static bool SameSet(VpkSetReport declared, InspectedSet inspected)
    {
        var files = PackageReports.Files(declared).ToList();
        return files.Count == inspected.Files.Count
            && declared.MissingChunks.SequenceEqual(inspected.MissingChunks)
            && files.Zip(inspected.Files).All(pair => pair.First.Chunk == pair.Second.Chunk
                && pair.First.File.Bytes == pair.Second.Size
                && pair.First.File.Sha256 == pair.Second.Sha256.Hex
                && pair.First.File.Label.SequenceEqual(pair.Second.Label, StringComparer.Ordinal));
    }

    private static async Task<StagedBlob> StageAsync(string outputDirectory, VpkFileReport file, bool isDirectory, BlobStore store, CancellationToken cancellationToken)
    {
        var name = file.Output!;
        using var handle = Open(Path.Join(outputDirectory, name), Native.FileSystem.GenericRead, (uint)FileShare.Read, 0);
        var size = CheckRegular(handle, name).Size;
        if (size != file.Bytes)
        {
            throw Invalid($"«{name}» ocupa {size} bytes y {ResultFileName} declara {file.Bytes}");
        }

        using var stream = new FileStream(handle, FileAccess.Read);
        if (isDirectory)
        {
            var head = new byte[_vpkSignature.Length];
            if (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) != head.Length || !head.AsSpan().SequenceEqual(_vpkSignature))
            {
                throw Invalid($"«{name}» no empieza por la firma de un VPK");
            }

            stream.Position = 0;
        }

        var staged = await store.StageAsync(stream, cancellationToken).ConfigureAwait(false);
        if (staged.Blob.Sha256.Hex != file.Sha256 || staged.Blob.Size != file.Bytes)
        {
            staged.Dispose();
            throw Invalid($"la huella de «{name}» calculada al copiarlo no es la que declara {ResultFileName}");
        }

        return staged;
    }

    private static Native.FileSystem.Information CheckRegular(SafeFileHandle handle, string name)
    {
        var information = Native.FileSystem.Query(handle);
        if ((information.Attributes & (Native.FileSystem.AttributeReparsePoint | Native.FileSystem.AttributeDirectory)) != 0)
        {
            throw Invalid($"«{Shown(name)}» en out no es un archivo regular");
        }

        return information.NumberOfLinks == 1 ? information : throw Invalid($"«{Shown(name)}» en out tiene {information.NumberOfLinks} enlaces");
    }

    private static SafeFileHandle Open(string path, uint access, uint share, uint flags)
    {
        try
        {
            return Native.FileSystem.Open(path, access, share, FileMode.Open, flags | Native.FileSystem.OpenReparsePoint);
        }
        catch (Win32Exception exception)
        {
            throw Invalid($"no se pudo abrir «{Shown(Path.GetFileName(path))}» en out: {exception.NativeErrorCode}");
        }
    }

    private static IEnumerable<string> Outputs(PackageReport report) =>
        report.Sets.SelectMany(PackageReports.Files).Select(member => member.File.Output).OfType<string>();

    private static WorkerFailedException Invalid(string detail) => WorkerFailedException.InvalidOutput(detail);

    private static string Shown(string name)
    {
        var printable = new string([.. name.Take(ShownNameLength).Select(character => char.IsControl(character) ? '?' : character)]);
        return name.Length > ShownNameLength ? printable + "…" : printable;
    }

    [GeneratedRegex("^[0-9]{5}\\.bin$", RegexOptions.CultureInvariant)]
    private static partial Regex OutputName();

    [GeneratedRegex("^libarchive [0-9]{1,4}(\\.[0-9]{1,4}){1,3}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReaderName();

    [GeneratedRegex("^([^/\\\\:*?\"<>|\\p{Cc}]+/)+[^/\\\\:*?\"<>|\\p{Cc}]+\\.vpk$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ManagerPath();
}
