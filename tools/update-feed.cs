#:project ../src/FrogLock.Core/FrogLock.Core.csproj
#:property PublishAot=false

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FrogLock.Core.AppUpdate;

const string ReleasesDownload = "https://github.com/FrogSpaceStudio/FrogLock/releases/download/";
const string FeedName = "froglock-update.json";
const int DefaultDays = 90;

var root = Run("git", "rev-parse", "--show-toplevel").Trim().Replace('/', Path.DirectorySeparatorChar);
var anchorsFile = Path.Combine(root, "src", "FrogLock.Core", "AppUpdate", "TrustAnchors.cs");
var keysFolder = Path.GetFullPath(Option("--keys")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "FrogSpaceStudio", "update-keys"));

try
{
    return args.FirstOrDefault() switch
    {
        "keygen" => Keygen(),
        "sign" when args.Length >= 2 => Sign(Path.GetFullPath(args[1])),
        "renew" when args.Length >= 2 => Renew(Path.GetFullPath(args[1])),
        "verify" when args.Length >= 2 => Verify(Path.GetFullPath(args[1])),
        _ => Usage(),
    };
}
catch (CryptographicException exception)
{
    Console.Error.WriteLine($"No se pudo usar la clave: {exception.Message}. ¿Es la frase correcta? No se ha escrito nada.");
    return 1;
}

int Usage()
{
    Console.Error.WriteLine("Uso: dotnet run tools/update-feed.cs -- keygen [--keys <carpeta>] [--active]");
    Console.Error.WriteLine("     dotnet run tools/update-feed.cs -- sign <carpeta de la release> [--key <clave.p8>] [--revoke <id>] [--days 90]");
    Console.Error.WriteLine("     dotnet run tools/update-feed.cs -- renew <froglock-update.json> [--key <clave.p8>] [--days 90]");
    Console.Error.WriteLine("     dotnet run tools/update-feed.cs -- verify <froglock-update.json>");
    return 2;
}

int Keygen()
{
    if (IsInside(keysFolder, root))
    {
        Console.Error.WriteLine($"{keysFolder} está dentro del repositorio. Las claves privadas van fuera: elige otra carpeta con --keys.");
        return 1;
    }

    var onlyActive = args.Contains("--active");
    var source = File.ReadAllText(anchorsFile);
    var hasKeys = Constant(source, "ActiveKey").Length > 0;
    if (hasKeys && !onlyActive)
    {
        Console.Error.WriteLine("TrustAnchors.cs ya tiene claves. Para una activa nueva, tras retirar la anterior con la de reserva, usa --active.");
        return 1;
    }

    if (!hasKeys && onlyActive)
    {
        Console.Error.WriteLine("Aún no hay claves: ejecuta keygen sin --active para crear la activa y la de reserva.");
        return 1;
    }

    var stamp = DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    var passphrase = Passphrase(confirm: true);
    Directory.CreateDirectory(keysFolder);
    source = WriteKey(source, "Active", $"active-{stamp}", passphrase);
    if (!onlyActive)
    {
        source = WriteKey(source, "Reserve", $"reserve-{stamp}", passphrase);
    }

    File.WriteAllText(anchorsFile, source);
    Console.WriteLine($"Claves públicas escritas en {anchorsFile}. Haz commit de ese archivo.");
    Console.WriteLine($"Claves privadas, cifradas con tu frase, en {keysFolder}.");
    if (!onlyActive)
    {
        Console.WriteLine($"Copia reserve-{stamp}.p8 a dos soportes sin conexión (un USB guardado y otro sitio) y bórrala de este equipo.");
        Console.WriteLine("Solo hará falta si se pierde o se filtra la activa: con ella se firma el aviso que la retira (ADR 0011).");
    }

    return 0;
}

string WriteKey(string source, string role, string id, string passphrase)
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var file = Path.Combine(keysFolder, id + ".p8");
    if (File.Exists(file))
    {
        throw new IOException($"{file} ya existe. No se sobrescribe una clave.");
    }

    var encrypted = key.ExportEncryptedPkcs8PrivateKeyPem(passphrase,
        new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000));
    File.WriteAllText(file, encrypted);
    source = SetConstant(source, role + "Id", id);
    return SetConstant(source, role + "Key", Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
}

int Sign(string folder)
{
    var setups = Directory.GetFiles(folder, "FrogLock-*-win-x64-Setup.exe");
    if (setups is not [var setupPath])
    {
        Console.Error.WriteLine($"En {folder} tiene que haber un solo FrogLock-<versión>-win-x64-Setup.exe; hay {setups.Length}.");
        return 1;
    }

    var name = Path.GetFileName(setupPath);
    var version = AppVersion.Parse(Regex.Match(name, "^FrogLock-(.+)-win-x64-Setup\\.exe$").Groups[1].Value);
    if (version is null)
    {
        Console.Error.WriteLine($"{name} no nombra una versión SemVer.");
        return 1;
    }

    var notes = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var file in Directory.GetFiles(folder, "whatsnew*.md"))
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        notes[stem == "whatsnew" ? "en" : stem["whatsnew.".Length..]] = File.ReadAllText(file).Trim();
    }

    if (!notes.ContainsKey("en"))
    {
        Console.Error.WriteLine($"Falta {Path.Combine(folder, "whatsnew.md")}: las novedades en inglés, en texto plano, que la app muestra en Ajustes › Actualizaciones.");
        return 1;
    }

    var bytes = File.ReadAllBytes(setupPath);
    var now = DateTimeOffset.UtcNow;
    var manifest = new ReleaseManifest(now.ToUnixTimeSeconds(), now, now.AddDays(Days()), version, notes,
        new SetupFile(name, new Uri($"{ReleasesDownload}v{version.Text}/{name}"), bytes.LongLength, Convert.ToHexStringLower(SHA256.HashData(bytes))),
        Option("--revoke") is { } revoke ? [revoke] : []);
    return Write(Path.Combine(folder, FeedName), manifest);
}

int Renew(string feedPath)
{
    using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(feedPath));
    var old = ReleaseManifest.Parse(document.RootElement.GetProperty("manifest").GetBytesFromBase64());
    if (old is null)
    {
        Console.Error.WriteLine($"{feedPath} no lleva un manifiesto válido.");
        return 1;
    }

    var now = DateTimeOffset.UtcNow;
    return Write(feedPath, old with { Sequence = now.ToUnixTimeSeconds(), Published = now, Expires = now.AddDays(Days()) });
}

int Write(string feedPath, ReleaseManifest manifest)
{
    if (TrustAnchors.Release is not { } anchors)
    {
        Console.Error.WriteLine("Esta compilación no tiene claves: ejecuta antes keygen y haz commit de TrustAnchors.cs.");
        return 1;
    }

    var keyFile = Option("--key") ?? Path.Combine(keysFolder, anchors.Active.Id + ".p8");
    var keyId = Path.GetFileNameWithoutExtension(keyFile);
    if (anchors.Find(keyId) is null)
    {
        Console.Error.WriteLine($"{keyId} no es ninguna de las claves de esta compilación ({anchors.Active.Id}, {anchors.Reserve.Id}).");
        return 1;
    }

    using var key = ECDsa.Create();
    key.ImportFromEncryptedPem(File.ReadAllText(keyFile), Passphrase(confirm: false));
    var manifestBytes = manifest.ToJson();
    var signature = key.SignData(manifestBytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    var feed = FeedVerifier.Envelope(keyId, signature, manifestBytes);
    var verdict = FeedVerifier.Verify(feed, anchors, [], 0, DateTimeOffset.UtcNow);
    if (!verdict.IsAccepted)
    {
        Console.Error.WriteLine($"La app rechazaría este aviso ({verdict.Rejection}). No se ha escrito nada.");
        return 1;
    }

    File.WriteAllBytes(feedPath, feed);
    Console.WriteLine($"{feedPath}: FrogLock {manifest.Version}, secuencia {manifest.Sequence}, firmado con {keyId}, caduca el {manifest.Expires:yyyy-MM-dd}.");
    Console.WriteLine("Súbelo a la release junto al Setup.exe. Si no publicas otra versión antes de que caduque, renuévalo con renew.");
    return 0;
}

int Verify(string feedPath)
{
    if (TrustAnchors.Release is not { } anchors)
    {
        Console.Error.WriteLine("Esta compilación no tiene claves: no acepta ningún aviso.");
        return 1;
    }

    var verdict = FeedVerifier.Verify(File.ReadAllBytes(feedPath), anchors, [], 0, DateTimeOffset.UtcNow);
    if (verdict is not { Manifest: { } manifest, SignedBy: { } signer })
    {
        Console.Error.WriteLine($"Rechazado: {verdict.Rejection}.");
        return 1;
    }

    Console.WriteLine($"Aceptado. FrogLock {manifest.Version}, firmado con {signer.Id} ({signer.Role}), secuencia {manifest.Sequence}.");
    Console.WriteLine($"Publicado {manifest.Published:O}, caduca {manifest.Expires:O}.");
    Console.WriteLine($"{manifest.Setup.Name}: {manifest.Setup.Size} bytes, SHA-256 {manifest.Setup.Sha256}");
    Console.WriteLine($"  {manifest.Setup.Url}");
    Console.WriteLine($"Novedades en: {string.Join(", ", manifest.Notes.Keys)}. Retira: {(manifest.Revokes.Count == 0 ? "nada" : string.Join(", ", manifest.Revokes))}.");
    return 0;
}

int Days()
{
    var text = Option("--days");
    return text is null ? DefaultDays
        : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days is > 0 and <= 365 ? days
        : throw new ArgumentException("--days va de 1 a 365.");
}

string Passphrase(bool confirm)
{
    if (Environment.GetEnvironmentVariable("FROGLOCK_UPDATE_PASSPHRASE") is { Length: > 0 } fromEnvironment)
    {
        return fromEnvironment;
    }

    var first = ReadHidden("Frase de las claves: ");
    if (first.Length < 12)
    {
        throw new ArgumentException("La frase necesita al menos 12 caracteres.");
    }

    if (confirm && ReadHidden("Repítela: ") != first)
    {
        throw new ArgumentException("Las dos frases no coinciden. No se ha escrito nada.");
    }

    return first;
}

static string ReadHidden(string prompt)
{
    Console.Write(prompt);
    var text = new StringBuilder();
    for (var key = Console.ReadKey(intercept: true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(intercept: true))
    {
        if (key.Key == ConsoleKey.Backspace)
        {
            if (text.Length > 0)
            {
                text.Length--;
            }
        }
        else if (!char.IsControl(key.KeyChar))
        {
            text.Append(key.KeyChar);
        }
    }

    Console.WriteLine();
    return text.ToString();
}

static string Constant(string source, string name) =>
    Regex.Match(source, $"private const string {name} = \"([^\"]*)\";").Groups[1].Value;

static string SetConstant(string source, string name, string value)
{
    var pattern = new Regex($"private const string {name} = \"[^\"]*\";");
    return pattern.IsMatch(source)
        ? pattern.Replace(source, $"private const string {name} = \"{value}\";", 1)
        : throw new InvalidOperationException($"TrustAnchors.cs no tiene la constante {name}.");
}

static bool IsInside(string path, string folder) =>
    Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static string Run(string file, params string[] arguments)
{
    var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, UseShellExecute = false };
    foreach (var argument in arguments)
    {
        start.ArgumentList.Add(argument);
    }

    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return output;
}
