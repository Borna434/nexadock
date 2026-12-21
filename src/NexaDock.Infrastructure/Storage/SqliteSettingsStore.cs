using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Core.Settings;

namespace NexaDock.Infrastructure.Storage;

/// <summary>
/// Stores settings as a JSON document in a small SQLite key/value table. Only a database SQLite itself
/// calls damaged is moved aside (never deleted) and replaced; a locked file or a full disk is reported
/// instead, because the same file also holds notes, to-dos and sign-ins.
/// </summary>
public sealed class SqliteSettingsStore : ISettingsStore, IKeyValueStore
{
    internal const string DataKeyPrefix = "data.";

    internal const string SettingsKey = "dock.settings";
    internal const int StorageSchemaVersion = 1;

    /// <summary>Settings that could not be read are kept under this prefix when new ones replace them.</summary>
    internal const string UnreadableKeyPrefix = "unreadable.";

    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    private readonly string _databasePath;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private bool _keepStoredSettings;

    public SqliteSettingsStore(string databasePath, ILogger<SqliteSettingsStore>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _databasePath = Path.GetFullPath(databasePath);
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string DatabasePath => _databasePath;

    public SettingsLoadResult Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_databasePath))
            {
                return new SettingsLoadResult(DockSettings.Default, SettingsLoadStatus.NotFound);
            }

            string? json;
            try
            {
                json = Read(SettingsKey);
            }
            catch (SqliteException ex) when (!IsDamaged(ex))
            {
                _keepStoredSettings = true;
                _logger.LogWarning(ex, "Settings database could not be read right now; using defaults.");
                return new SettingsLoadResult(DockSettings.Default, SettingsLoadStatus.Recovered, $"Database not available: {ex.Message}");
            }
            catch (SqliteException ex)
            {
                var backup = QuarantineDatabase();
                _logger.LogWarning(ex, "Settings database was unreadable; moved to {Backup} and using defaults.", backup);
                return new SettingsLoadResult(DockSettings.Default, SettingsLoadStatus.Recovered, $"Database unreadable: {ex.Message}");
            }

            if (json is null)
            {
                return new SettingsLoadResult(DockSettings.Default, SettingsLoadStatus.NotFound);
            }

            var settings = SettingsSerializer.Deserialize(json);
            if (settings is null)
            {
                _keepStoredSettings = true;
                _logger.LogWarning("Stored settings JSON was invalid; using defaults.");
                return new SettingsLoadResult(DockSettings.Default, SettingsLoadStatus.Recovered, "Stored settings were not valid JSON.");
            }

            return new SettingsLoadResult(settings, SettingsLoadStatus.Loaded);
        }
    }

    public void Save(DockSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var json = SettingsSerializer.Serialize(settings);

        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
            try
            {
                WriteJson(json);
            }
            catch (SqliteException ex) when (IsDamaged(ex))
            {
                // A corrupt file blocks writes too: set it aside and retry once on a fresh database.
                var backup = QuarantineDatabase();
                _logger.LogWarning(ex, "Settings database rejected a write; moved to {Backup} and retrying.", backup);
                WriteJson(json);
            }
        }
    }

    /// <summary>Reads widget content stored under <c>data.{key}</c>; <c>null</c> when missing or unreadable.</summary>
    public string? Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_gate)
        {
            if (!File.Exists(_databasePath))
            {
                return null;
            }

            try
            {
                return Read(DataKeyPrefix + key);
            }
            catch (SqliteException ex)
            {
                _logger.LogWarning(ex, "Reading {Key} failed.", key);
                return null;
            }
        }
    }

    public IReadOnlyDictionary<string, string> GetAll()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        lock (_gate)
        {
            if (!File.Exists(_databasePath))
            {
                return result;
            }

            try
            {
                using var connection = Open(SqliteOpenMode.ReadWrite);
                if (!HasSchema(connection))
                {
                    return result;
                }

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT key, value FROM settings WHERE key LIKE 'data.%';";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    result[reader.GetString(0)[DataKeyPrefix.Length..]] = reader.GetString(1);
                }
            }
            catch (SqliteException ex)
            {
                _logger.LogWarning(ex, "Reading stored data failed.");
            }
        }

        return result;
    }

    /// <summary>Stores (or with <c>null</c> deletes) widget content under <c>data.{key}</c>.</summary>
    public void Set(string key, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
            using var connection = Open(SqliteOpenMode.ReadWriteCreate);
            EnsureSchema(connection);
            using var cmd = connection.CreateCommand();
            if (value is null)
            {
                cmd.CommandText = "DELETE FROM settings WHERE key = $key;";
            }
            else
            {
                cmd.CommandText = """
                    INSERT INTO settings (key, value, updated_utc) VALUES ($key, $value, $updated)
                    ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_utc = excluded.updated_utc;
                    """;
                cmd.Parameters.AddWithValue("$value", value);
                cmd.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            }

            cmd.Parameters.AddWithValue("$key", DataKeyPrefix + key);
            cmd.ExecuteNonQuery();
        }
    }

    private static bool IsDamaged(SqliteException ex) => ex.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase;

    /// <summary>One value, without writing anything: reading must also work on a full disk.</summary>
    private string? Read(string fullKey)
    {
        // ReadWrite rather than ReadOnly: after a power cut SQLite has to roll back the half-written change.
        using var connection = Open(SqliteOpenMode.ReadWrite);
        if (!HasSchema(connection))
        {
            return null;
        }

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = $key;";
        cmd.Parameters.AddWithValue("$key", fullKey);
        return cmd.ExecuteScalar() as string;
    }

    private static bool HasSchema(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'settings';";
        return cmd.ExecuteScalar() is not null;
    }

    private void WriteJson(string json)
    {
        using var connection = Open(SqliteOpenMode.ReadWriteCreate);
        EnsureSchema(connection);
        using var tx = connection.BeginTransaction();
        if (_keepStoredSettings)
        {
            using var keep = connection.CreateCommand();
            keep.Transaction = tx;
            keep.CommandText = "INSERT OR REPLACE INTO settings (key, value, updated_utc) SELECT $copy, value, updated_utc FROM settings WHERE key = $key;";
            keep.Parameters.AddWithValue("$copy", $"{UnreadableKeyPrefix}{DateTime.UtcNow:yyyyMMddHHmmssfff}");
            keep.Parameters.AddWithValue("$key", SettingsKey);
            keep.ExecuteNonQuery();
        }

        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO settings (key, value, updated_utc) VALUES ($key, $value, $updated)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$key", SettingsKey);
        cmd.Parameters.AddWithValue("$value", json);
        cmd.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
        tx.Commit();
        _keepStoredSettings = false;
    }

    private SqliteConnection Open(SqliteOpenMode mode)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = mode,
            Pooling = false, // release the file handle immediately so recovery can move the file
        };
        var connection = new SqliteConnection(builder.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void EnsureSchema(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY NOT NULL,
                value TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );
            PRAGMA user_version = {StorageSchemaVersion};
            """;
        cmd.ExecuteNonQuery();
    }

    private string? QuarantineDatabase()
    {
        SqliteConnection.ClearAllPools();
        if (!File.Exists(_databasePath))
        {
            return null;
        }

        var backup = $"{_databasePath}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmssfff}";
        try
        {
            File.Move(_databasePath, backup);
            return backup;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not move corrupt settings database aside.");
            return null;
        }
    }
}
