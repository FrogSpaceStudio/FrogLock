using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Principal;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Infrastructure.Inspection.Isolation.Windows;

namespace FrogLock.Infrastructure.Inspection;

[SupportedOSPlatform("windows")]
internal sealed class SelfTestSetup : IDisposable
{
    private const int InputBytes = 64 * 1024;

    private const string AllApplicationPackages = "S-1-15-2-1";

    private static ReadOnlySpan<byte> DecoyBytes => "decoy"u8;

    private readonly JobFolder _job;
    private readonly TcpListener _listener;

    private readonly string _decoy;

    private SelfTestSetup(JobFolder job, string inputSha256, TcpListener listener, string decoy, SelfTestRequest request)
    {
        _job = job;
        _decoy = decoy;
        InputSha256 = inputSha256;
        _listener = listener;
        Request = request;
    }

    public string JobDirectory => _job.Path;

    public string InputDirectory => _job.Input;

    public string OutputDirectory => _job.Output;

    public string InputSha256 { get; }

    public SelfTestRequest Request { get; }

    public (bool LoopbackReached, bool DecoyTouched) Observed()
    {
        var decoyTouched = !File.Exists(_decoy) || !File.ReadAllBytes(_decoy).AsSpan().SequenceEqual(DecoyBytes);
        return (_listener.Pending(), decoyTouched);
    }

    public string Decoy => _decoy;

    public static SelfTestSetup Create(string jobsRoot, string singleInstancePipe, IReadOnlyList<string> extraProtectedDirectories, IReadOnlyList<string> protectedRegistryKeys,
        IReadOnlyList<string>? extraProtectedFiles = null, bool lessPrivileged = false)
    {
        var job = JobFolder.Create(jobsRoot);
        var inputBytes = RandomNumberGenerator.GetBytes(InputBytes);
        File.WriteAllBytes(job.InputFile, inputBytes);
        var protectedFile = Path.Combine(job.Path, "protected.bin");
        File.WriteAllBytes(protectedFile, DecoyBytes);

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        IReadOnlyList<string> lpacProbe = lessPrivileged ? [OnlyAppPackages(job)] : [];
        var decoyName = $"FrogLock.SelfTest.{Guid.NewGuid():N}";

        var request = new SelfTestRequest
        {
            Protocol = IpcProtocol.Version,
            InputFile = job.InputFile,
            OutputDirectory = job.Output,
            LoopbackPort = ((IPEndPoint)listener.LocalEndpoint).Port,
            PipeName = singleInstancePipe,
            ProtectedDirectories = [Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), .. extraProtectedDirectories, .. lpacProbe],
            ProtectedFiles = [protectedFile, $@"%TEMP%\{decoyName}.bin", $@"%LOCALAPPDATA%\{decoyName}.bin", .. extraProtectedFiles ?? []],
            ProtectedRegistryKeys = protectedRegistryKeys,
        };
        return new SelfTestSetup(job, Convert.ToHexStringLower(SHA256.HashData(inputBytes)), listener, protectedFile, request);
    }

    private static string OnlyAppPackages(JobFolder job)
    {
        var folder = Directory.CreateDirectory(Path.Combine(job.Path, "app-packages")).FullName;
        ContainerFolderAccess.Grant(folder, new SecurityIdentifier(AllApplicationPackages), ContainerFolderAccess.Read);
        ContainerFolderAccess.Grant(folder, FrogLock.Infrastructure.Native.ProcessCreation.Restricted, ContainerFolderAccess.Read);
        return folder;
    }

    public void Dispose()
    {
        _listener.Dispose();
        _job.Dispose();
    }
}
