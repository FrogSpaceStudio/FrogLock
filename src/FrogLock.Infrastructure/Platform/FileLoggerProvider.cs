using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Platform;

internal sealed class FileLoggerProvider(string directory, Redactor redactor, TimeProvider time, LogLevel minimum = LogLevel.Information, long maxFileBytes = FileLoggerProvider.DefaultMaxFileBytes)
    : ILoggerProvider
{
    public const int MaxFiles = 10;
    public const long DefaultMaxFileBytes = 5L << 20;

    public const int MaxEntryChars = 16 * 1024;

    private readonly LogLevel _minimum = minimum;
    private readonly Lock _gate = new();
    private FileStream? _file;
    private bool _disposed;

    public static string FileName(int generation) =>
        generation == 0 ? "froglock.log" : string.Create(CultureInfo.InvariantCulture, $"froglock.{generation}.log");

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _file?.Dispose();
            _file = null;
        }
    }

    private void Write(LogLevel level, string category, EventId eventId, string message, Exception? exception)
    {
        var entry = string.Create(CultureInfo.InvariantCulture, $"{time.GetUtcNow():yyyy-MM-ddTHH:mm:ss.fffZ} {Abbreviation(level)} {category}[{eventId.Id}] {message}");
        if (exception is not null)
        {
            entry += Environment.NewLine + exception;
        }

        entry = redactor.Redact(entry);
        if (entry.Length > MaxEntryChars)
        {
            entry = entry[..MaxEntryChars] + " […]";
        }

        var bytes = Encoding.UTF8.GetBytes(entry.ReplaceLineEndings("\n    ") + "\n");
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _file ??= Open();
                if (_file.Length > 0 && _file.Length + bytes.Length > maxFileBytes)
                {
                    _file.Dispose();
                    _file = null;
                    Rotate();
                    _file = Open();
                }

                _file.Write(bytes);
                _file.Flush();
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                _file?.Dispose();
                _file = null;
            }
        }
    }

    private FileStream Open()
    {
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory, FileName(0)), FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete);
    }

    private void Rotate()
    {
        File.Delete(Path.Combine(directory, FileName(MaxFiles - 1)));
        for (var generation = MaxFiles - 2; generation >= 0; generation--)
        {
            var source = Path.Combine(directory, FileName(generation));
            if (File.Exists(source))
            {
                File.Move(source, Path.Combine(directory, FileName(generation + 1)));
            }
        }
    }

    private static string Abbreviation(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        _ => "CRT",
    };

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= provider._minimum;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                provider.Write(logLevel, category, eventId, formatter(state, exception), exception);
            }
        }
    }
}
