using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using GovernmentMiningApp.Models;
using Microsoft.Data.Sqlite;

namespace GovernmentMiningApp.Services;

public sealed class DatabaseService
{
    private const int Pbkdf2Iterations = 210_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    private readonly string _dbPath;
    private readonly string _connectionString;

    public DatabaseService()
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var dataDir = Path.Combine(baseDir, "Data");
        Directory.CreateDirectory(dataDir);
        _dbPath = Path.Combine(dataDir, "government_ops.db");
        _connectionString = $"Data Source={_dbPath}";
    }

    public string DatabasePath => _dbPath;

    public void Initialize()
    {
        using var conn = Open();
        var schemaPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "schema.sql");
        string sql;
        if (File.Exists(schemaPath))
            sql = File.ReadAllText(schemaPath, Encoding.UTF8);
        else
            sql = EmbeddedSchema();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        Migrate(conn);
        EnsureBootstrapAdmin(conn);
    }

    private static void Migrate(SqliteConnection conn)
    {
        EnsureColumn(conn, "DetectedOperations", "LocationAccuracy", "REAL");
        EnsureColumn(conn, "DetectedOperations", "EvidenceType", "TEXT NOT NULL DEFAULT 'NetworkObservation'");
        EnsureColumn(conn, "DetectedOperations", "DataSource", "TEXT NOT NULL DEFAULT 'Unknown'");
        EnsureColumn(conn, "DetectedOperations", "SourceRecordId", "TEXT");
        EnsureColumn(conn, "DetectedOperations", "SourceQueriedAt", "TEXT");
        EnsureColumn(conn, "DetectedOperations", "MatchStatus", "TEXT NOT NULL DEFAULT 'Unresolved'");
        EnsureColumn(conn, "DetectedOperations", "EvidenceId", "TEXT");
        EnsureColumn(conn, "DetectedOperations", "IsSynthetic", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(conn, "DetectedOperations", "CreatedBy", "TEXT");
        EnsureColumn(conn, "AuthorizedPersonnel", "PasswordSalt", "TEXT");

        using var idx = conn.CreateCommand();
        idx.CommandText = """
            CREATE INDEX IF NOT EXISTS idx_detected_source ON DetectedOperations(DataSource, SourceRecordId);
            CREATE INDEX IF NOT EXISTS idx_detected_match ON DetectedOperations(MatchStatus);
            CREATE INDEX IF NOT EXISTS idx_assets_op ON DeviceAssets(OperationID);
            CREATE INDEX IF NOT EXISTS idx_evidence_op ON DeviceEvidence(OperationID);
            CREATE INDEX IF NOT EXISTS idx_evidence_type ON DeviceEvidence(EvidenceType);
            CREATE INDEX IF NOT EXISTS idx_contacts_op ON DeviceContacts(OperationID);
            CREATE INDEX IF NOT EXISTS idx_auth_op ON LegalAuthorizations(OperationCode);
            CREATE INDEX IF NOT EXISTS idx_exports_device ON ExportLog(DeviceID);
            CREATE INDEX IF NOT EXISTS idx_audit_time ON AuditLog(CreatedAt);
            """;
        idx.ExecuteNonQuery();
    }

    private static void EnsureColumn(SqliteConnection conn, string table, string column, string definition)
    {
        using var check = conn.CreateCommand();
        check.CommandText = $"PRAGMA table_info({table})";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return;
        }
        reader.Close();

        using var alter = conn.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition}";
        alter.ExecuteNonQuery();
    }

    private static string EmbeddedSchema() => @"
CREATE TABLE IF NOT EXISTS GovernmentOperations (
    OperationCode TEXT PRIMARY KEY, Region TEXT NOT NULL, AuthorizedBy TEXT NOT NULL,
    StartTime TEXT NOT NULL, EndTime TEXT, Status TEXT DEFAULT 'InProgress', Notes TEXT,
    CreatedAt TEXT DEFAULT (datetime('now','localtime')));
CREATE TABLE IF NOT EXISTS DetectedOperations (
    OperationID TEXT PRIMARY KEY, OperationCode TEXT NOT NULL, IPAddress TEXT NOT NULL, Port INTEGER NOT NULL,
    LocationLatitude REAL, LocationLongitude REAL, LocationAccuracy REAL, Province TEXT, City TEXT, Street TEXT,
    PostalCode TEXT, SubscriberName TEXT, PhoneNumber TEXT, ISP TEXT, OperatorName TEXT, DeviceModel TEXT,
    HashRate TEXT, EstimatedConsumption REAL, DetectionTime TEXT NOT NULL,
    ActionStatus TEXT DEFAULT 'منتظر‌دستورالعمل', ActionType TEXT, ActionTimestamp TEXT,
    ActionEnforcedBy TEXT, ActionNotes TEXT, Confidence REAL,
    EvidenceType TEXT NOT NULL DEFAULT 'NetworkObservation', DataSource TEXT NOT NULL DEFAULT 'Unknown',
    SourceRecordId TEXT, SourceQueriedAt TEXT, MatchStatus TEXT NOT NULL DEFAULT 'Unresolved',
    EvidenceId TEXT, IsSynthetic INTEGER NOT NULL DEFAULT 0, CreatedBy TEXT);
CREATE TABLE IF NOT EXISTS ASICDevices (
    DeviceID TEXT PRIMARY KEY, OperationID TEXT NOT NULL, IPAddress TEXT NOT NULL, Port INTEGER NOT NULL,
    DeviceModel TEXT, FirmwareVersion TEXT, PoolAddress TEXT, WalletAddress TEXT,
    PowerConsumption REAL, DetectionConfidence REAL,
    FirstDetected TEXT DEFAULT (datetime('now','localtime')), LastSeen TEXT);
CREATE TABLE IF NOT EXISTS DeviceAssets (
    AssetID TEXT PRIMARY KEY, OperationID TEXT NOT NULL, DeviceModel TEXT, Manufacturer TEXT,
    SerialNumber TEXT, FirmwareVersion TEXT, PoolAddress TEXT, WalletAddress TEXT, MacAddress TEXT,
    Hostname TEXT, HashRate TEXT, PowerWatts REAL, FirstSeen TEXT, LastSeen TEXT,
    DataSource TEXT NOT NULL DEFAULT 'Unobserved', SourceRecordId TEXT,
    MatchStatus TEXT NOT NULL DEFAULT 'Unresolved', IsSynthetic INTEGER NOT NULL DEFAULT 0, Notes TEXT);
CREATE TABLE IF NOT EXISTS DeviceEvidence (
    EvidenceID TEXT PRIMARY KEY, OperationID TEXT NOT NULL, EvidenceType TEXT NOT NULL,
    IPAddress TEXT, Port INTEGER, Value TEXT, Details TEXT, Source TEXT NOT NULL,
    SourceRecordId TEXT, ObservedAt TEXT NOT NULL, CapturedBy TEXT NOT NULL, Confidence REAL,
    MatchStatus TEXT NOT NULL DEFAULT 'Unresolved', IsSynthetic INTEGER NOT NULL DEFAULT 0,
    ContentSHA256 TEXT, Notes TEXT);
CREATE TABLE IF NOT EXISTS DeviceContacts (
    ContactID TEXT PRIMARY KEY, OperationID TEXT NOT NULL, ContactType TEXT NOT NULL,
    FullName TEXT, NationalID TEXT, PhoneNumber TEXT, Email TEXT, Address TEXT, Province TEXT,
    City TEXT, Source TEXT NOT NULL, SourceRecordId TEXT,
    MatchStatus TEXT NOT NULL DEFAULT 'Unresolved', Verified INTEGER NOT NULL DEFAULT 0,
    IsSynthetic INTEGER NOT NULL DEFAULT 0, ObservedAt TEXT NOT NULL, Notes TEXT);
CREATE TABLE IF NOT EXISTS ActionLogs (
    LogID TEXT PRIMARY KEY, OperationID TEXT NOT NULL, ActionType TEXT,
    ActionTime TEXT DEFAULT (datetime('now','localtime')), EnforcedBy TEXT, Outcome TEXT, Notes TEXT);
CREATE TABLE IF NOT EXISTS AuthorizedPersonnel (
    PersonnelID TEXT PRIMARY KEY, FullName TEXT NOT NULL, Department TEXT, Role TEXT, Badge TEXT UNIQUE,
    PhoneNumber TEXT, Email TEXT, PasswordHash TEXT NOT NULL, PasswordSalt TEXT,
    AuthorizationLevel INTEGER DEFAULT 1,
    CreatedAt TEXT DEFAULT (datetime('now','localtime')), LastLogin TEXT, IsActive INTEGER DEFAULT 1);
CREATE TABLE IF NOT EXISTS LegalAuthorizations (
    AuthorizationID TEXT PRIMARY KEY, OperationCode TEXT NOT NULL, OrderNumber TEXT NOT NULL,
    Authority TEXT NOT NULL, AuthorizationType TEXT NOT NULL, ScopeSummary TEXT, IpScope TEXT,
    Region TEXT, IssuedAt TEXT NOT NULL, ExpiresAt TEXT, Status TEXT NOT NULL DEFAULT 'Active',
    CreatedBy TEXT NOT NULL, Notes TEXT,
    CreatedAt TEXT DEFAULT (datetime('now','localtime')));
CREATE TABLE IF NOT EXISTS GeneratedReports (
    ReportID TEXT PRIMARY KEY, OperationCode TEXT, ReportType TEXT, GeneratedBy TEXT,
    GenerationTime TEXT DEFAULT (datetime('now','localtime')), FilePath TEXT,
    TotalDetections INTEGER, TotalPowerConsumption REAL, Status TEXT);
CREATE TABLE IF NOT EXISTS ExportLog (
    ExportID TEXT PRIMARY KEY, OperationID TEXT, OperationCode TEXT, DeviceID TEXT, Format TEXT NOT NULL,
    Purpose TEXT NOT NULL, AuthorizationID TEXT, RequestedBy TEXT NOT NULL, RequestedAt TEXT NOT NULL,
    FilePath TEXT, FileSHA256 TEXT, FileSizeBytes INTEGER, IncludesSynthetic INTEGER NOT NULL DEFAULT 0,
    Status TEXT NOT NULL DEFAULT 'Completed');
CREATE TABLE IF NOT EXISTS AuditLog (
    AuditID TEXT PRIMARY KEY, EventType TEXT NOT NULL, EntityType TEXT, EntityID TEXT,
    Actor TEXT NOT NULL, Details TEXT, CreatedAt TEXT NOT NULL, PreviousHash TEXT, Hash TEXT);
CREATE TABLE IF NOT EXISTS ScanHistory (
    ScanID TEXT PRIMARY KEY, OperationCode TEXT, ScanType TEXT, ScanStartTime TEXT, ScanEndTime TEXT,
    IPsScanned INTEGER, DevicesFound INTEGER, Notes TEXT);
CREATE TABLE IF NOT EXISTS AppSettings (Key TEXT PRIMARY KEY, Value TEXT);
CREATE INDEX IF NOT EXISTS idx_detected_opcode ON DetectedOperations(OperationCode);
CREATE INDEX IF NOT EXISTS idx_detected_ip ON DetectedOperations(IPAddress);
CREATE INDEX IF NOT EXISTS idx_detected_status ON DetectedOperations(ActionStatus);
";

    private static void EnsureBootstrapAdmin(SqliteConnection conn)
    {
        var badge = Environment.GetEnvironmentVariable("GMA_BOOTSTRAP_BADGE")
                    ?? Environment.GetEnvironmentVariable("CKASHEF_BOOTSTRAP_BADGE");
        var password = Environment.GetEnvironmentVariable("GMA_BOOTSTRAP_PASSWORD")
                    ?? Environment.GetEnvironmentVariable("CKASHEF_BOOTSTRAP_PASSWORD");
        if (string.IsNullOrWhiteSpace(badge) || string.IsNullOrWhiteSpace(password)) return;
        if (password.Length < 14)
            throw new InvalidOperationException("Rمز اولیه باید حداقل ۱۴ کاراکتر باشد.");

        HashPassword(password, out var salt);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT OR IGNORE INTO AuthorizedPersonnel
            (PersonnelID, FullName, Department, Role, Badge, PhoneNumber, Email, PasswordHash, PasswordSalt, AuthorizationLevel, IsActive)
            VALUES (@id, @name, @dept, @role, @badge, @phone, @email, @hash, @salt, 5, 1)";
        cmd.Parameters.AddWithValue("@id", Guid.NewGuid().ToString("N"));
        cmd.Parameters.AddWithValue("@name", "مدیر سیستم");
        cmd.Parameters.AddWithValue("@dept", "مرکز عملیات");
        cmd.Parameters.AddWithValue("@role", "Admin");
        cmd.Parameters.AddWithValue("@badge", badge.Trim());
        cmd.Parameters.AddWithValue("@phone", "");
        cmd.Parameters.AddWithValue("@email", "");
        cmd.Parameters.AddWithValue("@hash", HashPassword(password, salt));
        cmd.Parameters.AddWithValue("@salt", salt);
        cmd.ExecuteNonQuery();
    }

    public SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    public static string HashPassword(string password, out string salt)
    {
        salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(SaltSize));
        return HashPassword(password, salt);
    }

    public static string HashPassword(string password, string salt)
    {
        var saltBytes = Convert.FromHexString(salt);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, saltBytes, Pbkdf2Iterations, HashAlgorithmName.SHA256, HashSize);
        return Convert.ToHexString(hash);
    }

    public static bool VerifyPassword(string password, string? salt, string? expectedHash)
    {
        if (string.IsNullOrWhiteSpace(expectedHash)) return false;
        if (string.IsNullOrWhiteSpace(salt))
        {
            // Legacy SHA-256 format, retained only to migrate existing installations.
            var legacy = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("GMA|" + password)));
            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(legacy), Encoding.ASCII.GetBytes(expectedHash));
        }

        var candidate = HashPassword(password, salt);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(candidate), Encoding.ASCII.GetBytes(expectedHash));
    }

    public Personnel? Authenticate(string badge, string password)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT PersonnelID, FullName, Department, Role, Badge, PhoneNumber, Email,
            AuthorizationLevel, IsActive, LastLogin, PasswordHash, PasswordSalt
            FROM AuthorizedPersonnel WHERE Badge = @badge AND IsActive = 1";
        cmd.Parameters.AddWithValue("@badge", badge.Trim());
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;

        var p = ReadPersonnel(r);
        var hash = r.GetString(10);
        var salt = r.IsDBNull(11) ? null : r.GetString(11);
        if (!VerifyPassword(password, salt, hash)) return null;

        if (string.IsNullOrWhiteSpace(salt))
        {
            HashPassword(password, out var newSalt);
            using var upd = conn.CreateCommand();
            upd.CommandText = "UPDATE AuthorizedPersonnel SET PasswordHash=@h, PasswordSalt=@s WHERE PersonnelID=@id";
            upd.Parameters.AddWithValue("@h", HashPassword(password, newSalt));
            upd.Parameters.AddWithValue("@s", newSalt);
            upd.Parameters.AddWithValue("@id", p.PersonnelID);
            upd.ExecuteNonQuery();
        }

        using var upd2 = conn.CreateCommand();
        upd2.CommandText = "UPDATE AuthorizedPersonnel SET LastLogin = @t WHERE PersonnelID = @id";
        upd2.Parameters.AddWithValue("@t", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        upd2.Parameters.AddWithValue("@id", p.PersonnelID);
        upd2.ExecuteNonQuery();
        p.LastLogin = DateTime.Now;
        return p;
    }

    public int PersonnelCount()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM AuthorizedPersonnel WHERE IsActive = 1";
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    public DashboardStats GetDashboardStats()
    {
        using var conn = Open();
        var s = new DashboardStats();
        s.ActiveOperations = ScalarInt(conn, "SELECT COUNT(*) FROM GovernmentOperations WHERE Status = 'InProgress'");
        s.TotalDetections = ScalarInt(conn, "SELECT COUNT(*) FROM DetectedOperations");
        s.PendingActions = ScalarInt(conn, "SELECT COUNT(*) FROM DetectedOperations WHERE ActionStatus = 'منتظر‌دستورالعمل'");
        s.SeizedDevices = ScalarInt(conn, "SELECT COUNT(*) FROM DetectedOperations WHERE ActionStatus IN ('ضبط‌شده','Seized') OR ActionType = 'Seized'");
        s.TotalPowerKw = ScalarDouble(conn, "SELECT COALESCE(SUM(EstimatedConsumption),0) FROM DetectedOperations") / 1000.0;
        s.PersonnelCount = ScalarInt(conn, "SELECT COUNT(*) FROM AuthorizedPersonnel WHERE IsActive = 1");
        s.SyntheticDetections = ScalarInt(conn, "SELECT COUNT(*) FROM DetectedOperations WHERE IsSynthetic = 1");
        s.EvidenceCount = ScalarInt(conn, "SELECT COUNT(*) FROM DeviceEvidence");
        s.ActiveAuthorizations = ScalarInt(conn, @"SELECT COUNT(*) FROM LegalAuthorizations
            WHERE Status = 'Active' AND IssuedAt <= @now1 AND (ExpiresAt IS NULL OR ExpiresAt > @now2)",
            ("@now1", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")),
            ("@now2", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));
        s.CompleteDossiers = ScalarInt(conn, @"SELECT COUNT(*) FROM DetectedOperations d
            WHERE d.IsSynthetic = 0
              AND EXISTS (SELECT 1 FROM DeviceAssets a WHERE a.OperationID = d.OperationID)
              AND EXISTS (SELECT 1 FROM DeviceEvidence e WHERE e.OperationID = d.OperationID)
              AND (EXISTS (SELECT 1 FROM DeviceContacts c WHERE c.OperationID = d.OperationID)
                   OR EXISTS (SELECT 1 FROM LegalAuthorizations l WHERE l.OperationCode = d.OperationCode))");
        return s;
    }

    private static int ScalarInt(SqliteConnection conn, string sql, params (string, object)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    private static double ScalarDouble(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToDouble(cmd.ExecuteScalar() ?? 0);
    }

    public List<GovernmentOperation> GetOperations()
    {
        var list = new List<GovernmentOperation>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT o.OperationCode, o.Region, o.AuthorizedBy, o.StartTime, o.EndTime, o.Status, o.Notes,
  (SELECT COUNT(*) FROM DetectedOperations d WHERE d.OperationCode = o.OperationCode) AS DetCount,
  (SELECT COALESCE(SUM(EstimatedConsumption),0) FROM DetectedOperations d WHERE d.OperationCode = o.OperationCode) AS TotPow
FROM GovernmentOperations o ORDER BY o.StartTime DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new GovernmentOperation
            {
                OperationCode = r.GetString(0),
                Region = r.GetString(1),
                AuthorizedBy = r.GetString(2),
                StartTime = DateTime.Parse(r.GetString(3)),
                EndTime = r.IsDBNull(4) ? null : DateTime.Parse(r.GetString(4)),
                Status = r.GetString(5),
                Notes = r.IsDBNull(6) ? "" : r.GetString(6),
                DetectionCount = r.GetInt32(7),
                TotalConsumption = r.GetDouble(8)
            });
        }
        return list;
    }

    public void CreateOperation(GovernmentOperation op)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO GovernmentOperations (OperationCode, Region, AuthorizedBy, StartTime, Status, Notes)
        VALUES (@c, @r, @a, @s, @st, @n)";
        cmd.Parameters.AddWithValue("@c", op.OperationCode);
        cmd.Parameters.AddWithValue("@r", op.Region);
        cmd.Parameters.AddWithValue("@a", op.AuthorizedBy);
        cmd.Parameters.AddWithValue("@s", op.StartTime.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("@st", op.Status);
        cmd.Parameters.AddWithValue("@n", op.Notes ?? "");
        cmd.ExecuteNonQuery();
    }

    public void UpdateOperationStatus(string code, string status, DateTime? end = null)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE GovernmentOperations SET Status = @s, EndTime = @e WHERE OperationCode = @c";
        cmd.Parameters.AddWithValue("@s", status);
        cmd.Parameters.AddWithValue("@e", end?.ToString("yyyy-MM-dd HH:mm:ss") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@c", code);
        cmd.ExecuteNonQuery();
    }

    public List<DetectedDevice> GetDetections(string? operationCode = null, string? statusFilter = null)
    {
        var list = new List<DetectedDevice>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        var sql = new StringBuilder("SELECT * FROM DetectedOperations WHERE 1=1");
        if (!string.IsNullOrWhiteSpace(operationCode))
        {
            sql.Append(" AND OperationCode = @op");
            cmd.Parameters.AddWithValue("@op", operationCode);
        }
        if (!string.IsNullOrWhiteSpace(statusFilter) && statusFilter != "همه")
        {
            sql.Append(" AND ActionStatus = @st");
            cmd.Parameters.AddWithValue("@st", statusFilter);
        }
        sql.Append(" ORDER BY DetectionTime DESC");
        cmd.CommandText = sql.ToString();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadDetection(r));
        return list;
    }

    public void SaveDetection(DetectedDevice d)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
INSERT INTO DetectedOperations (
 OperationID, OperationCode, IPAddress, Port, LocationLatitude, LocationLongitude, LocationAccuracy,
 Province, City, Street, PostalCode, SubscriberName, PhoneNumber, ISP, OperatorName,
 DeviceModel, HashRate, EstimatedConsumption, DetectionTime, ActionStatus, ActionType, ActionTimestamp,
 ActionEnforcedBy, ActionNotes, Confidence, EvidenceType, DataSource, SourceRecordId, SourceQueriedAt,
 MatchStatus, EvidenceId, IsSynthetic, CreatedBy)
VALUES (@id,@op,@ip,@port,@lat,@lon,@acc,@prov,@city,@st,@pc,@sub,@ph,@isp,@oper,
 @model,@hash,@pow,@dt,@as,@at,@ats,@by,@an,@cf,@etype,@ds,@srid,@sqat,@match,@eid,@syn,@cb)
ON CONFLICT(OperationID) DO UPDATE SET
 OperationCode=excluded.OperationCode, IPAddress=excluded.IPAddress, Port=excluded.Port,
 LocationLatitude=excluded.LocationLatitude, LocationLongitude=excluded.LocationLongitude,
 LocationAccuracy=excluded.LocationAccuracy, Province=excluded.Province, City=excluded.City,
 Street=excluded.Street, PostalCode=excluded.PostalCode, SubscriberName=excluded.SubscriberName,
 PhoneNumber=excluded.PhoneNumber, ISP=excluded.ISP, OperatorName=excluded.OperatorName,
 DeviceModel=excluded.DeviceModel, HashRate=excluded.HashRate,
 EstimatedConsumption=excluded.EstimatedConsumption, DetectionTime=excluded.DetectionTime,
 Confidence=excluded.Confidence, EvidenceType=excluded.EvidenceType, DataSource=excluded.DataSource,
 SourceRecordId=excluded.SourceRecordId, SourceQueriedAt=excluded.SourceQueriedAt,
 MatchStatus=excluded.MatchStatus, EvidenceId=excluded.EvidenceId,
 IsSynthetic=excluded.IsSynthetic, CreatedBy=excluded.CreatedBy";
        cmd.Parameters.AddWithValue("@id", d.OperationID);
        cmd.Parameters.AddWithValue("@op", d.OperationCode);
        cmd.Parameters.AddWithValue("@ip", d.IPAddress);
        cmd.Parameters.AddWithValue("@port", d.Port);
        cmd.Parameters.AddWithValue("@lat", (object?)d.LocationLatitude ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@lon", (object?)d.LocationLongitude ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@acc", (object?)d.LocationAccuracy ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@prov", d.Province ?? "");
        cmd.Parameters.AddWithValue("@city", d.City ?? "");
        cmd.Parameters.AddWithValue("@st", d.Street ?? "");
        cmd.Parameters.AddWithValue("@pc", d.PostalCode ?? "");
        cmd.Parameters.AddWithValue("@sub", d.SubscriberName ?? "");
        cmd.Parameters.AddWithValue("@ph", d.PhoneNumber ?? "");
        cmd.Parameters.AddWithValue("@isp", d.ISP ?? "");
        cmd.Parameters.AddWithValue("@oper", d.OperatorName ?? "");
        cmd.Parameters.AddWithValue("@model", d.DeviceModel ?? "");
        cmd.Parameters.AddWithValue("@hash", d.HashRate ?? "");
        cmd.Parameters.AddWithValue("@pow", d.EstimatedConsumption);
        cmd.Parameters.AddWithValue("@dt", d.DetectionTime.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("@as", d.ActionStatus ?? "منتظر‌دستورالعمل");
        cmd.Parameters.AddWithValue("@at", d.ActionType ?? "");
        cmd.Parameters.AddWithValue("@ats", d.ActionTimestamp ?? "");
        cmd.Parameters.AddWithValue("@by", d.ActionEnforcedBy ?? "");
        cmd.Parameters.AddWithValue("@an", d.ActionNotes ?? "");
        cmd.Parameters.AddWithValue("@cf", d.Confidence);
        cmd.Parameters.AddWithValue("@etype", d.EvidenceType ?? "NetworkObservation");
        cmd.Parameters.AddWithValue("@ds", d.DataSource ?? "Unknown");
        cmd.Parameters.AddWithValue("@srid", (object?)d.SourceRecordId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@sqat", (object?)d.SourceQueriedAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@match", d.MatchStatus ?? "Unresolved");
        cmd.Parameters.AddWithValue("@eid", (object?)d.EvidenceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@syn", d.IsSynthetic ? 1 : 0);
        cmd.Parameters.AddWithValue("@cb", d.CreatedBy ?? "");
        cmd.ExecuteNonQuery();
    }

    public void RecordEnforcement(string operationId, string actionType, string enforcedBy, string notes)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = @"UPDATE DetectedOperations SET ActionStatus = @st, ActionType = @at,
 ActionTimestamp = @ts, ActionEnforcedBy = @by, ActionNotes = @n WHERE OperationID = @id";
            cmd.Parameters.AddWithValue("@st", actionType);
            cmd.Parameters.AddWithValue("@at", actionType);
            cmd.Parameters.AddWithValue("@ts", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            cmd.Parameters.AddWithValue("@by", enforcedBy);
            cmd.Parameters.AddWithValue("@n", notes ?? "");
            cmd.Parameters.AddWithValue("@id", operationId);
            cmd.ExecuteNonQuery();
        }
        using (var log = conn.CreateCommand())
        {
            log.Transaction = tx;
            log.CommandText = @"INSERT INTO ActionLogs (LogID, OperationID, ActionType, EnforcedBy, Outcome, Notes)
            VALUES (@lid, @oid, @at, @by, @out, @n)";
            log.Parameters.AddWithValue("@lid", Guid.NewGuid().ToString("N"));
            log.Parameters.AddWithValue("@oid", operationId);
            log.Parameters.AddWithValue("@at", actionType);
            log.Parameters.AddWithValue("@by", enforcedBy);
            log.Parameters.AddWithValue("@out", "ثبت‌شد");
            log.Parameters.AddWithValue("@n", notes ?? "");
            log.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void SaveScanHistory(string opCode, string scanType, DateTime start, DateTime end, int scanned, int found, string notes)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO ScanHistory (ScanID, OperationCode, ScanType, ScanStartTime, ScanEndTime, IPsScanned, DevicesFound, Notes)
        VALUES (@id,@op,@t,@s,@e,@sc,@f,@n)";
        cmd.Parameters.AddWithValue("@id", Guid.NewGuid().ToString("N"));
        cmd.Parameters.AddWithValue("@op", opCode);
        cmd.Parameters.AddWithValue("@t", scanType);
        cmd.Parameters.AddWithValue("@s", start.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("@e", end.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("@sc", scanned);
        cmd.Parameters.AddWithValue("@f", found);
        cmd.Parameters.AddWithValue("@n", notes ?? "");
        cmd.ExecuteNonQuery();
    }

    public void SaveReportMeta(string reportId, string? opCode, string type, string by, string path, int dets, double power)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO GeneratedReports (ReportID, OperationCode, ReportType, GeneratedBy, FilePath, TotalDetections, TotalPowerConsumption, Status)
        VALUES (@id,@op,@t,@by,@p,@d,@pow,'Generated')";
        cmd.Parameters.AddWithValue("@id", reportId);
        cmd.Parameters.AddWithValue("@op", (object?)opCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@t", type);
        cmd.Parameters.AddWithValue("@by", by);
        cmd.Parameters.AddWithValue("@p", path);
        cmd.Parameters.AddWithValue("@d", dets);
        cmd.Parameters.AddWithValue("@pow", power);
        cmd.ExecuteNonQuery();
    }

    public List<(string Province, int Count, double Power)> GetRegionalStats()
    {
        var list = new List<(string, int, double)>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT COALESCE(NULLIF(Province,''),'نامشخص') AS Prov, COUNT(*),
            COALESCE(SUM(EstimatedConsumption),0)
            FROM DetectedOperations GROUP BY Prov ORDER BY COUNT(*) DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add((r.GetString(0), r.GetInt32(1), r.GetDouble(2)));
        return list;
    }

    public List<Personnel> GetPersonnel()
    {
        var list = new List<Personnel>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT PersonnelID, FullName, Department, Role, Badge, PhoneNumber, Email,
            AuthorizationLevel, IsActive, LastLogin FROM AuthorizedPersonnel ORDER BY FullName";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadPersonnel(r));
        return list;
    }

    public void UpsertPersonnel(Personnel p, string? newPassword = null)
    {
        using var conn = Open();
        if (string.IsNullOrEmpty(p.PersonnelID))
            p.PersonnelID = Guid.NewGuid().ToString("N");

        using var exists = conn.CreateCommand();
        exists.CommandText = "SELECT COUNT(*) FROM AuthorizedPersonnel WHERE PersonnelID = @id";
        exists.Parameters.AddWithValue("@id", p.PersonnelID);
        var isNew = Convert.ToInt64(exists.ExecuteScalar()) == 0;

        using var cmd = conn.CreateCommand();
        if (isNew)
        {
            cmd.CommandText = @"INSERT INTO AuthorizedPersonnel
            (PersonnelID, FullName, Department, Role, Badge, PhoneNumber, Email, PasswordHash, PasswordSalt, AuthorizationLevel, IsActive)
            VALUES (@id,@n,@d,@r,@b,@p,@e,@hash,@salt,@lvl,@act)";
            HashPassword(newPassword ?? "ChangeMe@1", out var salt);
            cmd.Parameters.AddWithValue("@hash", HashPassword(newPassword ?? "ChangeMe@1", salt));
            cmd.Parameters.AddWithValue("@salt", salt);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(newPassword))
            {
                cmd.CommandText = @"UPDATE AuthorizedPersonnel SET FullName=@n, Department=@d, Role=@r, Badge=@b,
                 PhoneNumber=@p, Email=@e, AuthorizationLevel=@lvl, IsActive=@act WHERE PersonnelID=@id";
            }
            else
            {
                HashPassword(newPassword, out var salt2);
                cmd.CommandText = @"UPDATE AuthorizedPersonnel SET FullName=@n, Department=@d, Role=@r, Badge=@b,
                 PhoneNumber=@p, Email=@e, AuthorizationLevel=@lvl, IsActive=@act, PasswordHash=@hash, PasswordSalt=@salt WHERE PersonnelID=@id";
                cmd.Parameters.AddWithValue("@hash", HashPassword(newPassword, salt2));
                cmd.Parameters.AddWithValue("@salt", salt2);
            }
        }
        cmd.Parameters.AddWithValue("@id", p.PersonnelID);
        cmd.Parameters.AddWithValue("@n", p.FullName);
        cmd.Parameters.AddWithValue("@d", p.Department ?? "");
        cmd.Parameters.AddWithValue("@r", p.Role ?? "");
        cmd.Parameters.AddWithValue("@b", p.Badge);
        cmd.Parameters.AddWithValue("@p", p.PhoneNumber ?? "");
        cmd.Parameters.AddWithValue("@e", p.Email ?? "");
        cmd.Parameters.AddWithValue("@lvl", p.AuthorizationLevel);
        cmd.Parameters.AddWithValue("@act", p.IsActive ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public DetectedDevice? GetDetection(string operationId)
    {
        var list = GetDetections();
        return list.FirstOrDefault(d => d.OperationID == operationId);
    }

    public List<LegalAuthorization> GetLegalAuthorizations(string? operationCode = null)
    {
        var list = new List<LegalAuthorization>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT AuthorizationID, OperationCode, OrderNumber, Authority, AuthorizationType,
            ScopeSummary, IpScope, Region, IssuedAt, ExpiresAt, Status, CreatedBy, Notes, CreatedAt
            FROM LegalAuthorizations";
        if (!string.IsNullOrWhiteSpace(operationCode))
        {
            cmd.CommandText += " WHERE OperationCode = @op";
            cmd.Parameters.AddWithValue("@op", operationCode);
        }
        cmd.CommandText += " ORDER BY IssuedAt DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new LegalAuthorization
            {
                AuthorizationID = r.GetString(0),
                OperationCode = r.GetString(1),
                OrderNumber = r.GetString(2),
                Authority = r.GetString(3),
                AuthorizationType = r.GetString(4),
                ScopeSummary = r.IsDBNull(5) ? null : r.GetString(5),
                IpScope = r.IsDBNull(6) ? null : r.GetString(6),
                Region = r.IsDBNull(7) ? null : r.GetString(7),
                IssuedAt = DateTime.Parse(r.GetString(8)),
                ExpiresAt = r.IsDBNull(9) ? null : DateTime.Parse(r.GetString(9)),
                Status = r.GetString(10),
                CreatedBy = r.GetString(11),
                Notes = r.IsDBNull(12) ? null : r.GetString(12),
                CreatedAt = r.IsDBNull(13) ? DateTime.MinValue : DateTime.Parse(r.GetString(13))
            });
        }
        return list;
    }

    public LegalAuthorization? GetLegalAuthorization(string authorizationId)
    {
        var list = GetLegalAuthorizations();
        return list.FirstOrDefault(a => a.AuthorizationID == authorizationId);
    }

    public void AddLegalAuthorization(LegalAuthorization auth)
    {
        if (string.IsNullOrEmpty(auth.AuthorizationID)) auth.AuthorizationID = Guid.NewGuid().ToString("N");
        if (auth.CreatedAt == default) auth.CreatedAt = DateTime.Now;
        if (auth.IssuedAt == default) auth.IssuedAt = DateTime.Now;
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO LegalAuthorizations
        (AuthorizationID, OperationCode, OrderNumber, Authority, AuthorizationType, ScopeSummary, IpScope, Region,
         IssuedAt, ExpiresAt, Status, CreatedBy, Notes, CreatedAt)
        VALUES (@id,@op,@order,@auth,@type,@scope,@ips,@region,@issued,@expires,@status,@by,@notes,@created)";
        cmd.Parameters.AddWithValue("@id", auth.AuthorizationID);
        cmd.Parameters.AddWithValue("@op", auth.OperationCode);
        cmd.Parameters.AddWithValue("@order", auth.OrderNumber);
        cmd.Parameters.AddWithValue("@auth", auth.Authority);
        cmd.Parameters.AddWithValue("@type", auth.AuthorizationType);
        cmd.Parameters.AddWithValue("@scope", (object?)auth.ScopeSummary ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@ips", (object?)auth.IpScope ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@region", (object?)auth.Region ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@issued", auth.IssuedAt.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("@expires", (object?)auth.ExpiresAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", auth.Status);
        cmd.Parameters.AddWithValue("@by", auth.CreatedBy);
        cmd.Parameters.AddWithValue("@notes", (object?)auth.Notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@created", auth.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.ExecuteNonQuery();
    }

    public void UpdateLegalAuthorizationStatus(string authorizationId, string status)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE LegalAuthorizations SET Status = @s WHERE AuthorizationID = @id";
        cmd.Parameters.AddWithValue("@s", status);
        cmd.Parameters.AddWithValue("@id", authorizationId);
        cmd.ExecuteNonQuery();
    }

    public void UpdateLegalAuthorization(LegalAuthorization auth)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"UPDATE LegalAuthorizations SET OperationCode=@op, OrderNumber=@order, Authority=@auth,
            AuthorizationType=@type, ScopeSummary=@scope, IpScope=@ips, Region=@region, IssuedAt=@issued,
            ExpiresAt=@expires, Status=@status, CreatedBy=@by, Notes=@notes WHERE AuthorizationID=@id";
        cmd.Parameters.AddWithValue("@op", auth.OperationCode);
        cmd.Parameters.AddWithValue("@order", auth.OrderNumber);
        cmd.Parameters.AddWithValue("@auth", auth.Authority);
        cmd.Parameters.AddWithValue("@type", auth.AuthorizationType);
        cmd.Parameters.AddWithValue("@scope", (object?)auth.ScopeSummary ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@ips", (object?)auth.IpScope ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@region", (object?)auth.Region ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@issued", auth.IssuedAt.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("@expires", (object?)auth.ExpiresAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", auth.Status);
        cmd.Parameters.AddWithValue("@by", auth.CreatedBy);
        cmd.Parameters.AddWithValue("@notes", (object?)auth.Notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@id", auth.AuthorizationID);
        cmd.ExecuteNonQuery();
    }

    public bool AuthorizationCovers(string ip, string? region, string operationCode, DateTime when)
    {
        foreach (var a in GetLegalAuthorizations(operationCode))
            if (a.IsActiveAt(when) && ScopeCovers(a, ip, region))
                return true;
        return false;
    }

    public bool AuthorizationCoversFor(string authorizationId, string ip, string? region, DateTime when)
    {
        var a = GetLegalAuthorization(authorizationId);
        return a != null && a.IsActiveAt(when) && ScopeCovers(a, ip, region);
    }

    public static bool ScopeCovers(LegalAuthorization a, string ip, string? region)
    {
        var scopes = SplitScopes(a.IpScope);
        var regionMatches = !string.IsNullOrWhiteSpace(a.Region)
            && !string.IsNullOrWhiteSpace(region)
            && string.Equals(a.Region.Trim(), region.Trim(), StringComparison.OrdinalIgnoreCase);

        if (scopes.Count == 0)
            return regionMatches || string.IsNullOrWhiteSpace(a.Region);

        foreach (var scope in scopes)
        {
            if (scope.Equals("ALL", StringComparison.OrdinalIgnoreCase) || scope.Equals("کل", StringComparison.Ordinal))
                return true;
            if (IPAddress.TryParse(scope, out var addr) && addr.AddressFamily == AddressFamily.InterNetwork
                && IPAddress.TryParse(ip, out var host) && host.AddressFamily == AddressFamily.InterNetwork
                && IpEquals(host, addr))
                return true;
            if (scope.Contains('/') && IpInCidr(ip, scope))
                return true;
            if (!string.IsNullOrWhiteSpace(a.Region) && scope.Equals(a.Region.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return regionMatches && scopes.Any(s => s.Equals("ALL", StringComparison.OrdinalIgnoreCase)
            || s.Equals("کل", StringComparison.Ordinal)
            || !IPAddress.TryParse(s, out _) && !s.Contains('/'));
    }

    private static bool IpEquals(IPAddress a, IPAddress b)
    {
        var ab = a.GetAddressBytes();
        var bb = b.GetAddressBytes();
        return ab.Length == bb.Length && ab.AsSpan().SequenceEqual(bb);
    }

    private static bool IpInCidr(string ip, string cidr)
    {
        var parts = cidr.Split('/', 2);
        if (parts.Length != 2) return false;
        if (!IPAddress.TryParse(parts[0], out var net) || !IPAddress.TryParse(ip, out var host)) return false;
        if (net.AddressFamily != AddressFamily.InterNetwork || host.AddressFamily != AddressFamily.InterNetwork) return false;
        if (!int.TryParse(parts[1], out var prefix) || prefix < 0 || prefix > 32) return false;

        var netBytes = net.GetAddressBytes();
        var hostBytes = host.GetAddressBytes();
        var full = prefix / 8;
        var rem = prefix % 8;
        for (var i = 0; i < full; i++)
            if (netBytes[i] != hostBytes[i]) return false;
        if (rem == 0) return true;

        var mask = (byte)(0xFF << (8 - rem));
        return (netBytes[full] & mask) == (hostBytes[full] & mask);
    }

    private static List<string> SplitScopes(string? scopes) =>
        string.IsNullOrWhiteSpace(scopes)
            ? new List<string>()
            : scopes.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => s.Length > 0)
                .ToList();

public string? GetAppSetting(string key)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Value FROM AppSettings WHERE Key = @k";
        cmd.Parameters.AddWithValue("@k", key);
        return Convert.ToString(cmd.ExecuteScalar());
    }

    public void SetAppSetting(string key, string value)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO AppSettings(Key, Value) VALUES (@k, @v)
            ON CONFLICT(Key) DO UPDATE SET Value = @v";
        cmd.Parameters.AddWithValue("@k", key);
        cmd.Parameters.AddWithValue("@v", value);
        cmd.ExecuteNonQuery();
    }

    public List<EvidenceRecord> GetEvidence()
    {
        return QueryEvidence(null);
    }

    private List<EvidenceRecord> QueryEvidence(string? operationId)
    {
        var list = new List<EvidenceRecord>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT EvidenceID, OperationID, EvidenceType, IPAddress, Port, Value, Details, Source,
            SourceRecordId, ObservedAt, CapturedBy, Confidence, MatchStatus, IsSynthetic, ContentSHA256, Notes
            FROM DeviceEvidence";
        if (!string.IsNullOrWhiteSpace(operationId))
        {
            cmd.CommandText += " WHERE OperationID = @id";
            cmd.Parameters.AddWithValue("@id", operationId);
        }
        cmd.CommandText += " ORDER BY ObservedAt DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new EvidenceRecord
            {
                EvidenceID = r.GetString(0),
                OperationID = r.GetString(1),
                EvidenceType = r.GetString(2),
                IPAddress = r.IsDBNull(3) ? null : r.GetString(3),
                Port = r.IsDBNull(4) ? null : r.GetInt32(4),
                Value = r.IsDBNull(5) ? null : r.GetString(5),
                Details = r.IsDBNull(6) ? null : r.GetString(6),
                Source = r.GetString(7),
                SourceRecordId = r.IsDBNull(8) ? null : r.GetString(8),
                ObservedAt = DateTime.Parse(r.GetString(9)),
                CapturedBy = r.GetString(10),
                Confidence = r.IsDBNull(11) ? null : r.GetDouble(11),
                MatchStatus = r.GetString(12),
                IsSynthetic = r.GetInt32(13) == 1,
                ContentSHA256 = r.IsDBNull(14) ? null : r.GetString(14),
                Notes = r.IsDBNull(15) ? null : r.GetString(15)
            });
        }
        return list;
    }

    public List<DeviceAsset> GetAssets(string operationId)
    {
        var list = new List<DeviceAsset>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT AssetID, OperationID, DeviceModel, Manufacturer, SerialNumber, FirmwareVersion,
            PoolAddress, WalletAddress, MacAddress, Hostname, HashRate, PowerWatts, FirstSeen, LastSeen,
            DataSource, SourceRecordId, MatchStatus, IsSynthetic, Notes FROM DeviceAssets WHERE OperationID = @id ORDER BY FirstSeen";
        cmd.Parameters.AddWithValue("@id", operationId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new DeviceAsset
            {
                AssetID = r.GetString(0),
                OperationID = r.GetString(1),
                DeviceModel = r.IsDBNull(2) ? "" : r.GetString(2),
                Manufacturer = r.IsDBNull(3) ? null : r.GetString(3),
                SerialNumber = r.IsDBNull(4) ? null : r.GetString(4),
                FirmwareVersion = r.IsDBNull(5) ? null : r.GetString(5),
                PoolAddress = r.IsDBNull(6) ? null : r.GetString(6),
                WalletAddress = r.IsDBNull(7) ? null : r.GetString(7),
                MacAddress = r.IsDBNull(8) ? null : r.GetString(8),
                Hostname = r.IsDBNull(9) ? null : r.GetString(9),
                HashRate = r.IsDBNull(10) ? null : r.GetString(10),
                PowerWatts = r.IsDBNull(11) ? null : r.GetDouble(11),
                FirstSeen = r.IsDBNull(12) ? null : r.GetString(12),
                LastSeen = r.IsDBNull(13) ? null : r.GetString(13),
                DataSource = r.GetString(14),
                SourceRecordId = r.IsDBNull(15) ? null : r.GetString(15),
                MatchStatus = r.GetString(16),
                IsSynthetic = r.GetInt32(17) == 1,
                Notes = r.IsDBNull(18) ? null : r.GetString(18)
            });
        }
        return list;
    }

    public List<EvidenceRecord> GetEvidence(string operationId)
    {
        var list = new List<EvidenceRecord>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT EvidenceID, OperationID, EvidenceType, IPAddress, Port, Value, Details, Source,
            SourceRecordId, ObservedAt, CapturedBy, Confidence, MatchStatus, IsSynthetic, ContentSHA256, Notes
            FROM DeviceEvidence WHERE OperationID = @id ORDER BY ObservedAt DESC";
        cmd.Parameters.AddWithValue("@id", operationId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new EvidenceRecord
            {
                EvidenceID = r.GetString(0),
                OperationID = r.GetString(1),
                EvidenceType = r.GetString(2),
                IPAddress = r.IsDBNull(3) ? null : r.GetString(3),
                Port = r.IsDBNull(4) ? null : r.GetInt32(4),
                Value = r.IsDBNull(5) ? null : r.GetString(5),
                Details = r.IsDBNull(6) ? null : r.GetString(6),
                Source = r.GetString(7),
                SourceRecordId = r.IsDBNull(8) ? null : r.GetString(8),
                ObservedAt = DateTime.Parse(r.GetString(9)),
                CapturedBy = r.GetString(10),
                Confidence = r.IsDBNull(11) ? null : r.GetDouble(11),
                MatchStatus = r.GetString(12),
                IsSynthetic = r.GetInt32(13) == 1,
                ContentSHA256 = r.IsDBNull(14) ? null : r.GetString(14),
                Notes = r.IsDBNull(15) ? null : r.GetString(15)
            });
        }
        return list;
    }

    public List<ContactRecord> GetContacts(string operationId)
    {
        var list = new List<ContactRecord>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT ContactID, OperationID, ContactType, FullName, NationalID, PhoneNumber, Email,
            Address, Province, City, Source, SourceRecordId, MatchStatus, Verified, IsSynthetic, ObservedAt, Notes
            FROM DeviceContacts WHERE OperationID = @id ORDER BY ObservedAt DESC";
        cmd.Parameters.AddWithValue("@id", operationId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ContactRecord
            {
                ContactID = r.GetString(0),
                OperationID = r.GetString(1),
                ContactType = r.GetString(2),
                FullName = r.IsDBNull(3) ? null : r.GetString(3),
                NationalID = r.IsDBNull(4) ? null : r.GetString(4),
                PhoneNumber = r.IsDBNull(5) ? null : r.GetString(5),
                Email = r.IsDBNull(6) ? null : r.GetString(6),
                Address = r.IsDBNull(7) ? null : r.GetString(7),
                Province = r.IsDBNull(8) ? null : r.GetString(8),
                City = r.IsDBNull(9) ? null : r.GetString(9),
                Source = r.GetString(10),
                SourceRecordId = r.IsDBNull(11) ? null : r.GetString(11),
                MatchStatus = r.GetString(12),
                Verified = r.GetInt32(13) == 1,
                IsSynthetic = r.GetInt32(14) == 1,
                ObservedAt = DateTime.Parse(r.GetString(15)),
                Notes = r.IsDBNull(16) ? null : r.GetString(16)
            });
        }
        return list;
    }

    public List<ExportRecord> GetExports(string? operationId = null)
    {
        var list = new List<ExportRecord>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT ExportID, OperationID, OperationCode, DeviceID, Format, Purpose, AuthorizationID,
            RequestedBy, RequestedAt, FilePath, FileSHA256, FileSizeBytes, IncludesSynthetic, Status
            FROM ExportLog";
        if (!string.IsNullOrWhiteSpace(operationId))
        {
            cmd.CommandText += " WHERE OperationID = @oid OR DeviceID = @oid";
            cmd.Parameters.AddWithValue("@oid", operationId);
        }
        cmd.CommandText += " ORDER BY RequestedAt DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ExportRecord
            {
                ExportID = r.GetString(0),
                OperationID = r.IsDBNull(1) ? null : r.GetString(1),
                OperationCode = r.IsDBNull(2) ? null : r.GetString(2),
                DeviceID = r.IsDBNull(3) ? null : r.GetString(3),
                Format = r.GetString(4),
                Purpose = r.GetString(5),
                AuthorizationID = r.IsDBNull(6) ? null : r.GetString(6),
                RequestedBy = r.GetString(7),
                RequestedAt = DateTime.Parse(r.GetString(8)),
                FilePath = r.IsDBNull(9) ? null : r.GetString(9),
                FileSHA256 = r.IsDBNull(10) ? null : r.GetString(10),
                FileSizeBytes = r.IsDBNull(11) ? null : r.GetInt64(11),
                IncludesSynthetic = r.GetInt32(12) == 1,
                Status = r.GetString(13)
            });
        }
        return list;
    }

    public List<AuditEntry> GetAuditLog(int take = 200)
    {
        var list = new List<AuditEntry>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT AuditID, EventType, EntityType, EntityID, Actor, Details, CreatedAt, PreviousHash, Hash
            FROM AuditLog ORDER BY rowid DESC LIMIT @take";
        cmd.Parameters.AddWithValue("@take", Math.Clamp(take, 1, 1000));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AuditEntry
            {
                AuditID = r.GetString(0),
                EventType = r.GetString(1),
                EntityType = r.IsDBNull(2) ? null : r.GetString(2),
                EntityID = r.IsDBNull(3) ? null : r.GetString(3),
                Actor = r.GetString(4),
                Details = r.IsDBNull(5) ? null : r.GetString(5),
                CreatedAt = DateTime.Parse(r.GetString(6)),
                PreviousHash = r.IsDBNull(7) ? null : r.GetString(7),
                Hash = r.IsDBNull(8) ? null : r.GetString(8)
            });
        }
        return list;
    }

    public void AddAsset(DeviceAsset asset)
    {
        if (string.IsNullOrEmpty(asset.AssetID)) asset.AssetID = Guid.NewGuid().ToString("N");
        if (asset.FirstSeen == null) asset.FirstSeen = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        if (asset.LastSeen == null) asset.LastSeen = asset.FirstSeen;
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO DeviceAssets
        (AssetID, OperationID, DeviceModel, Manufacturer, SerialNumber, FirmwareVersion, PoolAddress, WalletAddress,
         MacAddress, Hostname, HashRate, PowerWatts, FirstSeen, LastSeen, DataSource, SourceRecordId,
         MatchStatus, IsSynthetic, Notes)
        VALUES (@id,@op,@model,@mfr,@serial,@fw,@pool,@wallet,@mac,@host,@hash,@power,@first,@last,
         @ds,@srid,@match,@syn,@notes)";
        cmd.Parameters.AddWithValue("@id", asset.AssetID);
        cmd.Parameters.AddWithValue("@op", asset.OperationID);
        cmd.Parameters.AddWithValue("@model", asset.DeviceModel ?? "");
        cmd.Parameters.AddWithValue("@mfr", (object?)asset.Manufacturer ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@serial", (object?)asset.SerialNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@fw", (object?)asset.FirmwareVersion ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@pool", (object?)asset.PoolAddress ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@wallet", (object?)asset.WalletAddress ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@mac", (object?)asset.MacAddress ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@host", (object?)asset.Hostname ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@hash", (object?)asset.HashRate ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@power", (object?)asset.PowerWatts ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@first", asset.FirstSeen);
        cmd.Parameters.AddWithValue("@last", asset.LastSeen);
        cmd.Parameters.AddWithValue("@ds", asset.DataSource);
        cmd.Parameters.AddWithValue("@srid", (object?)asset.SourceRecordId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@match", asset.MatchStatus);
        cmd.Parameters.AddWithValue("@syn", asset.IsSynthetic ? 1 : 0);
        cmd.Parameters.AddWithValue("@notes", (object?)asset.Notes ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void AddEvidence(EvidenceRecord evidence)
    {
        if (string.IsNullOrEmpty(evidence.EvidenceID)) evidence.EvidenceID = Guid.NewGuid().ToString("N");
        if (evidence.ObservedAt == default) evidence.ObservedAt = DateTime.Now;
        if (string.IsNullOrWhiteSpace(evidence.ContentSHA256))
            evidence.ContentSHA256 = Sha256($"{evidence.Value ?? ""}\n{evidence.Details ?? ""}");
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO DeviceEvidence
        (EvidenceID, OperationID, EvidenceType, IPAddress, Port, Value, Details, Source, SourceRecordId,
         ObservedAt, CapturedBy, Confidence, MatchStatus, IsSynthetic, ContentSHA256, Notes)
        VALUES (@id,@op,@type,@ip,@port,@value,@details,@source,@srid,@observed,@by,@conf,@match,@syn,@hash,@notes)";
        cmd.Parameters.AddWithValue("@id", evidence.EvidenceID);
        cmd.Parameters.AddWithValue("@op", evidence.OperationID);
        cmd.Parameters.AddWithValue("@type", evidence.EvidenceType);
        cmd.Parameters.AddWithValue("@ip", (object?)evidence.IPAddress ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@port", (object?)evidence.Port ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@value", (object?)evidence.Value ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@details", (object?)evidence.Details ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@source", evidence.Source);
        cmd.Parameters.AddWithValue("@srid", (object?)evidence.SourceRecordId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@observed", evidence.ObservedAt.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("@by", evidence.CapturedBy);
        cmd.Parameters.AddWithValue("@conf", (object?)evidence.Confidence ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@match", evidence.MatchStatus);
        cmd.Parameters.AddWithValue("@syn", evidence.IsSynthetic ? 1 : 0);
        cmd.Parameters.AddWithValue("@hash", evidence.ContentSHA256);
        cmd.Parameters.AddWithValue("@notes", (object?)evidence.Notes ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void AddContact(ContactRecord contact)
    {
        if (string.IsNullOrEmpty(contact.ContactID)) contact.ContactID = Guid.NewGuid().ToString("N");
        if (contact.ObservedAt == default) contact.ObservedAt = DateTime.Now;
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO DeviceContacts
        (ContactID, OperationID, ContactType, FullName, NationalID, PhoneNumber, Email, Address, Province, City,
         Source, SourceRecordId, MatchStatus, Verified, IsSynthetic, ObservedAt, Notes)
        VALUES (@id,@op,@type,@name,@nid,@phone,@email,@addr,@prov,@city,@source,@srid,@match,@verified,@syn,@observed,@notes)";
        cmd.Parameters.AddWithValue("@id", contact.ContactID);
        cmd.Parameters.AddWithValue("@op", contact.OperationID);
        cmd.Parameters.AddWithValue("@type", contact.ContactType);
        cmd.Parameters.AddWithValue("@name", (object?)contact.FullName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@nid", (object?)contact.NationalID ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@phone", (object?)contact.PhoneNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@email", (object?)contact.Email ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@addr", (object?)contact.Address ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@prov", (object?)contact.Province ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@city", (object?)contact.City ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@source", contact.Source);
        cmd.Parameters.AddWithValue("@srid", (object?)contact.SourceRecordId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@match", contact.MatchStatus);
        cmd.Parameters.AddWithValue("@verified", contact.Verified ? 1 : 0);
        cmd.Parameters.AddWithValue("@syn", contact.IsSynthetic ? 1 : 0);
        cmd.Parameters.AddWithValue("@observed", contact.ObservedAt.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("@notes", (object?)contact.Notes ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void AddExport(ExportRecord export)
    {
        if (string.IsNullOrEmpty(export.ExportID)) export.ExportID = Guid.NewGuid().ToString("N");
        if (export.RequestedAt == default) export.RequestedAt = DateTime.Now;
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO ExportLog
        (ExportID, OperationID, OperationCode, DeviceID, Format, Purpose, AuthorizationID, RequestedBy,
         RequestedAt, FilePath, FileSHA256, FileSizeBytes, IncludesSynthetic, Status)
        VALUES (@id,@opid,@opcode,@device,@format,@purpose,@auth,@by,@requested,@path,@hash,@size,@syn,@status)";
        cmd.Parameters.AddWithValue("@id", export.ExportID);
        cmd.Parameters.AddWithValue("@opid", (object?)export.OperationID ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@opcode", (object?)export.OperationCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@device", (object?)export.DeviceID ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@format", export.Format);
        cmd.Parameters.AddWithValue("@purpose", export.Purpose);
        cmd.Parameters.AddWithValue("@auth", (object?)export.AuthorizationID ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@by", export.RequestedBy);
        cmd.Parameters.AddWithValue("@requested", export.RequestedAt.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.Parameters.AddWithValue("@path", (object?)export.FilePath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@hash", (object?)export.FileSHA256 ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@size", (object?)export.FileSizeBytes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@syn", export.IncludesSynthetic ? 1 : 0);
        cmd.Parameters.AddWithValue("@status", export.Status);
        cmd.ExecuteNonQuery();
    }

    public void AddAudit(AuditEntry entry)
    {
        if (string.IsNullOrEmpty(entry.AuditID)) entry.AuditID = Guid.NewGuid().ToString("N");
        if (entry.CreatedAt == default) entry.CreatedAt = DateTime.Now;

        using var conn = Open();
        string? previous;
        using (var get = conn.CreateCommand())
        {
            get.CommandText = "SELECT Hash FROM AuditLog ORDER BY rowid DESC LIMIT 1";
            previous = Convert.ToString(get.ExecuteScalar());
        }

        entry.PreviousHash = previous;
        entry.Hash = Sha256($"{previous}|{entry.EventType}|{entry.EntityType}|{entry.EntityID}|{entry.Actor}|{entry.CreatedAt:O}|{entry.Details}");

        using var cmd2 = conn.CreateCommand();
        cmd2.CommandText = @"INSERT INTO AuditLog
        (AuditID, EventType, EntityType, EntityID, Actor, Details, CreatedAt, PreviousHash, Hash)
        VALUES (@id,@etype,@etyp,@eid,@actor,@details,@created,@prev,@hash)";
        cmd2.Parameters.AddWithValue("@id", entry.AuditID);
        cmd2.Parameters.AddWithValue("@etype", entry.EventType);
        cmd2.Parameters.AddWithValue("@etyp", (object?)entry.EntityType ?? DBNull.Value);
        cmd2.Parameters.AddWithValue("@eid", (object?)entry.EntityID ?? DBNull.Value);
        cmd2.Parameters.AddWithValue("@actor", entry.Actor);
        cmd2.Parameters.AddWithValue("@details", (object?)entry.Details ?? DBNull.Value);
        cmd2.Parameters.AddWithValue("@created", entry.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss.fff"));
        cmd2.Parameters.AddWithValue("@prev", (object?)entry.PreviousHash ?? DBNull.Value);
        cmd2.Parameters.AddWithValue("@hash", entry.Hash);
        cmd2.ExecuteNonQuery();
    }

    public static string Sha256(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes);
    }

    public static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        var bytes = SHA256.HashData(stream);
        return Convert.ToHexString(bytes);
    }

    public static string FormatBytes(long? bytes) =>
        bytes switch
        {
            null or <= 0 => "0",
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
            _ => $"{bytes / 1024.0 / 1024.0:F2} MB"
        };

    public int CreateTrainingSample()
    {
        const string opCode = "OP-TRAINING-001";
        if (GetOperations().Any(o => o.OperationCode == opCode) && GetDetections(opCode).Any())
            return 0;

        if (!GetOperations().Any(o => o.OperationCode == opCode))
        {
            CreateOperation(new GovernmentOperation
            {
                OperationCode = opCode,
                Region = "تهران",
                AuthorizedBy = "SYSTEM-TRAINING",
                StartTime = DateTime.Now.AddDays(-1),
                Status = "InProgress",
                Notes = "داده آموزشی/مصنوعی — برای نمایش فرایند پرونده، نه ادله عملیاتی"
            });
        }

        var models = new[]
        {
            ("Antminer S19 Pro", "110TH/s", 1450, "11000000-0000-4000-8000-000000000001"),
            ("Whatsminer M50", "112TH/s", 3418, "11000000-0000-4000-8000-000000000002"),
            ("Canaan A1366", "70TH/s", 3250, "11000000-0000-4000-8000-000000000003")
        };

        for (var i = 0; i < models.Length; i++)
        {
            var (model, hash, watts, serial) = models[i];
            var id = Guid.NewGuid().ToString("N");
            var ip = $"192.0.2.{10 + i}";
            var observed = DateTime.Now.AddMinutes(-i * 20);

            SaveDetection(new DetectedDevice
            {
                OperationID = id,
                OperationCode = opCode,
                IPAddress = ip,
                Port = 3333,
                LocationLatitude = 35.7 + i * 0.01,
                LocationLongitude = 51.4 + i * 0.01,
                LocationAccuracy = 25,
                Province = "تهران",
                City = "تهران",
                Street = "خیابان نمونه آموزشی",
                PostalCode = "1111111111",
                SubscriberName = $"مشترک نمونه {i + 1}",
                PhoneNumber = $"09120000{i + 1:0000}",
                ISP = "مخابرات ایران (TCI) — نمونه",
                OperatorName = "مخابرات ایران (TCI) — نمونه",
                DeviceModel = $"{model} (نمونه)",
                HashRate = hash,
                EstimatedConsumption = watts,
                DetectionTime = observed,
                ActionStatus = "منتظر‌دستورالعمل",
                Confidence = 0.99,
                EvidenceType = "TrainingFixture",
                DataSource = "TrainingFixture",
                SourceRecordId = $"TRAIN-{i + 1}",
                MatchStatus = "Synthetic",
                IsSynthetic = true,
                CreatedBy = "SYSTEM-TRAINING"
            });

            AddAsset(new DeviceAsset
            {
                OperationID = id,
                DeviceModel = model,
                Manufacturer = "سازنده (نمونه)",
                SerialNumber = serial,
                FirmwareVersion = "training-firmware-1.0",
                PoolAddress = "stratum+tcp://192.0.2.100:3333/train",
                WalletAddress = "bc1qtworldtrainingexample",
                MacAddress = $"02:00:00:00:00:{i + 1:00}",
                Hostname = $"train-miner-{i + 1}",
                HashRate = hash,
                PowerWatts = watts,
                FirstSeen = observed.ToString("yyyy-MM-dd HH:mm:ss"),
                LastSeen = observed.ToString("yyyy-MM-dd HH:mm:ss"),
                DataSource = "TrainingFixture",
                SourceRecordId = $"TRAIN-ASSET-{i + 1}",
                MatchStatus = "Synthetic",
                IsSynthetic = true,
                Notes = "داده مصنوعی برای نمونه‌سازی پرونده"
            });

            AddEvidence(new EvidenceRecord
            {
                OperationID = id,
                EvidenceType = "TrainingFixture",
                IPAddress = ip,
                Port = 3333,
                Value = "synthetic network/device observation",
                Details = $"{{\"note\":\"training\",\"model\":\"{model}\"}}",
                Source = "TrainingFixture",
                SourceRecordId = $"TRAIN-EV-{i + 1}",
                ObservedAt = observed,
                CapturedBy = "SYSTEM-TRAINING",
                Confidence = 1,
                MatchStatus = "Synthetic",
                IsSynthetic = true,
                Notes = "شاهد مصنوعی؛ معتبر برای ادله نیست"
            });

            AddContact(new ContactRecord
            {
                OperationID = id,
                ContactType = "Subscriber (نمونه)",
                FullName = $"مشترک نمونه {i + 1}",
                NationalID = $"0000000000{i + 1:00}",
                PhoneNumber = $"09120000{i + 1:0000}",
                Email = $"train{i + 1}@example.test",
                Address = "خیابان نمونه آموزشی، تهران",
                Province = "تهران",
                City = "تهران",
                Source = "TrainingFixture",
                SourceRecordId = $"TRAIN-C-{i + 1}",
                MatchStatus = "Synthetic",
                Verified = false,
                IsSynthetic = true,
                ObservedAt = observed,
                Notes = "داده مصنوعی برای نمونه‌سازی"
            });
        }

        AddLegalAuthorization(new LegalAuthorization
        {
            OperationCode = opCode,
            OrderNumber = "TRAIN-ORDER-001",
            Authority = "مرجع نمونه",
            AuthorizationType = "TrainingFixture",
            ScopeSummary = "داده آموزشی/مصنوعی",
            IpScope = "192.0.2.0/24",
            Region = "تهران",
            IssuedAt = DateTime.Now.AddDays(-1),
            ExpiresAt = DateTime.Now.AddDays(30),
            Status = "Active",
            CreatedBy = "SYSTEM-TRAINING",
            Notes = "مجوز نمونه برای آزمون خروجی"
        });

        SaveScanHistory(opCode, "TrainingFixture", DateTime.Now.AddDays(-1), DateTime.Now, 3, models.Length,
            "بارگذاری نمونه آموزشی؛ شامل داده مصنوعی");
        AddAudit(new AuditEntry
        {
            EventType = "TrainingDataLoaded",
            EntityType = "Operation",
            EntityID = opCode,
            Actor = "SYSTEM-TRAINING",
            Details = "بارگذاری ۳ دستگاه مصنوعی و مجوز نمونه"
        });
        return models.Length;
    }

    private static Personnel ReadPersonnel(SqliteDataReader r)
    {
        string S(int i) => r.IsDBNull(i) ? "" : r.GetString(i);
        return new Personnel
        {
            PersonnelID = S(0),
            FullName = S(1),
            Department = S(2),
            Role = S(3),
            Badge = S(4),
            PhoneNumber = S(5),
            Email = S(6),
            AuthorizationLevel = r.IsDBNull(7) ? 1 : r.GetInt32(7),
            IsActive = !r.IsDBNull(8) && r.GetInt32(8) == 1,
            LastLogin = r.IsDBNull(9) ? null : DateTime.Parse(r.GetString(9))
        };
    }

    private static DetectedDevice ReadDetection(SqliteDataReader r)
    {
        string S(string col) => r[col] is DBNull or null ? "" : Convert.ToString(r[col]) ?? "";
        double? D(string col) => r[col] is DBNull or null ? null : Convert.ToDouble(r[col]);
        return new DetectedDevice
        {
            OperationID = S("OperationID"),
            OperationCode = S("OperationCode"),
            IPAddress = S("IPAddress"),
            Port = Convert.ToInt32(r["Port"]),
            LocationLatitude = D("LocationLatitude"),
            LocationLongitude = D("LocationLongitude"),
            LocationAccuracy = D("LocationAccuracy"),
            Province = S("Province"),
            City = S("City"),
            Street = S("Street"),
            PostalCode = S("PostalCode"),
            SubscriberName = S("SubscriberName"),
            PhoneNumber = S("PhoneNumber"),
            ISP = S("ISP"),
            OperatorName = S("OperatorName"),
            DeviceModel = S("DeviceModel"),
            HashRate = S("HashRate"),
            EstimatedConsumption = D("EstimatedConsumption") ?? 0,
            DetectionTime = DateTime.Parse(S("DetectionTime")),
            ActionStatus = S("ActionStatus"),
            ActionType = S("ActionType"),
            ActionTimestamp = S("ActionTimestamp"),
            ActionEnforcedBy = S("ActionEnforcedBy"),
            ActionNotes = S("ActionNotes"),
            Confidence = D("Confidence") ?? 0,
            EvidenceType = S("EvidenceType"),
            DataSource = S("DataSource"),
            SourceRecordId = S("SourceRecordId"),
            SourceQueriedAt = r["SourceQueriedAt"] is DBNull or null ? null : DateTime.Parse(S("SourceQueriedAt")),
            MatchStatus = S("MatchStatus"),
            EvidenceId = S("EvidenceId"),
            IsSynthetic = !r.IsDBNull(r.GetOrdinal("IsSynthetic")) && r.GetInt32(r.GetOrdinal("IsSynthetic")) == 1,
            CreatedBy = S("CreatedBy")
        };
    }
}
