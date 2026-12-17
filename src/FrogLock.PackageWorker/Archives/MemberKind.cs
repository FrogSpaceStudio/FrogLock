using System.Collections.Frozen;
using FrogLock.Contracts.Ipc.V1;

namespace FrogLock.PackageWorker.Archives;

internal enum MemberKind
{
    Zip,
    SevenZip,
    Vpk,

    Rar,
    UnsupportedArchive,
    Script,
    Binary,
    Other,
}

internal static class MemberKinds
{
    public const int HeadBytes = 8;

    private static readonly (MemberKind Kind, byte[] Signature)[] _signatures =
    [
        (MemberKind.Vpk, [0x34, 0x12, 0xAA, 0x55]),
        (MemberKind.Zip, "PK\x03\x04"u8.ToArray()),
        (MemberKind.Zip, "PK\x05\x06"u8.ToArray()),
        (MemberKind.Zip, "PK\x07\x08"u8.ToArray()),
        (MemberKind.SevenZip, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C]),
        (MemberKind.Rar, "Rar!\x1A\x07"u8.ToArray()),
        (MemberKind.UnsupportedArchive, [0x1F, 0x8B]),
        (MemberKind.UnsupportedArchive, "BZh"u8.ToArray()),
        (MemberKind.UnsupportedArchive, [0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00]),
        (MemberKind.UnsupportedArchive, [0x28, 0xB5, 0x2F, 0xFD]),
        (MemberKind.UnsupportedArchive, "MSCF"u8.ToArray()),
        (MemberKind.Binary, "MZ"u8.ToArray()),
        (MemberKind.Binary, [0x7F, 0x45, 0x4C, 0x46]),
        (MemberKind.Binary, [0xFE, 0xED, 0xFA, 0xCE]),
        (MemberKind.Binary, [0xFE, 0xED, 0xFA, 0xCF]),
        (MemberKind.Binary, [0xCE, 0xFA, 0xED, 0xFE]),
        (MemberKind.Binary, [0xCF, 0xFA, 0xED, 0xFE]),
        (MemberKind.Binary, [0xCA, 0xFE, 0xBA, 0xBE]),
        (MemberKind.Script, "#!"u8.ToArray()),
    ];

    private static readonly FrozenSet<string> _scriptExtensions = new[]
    {
        "bat", "cmd", "ps1", "psm1", "psd1", "vbs", "vbe", "js", "jse", "wsf", "wsh", "hta", "sh", "bash", "zsh",
        "py", "pyw", "lua", "rb", "pl", "php", "reg", "ahk", "au3", "applescript", "command",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> _binaryExtensions = new[]
    {
        "exe", "dll", "sys", "scr", "com", "msi", "msp", "cpl", "ocx", "drv", "efi", "so", "dylib", "jar", "appx", "msix",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> _gameScriptExtensions = new[]
    {
        "vjs_c", "vts_c", "vjs", "vts", "js", "ts", "lua",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> _gameLayoutExtensions = new[]
    {
        "vxml_c", "vcss_c", "vxml", "vcss", "xml", "css",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static MemberKind Detect(ReadOnlySpan<byte> head, string name)
    {
        foreach (var (kind, signature) in _signatures)
        {
            if (head.StartsWith(signature))
            {
                return kind;
            }
        }

        var extension = Extension(name);
        if (_scriptExtensions.Contains(extension))
        {
            return MemberKind.Script;
        }

        return _binaryExtensions.Contains(extension) ? MemberKind.Binary : MemberKind.Other;
    }

    public static FindingKind? ClassifyVpkEntry(string typeName)
    {
        if (_gameScriptExtensions.Contains(typeName))
        {
            return FindingKind.GameScript;
        }

        if (_gameLayoutExtensions.Contains(typeName))
        {
            return FindingKind.GameLayout;
        }

        if (_scriptExtensions.Contains(typeName))
        {
            return FindingKind.Script;
        }

        return _binaryExtensions.Contains(typeName) ? FindingKind.Binary : null;
    }

    private static string Extension(string name)
    {
        var lastSegment = name.AsSpan(name.AsSpan().LastIndexOfAny('/', '\\') + 1);
        var dot = lastSegment.LastIndexOf('.');
        return dot < 0 ? "" : lastSegment[(dot + 1)..].ToString();
    }
}
