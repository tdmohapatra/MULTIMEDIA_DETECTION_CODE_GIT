using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace STAR.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AIModels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ModelKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Version = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TaskType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Format = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ProviderDefault = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StoragePath = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    InputShapeJson = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Sha256Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    RegisteredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AIModels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationSettings",
                columns: table => new
                {
                    Key = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    ValueJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IsSecretRef = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationSettings", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationUsers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    Role = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastLoginAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationUsers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CameraSources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    UriOrDeviceKey = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    RecordingEnabled = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CameraSources", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ModelBenchmarks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AIModelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    HardwareProfile = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    InputSize = table.Column<int>(type: "int", nullable: false),
                    SampleFrames = table.Column<int>(type: "int", nullable: false),
                    P50Ms = table.Column<double>(type: "float", nullable: false),
                    P95Ms = table.Column<double>(type: "float", nullable: false),
                    P99Ms = table.Column<double>(type: "float", nullable: false),
                    AvgMs = table.Column<double>(type: "float", nullable: false),
                    ThroughputFps = table.Column<double>(type: "float", nullable: false),
                    PeakMemoryMb = table.Column<double>(type: "float", nullable: false),
                    MetricsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ExecutedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModelBenchmarks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ModelBenchmarks_AIModels_AIModelId",
                        column: x => x.AIModelId,
                        principalTable: "AIModels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AuditEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Action = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ResourceType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ResourceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ClientIp = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuditEvents_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "DocumentJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SourceFileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    StorageKey = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    Preset = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    DocumentClass = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Language = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    PotentialTamper = table.Column<bool>(type: "bit", nullable: false),
                    TamperScore = table.Column<double>(type: "float", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentJobs_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "DetectionZones",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CameraSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ZoneType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    PolygonJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TargetLabelsJson = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    RuleMode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DetectionZones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DetectionZones_CameraSources_CameraSourceId",
                        column: x => x.CameraSourceId,
                        principalTable: "CameraSources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VisionSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SessionKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CameraSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActiveModelId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SettingsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BaselineMovement = table.Column<double>(type: "float", nullable: false),
                    FramesProcessed = table.Column<int>(type: "int", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastHeartbeatUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VisionSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VisionSessions_AIModels_ActiveModelId",
                        column: x => x.ActiveModelId,
                        principalTable: "AIModels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_VisionSessions_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_VisionSessions_CameraSources_CameraSourceId",
                        column: x => x.CameraSourceId,
                        principalTable: "CameraSources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "DocumentArtifacts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArtifactType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentArtifacts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentArtifacts_DocumentJobs_DocumentJobId",
                        column: x => x.DocumentJobId,
                        principalTable: "DocumentJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OCRResults",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PageNumber = table.Column<int>(type: "int", nullable: false),
                    Engine = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ExtractedText = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MeanConfidence = table.Column<double>(type: "float", nullable: false),
                    StructuredFieldsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DiagnosticsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ExtractionMs = table.Column<double>(type: "float", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OCRResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OCRResults_DocumentJobs_DocumentJobId",
                        column: x => x.DocumentJobId,
                        principalTable: "DocumentJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DetectionEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VisionSessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DetectionZoneId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EventType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    TrackId = table.Column<int>(type: "int", nullable: true),
                    Confidence = table.Column<double>(type: "float", nullable: false),
                    BBoxJson = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    SnapshotStorageKey = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    MetadataJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DetectionEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DetectionEvents_DetectionZones_DetectionZoneId",
                        column: x => x.DetectionZoneId,
                        principalTable: "DetectionZones",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DetectionEvents_VisionSessions_VisionSessionId",
                        column: x => x.VisionSessionId,
                        principalTable: "VisionSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "UX_AIModels_ModelKey_Version",
                table: "AIModels",
                columns: new[] { "ModelKey", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ApplicationUsers_Email",
                table: "ApplicationUsers",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_OccurredAtUtc_Action",
                table: "AuditEvents",
                columns: new[] { "OccurredAtUtc", "Action" },
                descending: new[] { true, false });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_UserId",
                table: "AuditEvents",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectionEvents_DetectionZoneId",
                table: "DetectionEvents",
                column: "DetectionZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectionEvents_Session_OccurredAtUtc",
                table: "DetectionEvents",
                columns: new[] { "VisionSessionId", "OccurredAtUtc" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_DetectionEvents_Severity_OccurredAtUtc",
                table: "DetectionEvents",
                columns: new[] { "Severity", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_DetectionEvents_Type_Severity_OccurredAtUtc",
                table: "DetectionEvents",
                columns: new[] { "EventType", "Severity", "OccurredAtUtc" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_DetectionZones_CameraSourceId_IsEnabled",
                table: "DetectionZones",
                columns: new[] { "CameraSourceId", "IsEnabled" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentArtifacts_DocumentJobId",
                table: "DocumentArtifacts",
                column: "DocumentJobId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentArtifacts_ExpiresAtUtc",
                table: "DocumentArtifacts",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentJobs_Pending",
                table: "DocumentJobs",
                columns: new[] { "Status", "CreatedAtUtc" },
                filter: "[Status] IN (N'Queued', N'Processing')");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentJobs_User_CreatedAtUtc",
                table: "DocumentJobs",
                columns: new[] { "UserId", "CreatedAtUtc" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_ModelBenchmarks_Model_ExecutedAtUtc",
                table: "ModelBenchmarks",
                columns: new[] { "AIModelId", "ExecutedAtUtc" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_OCRResults_Job_Page",
                table: "OCRResults",
                columns: new[] { "DocumentJobId", "PageNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_VisionSessions_ActiveModelId",
                table: "VisionSessions",
                column: "ActiveModelId");

            migrationBuilder.CreateIndex(
                name: "IX_VisionSessions_CameraSourceId",
                table: "VisionSessions",
                column: "CameraSourceId");

            migrationBuilder.CreateIndex(
                name: "IX_VisionSessions_Status_LastHeartbeatUtc",
                table: "VisionSessions",
                columns: new[] { "Status", "LastHeartbeatUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_VisionSessions_UserId",
                table: "VisionSessions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_VisionSessions_SessionKey",
                table: "VisionSessions",
                column: "SessionKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApplicationSettings");

            migrationBuilder.DropTable(
                name: "AuditEvents");

            migrationBuilder.DropTable(
                name: "DetectionEvents");

            migrationBuilder.DropTable(
                name: "DocumentArtifacts");

            migrationBuilder.DropTable(
                name: "ModelBenchmarks");

            migrationBuilder.DropTable(
                name: "OCRResults");

            migrationBuilder.DropTable(
                name: "DetectionZones");

            migrationBuilder.DropTable(
                name: "VisionSessions");

            migrationBuilder.DropTable(
                name: "DocumentJobs");

            migrationBuilder.DropTable(
                name: "AIModels");

            migrationBuilder.DropTable(
                name: "CameraSources");

            migrationBuilder.DropTable(
                name: "ApplicationUsers");
        }
    }
}
