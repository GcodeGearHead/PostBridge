using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Data.Sqlite;
using PostBridge.Domain.Entities;
using PostBridge.Domain.Interfaces;

namespace PostBridge.Infrastructure.Services;

internal static class SqliteLog
{
    public static readonly object Gate = new();

    public static SqliteConnection Open(string path)
    {
        var conn = new SqliteConnection($"Data Source={path}");
        conn.Open();
        return conn;
    }

    public static string Now(DateTime t) => t.ToString("o", CultureInfo.InvariantCulture);

    public static DateTime Parse(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.Now;
}

public class SqlitePrintedTicketRepository : IPrintedTicketRepository
{
    private readonly string _path;

    public SqlitePrintedTicketRepository(string path)
    {
        _path = path;
        lock (SqliteLog.Gate)
        {
            using var conn = SqliteLog.Open(_path);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS PrintedTickets (
                Id TEXT PRIMARY KEY, Timestamp TEXT, PrinterName TEXT, TicketId TEXT,
                TicketName TEXT, PaperWidthMm INTEGER, Success INTEGER, Source TEXT,
                ErrorMessage TEXT, VariablesJson TEXT);";
            cmd.ExecuteNonQuery();
        }
    }

    public void Add(PrintedTicketRecord r)
    {
        lock (SqliteLog.Gate)
        {
            using var conn = SqliteLog.Open(_path);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"INSERT INTO PrintedTickets
                (Id, Timestamp, PrinterName, TicketId, TicketName, PaperWidthMm, Success, Source, ErrorMessage, VariablesJson)
                VALUES (@id, @ts, @pn, @tid, @tn, @pw, @ok, @src, @err, @vars);";
            cmd.Parameters.AddWithValue("@id", r.Id);
            cmd.Parameters.AddWithValue("@ts", SqliteLog.Now(r.Timestamp));
            cmd.Parameters.AddWithValue("@pn", r.PrinterName ?? string.Empty);
            cmd.Parameters.AddWithValue("@tid", r.TicketId ?? string.Empty);
            cmd.Parameters.AddWithValue("@tn", r.TicketName ?? string.Empty);
            cmd.Parameters.AddWithValue("@pw", r.PaperWidthMm);
            cmd.Parameters.AddWithValue("@ok", r.Success ? 1 : 0);
            cmd.Parameters.AddWithValue("@src", r.Source ?? string.Empty);
            cmd.Parameters.AddWithValue("@err", r.ErrorMessage ?? string.Empty);
            cmd.Parameters.AddWithValue("@vars", r.VariablesJson ?? string.Empty);
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<PrintedTicketRecord> GetRecent(int max)
    {
        var list = new List<PrintedTicketRecord>();
        lock (SqliteLog.Gate)
        {
            using var conn = SqliteLog.Open(_path);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, Timestamp, PrinterName, TicketId, TicketName, PaperWidthMm, Success, Source, ErrorMessage, VariablesJson FROM PrintedTickets ORDER BY Timestamp DESC LIMIT @max;";
            cmd.Parameters.AddWithValue("@max", max);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new PrintedTicketRecord
                {
                    Id = r.GetString(0),
                    Timestamp = SqliteLog.Parse(r.GetString(1)),
                    PrinterName = r.GetString(2),
                    TicketId = r.GetString(3),
                    TicketName = r.GetString(4),
                    PaperWidthMm = r.GetInt32(5),
                    Success = r.GetInt32(6) != 0,
                    Source = r.GetString(7),
                    ErrorMessage = r.GetString(8),
                    VariablesJson = r.GetString(9),
                });
        }
        return list;
    }

    public void Clear()
    {
        lock (SqliteLog.Gate)
        {
            using var conn = SqliteLog.Open(_path);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM PrintedTickets;";
            cmd.ExecuteNonQuery();
        }
    }
}

public class SqliteRequestLogRepository : IRequestLogRepository
{
    private readonly string _path;

    public SqliteRequestLogRepository(string path)
    {
        _path = path;
        lock (SqliteLog.Gate)
        {
            using var conn = SqliteLog.Open(_path);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS RequestLog (
                Id INTEGER PRIMARY KEY AUTOINCREMENT, Timestamp TEXT, Method TEXT,
                Path TEXT, StatusCode INTEGER, ClientAddress TEXT, Origin TEXT, TokenLabel TEXT,
                QueryString TEXT, ContentType TEXT, RequestHeaders TEXT, RequestBody TEXT,
                ResponseBody TEXT, Error TEXT, DurationMs INTEGER);";
            cmd.ExecuteNonQuery();

            foreach (var col in new[]
            {
                "QueryString TEXT", "ContentType TEXT", "RequestHeaders TEXT", "RequestBody TEXT",
                "ResponseBody TEXT", "Error TEXT", "DurationMs INTEGER",
            })
            {
                try
                {
                    using var alter = conn.CreateCommand();
                    alter.CommandText = "ALTER TABLE RequestLog ADD COLUMN " + col + ";";
                    alter.ExecuteNonQuery();
                }
                catch { }
            }
        }
    }

    public void Add(RequestLogEntry e)
    {
        lock (SqliteLog.Gate)
        {
            using var conn = SqliteLog.Open(_path);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"INSERT INTO RequestLog
                (Timestamp, Method, Path, StatusCode, ClientAddress, Origin, TokenLabel,
                 QueryString, ContentType, RequestHeaders, RequestBody, ResponseBody, Error, DurationMs)
                VALUES (@ts, @m, @p, @sc, @ip, @o, @tok, @qs, @ct, @rh, @rb, @resb, @err, @dur);";
            cmd.Parameters.AddWithValue("@ts", SqliteLog.Now(e.Timestamp));
            cmd.Parameters.AddWithValue("@m", e.Method ?? string.Empty);
            cmd.Parameters.AddWithValue("@p", e.Path ?? string.Empty);
            cmd.Parameters.AddWithValue("@sc", e.StatusCode);
            cmd.Parameters.AddWithValue("@ip", e.ClientAddress ?? string.Empty);
            cmd.Parameters.AddWithValue("@o", e.Origin ?? string.Empty);
            cmd.Parameters.AddWithValue("@tok", e.TokenLabel ?? string.Empty);
            cmd.Parameters.AddWithValue("@qs", e.QueryString ?? string.Empty);
            cmd.Parameters.AddWithValue("@ct", e.ContentType ?? string.Empty);
            cmd.Parameters.AddWithValue("@rh", e.RequestHeaders ?? string.Empty);
            cmd.Parameters.AddWithValue("@rb", e.RequestBody ?? string.Empty);
            cmd.Parameters.AddWithValue("@resb", e.ResponseBody ?? string.Empty);
            cmd.Parameters.AddWithValue("@err", e.Error ?? string.Empty);
            cmd.Parameters.AddWithValue("@dur", e.DurationMs);
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<RequestLogEntry> GetRecent(int max)
    {
        var list = new List<RequestLogEntry>();
        lock (SqliteLog.Gate)
        {
            using var conn = SqliteLog.Open(_path);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"SELECT Timestamp, Method, Path, StatusCode, ClientAddress, Origin, TokenLabel,
                QueryString, ContentType, RequestHeaders, RequestBody, ResponseBody, Error, DurationMs
                FROM RequestLog ORDER BY Id DESC LIMIT @max;";
            cmd.Parameters.AddWithValue("@max", max);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new RequestLogEntry
                {
                    Timestamp = SqliteLog.Parse(r.GetString(0)),
                    Method = r.GetString(1),
                    Path = r.GetString(2),
                    StatusCode = r.GetInt32(3),
                    ClientAddress = r.GetString(4),
                    Origin = r.GetString(5),
                    TokenLabel = r.GetString(6),
                    QueryString = Str(r, 7),
                    ContentType = Str(r, 8),
                    RequestHeaders = Str(r, 9),
                    RequestBody = Str(r, 10),
                    ResponseBody = Str(r, 11),
                    Error = Str(r, 12),
                    DurationMs = r.IsDBNull(13) ? 0 : r.GetInt64(13),
                });
        }
        return list;
    }

    private static string Str(Microsoft.Data.Sqlite.SqliteDataReader r, int i)
        => r.IsDBNull(i) ? string.Empty : r.GetString(i);

    public void Clear()
    {
        lock (SqliteLog.Gate)
        {
            using var conn = SqliteLog.Open(_path);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM RequestLog;";
            cmd.ExecuteNonQuery();
        }
    }
}
