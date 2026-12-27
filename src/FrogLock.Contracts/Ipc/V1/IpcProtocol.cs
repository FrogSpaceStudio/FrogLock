namespace FrogLock.Contracts.Ipc.V1;

public static class IpcProtocol
{
    public const string Version = "froglock-ipc/1";

    public const int MaxJobMessageBytes = 1 << 20;

    public const int MaxPackageReportBytes = 8 << 20;

    public const int MaxMediaHeaderBytes = 16 << 10;

    public const int MaxMediaPayloadBytes = 8 << 20;

    public const int MaxSoundPayloadBytes = 32 << 20;
}
