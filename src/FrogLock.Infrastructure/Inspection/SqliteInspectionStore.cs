using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Inspection;

[SupportedOSPlatform("windows")]
internal sealed class SqliteInspectionStore(SqliteConnectionFactory database) : IInspectionStore
{
    private volatile bool _checkedThisRun;

    private static readonly Dictionary<InspectionVerdict, string> _verdicts = new()
    {
        [InspectionVerdict.Completed] = "completed",
        [InspectionVerdict.Rejected] = "rejected",
        [InspectionVerdict.Incomplete] = "incomplete",
    };

    private static readonly Dictionary<TrustVerdict, string> _trustVerdicts = new()
    {
        [TrustVerdict.Approved] = "approved",
        [TrustVerdict.Rejected] = "rejected",
    };

    public void SaveReport(WriteTransaction batch, InspectionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO inspection_report (sha256, policy_version, inspector_version, inspected_at, verdict, body)
            VALUES ($sha256, $policy, $inspector, $at, $verdict, $body)
            ON CONFLICT (sha256, policy_version, inspector_version) DO UPDATE SET
                inspected_at = excluded.inspected_at, verdict = excluded.verdict, body = excluded.body;
            """);
        BindIdentity(command.Parameters, report.Artifact, report.Inspector);
        command.Parameters.AddWithValue("$at", report.InspectedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$verdict", _verdicts[report.Verdict]);
        command.Parameters.AddWithValue("$body", JsonSerializer.Serialize(
            new ReportBody(report.Problems, report.Sets, report.Findings, report.NotAnalyzed, report.Reader), InspectionJsonContext.Default.ReportBody));
        command.ExecuteNonQuery();
    }

    public InspectionReport? FindReport(Sha256 artifact, InspectorVersion inspector)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentNullException.ThrowIfNull(inspector);
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT inspected_at, verdict, body FROM inspection_report
            WHERE sha256 = $sha256 AND policy_version = $policy AND inspector_version = $inspector;
            """;
        BindIdentity(command.Parameters, artifact, inspector);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        ReportBody? body;
        try
        {
            body = JsonSerializer.Deserialize(reader.GetString(2), InspectionJsonContext.Default.ReportBody);
        }
        catch (JsonException)
        {
            return null;
        }

        return body is null ? null : new InspectionReport(
            artifact,
            inspector,
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)),
            _verdicts.Single(pair => pair.Value == reader.GetString(1)).Key,
            body.Problems,
            body.Sets,
            body.Findings,
            body.NotAnalyzed)
        {
            Reader = body.Reader,
        };
    }

    public void SaveDecision(WriteTransaction batch, TrustDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO trust_decision (sha256, policy_version, inspector_version, verdict, decided_at)
            VALUES ($sha256, $policy, $inspector, $verdict, $at)
            ON CONFLICT (sha256, policy_version, inspector_version) DO UPDATE SET verdict = excluded.verdict, decided_at = excluded.decided_at;
            """);
        BindIdentity(command.Parameters, decision.Artifact, decision.Inspector);
        command.Parameters.AddWithValue("$verdict", _trustVerdicts[decision.Verdict]);
        command.Parameters.AddWithValue("$at", decision.DecidedAt.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<TrustDecision> DecisionsFor(Sha256 artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return DecisionsFor([artifact])[artifact];
    }

    public IReadOnlyDictionary<Sha256, IReadOnlyList<TrustDecision>> DecisionsFor(IReadOnlyCollection<Sha256> artifacts)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        var found = artifacts.Distinct().ToDictionary(artifact => artifact.Hex, artifact => (Artifact: artifact, Decisions: new List<TrustDecision>()));
        if (found.Count > 0)
        {
            using var connection = database.OpenRead();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT sha256, policy_version, inspector_version, verdict, decided_at FROM trust_decision
                WHERE sha256 IN (SELECT value FROM json_each($sha256s)) ORDER BY decided_at, policy_version, inspector_version;
                """;
            command.Parameters.AddWithValue("$sha256s", "[\"" + string.Join("\",\"", found.Keys) + "\"]");
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var (artifact, decisions) = found[reader.GetString(0)];
                decisions.Add(new TrustDecision(
                    artifact,
                    new InspectorVersion(reader.GetInt32(1), reader.GetString(2)),
                    _trustVerdicts.Single(pair => pair.Value == reader.GetString(3)).Key,
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4))));
            }
        }

        return found.Values.ToDictionary(pair => pair.Artifact, pair => (IReadOnlyList<TrustDecision>)pair.Decisions);
    }

    public void SaveIsolationCheck(WriteTransaction batch, IsolationStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO isolation_check (id, checked_at, mechanism, failed_check, reason) VALUES (1, $at, $mechanism, $failed, $reason)
            ON CONFLICT (id) DO UPDATE SET
                checked_at = excluded.checked_at, mechanism = excluded.mechanism, failed_check = excluded.failed_check, reason = excluded.reason;
            """);
        command.Parameters.AddWithValue("$at", status.CheckedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$mechanism", status.Mechanism);
        command.Parameters.AddWithValue("$failed", (object?)status.FailedCheck?.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("$reason", status.Reason);
        command.ExecuteNonQuery();
        _checkedThisRun = true;
    }

    public IsolationStatus? LatestIsolationCheck()
    {
        if (!_checkedThisRun)
        {
            return null;
        }

        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT checked_at, mechanism, failed_check, reason FROM isolation_check WHERE id = 1;";
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? IsolationStatus.Restore(
                reader.GetString(1),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)),
                reader.IsDBNull(2) ? null : Enum.Parse<IsolationCheck>(reader.GetString(2)),
                reader.GetString(3))
            : null;
    }

    private static void BindIdentity(SqliteParameterCollection parameters, Sha256 artifact, InspectorVersion inspector)
    {
        parameters.AddWithValue("$sha256", artifact.Hex);
        parameters.AddWithValue("$policy", inspector.Policy);
        parameters.AddWithValue("$inspector", inspector.Inspector);
    }
}

internal sealed record ReportBody(
    IReadOnlyList<InspectionProblem> Problems,
    IReadOnlyList<InspectedSet> Sets,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<NotAnalyzedEntry> NotAnalyzed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reader = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    IgnoreReadOnlyProperties = true,
    UseStringEnumConverter = true,
    Converters = [typeof(Sha256JsonConverter)])]
[JsonSerializable(typeof(ReportBody))]
internal sealed partial class InspectionJsonContext : JsonSerializerContext;

internal sealed class Sha256JsonConverter : JsonConverter<Sha256>
{
    public override Sha256 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Sha256.TryParse(reader.GetString(), out var value) ? value : throw new JsonException("Huella SHA-256 no válida.");

    public override void Write(Utf8JsonWriter writer, Sha256 value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStringValue(value.Hex);
    }
}
