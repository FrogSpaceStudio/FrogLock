using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FrogLock.Infrastructure.Persistence;

internal sealed record Migration(int Version, string Name, string Sql)
{
    private const string ResourcePrefix = "FrogLock.Migrations.";

    public string Checksum { get; } = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sql.ReplaceLineEndings("\n"))));

    public static IReadOnlyList<Migration> Embedded { get; } = LoadEmbedded();

    private static List<Migration> LoadEmbedded()
    {
        var assembly = typeof(Migration).Assembly;
        var migrations = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Select(name =>
            {
                var file = name[ResourcePrefix.Length..^".sql".Length];
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!, Encoding.UTF8);
                return new Migration(int.Parse(file[..4], NumberStyles.None, CultureInfo.InvariantCulture), file[5..], reader.ReadToEnd());
            })
            .OrderBy(migration => migration.Version)
            .ToList();

        for (var index = 0; index < migrations.Count; index++)
        {
            if (migrations[index].Version != index + 1)
            {
                throw new InvalidDataException($"Las migraciones embebidas deben numerarse desde 1 sin huecos; la {index + 1} es la {migrations[index].Version}.");
            }
        }

        return migrations;
    }
}
