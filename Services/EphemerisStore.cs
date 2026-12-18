using System.Data;
using System.Globalization;
using System.Text.Json;
using Ephemeris.Models;
using Microsoft.Data.Sqlite;

namespace Ephemeris.Services;

public sealed partial class EphemerisStore(
    EphemerisPaths paths,
    ILogger<EphemerisStore> logger)
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = paths.DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared,
        Pooling = true,
        ForeignKeys = true,
    }.ToString();

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string DatabasePath => paths.DatabasePath;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = Schema;
        await command.ExecuteNonQueryAsync(cancellationToken);
        EphemerisPaths.HardenFile(paths.DatabasePath);
        logger.LogInformation("Ephemeris database ready at {DatabasePath}", paths.DatabasePath);
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;";
        await command.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    // ───────────────────────── Authentication ─────────────────────────

    public async Task<int> CountUsersAsync(CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM users;";
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    public async Task<User?> FindUserByUsernameAsync(
        string username,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM users WHERE username = $username COLLATE NOCASE LIMIT 1;";
        command.Parameters.AddWithValue("$username", username);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadUser(reader) : null;
    }

    public async Task<User?> FindUserByIdAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM users WHERE id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", id);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadUser(reader) : null;
    }

    public async Task InsertUserAsync(User user, CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO users (
                id, username, password_hash, avatar_url, first_name, last_name,
                email, role, permissions_json, two_factor_enabled, created_at)
            VALUES (
                $id, $username, $passwordHash, $avatarUrl, $firstName, $lastName,
                $email, $role, $permissions, $twoFactor, $createdAt);
            """;
        Add(command, "$id", user.Id);
        Add(command, "$username", user.Username);
        Add(command, "$passwordHash", user.PasswordHash);
        Add(command, "$avatarUrl", user.AvatarUrl);
        Add(command, "$firstName", user.FirstName);
        Add(command, "$lastName", user.LastName);
        Add(command, "$email", user.Email);
        Add(command, "$role", user.Role);
        Add(command, "$permissions", JsonSerializer.Serialize(user.Permissions, JsonOptions));
        Add(command, "$twoFactor", user.TwoFactorEnabled ? 1 : 0);
        Add(command, "$createdAt", Format(user.CreatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateUserAsync(User user, CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE users SET
                username = $username,
                password_hash = $passwordHash,
                avatar_url = $avatarUrl,
                first_name = $firstName,
                last_name = $lastName,
                email = $email,
                role = $role,
                permissions_json = $permissions,
                two_factor_enabled = $twoFactor
            WHERE id = $id;
            """;
        Add(command, "$id", user.Id);
        Add(command, "$username", user.Username);
        Add(command, "$passwordHash", user.PasswordHash);
        Add(command, "$avatarUrl", user.AvatarUrl);
        Add(command, "$firstName", user.FirstName);
        Add(command, "$lastName", user.LastName);
        Add(command, "$email", user.Email);
        Add(command, "$role", user.Role);
        Add(command, "$permissions", JsonSerializer.Serialize(user.Permissions, JsonOptions));
        Add(command, "$twoFactor", user.TwoFactorEnabled ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<WebAuthnCredential>> ListCredentialsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var result = new List<WebAuthnCredential>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM webauthn_credentials WHERE user_id = $userId ORDER BY created_at DESC;";
        command.Parameters.AddWithValue("$userId", userId);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadCredential(reader));
        return result;
    }

    public async Task<WebAuthnCredential?> FindCredentialByRawIdAsync(
        byte[] credentialId,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM webauthn_credentials WHERE credential_id = $credentialId LIMIT 1;";
        command.Parameters.Add("$credentialId", SqliteType.Blob).Value = credentialId;
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadCredential(reader) : null;
    }

    public async Task<bool> CredentialExistsAsync(
        byte[] credentialId,
        CancellationToken cancellationToken = default) =>
        await FindCredentialByRawIdAsync(credentialId, cancellationToken) is not null;

    public async Task InsertCredentialAsync(
        WebAuthnCredential credential,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO webauthn_credentials (
                id, user_id, username, credential_id, public_key, user_handle,
                sign_count, credential_type, nickname, created_at, last_used_at)
            VALUES (
                $id, $userId, $username, $credentialId, $publicKey, $userHandle,
                $signCount, $credentialType, $nickname, $createdAt, $lastUsedAt);
            """;
        AddCredentialParameters(command, credential);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateCredentialAsync(
        WebAuthnCredential credential,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE webauthn_credentials SET
                sign_count = $signCount,
                nickname = $nickname,
                last_used_at = $lastUsedAt
            WHERE id = $id;
            """;
        Add(command, "$id", credential.Id);
        Add(command, "$signCount", (long)credential.SignCount);
        Add(command, "$nickname", credential.Nickname);
        Add(command, "$lastUsedAt", Format(credential.LastUsedAt));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> DeleteCredentialAsync(
        string id,
        string userId,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM webauthn_credentials WHERE id = $id AND user_id = $userId;";
        Add(command, "$id", id);
        Add(command, "$userId", userId);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> HasCredentialsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM webauthn_credentials WHERE user_id = $userId);";
        Add(command, "$userId", userId);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) == 1;
    }

    private static User ReadUser(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Username = reader.GetString(reader.GetOrdinal("username")),
        PasswordHash = reader.GetString(reader.GetOrdinal("password_hash")),
        AvatarUrl = reader.GetString(reader.GetOrdinal("avatar_url")),
        FirstName = reader.GetString(reader.GetOrdinal("first_name")),
        LastName = reader.GetString(reader.GetOrdinal("last_name")),
        Email = reader.GetString(reader.GetOrdinal("email")),
        Role = reader.GetString(reader.GetOrdinal("role")),
        Permissions = DeserializeList(reader.GetString(reader.GetOrdinal("permissions_json"))),
        TwoFactorEnabled = reader.GetInt64(reader.GetOrdinal("two_factor_enabled")) == 1,
        CreatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("created_at"))).UtcDateTime,
    };

    private static WebAuthnCredential ReadCredential(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        UserId = reader.GetString(reader.GetOrdinal("user_id")),
        Username = reader.GetString(reader.GetOrdinal("username")),
        CredentialId = (byte[])reader["credential_id"],
        PublicKey = (byte[])reader["public_key"],
        UserHandle = (byte[])reader["user_handle"],
        SignCount = checked((uint)reader.GetInt64(reader.GetOrdinal("sign_count"))),
        CredType = reader.GetString(reader.GetOrdinal("credential_type")),
        Nickname = reader.GetString(reader.GetOrdinal("nickname")),
        CreatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("created_at"))).UtcDateTime,
        LastUsedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("last_used_at"))).UtcDateTime,
    };

    private static void AddCredentialParameters(SqliteCommand command, WebAuthnCredential value)
    {
        Add(command, "$id", value.Id);
        Add(command, "$userId", value.UserId);
        Add(command, "$username", value.Username);
        command.Parameters.Add("$credentialId", SqliteType.Blob).Value = value.CredentialId;
        command.Parameters.Add("$publicKey", SqliteType.Blob).Value = value.PublicKey;
        command.Parameters.Add("$userHandle", SqliteType.Blob).Value = value.UserHandle;
        Add(command, "$signCount", (long)value.SignCount);
        Add(command, "$credentialType", value.CredType);
        Add(command, "$nickname", value.Nickname);
        Add(command, "$createdAt", Format(value.CreatedAt));
        Add(command, "$lastUsedAt", Format(value.LastUsedAt));
    }

    internal static void Add(SqliteCommand command, string name, object? value) =>
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);

    internal static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    internal static string Format(DateTime value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    internal static DateTimeOffset ParseDateTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    internal static DateTimeOffset? ReadNullableDate(SqliteDataReader reader, string column)
    {
        int ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : ParseDateTime(reader.GetString(ordinal));
    }

    internal static string? ReadNullableString(SqliteDataReader reader, string column)
    {
        int ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    internal static IReadOnlyList<string> DeserializeReadOnlyList(string json) =>
        JsonSerializer.Deserialize<string[]>(json, JsonOptions) ?? [];

    private static List<string> DeserializeList(string json) =>
        JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? [];

    internal static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    private const string Schema = """
        PRAGMA journal_mode=WAL;
        PRAGMA synchronous=NORMAL;
        PRAGMA foreign_keys=ON;

        CREATE TABLE IF NOT EXISTS schema_info (
            version INTEGER NOT NULL
        );
        INSERT INTO schema_info(version)
        SELECT 1 WHERE NOT EXISTS (SELECT 1 FROM schema_info);

        CREATE TABLE IF NOT EXISTS users (
            id TEXT PRIMARY KEY,
            username TEXT NOT NULL COLLATE NOCASE UNIQUE,
            password_hash TEXT NOT NULL,
            avatar_url TEXT NOT NULL DEFAULT '',
            first_name TEXT NOT NULL DEFAULT '',
            last_name TEXT NOT NULL DEFAULT '',
            email TEXT NOT NULL DEFAULT '',
            role TEXT NOT NULL,
            permissions_json TEXT NOT NULL DEFAULT '[]',
            two_factor_enabled INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS webauthn_credentials (
            id TEXT PRIMARY KEY,
            user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
            username TEXT NOT NULL,
            credential_id BLOB NOT NULL UNIQUE,
            public_key BLOB NOT NULL,
            user_handle BLOB NOT NULL,
            sign_count INTEGER NOT NULL,
            credential_type TEXT NOT NULL,
            nickname TEXT NOT NULL,
            created_at TEXT NOT NULL,
            last_used_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_webauthn_user ON webauthn_credentials(user_id);

        CREATE TABLE IF NOT EXISTS projects (
            id TEXT PRIMARY KEY,
            slug TEXT NOT NULL COLLATE NOCASE UNIQUE,
            name TEXT NOT NULL,
            summary TEXT NOT NULL DEFAULT '',
            status TEXT NOT NULL,
            health TEXT NOT NULL,
            primary_source_path TEXT,
            repository_path TEXT,
            repository_url TEXT,
            branch TEXT,
            tags_json TEXT NOT NULL DEFAULT '[]',
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            last_activity_at TEXT
        );

        CREATE TABLE IF NOT EXISTS work_items (
            id TEXT PRIMARY KEY,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            parent_id TEXT REFERENCES work_items(id) ON DELETE SET NULL,
            kind TEXT NOT NULL,
            title TEXT NOT NULL,
            description TEXT NOT NULL DEFAULT '',
            status TEXT NOT NULL,
            priority INTEGER NOT NULL DEFAULT 2 CHECK(priority BETWEEN 0 AND 4),
            progress INTEGER NOT NULL DEFAULT 0 CHECK(progress BETWEEN 0 AND 100),
            due_at TEXT,
            source_uri TEXT,
            source_line INTEGER,
            source_key TEXT,
            origin TEXT NOT NULL DEFAULT 'manual',
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            UNIQUE(project_id, source_key)
        );
        CREATE INDEX IF NOT EXISTS ix_work_items_project ON work_items(project_id, kind, status);
        CREATE INDEX IF NOT EXISTS ix_work_items_parent ON work_items(parent_id);

        CREATE TABLE IF NOT EXISTS relationships (
            id TEXT PRIMARY KEY,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            from_id TEXT NOT NULL,
            to_id TEXT NOT NULL,
            kind TEXT NOT NULL,
            summary TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            UNIQUE(project_id, from_id, to_id, kind)
        );
        CREATE INDEX IF NOT EXISTS ix_relationships_project ON relationships(project_id);

        CREATE TABLE IF NOT EXISTS evidence (
            id TEXT PRIMARY KEY,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            kind TEXT NOT NULL,
            title TEXT NOT NULL,
            summary TEXT NOT NULL DEFAULT '',
            source_uri TEXT NOT NULL,
            source_ref TEXT NOT NULL DEFAULT '',
            content_hash TEXT NOT NULL DEFAULT '',
            metadata_json TEXT NOT NULL DEFAULT '{}',
            observed_at TEXT NOT NULL,
            indexed_at TEXT NOT NULL,
            UNIQUE(project_id, kind, source_uri, source_ref)
        );
        CREATE INDEX IF NOT EXISTS ix_evidence_project ON evidence(project_id, observed_at DESC);
        CREATE INDEX IF NOT EXISTS ix_evidence_hash ON evidence(content_hash);

        CREATE TABLE IF NOT EXISTS project_events (
            sequence INTEGER PRIMARY KEY AUTOINCREMENT,
            stream_id TEXT NOT NULL,
            project_id TEXT REFERENCES projects(id) ON DELETE CASCADE,
            kind TEXT NOT NULL,
            actor TEXT NOT NULL,
            payload_json TEXT NOT NULL DEFAULT '{}',
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_events_project ON project_events(project_id, sequence DESC);

        CREATE TABLE IF NOT EXISTS agent_runs (
            id TEXT PRIMARY KEY,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            operation TEXT NOT NULL,
            provider TEXT NOT NULL,
            model TEXT NOT NULL,
            prompt TEXT NOT NULL,
            response TEXT NOT NULL,
            evidence_ids_json TEXT NOT NULL DEFAULT '[]',
            used_fallback INTEGER NOT NULL DEFAULT 0,
            input_tokens INTEGER NOT NULL DEFAULT 0,
            output_tokens INTEGER NOT NULL DEFAULT 0,
            started_at TEXT NOT NULL,
            finished_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_agent_runs_project ON agent_runs(project_id, finished_at DESC);

        CREATE TABLE IF NOT EXISTS proposals (
            id TEXT PRIMARY KEY,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            kind TEXT NOT NULL,
            status TEXT NOT NULL,
            title TEXT NOT NULL,
            summary TEXT NOT NULL DEFAULT '',
            target_path TEXT NOT NULL,
            base_hash TEXT NOT NULL DEFAULT '',
            before_content TEXT NOT NULL DEFAULT '',
            after_content TEXT NOT NULL DEFAULT '',
            diff TEXT NOT NULL DEFAULT '',
            agent_run_id TEXT REFERENCES agent_runs(id) ON DELETE SET NULL,
            created_by TEXT NOT NULL,
            created_at TEXT NOT NULL,
            reviewed_at TEXT,
            review_message TEXT
        );
        CREATE INDEX IF NOT EXISTS ix_proposals_status ON proposals(status, created_at DESC);
        CREATE INDEX IF NOT EXISTS ix_proposals_project ON proposals(project_id, created_at DESC);

        CREATE TABLE IF NOT EXISTS pulse_plans (
            id TEXT PRIMARY KEY,
            actor TEXT NOT NULL,
            available_minutes INTEGER NOT NULL CHECK(available_minutes BETWEEN 15 AND 720),
            energy TEXT NOT NULL,
            mode TEXT NOT NULL,
            direction TEXT NOT NULL DEFAULT '',
            project_filter TEXT,
            candidate_count INTEGER NOT NULL DEFAULT 0,
            excluded_count INTEGER NOT NULL DEFAULT 0,
            recommendations_json TEXT NOT NULL DEFAULT '[]',
            generated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_pulse_plans_actor ON pulse_plans(actor, generated_at DESC);

        CREATE TABLE IF NOT EXISTS pulse_sessions (
            id TEXT PRIMARY KEY,
            plan_id TEXT REFERENCES pulse_plans(id) ON DELETE SET NULL,
            recommendation_id TEXT,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            work_item_id TEXT REFERENCES work_items(id) ON DELETE SET NULL,
            title TEXT NOT NULL,
            objective TEXT NOT NULL,
            status TEXT NOT NULL,
            energy TEXT NOT NULL,
            mode TEXT NOT NULL,
            available_minutes INTEGER NOT NULL,
            planned_minutes INTEGER NOT NULL,
            recommendation_score INTEGER NOT NULL DEFAULT 0,
            context_markdown TEXT NOT NULL DEFAULT '',
            context_agent_run_id TEXT REFERENCES agent_runs(id) ON DELETE SET NULL,
            reconcile_agent_run_id TEXT REFERENCES agent_runs(id) ON DELETE SET NULL,
            reconcile_proposal_id TEXT REFERENCES proposals(id) ON DELETE SET NULL,
            log_proposal_id TEXT REFERENCES proposals(id) ON DELETE SET NULL,
            outcome TEXT,
            closing_summary TEXT NOT NULL DEFAULT '',
            created_by TEXT NOT NULL,
            started_at TEXT NOT NULL,
            target_end_at TEXT NOT NULL,
            paused_at TEXT,
            paused_seconds INTEGER NOT NULL DEFAULT 0,
            completed_at TEXT,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_pulse_sessions_actor ON pulse_sessions(created_by, status, started_at DESC);
        CREATE INDEX IF NOT EXISTS ix_pulse_sessions_project ON pulse_sessions(project_id, started_at DESC);
        CREATE UNIQUE INDEX IF NOT EXISTS ux_pulse_one_active ON pulse_sessions((1))
            WHERE status IN ('Preparing', 'Active', 'Paused', 'Completing');

        CREATE TABLE IF NOT EXISTS pulse_entries (
            id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES pulse_sessions(id) ON DELETE CASCADE,
            project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            kind TEXT NOT NULL,
            content TEXT NOT NULL,
            evidence_uri TEXT,
            created_by TEXT NOT NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_pulse_entries_session ON pulse_entries(session_id, created_at ASC);

        CREATE TABLE IF NOT EXISTS index_runs (
            id TEXT PRIMARY KEY,
            trigger_name TEXT NOT NULL,
            status TEXT NOT NULL,
            projects_seen INTEGER NOT NULL DEFAULT 0,
            documents_seen INTEGER NOT NULL DEFAULT 0,
            repositories_seen INTEGER NOT NULL DEFAULT 0,
            evidence_changed INTEGER NOT NULL DEFAULT 0,
            warnings_json TEXT NOT NULL DEFAULT '[]',
            started_at TEXT NOT NULL,
            finished_at TEXT
        );
        CREATE INDEX IF NOT EXISTS ix_index_runs_started ON index_runs(started_at DESC);

        UPDATE schema_info SET version = 2 WHERE version < 2;
        """;
}
