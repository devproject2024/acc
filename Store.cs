using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace TradingWorkspace;

internal sealed record Preferences(
    Guid Id,
    string PairingKey,
    string Theme,
    bool Floating,
    string[] Shortcuts,
    string? FloatingFeature = "Notes");

internal sealed record Batch(string Id, string Name)
{
    public override string ToString() => Name;
}
internal sealed record Note(string Id, string BatchId, string Title, string Body, string Rich, string Source, string Created, string Updated);
internal sealed record GalleryImage(string Id, string Name, byte[] Png);

internal sealed class Store
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TradingWorkspace");
    private static string SettingsPath => Path.Combine(Folder, "settings.json");
    private readonly string connectionString;

    public Store()
    {
        Directory.CreateDirectory(Folder);
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(Folder, "workspace.db"), ForeignKeys = true }.ToString();
        using var db = Open();
        using var schema = db.CreateCommand();
        schema.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS batches (id TEXT PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE UNIQUE);
            CREATE TABLE IF NOT EXISTS notes (
              id TEXT PRIMARY KEY, batch_id TEXT NOT NULL REFERENCES batches(id), title TEXT NOT NULL,
              body TEXT NOT NULL, rich TEXT NOT NULL, source TEXT NOT NULL, created TEXT NOT NULL, updated TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS images (id TEXT PRIMARY KEY, name TEXT NOT NULL, png BLOB NOT NULL);
            INSERT OR IGNORE INTO batches VALUES ('inbox','Inbox');
            """;
        schema.ExecuteNonQuery();
    }

    public static string GeneratePairingKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static Preferences LoadPreferences()
    {
        try
        {
            var saved = File.Exists(SettingsPath) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath)) : null;
            if (saved is { PairingKey.Length: 64, Shortcuts: not null })
                return saved with { FloatingFeature = string.IsNullOrWhiteSpace(saved.FloatingFeature) ? "Notes" : saved.FloatingFeature };
        }
        catch (JsonException) { }
        var settings = new Preferences(Guid.NewGuid(), GeneratePairingKey(), "Notatify Light", false, ["Notes", "Saved Img"], "Notes");
        SavePreferences(settings);
        return settings;
    }

    public static void SavePreferences(Preferences settings)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(SettingsPath + ".tmp", JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(SettingsPath + ".tmp", SettingsPath, true);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, params (string Name, object Value)[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    public List<Batch> Batches()
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT id,name FROM batches ORDER BY name");
        using var rows = cmd.ExecuteReader();
        var result = new List<Batch>();
        while (rows.Read()) result.Add(new(rows.GetString(0), rows.GetString(1)));
        return result;
    }

    public Batch? GetBatch(string id)
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT id,name FROM batches WHERE id=$id", ("$id", id));
        using var rows = cmd.ExecuteReader();
        return rows.Read() ? new(rows.GetString(0), rows.GetString(1)) : null;
    }

    public Batch CreateBatch(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > 80) throw new ArgumentException("Enter a batch name of 1–80 characters.");
        using var db = Open();
        using var cmd = Command(db, """
            INSERT INTO batches VALUES ($id,$name)
            ON CONFLICT(name) DO UPDATE SET name=batches.name
            RETURNING id,name
            """, ("$id", Guid.NewGuid().ToString()), ("$name", name));
        using var row = cmd.ExecuteReader();
        row.Read();
        return new(row.GetString(0), row.GetString(1));
    }

    public List<Note> Notes(string? batch = null, string? search = null)
    {
        using var db = Open();
        var q = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%";
        using var cmd = Command(db, """
            SELECT id,batch_id,title,body,rich,source,created,updated FROM notes
            WHERE ($batch IS NULL OR batch_id=$batch)
              AND ($q IS NULL OR title LIKE $q)
            ORDER BY updated DESC
            """, ("$batch", (object?)batch ?? DBNull.Value), ("$q", (object?)q ?? DBNull.Value));
        using var row = cmd.ExecuteReader();
        var result = new List<Note>();
        while (row.Read())
            result.Add(new(row.GetString(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4), row.GetString(5), row.GetString(6), row.GetString(7)));
        return result;
    }

    public void Save(Note note, bool import = false)
    {
        using var db = Open();
        var conflict = import ? "DO NOTHING" : "DO UPDATE SET title=excluded.title,body=excluded.body,updated=excluded.updated";
        using var cmd = Command(db, $"""
            INSERT INTO notes VALUES ($id,$batch,$title,$body,$rich,$source,$created,$updated)
            ON CONFLICT(id) {conflict}
            """, ("$id", note.Id), ("$batch", note.BatchId), ("$title", note.Title), ("$body", note.Body),
            ("$rich", note.Rich), ("$source", note.Source), ("$created", note.Created), ("$updated", note.Updated));
        cmd.ExecuteNonQuery();
    }

    public void DeleteNote(string id)
    {
        using var db = Open();
        using var cmd = Command(db, "DELETE FROM notes WHERE id=$id", ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public void DeleteNotesInBatch(string batchId)
    {
        using var db = Open();
        using var cmd = Command(db, "DELETE FROM notes WHERE batch_id=$batch", ("$batch", batchId));
        cmd.ExecuteNonQuery();
    }

    public void AddImage(string name, byte[] data)
    {
        using var db = Open();
        using var cmd = Command(db, "INSERT INTO images VALUES ($id,$name,$data)",
            ("$id", Guid.NewGuid().ToString()), ("$name", name), ("$data", data));
        cmd.ExecuteNonQuery();
    }

    public void DeleteImage(string id)
    {
        using var db = Open();
        using var cmd = Command(db, "DELETE FROM images WHERE id=$id", ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public List<GalleryImage> Images()
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT id,name,png FROM images ORDER BY rowid DESC");
        using var rows = cmd.ExecuteReader();
        var result = new List<GalleryImage>();
        while (rows.Read()) result.Add(new(rows.GetString(0), rows.GetString(1), (byte[])rows[2]));
        return result;
    }
}
