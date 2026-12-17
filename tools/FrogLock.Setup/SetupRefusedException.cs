using System.Globalization;
using FrogLock.Setup.Localization;

namespace FrogLock.Setup;

public sealed class SetupRefusedException : Exception
{
    public SetupRefusedException()
    {
        Arguments = [];
    }

    public SetupRefusedException(string message)
        : base(message)
    {
        Arguments = [];
    }

    public SetupRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Arguments = [];
    }

    internal SetupRefusedException(Refusal reason, params object[] arguments)
        : base(new Texts(CultureInfo.CurrentUICulture).Refusal(reason, arguments))
    {
        Reason = reason;
        Arguments = arguments;
    }

    internal Refusal Reason { get; }

    internal IReadOnlyList<object> Arguments { get; }
}

internal enum Refusal
{
    None,
    NeedsWindows11,
    Usage,
    AlreadyInTarget,
    MissingChecksums,
    UnreadableChecksumLine,
    ForeignFilesInTarget,
    AppOpen,
    MissingFile,
    ChecksumMismatch,
    ForeignFilesInLeftover,
    NotAnInstallation,
    AppOpenUninstall,
    FilesNotDeleted,
    PackageDamaged,
}
