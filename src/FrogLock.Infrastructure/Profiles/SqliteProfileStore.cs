using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Library;
using FrogLock.Core.Profiles;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Profiles;

[SupportedOSPlatform("windows")]
internal sealed class SqliteProfileStore(SqliteConnectionFactory database) : IProfileStore
{
    private const string ProfileColumns = "profile.id, profile.name, profile.created_at";

    private const string ByChoice = "profile.chosen_at IS NULL, profile.chosen_at DESC, profile.created_at, profile.id";

    private const string RevisionRefColumns = ProfileColumns + ", revision.id, revision.sequence, revision.saved_at, revision.operation_id";

    public void Add(WriteTransaction batch, Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        using var command = SqliteWriteQueue.Command(batch, "INSERT INTO profile (id, name, created_at) VALUES ($id, $name, $at);");
        command.Parameters.AddWithValue("$id", profile.Id.ToString());
        command.Parameters.AddWithValue("$name", profile.Name);
        command.Parameters.AddWithValue("$at", profile.CreatedAt.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    public Profile? Current()
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        return Current(command);
    }

    public Profile? Current(WriteTransaction batch)
    {
        using var command = SqliteWriteQueue.Command(batch, "");
        return Current(command);
    }

    public IReadOnlyList<Profile> Profiles()
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ProfileColumns} FROM profile ORDER BY {ByChoice};";
        return ReadProfiles(command);
    }

    public Profile? Find(WriteTransaction batch, Guid profileId)
    {
        using var command = SqliteWriteQueue.Command(batch, $"SELECT {ProfileColumns} FROM profile WHERE id = $id;");
        command.Parameters.AddWithValue("$id", profileId.ToString());
        return ReadProfiles(command).SingleOrDefault();
    }

    public bool NameTaken(WriteTransaction batch, string name, Guid? except)
    {
        using var command = SqliteWriteQueue.Command(batch,
            "SELECT EXISTS (SELECT 1 FROM profile WHERE name = $name AND ($except IS NULL OR id <> $except));");
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$except", (object?)except?.ToString() ?? DBNull.Value);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
    }

    public void Rename(WriteTransaction batch, Guid profileId, string name)
    {
        using var command = SqliteWriteQueue.Command(batch, "UPDATE profile SET name = $name WHERE id = $id;");
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$id", profileId.ToString());
        command.ExecuteNonQuery();
    }

    public void Choose(WriteTransaction batch, Guid profileId, DateTimeOffset at)
    {
        using var command = SqliteWriteQueue.Command(batch,
            "UPDATE profile SET chosen_at = max($at, coalesce((SELECT max(chosen_at) FROM profile), 0) + 1) WHERE id = $id;");
        command.Parameters.AddWithValue("$at", at.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$id", profileId.ToString());
        command.ExecuteNonQuery();
    }

    public void Delete(WriteTransaction batch, Guid profileId)
    {
        foreach (var sql in new[]
        {
            "DELETE FROM profile_revision_item WHERE revision_id IN (SELECT id FROM profile_revision WHERE profile_id = $profile);",
            "DELETE FROM profile_revision WHERE profile_id = $profile;",
            "DELETE FROM profile_draft_item WHERE profile_id = $profile;",
            "DELETE FROM profile WHERE id = $profile;",
        })
        {
            using var command = SqliteWriteQueue.Command(batch, sql);
            command.Parameters.AddWithValue("$profile", profileId.ToString());
            command.ExecuteNonQuery();
        }
    }

    public Profile? OfCollection(ProviderItemId collection)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        return OfCollection(command, collection);
    }

    public Profile? OfCollection(WriteTransaction batch, ProviderItemId collection)
    {
        using var command = SqliteWriteQueue.Command(batch, "");
        return OfCollection(command, collection);
    }

    public void LinkCollection(WriteTransaction batch, Guid profileId, ProviderItemId collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        using var command = SqliteWriteQueue.Command(batch, "INSERT INTO profile_collection (profile_id, provider, collection_id) VALUES ($profile, $provider, $id);");
        command.Parameters.AddWithValue("$profile", profileId.ToString());
        command.Parameters.AddWithValue("$provider", collection.Provider.ToString());
        command.Parameters.AddWithValue("$id", collection.Id);
        command.ExecuteNonQuery();
    }

    public void Await(WriteTransaction batch, Guid profileId, IReadOnlyList<ProviderItemId> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        foreach (var item in items)
        {
            using var command = SqliteWriteQueue.Command(batch,
                "INSERT OR IGNORE INTO profile_awaiting (profile_id, provider, section, item_id) VALUES ($profile, $provider, $section, $id);");
            BindAwaiting(command, profileId, item);
            command.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<Guid> Awaiting(ProviderItemId item)
    {
        ArgumentNullException.ThrowIfNull(item);
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT profile_id FROM profile_awaiting WHERE provider = $provider AND section = $section AND item_id = $id;";
        command.Parameters.AddWithValue("$provider", item.Provider.ToString());
        command.Parameters.AddWithValue("$section", item.Section.ToString());
        command.Parameters.AddWithValue("$id", item.Id);
        var found = new List<Guid>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            found.Add(Guid.Parse(reader.GetString(0)));
        }

        return found;
    }

    public IReadOnlyList<ProviderItemId> AwaitedBy(Guid profileId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT provider, section, item_id FROM profile_awaiting WHERE profile_id = $profile ORDER BY section, item_id;";
        command.Parameters.AddWithValue("$profile", profileId.ToString());
        var found = new List<ProviderItemId>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            found.Add(new ProviderItemId(Enum.Parse<CatalogProvider>(reader.GetString(0)), Enum.Parse<CatalogSection>(reader.GetString(1)), reader.GetInt64(2)));
        }

        return found;
    }

    public void StopAwaiting(WriteTransaction batch, Guid profileId, ProviderItemId item)
    {
        using var command = SqliteWriteQueue.Command(batch,
            "DELETE FROM profile_awaiting WHERE profile_id = $profile AND provider = $provider AND section = $section AND item_id = $id;");
        BindAwaiting(command, profileId, item);
        command.ExecuteNonQuery();
    }

    private static void BindAwaiting(SqliteCommand command, Guid profileId, ProviderItemId item)
    {
        command.Parameters.AddWithValue("$profile", profileId.ToString());
        command.Parameters.AddWithValue("$provider", item.Provider.ToString());
        command.Parameters.AddWithValue("$section", item.Section.ToString());
        command.Parameters.AddWithValue("$id", item.Id);
    }

    private static Profile? OfCollection(SqliteCommand command, ProviderItemId collection)
    {
        command.CommandText = $"""
            SELECT {ProfileColumns} FROM profile JOIN profile_collection ON profile_collection.profile_id = profile.id
            WHERE profile_collection.provider = $provider AND profile_collection.collection_id = $id;
            """;
        command.Parameters.AddWithValue("$provider", collection.Provider.ToString());
        command.Parameters.AddWithValue("$id", collection.Id);
        return ReadProfiles(command).SingleOrDefault();
    }

    public ProfileDraft Draft(Guid profileId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        return Draft(command, profileId);
    }

    public ProfileDraft Draft(WriteTransaction batch, Guid profileId)
    {
        using var command = SqliteWriteQueue.Command(batch, "");
        return Draft(command, profileId);
    }

    public void SaveDraft(WriteTransaction batch, ProfileDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        using (var cleared = SqliteWriteQueue.Command(batch, "DELETE FROM profile_draft_item WHERE profile_id = $profile;"))
        {
            cleared.Parameters.AddWithValue("$profile", draft.ProfileId.ToString());
            cleared.ExecuteNonQuery();
        }

        var position = 0;
        foreach (var entry in draft.Entries)
        {
            using var command = SqliteWriteQueue.Command(batch, """
                INSERT INTO profile_draft_item (profile_id, entry_id, position)
                SELECT $profile, $entry, $position WHERE EXISTS (SELECT 1 FROM library_entry WHERE id = $entry);
                """);
            command.Parameters.AddWithValue("$profile", draft.ProfileId.ToString());
            command.Parameters.AddWithValue("$entry", entry.ToString());
            command.Parameters.AddWithValue("$position", position);
            position += command.ExecuteNonQuery();
        }
    }

    public GlobalLayer GlobalLayer()
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        return GlobalLayer(command);
    }

    public GlobalLayer GlobalLayer(WriteTransaction batch)
    {
        using var command = SqliteWriteQueue.Command(batch, "");
        return GlobalLayer(command);
    }

    public void SaveGlobalLayer(WriteTransaction batch, GlobalLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        using (var cleared = SqliteWriteQueue.Command(batch, "DELETE FROM global_layer_item;"))
        {
            cleared.ExecuteNonQuery();
        }

        var position = 0;
        foreach (var entry in layer.Entries)
        {
            using var command = SqliteWriteQueue.Command(batch, """
                INSERT INTO global_layer_item (entry_id, position)
                SELECT $entry, $position WHERE EXISTS (SELECT 1 FROM library_entry WHERE id = $entry);
                """);
            command.Parameters.AddWithValue("$entry", entry.ToString());
            command.Parameters.AddWithValue("$position", position);
            position += command.ExecuteNonQuery();
        }
    }

    public int NextSequence(WriteTransaction batch, Guid profileId)
    {
        using var command = SqliteWriteQueue.Command(batch, "SELECT coalesce(max(sequence), 0) + 1 FROM profile_revision WHERE profile_id = $profile;");
        command.Parameters.AddWithValue("$profile", profileId.ToString());
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void AddRevision(WriteTransaction batch, ProfileRevision revision)
    {
        ArgumentNullException.ThrowIfNull(revision);
        using (var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO profile_revision (id, profile_id, sequence, content_hash, saved_at, operation_id, note, reverted_from)
            VALUES ($id, $profile, $sequence, $hash, $at, $operation, $note, $reverted);
            """))
        {
            command.Parameters.AddWithValue("$id", revision.Id.ToString());
            command.Parameters.AddWithValue("$profile", revision.ProfileId.ToString());
            command.Parameters.AddWithValue("$sequence", revision.Sequence);
            command.Parameters.AddWithValue("$hash", revision.ContentHash);
            command.Parameters.AddWithValue("$at", revision.SavedAt.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$operation", (object?)revision.OperationId?.ToString() ?? DBNull.Value);
            command.Parameters.AddWithValue("$note", (object?)revision.Note ?? DBNull.Value);
            command.Parameters.AddWithValue("$reverted", (object?)revision.RevertedFrom ?? DBNull.Value);
            command.ExecuteNonQuery();
        }

        for (var position = 0; position < revision.Items.Count; position++)
        {
            var item = revision.Items[position];
            using var command = SqliteWriteQueue.Command(batch, """
                INSERT INTO profile_revision_item (revision_id, entry_id, position, package_sha256, set_id, members)
                VALUES ($revision, $entry, $position, $package, $set, $members);
                """);
            command.Parameters.AddWithValue("$revision", revision.Id.ToString());
            command.Parameters.AddWithValue("$entry", item.EntryId.ToString());
            command.Parameters.AddWithValue("$position", position);
            command.Parameters.AddWithValue("$package", item.Package.Hex);
            command.Parameters.AddWithValue("$set", item.Set.Id.ToString());
            command.Parameters.AddWithValue("$members", JsonSerializer.Serialize(
                [.. item.Set.Members.Select(member => new StoredMember(member.Chunk, member.Sha256.Hex, member.Size, member.Label))],
                ProfileJsonContext.Default.ListStoredMember));
            command.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<ProfileRevision> Revisions(Guid profileId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        return Revisions(command, profileId);
    }

    public IReadOnlyList<ProfileRevision> Revisions(WriteTransaction batch, Guid profileId)
    {
        using var command = SqliteWriteQueue.Command(batch, "");
        return Revisions(command, profileId);
    }

    public IReadOnlyList<RevisionRef> WithContent(string contentHash, Guid? preferred)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {RevisionRefColumns}
            FROM profile_revision AS revision JOIN profile ON profile.id = revision.profile_id
            WHERE revision.content_hash = $hash
            ORDER BY revision.profile_id = $preferred DESC, revision.operation_id IS NOT NULL DESC, revision.saved_at DESC, revision.sequence DESC;
            """;
        command.Parameters.AddWithValue("$hash", contentHash);
        command.Parameters.AddWithValue("$preferred", (object?)preferred?.ToString() ?? DBNull.Value);
        return ReadRevisionRefs(command);
    }

    public IReadOnlyList<Profile> Choosing(Guid entryId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {ProfileColumns} FROM profile JOIN profile_draft_item AS item ON item.profile_id = profile.id
            WHERE item.entry_id = $entry ORDER BY {ByChoice};
            """;
        command.Parameters.AddWithValue("$entry", entryId.ToString());
        return ReadProfiles(command);
    }

    public IReadOnlyList<RevisionRef> Containing(Guid entryId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {RevisionRefColumns}
            FROM profile_revision_item AS item
            JOIN profile_revision AS revision ON revision.id = item.revision_id
            JOIN profile ON profile.id = revision.profile_id
            WHERE item.entry_id = $entry
            ORDER BY revision.saved_at DESC, revision.sequence DESC;
            """;
        command.Parameters.AddWithValue("$entry", entryId.ToString());
        return ReadRevisionRefs(command);
    }

    private static Profile? Current(SqliteCommand command)
    {
        command.CommandText = $"SELECT {ProfileColumns} FROM profile ORDER BY {ByChoice} LIMIT 1;";
        return ReadProfiles(command).SingleOrDefault();
    }

    private static ProfileDraft Draft(SqliteCommand command, Guid profileId)
    {
        command.CommandText = "SELECT entry_id FROM profile_draft_item WHERE profile_id = $profile ORDER BY position;";
        command.Parameters.AddWithValue("$profile", profileId.ToString());
        using var reader = command.ExecuteReader();
        var entries = new List<Guid>();
        while (reader.Read())
        {
            entries.Add(Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture));
        }

        return new ProfileDraft(profileId, entries);
    }

    private static GlobalLayer GlobalLayer(SqliteCommand command)
    {
        command.CommandText = "SELECT entry_id FROM global_layer_item ORDER BY position;";
        using var reader = command.ExecuteReader();
        var entries = new List<Guid>();
        while (reader.Read())
        {
            entries.Add(Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture));
        }

        return new GlobalLayer(entries);
    }

    private static List<ProfileRevision> Revisions(SqliteCommand command, Guid profileId)
    {
        command.CommandText = """
            SELECT revision.id, revision.sequence, revision.content_hash, revision.saved_at, revision.operation_id,
                   item.entry_id, item.package_sha256, item.set_id, item.members, revision.note, revision.reverted_from
            FROM profile_revision AS revision
            LEFT JOIN profile_revision_item AS item ON item.revision_id = revision.id
            WHERE revision.profile_id = $profile
            ORDER BY revision.sequence, item.position;
            """;
        command.Parameters.AddWithValue("$profile", profileId.ToString());
        using var reader = command.ExecuteReader();
        var rows = new List<(ProfileRevision Revision, string Hash, List<RevisionItem> Items)>();
        while (reader.Read())
        {
            var id = Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture);
            if (rows.Count == 0 || rows[^1].Revision.Id != id)
            {
                var revision = new ProfileRevision(id, profileId, reader.GetInt32(1), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3)),
                    reader.IsDBNull(4) ? null : Guid.Parse(reader.GetString(4), CultureInfo.InvariantCulture), [],
                    reader.IsDBNull(9) ? null : reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetInt32(10));
                rows.Add((revision, reader.GetString(2), []));
            }

            if (!reader.IsDBNull(5))
            {
                var members = JsonSerializer.Deserialize(reader.GetString(8), ProfileJsonContext.Default.ListStoredMember) ?? [];
                rows[^1].Items.Add(new RevisionItem(
                    Guid.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
                    Sha256.Parse(reader.GetString(6)),
                    new VpkSet(Guid.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                        [.. members.Select(member => new VpkSetMember(member.Label, member.Chunk, Sha256.Parse(member.Sha256), member.Size))])));
            }
        }

        return [.. rows.Select(row =>
        {
            var revision = row.Revision with { Items = row.Items };
            return revision.ContentHash == row.Hash
                ? revision
                : throw new InvalidDataException($"La revisión {revision.Sequence} no coincide con su huella: se modificó fuera de FrogLock.");
        })];
    }

    private static List<Profile> ReadProfiles(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var profiles = new List<Profile>();
        while (reader.Read())
        {
            profiles.Add(ProfileAt(reader));
        }

        return profiles;
    }

    private static List<RevisionRef> ReadRevisionRefs(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var revisions = new List<RevisionRef>();
        while (reader.Read())
        {
            revisions.Add(new RevisionRef(ProfileAt(reader), Guid.Parse(reader.GetString(3), CultureInfo.InvariantCulture), reader.GetInt32(4),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)),
                reader.IsDBNull(6) ? null : Guid.Parse(reader.GetString(6), CultureInfo.InvariantCulture)));
        }

        return revisions;
    }

    private static Profile ProfileAt(SqliteDataReader reader) =>
        new(Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture), reader.GetString(1), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2)));

    internal sealed record StoredMember(int? Chunk, string Sha256, long Size, IReadOnlyList<string> Label);
}

[JsonSerializable(typeof(List<SqliteProfileStore.StoredMember>))]
internal sealed partial class ProfileJsonContext : JsonSerializerContext;
