using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace FrogLock.Setup;

internal static class AppliedMods
{
    private const long ManifestLimit = 64L * 1024 * 1024;

    public static AppliedModsCheck Find(string dataRoot)
    {
        var database = Path.Combine(dataRoot, "library.db");
        if (!File.Exists(database))
        {
            return new([], Complete: true);
        }

        List<string> roots;
        try
        {
            roots = InstallationRoots(database);
        }
        catch (SqliteException)
        {
            return new([], Complete: false);
        }

        var found = new List<GameWithMods>();
        var complete = true;
        foreach (var root in roots)
        {
            switch (CountPublishedFiles(Path.Join(root, "game", "citadel", "froglock_state", "manifest.json")))
            {
                case null:
                    complete = false;
                    break;
                case > 0 and var files:
                    found.Add(new(root, files));
                    break;
            }
        }

        return new(found, complete);
    }

    private static List<string> InstallationRoots(string database)
    {
        var connection = new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        using var sqlite = new SqliteConnection(connection.ToString());
        sqlite.Open();
        using var command = sqlite.CreateCommand();
        command.CommandText = "SELECT root FROM game_installation ORDER BY root";
        using var reader = command.ExecuteReader();
        var roots = new List<string>();
        while (reader.Read())
        {
            roots.Add(reader.GetString(0));
        }

        return roots;
    }

    private static int? CountPublishedFiles(string manifest)
    {
        try
        {
            var info = new FileInfo(manifest);
            if (!info.Exists)
            {
                return 0;
            }

            if (info.Length > ManifestLimit)
            {
                return null;
            }

            using var stream = info.OpenRead();
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 8 });
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array
                ? files.GetArrayLength()
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

internal sealed record GameWithMods(string Root, int Files);

internal sealed record AppliedModsCheck(IReadOnlyList<GameWithMods> Found, bool Complete);
