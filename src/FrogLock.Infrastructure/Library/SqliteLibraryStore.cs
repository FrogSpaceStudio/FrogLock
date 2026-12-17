using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Updates;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Library;

[SupportedOSPlatform("windows")]
internal sealed class SqliteLibraryStore(SqliteConnectionFactory database) : ILibraryStore
{
    public void Add(WriteTransaction batch, LibraryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using (var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO library_entry (id, name, package_sha256, origin, imported_at) VALUES ($id, $name, $package, $origin, $at);
            """))
        {
            command.Parameters.AddWithValue("$id", entry.Id.ToString());
            command.Parameters.AddWithValue("$name", entry.Name);
            command.Parameters.AddWithValue("$package", entry.Package.Hex);
            command.Parameters.AddWithValue("$origin", entry.Origin);
            command.Parameters.AddWithValue("$at", entry.ImportedAt.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }

        AddContent(batch, entry);
    }

    public void Update(WriteTransaction batch, LibraryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using (var command = SqliteWriteQueue.Command(batch, "UPDATE library_entry SET package_sha256 = $package WHERE id = $id;"))
        {
            command.Parameters.AddWithValue("$id", entry.Id.ToString());
            command.Parameters.AddWithValue("$package", entry.Package.Hex);
            if (command.ExecuteNonQuery() != 1)
            {
                throw new InvalidOperationException($"La entrada {entry.Id} ya no está en la biblioteca.");
            }
        }

        RemoveContent(batch, entry.Id);
        AddContent(batch, entry);
    }

    public bool Rename(WriteTransaction batch, Guid entryId, string name)
    {
        using var command = SqliteWriteQueue.Command(batch, "UPDATE library_entry SET name = $name WHERE id = $id;");
        command.Parameters.AddWithValue("$id", entryId.ToString());
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteNonQuery() == 1;
    }

    public void Remove(WriteTransaction batch, Guid entryId)
    {
        RemoveContent(batch, entryId);
        using var command = SqliteWriteQueue.Command(batch, "DELETE FROM library_entry WHERE id = $id;");
        command.Parameters.AddWithValue("$id", entryId.ToString());
        command.ExecuteNonQuery();
    }

    public LibraryEntry? Find(Guid entryId)
    {
        using var connection = database.OpenRead();
        return Read(On(connection), "WHERE entry.id = $id", parameters => parameters.AddWithValue("$id", entryId.ToString())).SingleOrDefault();
    }

    public LibraryEntry? Find(WriteTransaction batch, Guid entryId) =>
        Read(sql => SqliteWriteQueue.Command(batch, sql), "WHERE entry.id = $id", parameters => parameters.AddWithValue("$id", entryId.ToString()))
            .SingleOrDefault();

    public LibraryEntry? FindInstalled(ProviderItemId item)
    {
        using var connection = database.OpenRead();
        return FindInstalled(On(connection), item);
    }

    public LibraryEntry? FindInstalled(WriteTransaction batch, ProviderItemId item) => FindInstalled(sql => SqliteWriteQueue.Command(batch, sql), item);

    public IReadOnlyList<LibraryEntry> Entries()
    {
        using var connection = database.OpenRead();
        return Read(On(connection), "", _ => { });
    }

    private static Func<string, SqliteCommand> On(SqliteConnection connection) => sql =>
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return command;
    };

    private static void AddContent(WriteTransaction batch, LibraryEntry entry)
    {
        for (var setOrdinal = 0; setOrdinal < entry.Sets.Count; setOrdinal++)
        {
            var set = entry.Sets[setOrdinal];
            using (var command = SqliteWriteQueue.Command(batch, """
                INSERT INTO vpk_set (id, entry_id, ordinal, set_digest, package_sha256) VALUES ($id, $entry, $ordinal, $digest, $package);
                """))
            {
                command.Parameters.AddWithValue("$id", set.Id.ToString());
                command.Parameters.AddWithValue("$entry", entry.Id.ToString());
                command.Parameters.AddWithValue("$ordinal", setOrdinal);
                command.Parameters.AddWithValue("$digest", set.Digest.Hex);
                command.Parameters.AddWithValue("$package", entry.PackageOf(set).Hex);
                command.ExecuteNonQuery();
            }

            for (var memberOrdinal = 0; memberOrdinal < set.Members.Count; memberOrdinal++)
            {
                var member = set.Members[memberOrdinal];
                using var command = SqliteWriteQueue.Command(batch, """
                    INSERT INTO vpk_set_member (set_id, ordinal, chunk, sha256, size, label) VALUES ($set, $ordinal, $chunk, $sha256, $size, $label);
                    """);
                command.Parameters.AddWithValue("$set", set.Id.ToString());
                command.Parameters.AddWithValue("$ordinal", memberOrdinal);
                command.Parameters.AddWithValue("$chunk", (object?)member.Chunk ?? DBNull.Value);
                command.Parameters.AddWithValue("$sha256", member.Sha256.Hex);
                command.Parameters.AddWithValue("$size", member.Size);
                command.Parameters.AddWithValue("$label", JsonSerializer.Serialize(member.Label, LibraryJsonContext.Default.IReadOnlyListString));
                command.ExecuteNonQuery();
            }
        }

        var chosen = entry.Chosen?.Sets ?? [];
        for (var position = 0; position < chosen.Count; position++)
        {
            using var command = SqliteWriteQueue.Command(batch, "INSERT INTO variant_selection (entry_id, position, set_id) VALUES ($entry, $position, $set);");
            command.Parameters.AddWithValue("$entry", entry.Id.ToString());
            command.Parameters.AddWithValue("$position", position);
            command.Parameters.AddWithValue("$set", chosen[position].Id.ToString());
            command.ExecuteNonQuery();
        }

        if (entry.Release is { } release)
        {
            AddRelease(batch, entry.Id, release);
        }

        if (entry.Staged is { } staged)
        {
            AddStaged(batch, entry.Id, staged);
        }
    }

    private static void AddStaged(WriteTransaction batch, Guid entryId, StagedRelease staged)
    {
        using (var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO staged_release (entry_id, version, offer_hash, staged_at) VALUES ($entry, $version, $offer, $at);
            """))
        {
            command.Parameters.AddWithValue("$entry", entryId.ToString());
            command.Parameters.AddWithValue("$version", (object?)staged.Version ?? DBNull.Value);
            command.Parameters.AddWithValue("$offer", staged.OfferHash);
            command.Parameters.AddWithValue("$at", staged.StagedAt.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }

        foreach (var file in staged.Files)
        {
            using var command = SqliteWriteQueue.Command(batch, """
                INSERT INTO staged_file (entry_id, file_id, name, size, md5, sha256, sets) VALUES ($entry, $file, $name, $size, $md5, $sha256, $sets);
                """);
            command.Parameters.AddWithValue("$entry", entryId.ToString());
            command.Parameters.AddWithValue("$file", file.File.Id.Id);
            command.Parameters.AddWithValue("$name", file.File.Name);
            command.Parameters.AddWithValue("$size", file.File.Size);
            command.Parameters.AddWithValue("$md5", (object?)file.File.Md5Hint ?? DBNull.Value);
            command.Parameters.AddWithValue("$sha256", file.File.Content.Hex);
            command.Parameters.AddWithValue("$sets", JsonSerializer.Serialize(
                [.. file.Sets.Select(set => new StagedSetRow(set.Id, [.. set.Members.Select(member => new StagedMemberRow(member.Label, member.Chunk, member.Sha256.Hex, member.Size))]))],
                LibraryJsonContext.Default.IReadOnlyListStagedSetRow));
            command.ExecuteNonQuery();
        }
    }

    private static void RemoveContent(WriteTransaction batch, Guid entryId)
    {
        using var command = SqliteWriteQueue.Command(batch, """
            DELETE FROM staged_file WHERE entry_id = $id;
            DELETE FROM staged_release WHERE entry_id = $id;
            DELETE FROM variant_selection WHERE entry_id = $id;
            DELETE FROM vpk_set_member WHERE set_id IN (SELECT id FROM vpk_set WHERE entry_id = $id);
            DELETE FROM vpk_set WHERE entry_id = $id;
            DELETE FROM installed_file WHERE entry_id = $id;
            DELETE FROM installed_release WHERE entry_id = $id;
            """);
        command.Parameters.AddWithValue("$id", entryId.ToString());
        command.ExecuteNonQuery();
    }

    private static void AddRelease(WriteTransaction batch, Guid entryId, InstalledRelease release)
    {
        using (var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO installed_release (entry_id, provider, section, item_id, version, offer_hash, installed_at)
            VALUES ($entry, $provider, $section, $item, $version, $offer, $at);
            """))
        {
            command.Parameters.AddWithValue("$entry", entryId.ToString());
            command.Parameters.AddWithValue("$provider", release.Item.Provider.ToString());
            command.Parameters.AddWithValue("$section", release.Item.Section.ToString());
            command.Parameters.AddWithValue("$item", release.Item.Id);
            command.Parameters.AddWithValue("$version", (object?)release.Version ?? DBNull.Value);
            command.Parameters.AddWithValue("$offer", release.OfferHash);
            command.Parameters.AddWithValue("$at", release.InstalledAt.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }

        foreach (var file in release.Files)
        {
            using var command = SqliteWriteQueue.Command(batch, """
                INSERT INTO installed_file (entry_id, file_id, name, size, md5, sha256) VALUES ($entry, $file, $name, $size, $md5, $sha256);
                """);
            command.Parameters.AddWithValue("$entry", entryId.ToString());
            command.Parameters.AddWithValue("$file", file.Id.Id);
            command.Parameters.AddWithValue("$name", file.Name);
            command.Parameters.AddWithValue("$size", file.Size);
            command.Parameters.AddWithValue("$md5", (object?)file.Md5Hint ?? DBNull.Value);
            command.Parameters.AddWithValue("$sha256", file.Content.Hex);
            command.ExecuteNonQuery();
        }
    }

    private static LibraryEntry? FindInstalled(Func<string, SqliteCommand> create, ProviderItemId item)
    {
        ArgumentNullException.ThrowIfNull(item);
        string? id;
        using (var command = create("SELECT entry_id FROM installed_release WHERE provider = $provider AND section = $section AND item_id = $item;"))
        {
            command.Parameters.AddWithValue("$provider", item.Provider.ToString());
            command.Parameters.AddWithValue("$section", item.Section.ToString());
            command.Parameters.AddWithValue("$item", item.Id);
            id = command.ExecuteScalar() as string;
        }

        return id is null ? null : Read(create, "WHERE entry.id = $id", parameters => parameters.AddWithValue("$id", id)).SingleOrDefault();
    }

    private static Dictionary<Guid, InstalledRelease> ReadReleases(Func<string, SqliteCommand> create, string where, Action<SqliteParameterCollection> bind)
    {
        using var command = create($"""
            SELECT release.entry_id, release.provider, release.section, release.item_id, release.version, release.offer_hash, release.installed_at,
                   file.file_id, file.name, file.size, file.md5, file.sha256
            FROM installed_release AS release
            JOIN library_entry AS entry ON entry.id = release.entry_id
            LEFT JOIN installed_file AS file ON file.entry_id = release.entry_id
            {where}
            ORDER BY release.entry_id, file.rowid;
            """);
        bind(command.Parameters);
        using var reader = command.ExecuteReader();
        var releases = new Dictionary<Guid, (InstalledRelease Release, List<InstalledFile> Files)>();
        while (reader.Read())
        {
            var entryId = Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture);
            var provider = Enum.Parse<CatalogProvider>(reader.GetString(1));
            if (!releases.TryGetValue(entryId, out var known))
            {
                known = (new InstalledRelease(
                    new ProviderItemId(provider, Enum.Parse<CatalogSection>(reader.GetString(2)), reader.GetInt64(3)),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.GetString(5),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
                    []), []);
                releases.Add(entryId, known);
            }

            if (!reader.IsDBNull(7))
            {
                known.Files.Add(new InstalledFile(new ProviderFileId(provider, reader.GetInt64(7)), reader.GetString(8), reader.GetInt64(9),
                    reader.IsDBNull(10) ? null : reader.GetString(10), Sha256.Parse(reader.GetString(11))));
            }
        }

        return releases.ToDictionary(pair => pair.Key, pair => pair.Value.Release with { Files = pair.Value.Files });
    }

    private static Dictionary<Guid, StagedRelease> ReadStaged(Func<string, SqliteCommand> create, string where, Action<SqliteParameterCollection> bind)
    {
        using var command = create($"""
            SELECT staged.entry_id, staged.version, staged.offer_hash, staged.staged_at, release.provider,
                   file.file_id, file.name, file.size, file.md5, file.sha256, file.sets
            FROM staged_release AS staged
            JOIN installed_release AS release ON release.entry_id = staged.entry_id
            JOIN library_entry AS entry ON entry.id = staged.entry_id
            LEFT JOIN staged_file AS file ON file.entry_id = staged.entry_id
            {where}
            ORDER BY staged.entry_id, file.rowid;
            """);
        bind(command.Parameters);
        using var reader = command.ExecuteReader();
        var staged = new Dictionary<Guid, (StagedRelease Release, List<StagedFile> Files)>();
        while (reader.Read())
        {
            var entryId = Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture);
            if (!staged.TryGetValue(entryId, out var known))
            {
                known = (new StagedRelease(reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetString(2),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3)), []), []);
                staged.Add(entryId, known);
            }

            if (reader.IsDBNull(5))
            {
                continue;
            }

            var provider = Enum.Parse<CatalogProvider>(reader.GetString(4));
            var sets = JsonSerializer.Deserialize(reader.GetString(10), LibraryJsonContext.Default.IReadOnlyListStagedSetRow) ?? [];
            known.Files.Add(new StagedFile(
                new InstalledFile(new ProviderFileId(provider, reader.GetInt64(5)), reader.GetString(6), reader.GetInt64(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8), Sha256.Parse(reader.GetString(9))),
                [.. sets.Select(set => new VpkSet(set.Id, [.. set.Members.Select(member => new VpkSetMember(member.Label, member.Chunk, Sha256.Parse(member.Sha256), member.Size))]))]));
        }

        return staged.ToDictionary(pair => pair.Key, pair => pair.Value.Release with { Files = pair.Value.Files });
    }

    private static Dictionary<Guid, List<Guid>> ReadSelections(Func<string, SqliteCommand> create, string where, Action<SqliteParameterCollection> bind)
    {
        using var command = create($"""
            SELECT selection.entry_id, selection.set_id
            FROM variant_selection AS selection
            JOIN library_entry AS entry ON entry.id = selection.entry_id
            {where}
            ORDER BY selection.entry_id, selection.position;
            """);
        bind(command.Parameters);
        using var reader = command.ExecuteReader();
        var selections = new Dictionary<Guid, List<Guid>>();
        while (reader.Read())
        {
            var entryId = Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture);
            if (!selections.TryGetValue(entryId, out var sets))
            {
                selections[entryId] = sets = [];
            }

            sets.Add(Guid.Parse(reader.GetString(1), CultureInfo.InvariantCulture));
        }

        return selections;
    }

    private static List<LibraryEntry> Read(Func<string, SqliteCommand> create, string where, Action<SqliteParameterCollection> bind)
    {
        var entries = new List<(LibraryEntry Entry, List<(Guid Id, Sha256? Package, List<VpkSetMember> Members)> Sets)>();
        using (var command = create($"""
            SELECT entry.id, entry.name, entry.package_sha256, entry.origin, entry.imported_at,
                   vpk_set.id, vpk_set.package_sha256, member.chunk, member.sha256, member.size, member.label
            FROM library_entry AS entry
            LEFT JOIN vpk_set ON vpk_set.entry_id = entry.id
            LEFT JOIN vpk_set_member AS member ON member.set_id = vpk_set.id
            {where}
            ORDER BY entry.imported_at, entry.id, vpk_set.ordinal, member.ordinal;
            """))
        {
            bind(command.Parameters);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var entryId = Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture);
                if (entries.Count == 0 || entries[^1].Entry.Id != entryId)
                {
                    var entry = new LibraryEntry(
                        entryId,
                        reader.GetString(1),
                        Sha256.Parse(reader.GetString(2)),
                        reader.GetString(3),
                        DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)),
                        []);
                    entries.Add((entry, []));
                }

                if (reader.IsDBNull(5))
                {
                    continue;
                }

                var sets = entries[^1].Sets;
                var setId = Guid.Parse(reader.GetString(5), CultureInfo.InvariantCulture);
                if (sets.Count == 0 || sets[^1].Id != setId)
                {
                    sets.Add((setId, reader.IsDBNull(6) ? null : Sha256.Parse(reader.GetString(6)), []));
                }

                if (reader.IsDBNull(8))
                {
                    continue;
                }

                sets[^1].Members.Add(new VpkSetMember(
                    JsonSerializer.Deserialize(reader.GetString(10), LibraryJsonContext.Default.IReadOnlyListString) ?? [],
                    reader.IsDBNull(7) ? null : reader.GetInt32(7),
                    Sha256.Parse(reader.GetString(8)),
                    reader.GetInt64(9)));
            }
        }

        if (entries.Count == 0)
        {
            return [];
        }

        var releases = ReadReleases(create, where, bind);
        var selections = ReadSelections(create, where, bind);
        var staged = ReadStaged(create, where, bind);
        return [.. entries.Select(item =>
        {
            var sets = item.Sets.Select(set => new VpkSet(set.Id, set.Members)).ToList();
            var chosen = selections.GetValueOrDefault(item.Entry.Id)?.Select(id => sets.Find(set => set.Id == id)).OfType<VpkSet>().ToList();
            return item.Entry with
            {
                Sets = sets,
                SetPackages = item.Sets.Where(set => set.Package is not null).ToDictionary(set => set.Id, set => set.Package!),
                Chosen = chosen is { Count: > 0 } ? new VariantSelection(chosen) : null,
                Release = releases.GetValueOrDefault(item.Entry.Id),
                Staged = staged.GetValueOrDefault(item.Entry.Id),
            };
        })];
    }
}

internal sealed record StagedSetRow(Guid Id, IReadOnlyList<StagedMemberRow> Members);

internal sealed record StagedMemberRow(IReadOnlyList<string> Label, int? Chunk, string Sha256, long Size);

[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(IReadOnlyList<StagedSetRow>))]
internal sealed partial class LibraryJsonContext : JsonSerializerContext;
