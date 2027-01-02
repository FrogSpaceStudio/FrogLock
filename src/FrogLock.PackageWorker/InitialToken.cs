using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FrogLock.PackageWorker;

internal static partial class InitialToken
{
    public const string Variable = "FROGLOCK_INITIAL_TOKEN";

    public static readonly string[] MediaImports = ["user32.dll", "FONTSUB.dll", "ole32.dll"];

    public static readonly string[] RarImports = ["XmlLite.dll", "archiveint.dll"];

    public static bool DropIfAsked()
    {
        var asked = Environment.GetEnvironmentVariable(Variable);
        if (asked is not ("drop" or "drop-media"))
        {
            return true;
        }

        Preload(media: asked == "drop-media");
        return RevertToSelf();
    }

    public static bool TryLoad(string[] libraries) => libraries.All(library =>
        NativeLibrary.TryLoad(library, Assembly.GetExecutingAssembly(), DllImportSearchPath.System32, out _));

    private static void Preload(bool media)
    {
        if (media)
        {
            foreach (var library in MediaImports)
            {
                NativeLibrary.Load(library);
            }

            using var data = SkiaSharp.SKData.CreateCopy([0]);
        }

        _ = HashCode.Combine(1, 2);
        _ = SHA256.HashData("FrogLock"u8);
        _ = "Café".Normalize(NormalizationForm.FormC).ToUpperInvariant();
        _ = CultureInfo.InvariantCulture.CompareInfo.Compare("a", "B", CompareOptions.IgnoreCase);
        using var compressed = new MemoryStream();
        using (var deflate = new DeflateStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflate.Write("FrogLock"u8);
        }

        if (!media)
        {
            _ = TryLoad(RarImports);
        }
    }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RevertToSelf();
}
