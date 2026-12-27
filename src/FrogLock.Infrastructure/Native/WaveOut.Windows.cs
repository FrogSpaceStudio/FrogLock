using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FrogLock.Infrastructure.Native;

[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WaveOut : IDisposable
{
    private const uint DefaultDevice = uint.MaxValue;

    private const uint CallbackEvent = 0x0005_0000;

    private const ushort Pcm = 1;

    private const uint Done = 0x0000_0001;

    private readonly Lock _gate = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Action _ended;
    private MemoryHandle _pcm;
    private Header* _header;
    private RegisteredWaitHandle? _wait;
    private nint _device;
    private bool _released;

    private WaveOut(ReadOnlyMemory<byte> pcm, Action ended)
    {
        _ended = ended;
        _pcm = pcm.Pin();
        _header = (Header*)NativeMemory.AllocZeroed((nuint)sizeof(Header));
        _header->Data = (nint)_pcm.Pointer;
        _header->Length = (uint)pcm.Length;
    }

    public static uint TryStart(int sampleRate, int channels, ReadOnlyMemory<byte> pcm, Action ended, [NotNullWhen(true)] out WaveOut? wave)
    {
        wave = null;
        var frameBytes = channels * sizeof(short);
        var format = new Format
        {
            Tag = Pcm,
            Channels = (ushort)channels,
            SamplesPerSecond = (uint)sampleRate,
            BytesPerSecond = (uint)(sampleRate * frameBytes),
            BlockAlign = (ushort)frameBytes,
            BitsPerSample = 8 * sizeof(short),
        };
        var opening = new WaveOut(pcm, ended);
        var result = opening.Start(format);
        if (result != 0)
        {
            opening.Dispose();
            return result;
        }

        wave = opening;
        return 0;
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (!_released)
            {
                _ = waveOutPause(_device);
            }
        }
    }

    public void Restart()
    {
        lock (_gate)
        {
            if (!_released)
            {
                _ = waveOutRestart(_device);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_released)
            {
                return;
            }

            _released = true;
            _wait?.Unregister(null);
            if (_device != 0)
            {
                _ = waveOutReset(_device);
                _ = waveOutUnprepareHeader(_device, _header, (uint)sizeof(Header));
                _ = waveOutClose(_device);
                _device = 0;
            }

            NativeMemory.Free(_header);
            _header = null;
            _pcm.Dispose();
            _signal.Dispose();
        }
    }

    private uint Start(Format format)
    {
        var result = waveOutOpen(out _device, DefaultDevice, format, _signal.SafeWaitHandle, 0, CallbackEvent);
        if (result != 0)
        {
            _device = 0;
            return result;
        }

        result = waveOutPrepareHeader(_device, _header, (uint)sizeof(Header));
        if (result != 0)
        {
            return result;
        }

        _wait = ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => Check(), null, Timeout.Infinite, executeOnlyOnce: false);
        return waveOutWrite(_device, _header, (uint)sizeof(Header));
    }

    private void Check()
    {
        lock (_gate)
        {
            if (_released || (Volatile.Read(ref _header->Flags) & Done) == 0 || _wait is null)
            {
                return;
            }

            _wait.Unregister(null);
            _wait = null;
        }

        _ended();
    }

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutOpen(out nint device, uint id, in Format format, SafeHandle callback, nint instance, uint flags);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutPrepareHeader(nint device, Header* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutUnprepareHeader(nint device, Header* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutWrite(nint device, Header* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutPause(nint device);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutRestart(nint device);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutReset(nint device);

    [LibraryImport("winmm.dll")]
    private static partial uint waveOutClose(nint device);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Format
    {
        public ushort Tag;
        public ushort Channels;
        public uint SamplesPerSecond;
        public uint BytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public nint Data;
        public uint Length;
        public uint Recorded;
        public nint User;
        public uint Flags;
        public uint Loops;
        public nint Next;
        public nint Reserved;
    }
}
