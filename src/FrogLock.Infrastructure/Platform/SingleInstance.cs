using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text.Json;
using FrogLock.Infrastructure.FileSystem;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Platform;

[SupportedOSPlatform("windows")]
internal sealed partial class SingleInstance : IDisposable
{
    public const string LockFileName = "instance.lock";

    public const int MaxMessageBytes = 128 * 1024;

    private const byte Accepted = 1;
    private const int ErrorSharingViolation = unchecked((int)0x8007_0020);

    private static readonly TimeSpan _receiveTimeout = TimeSpan.FromSeconds(5);

    private static readonly byte[] _acceptedReply = [Accepted];

    private readonly FileStream _lock;
    private readonly Action<IReadOnlyList<string>> _onArguments;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serving;

    private SingleInstance(FileStream lockFile, Action<IReadOnlyList<string>> onArguments, ILogger logger)
    {
        _lock = lockFile;
        _onArguments = onArguments;
        _logger = logger;
        PipeName = PipeNameOf(lockFile.Name);
        _serving = Task.Run(ServeAsync);
    }

    public string PipeName { get; }

    public static SingleInstance? TryAcquire(string dataRoot, Action<IReadOnlyList<string>> onArguments, ILogger logger)
    {
        Directory.CreateDirectory(dataRoot);
        try
        {
            var lockFile = new FileStream(Path.Combine(dataRoot, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new SingleInstance(lockFile, onArguments, logger);
        }
        catch (IOException exception) when (exception.HResult == ErrorSharingViolation)
        {
            return null;
        }
    }

    public static async Task<bool> ForwardAsync(string dataRoot, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(arguments);
        if (payload.Length > MaxMessageBytes)
        {
            return false;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", PipeNameOf(Path.Combine(dataRoot, LockFileName)), PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
            var header = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
            await pipe.WriteAsync(header, deadline.Token).ConfigureAwait(false);
            await pipe.WriteAsync(payload, deadline.Token).ConfigureAwait(false);
            var reply = new byte[1];
            return await pipe.ReadAsync(reply, deadline.Token).ConfigureAwait(false) == 1 && reply[0] == Accepted;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _serving.GetAwaiter().GetResult();
        }
        finally
        {
            _stop.Dispose();
            _lock.Dispose();
        }
    }

    private static string PipeNameOf(string lockFile)
    {
        var identity = FileIdentity.Of(lockFile);
        return string.Create(CultureInfo.InvariantCulture, $"FrogLock.Instance.{identity.VolumeSerial:X8}{identity.FileId:X16}");
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                ChannelUnavailable(_logger, exception, PipeName);
                return;
            }

            await using (server.ConfigureAwait(false))
            {
                try
                {
                    await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                    await ReceiveAsync(server).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested)
                {
                    return;
                }
                catch (OperationCanceledException)
                {
                    MessageRejected(_logger, $"no llegó completo en {_receiveTimeout.TotalSeconds:0} s");
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private async Task ReceiveAsync(NamedPipeServerStream server)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        deadline.CancelAfter(_receiveTimeout);
        var header = new byte[sizeof(int)];
        await server.ReadExactlyAsync(header, deadline.Token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 0 or > MaxMessageBytes)
        {
            MessageRejected(_logger, string.Create(CultureInfo.InvariantCulture, $"anuncia {length} bytes y el máximo es {MaxMessageBytes}"));
            return;
        }

        var payload = new byte[length];
        await server.ReadExactlyAsync(payload, deadline.Token).ConfigureAwait(false);
        string[]? arguments;
        try
        {
            arguments = JsonSerializer.Deserialize<string[]>(payload);
        }
        catch (JsonException)
        {
            arguments = null;
        }

        if (arguments is null || arguments.Any(argument => argument is null))
        {
            MessageRejected(_logger, "no es una lista de argumentos");
            return;
        }

        _onArguments(arguments);
        await server.WriteAsync(_acceptedReply, deadline.Token).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo publicar el canal de instancia única {PipeName}: no se recibirán argumentos de otras instancias")]
    private static partial void ChannelUnavailable(ILogger logger, Exception exception, string pipeName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Canal de instancia única: mensaje rechazado, {Reason}")]
    private static partial void MessageRejected(ILogger logger, string reason);
}
