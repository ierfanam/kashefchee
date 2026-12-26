-- پایگاه داده برنامه قانونی و مجوزدار سفارشی دولت
-- نسخه schema: 2 (افزودن پروونانس، شواهد، مالک/مشترک، مجوز قانونی و صلاحیت خروج)

CREATE TABLE IF NOT EXISTS GovernmentOperations (
    OperationCode TEXT PRIMARY KEY,
    Region TEXT NOT NULL,
    AuthorizedBy TEXT NOT NULL,
    StartTime TEXT NOT NULL,
    EndTime TEXT,
    Status TEXT DEFAULT 'InProgress',
    Notes TEXT,
    CreatedAt TEXT DEFAULT (datetime('now','localtime'))
);

CREATE TABLE IF NOT EXISTS DetectedOperations (
    OperationID TEXT PRIMARY KEY,
    OperationCode TEXT NOT NULL,
    IPAddress TEXT NOT NULL,
    Port INTEGER NOT NULL,
    LocationLatitude REAL,
    LocationLongitude REAL,
    LocationAccuracy REAL,
    Province TEXT,
    City TEXT,
    Street TEXT,
    PostalCode TEXT,
    SubscriberName TEXT,
    PhoneNumber TEXT,
    ISP TEXT,
    OperatorName TEXT,
    DeviceModel TEXT,
    HashRate TEXT,
    EstimatedConsumption REAL,
    DetectionTime TEXT NOT NULL,
    ActionStatus TEXT DEFAULT 'منتظر‌دستورالعمل',
    ActionType TEXT,
    ActionTimestamp TEXT,
    ActionEnforcedBy TEXT,
    ActionNotes TEXT,
    Confidence REAL,
    EvidenceType TEXT NOT NULL DEFAULT 'NetworkObservation',
    DataSource TEXT NOT NULL DEFAULT 'Unknown',
    SourceRecordId TEXT,
    SourceQueriedAt TEXT,
    MatchStatus TEXT NOT NULL DEFAULT 'Unresolved',
    EvidenceId TEXT,
    IsSynthetic INTEGER NOT NULL DEFAULT 0,
    CreatedBy TEXT,
    FOREIGN KEY (OperationCode) REFERENCES GovernmentOperations(OperationCode)
);

CREATE TABLE IF NOT EXISTS ASICDevices (
    DeviceID TEXT PRIMARY KEY,
    OperationID TEXT NOT NULL,
    IPAddress TEXT NOT NULL,
    Port INTEGER NOT NULL,
    DeviceModel TEXT,
    FirmwareVersion TEXT,
    PoolAddress TEXT,
    WalletAddress TEXT,
    PowerConsumption REAL,
    DetectionConfidence REAL,
    FirstDetected TEXT DEFAULT (datetime('now','localtime')),
    LastSeen TEXT,
    FOREIGN KEY (OperationID) REFERENCES DetectedOperations(OperationID)
);

-- جزئیات دارایی/دستگاه به‌صورت جداگانه تا هر فیلد منبع و وضعیت اعتبار خود را داشته باشد.
CREATE TABLE IF NOT EXISTS DeviceAssets (
    AssetID TEXT PRIMARY KEY,
    OperationID TEXT NOT NULL,
    DeviceModel TEXT,
    Manufacturer TEXT,
    SerialNumber TEXT,
    FirmwareVersion TEXT,
    PoolAddress TEXT,
    WalletAddress TEXT,
    MacAddress TEXT,
    Hostname TEXT,
    HashRate TEXT,
    PowerWatts REAL,
    FirstSeen TEXT,
    LastSeen TEXT,
    DataSource TEXT NOT NULL DEFAULT 'Unobserved',
    SourceRecordId TEXT,
    MatchStatus TEXT NOT NULL DEFAULT 'Unresolved',
    IsSynthetic INTEGER NOT NULL DEFAULT 0,
    Notes TEXT,
    FOREIGN KEY (OperationID) REFERENCES DetectedOperations(OperationID)
);

CREATE TABLE IF NOT EXISTS DeviceEvidence (
    EvidenceID TEXT PRIMARY KEY,
    OperationID TEXT NOT NULL,
    EvidenceType TEXT NOT NULL,
    IPAddress TEXT,
    Port INTEGER,
    Value TEXT,
    Details TEXT,
    Source TEXT NOT NULL,
    SourceRecordId TEXT,
    ObservedAt TEXT NOT NULL,
    CapturedBy TEXT NOT NULL,
    Confidence REAL,
    MatchStatus TEXT NOT NULL DEFAULT 'Unresolved',
    IsSynthetic INTEGER NOT NULL DEFAULT 0,
    ContentSHA256 TEXT,
    Notes TEXT,
    FOREIGN KEY (OperationID) REFERENCES DetectedOperations(OperationID)
);

-- داده‌های مالک/مشترک فقط از منبع رسمی، حکم قضایی یا بررسی میدانی مجاز ثبت می‌شوند.
CREATE TABLE IF NOT EXISTS DeviceContacts (
    ContactID TEXT PRIMARY KEY,
    OperationID TEXT NOT NULL,
    ContactType TEXT NOT NULL,
    FullName TEXT,
    NationalID TEXT,
    PhoneNumber TEXT,
    Email TEXT,
    Address TEXT,
    Province TEXT,
    City TEXT,
    Source TEXT NOT NULL,
    SourceRecordId TEXT,
    MatchStatus TEXT NOT NULL DEFAULT 'Unresolved',
    Verified INTEGER NOT NULL DEFAULT 0,
    IsSynthetic INTEGER NOT NULL DEFAULT 0,
    ObservedAt TEXT NOT NULL,
    Notes TEXT,
    FOREIGN KEY (OperationID) REFERENCES DetectedOperations(OperationID)
);

CREATE TABLE IF NOT EXISTS ActionLogs (
    LogID TEXT PRIMARY KEY,
    OperationID TEXT NOT NULL,
    ActionType TEXT,
    ActionTime TEXT DEFAULT (datetime('now','localtime')),
    EnforcedBy TEXT,
    Outcome TEXT,
    Notes TEXT,
    FOREIGN KEY (OperationID) REFERENCES DetectedOperations(OperationID)
);

CREATE TABLE IF NOT EXISTS AuthorizedPersonnel (
    PersonnelID TEXT PRIMARY KEY,
    FullName TEXT NOT NULL,
    Department TEXT,
    Role TEXT,
    Badge TEXT UNIQUE,
    PhoneNumber TEXT,
    Email TEXT,
    PasswordHash TEXT NOT NULL,
    PasswordSalt TEXT,
    AuthorizationLevel INTEGER DEFAULT 1,
    CreatedAt TEXT DEFAULT (datetime('now','localtime')),
    LastLogin TEXT,
    IsActive INTEGER DEFAULT 1
);

CREATE TABLE IF NOT EXISTS LegalAuthorizations (
    AuthorizationID TEXT PRIMARY KEY,
    OperationCode TEXT NOT NULL,
    OrderNumber TEXT NOT NULL,
    Authority TEXT NOT NULL,
    AuthorizationType TEXT NOT NULL,
    ScopeSummary TEXT,
    IpScope TEXT,
    Region TEXT,
    IssuedAt TEXT NOT NULL,
    ExpiresAt TEXT,
    Status TEXT NOT NULL DEFAULT 'Active',
    CreatedBy TEXT NOT NULL,
    Notes TEXT,
    CreatedAt TEXT DEFAULT (datetime('now','localtime')),
    FOREIGN KEY (OperationCode) REFERENCES GovernmentOperations(OperationCode)
);

CREATE TABLE IF NOT EXISTS GeneratedReports (
    ReportID TEXT PRIMARY KEY,
    OperationCode TEXT,
    ReportType TEXT,
    GeneratedBy TEXT,
    GenerationTime TEXT DEFAULT (datetime('now','localtime')),
    FilePath TEXT,
    TotalDetections INTEGER,
    TotalPowerConsumption REAL,
    Status TEXT
);

CREATE TABLE IF NOT EXISTS ExportLog (
    ExportID TEXT PRIMARY KEY,
    OperationID TEXT,
    OperationCode TEXT,
    DeviceID TEXT,
    Format TEXT NOT NULL,
    Purpose TEXT NOT NULL,
    AuthorizationID TEXT,
    RequestedBy TEXT NOT NULL,
    RequestedAt TEXT NOT NULL,
    FilePath TEXT,
    FileSHA256 TEXT,
    FileSizeBytes INTEGER,
    IncludesSynthetic INTEGER NOT NULL DEFAULT 0,
    Status TEXT NOT NULL DEFAULT 'Completed'
);

CREATE TABLE IF NOT EXISTS AuditLog (
    AuditID TEXT PRIMARY KEY,
    EventType TEXT NOT NULL,
    EntityType TEXT,
    EntityID TEXT,
    Actor TEXT NOT NULL,
    Details TEXT,
    CreatedAt TEXT NOT NULL,
    PreviousHash TEXT,
    Hash TEXT
);

CREATE TABLE IF NOT EXISTS ScanHistory (
    ScanID TEXT PRIMARY KEY,
    OperationCode TEXT,
    ScanType TEXT,
    ScanStartTime TEXT,
    ScanEndTime TEXT,
    IPsScanned INTEGER,
    DevicesFound INTEGER,
    Notes TEXT
);

CREATE TABLE IF NOT EXISTS AppSettings (
    Key TEXT PRIMARY KEY,
    Value TEXT
);

CREATE INDEX IF NOT EXISTS idx_detected_opcode ON DetectedOperations(OperationCode);
CREATE INDEX IF NOT EXISTS idx_detected_ip ON DetectedOperations(IPAddress);
CREATE INDEX IF NOT EXISTS idx_detected_status ON DetectedOperations(ActionStatus);
CREATE INDEX IF NOT EXISTS idx_detected_source ON DetectedOperations(DataSource, SourceRecordId);
CREATE INDEX IF NOT EXISTS idx_detected_match ON DetectedOperations(MatchStatus);
CREATE INDEX IF NOT EXISTS idx_assets_op ON DeviceAssets(OperationID);
CREATE INDEX IF NOT EXISTS idx_evidence_op ON DeviceEvidence(OperationID);
CREATE INDEX IF NOT EXISTS idx_evidence_type ON DeviceEvidence(EvidenceType);
CREATE INDEX IF NOT EXISTS idx_contacts_op ON DeviceContacts(OperationID);
CREATE INDEX IF NOT EXISTS idx_auth_op ON LegalAuthorizations(OperationCode);
CREATE INDEX IF NOT EXISTS idx_exports_device ON ExportLog(DeviceID);
CREATE INDEX IF NOT EXISTS idx_audit_time ON AuditLog(CreatedAt);
CREATE INDEX IF NOT EXISTS idx_logs_opid ON ActionLogs(OperationID);
