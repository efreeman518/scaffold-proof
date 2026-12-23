using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaskFlow.Infrastructure.Data.Migrations.PostgreSql.Migrations.FlowEngine
{
    /// <inheritdoc />
    public partial class InitialFlowEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "flowengine");

            migrationBuilder.CreateTable(
                name: "ChildSignals",
                schema: "flowengine",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ParentInstanceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Data = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChildSignals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CircuitBreakers",
                schema: "flowengine",
                columns: table => new
                {
                    Key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    OpenUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FailureCount = table.Column<int>(type: "integer", nullable: false),
                    FailureTimestampsJson = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CircuitBreakers", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Executions",
                schema: "flowengine",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    WorkflowId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ParentInstanceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CorrelationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    TenantId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true, collation: "C"),
                    WorkflowVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EventKey = table.Column<string>(type: "character varying(257)", maxLength: 257, nullable: true, collation: "C"),
                    PairKey = table.Column<string>(type: "character varying(257)", maxLength: 257, nullable: true, collation: "C"),
                    TenantKey = table.Column<string>(type: "character varying(129)", maxLength: 129, nullable: true, collation: "C"),
                    DueKey = table.Column<string>(type: "character varying(275)", maxLength: 275, nullable: true, collation: "C"),
                    CreatedAt = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedAt = table.Column<long>(type: "bigint", nullable: false),
                    Deadline = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StartKey = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Data = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Executions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FlowEngineTerminalTaskCleanupReceipts",
                schema: "flowengine",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", unicode: false, maxLength: 64, nullable: false, collation: "C"),
                    InstanceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ReplayId = table.Column<Guid>(type: "uuid", nullable: true),
                    ObservedVersion = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FlowEngineTerminalTaskCleanupReceipts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FlowEngineWorkflowRevisions",
                schema: "flowengine",
                columns: table => new
                {
                    Key = table.Column<string>(type: "character varying(33)", maxLength: 33, nullable: false),
                    Data = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FlowEngineWorkflowRevisions", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "HumanTasks",
                schema: "flowengine",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    InstanceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    InstanceKey = table.Column<string>(type: "character varying(65)", maxLength: 65, nullable: true, collation: "C"),
                    AssignedTo = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    AssignmentKey = table.Column<string>(type: "character varying(257)", maxLength: 257, nullable: true, collation: "C"),
                    TenantKey = table.Column<string>(type: "character varying(129)", maxLength: 129, nullable: true, collation: "C"),
                    CreatedKey = table.Column<string>(type: "character varying(275)", maxLength: 275, nullable: true, collation: "C"),
                    DueKey = table.Column<string>(type: "character varying(275)", maxLength: 275, nullable: true, collation: "C"),
                    Data = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HumanTasks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Outbox",
                schema: "flowengine",
                columns: table => new
                {
                    EntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    InstanceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, collation: "C"),
                    NodeId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    ClientRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Payload = table.Column<string>(type: "text", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    EnqueuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    NextRetryAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Outbox", x => new { x.InstanceId, x.EntryId });
                });

            migrationBuilder.CreateTable(
                name: "Workflows",
                schema: "flowengine",
                columns: table => new
                {
                    CompositeKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    WorkflowId = table.Column<byte[]>(type: "bytea", maxLength: 128, nullable: false),
                    Version = table.Column<byte[]>(type: "bytea", maxLength: 64, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Data = table.Column<string>(type: "text", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workflows", x => x.CompositeKey);
                });

            migrationBuilder.CreateTable(
                name: "FlowEngineExecutionTagRow",
                schema: "flowengine",
                columns: table => new
                {
                    InstanceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Value = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FlowEngineExecutionTagRow", x => new { x.InstanceId, x.Key });
                    table.ForeignKey(
                        name: "FK_FlowEngineExecutionTagRow_Executions_InstanceId",
                        column: x => x.InstanceId,
                        principalSchema: "flowengine",
                        principalTable: "Executions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChildSignals_ParentInstanceId",
                schema: "flowengine",
                table: "ChildSignals",
                column: "ParentInstanceId");

            migrationBuilder.CreateIndex(
                name: "IX_CircuitBreakers_OpenUntil",
                schema: "flowengine",
                table: "CircuitBreakers",
                column: "OpenUntil");

            migrationBuilder.CreateIndex(
                name: "IX_Executions_CorrelationId",
                schema: "flowengine",
                table: "Executions",
                column: "CorrelationId");

            migrationBuilder.CreateIndex(
                name: "IX_Executions_DueKey",
                schema: "flowengine",
                table: "Executions",
                column: "DueKey",
                filter: "\"DueKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Executions_EventKey_PairKey_Status",
                schema: "flowengine",
                table: "Executions",
                columns: new[] { "EventKey", "PairKey", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Executions_EventKey_Status_Id",
                schema: "flowengine",
                table: "Executions",
                columns: new[] { "EventKey", "Status", "Id" })
                .Annotation("Relational:Collation", new[] { null, null, "C" });

            migrationBuilder.CreateIndex(
                name: "IX_Executions_ParentInstanceId",
                schema: "flowengine",
                table: "Executions",
                column: "ParentInstanceId");

            migrationBuilder.CreateIndex(
                name: "IX_Executions_StartKey",
                schema: "flowengine",
                table: "Executions",
                column: "StartKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Executions_Status_UpdatedAt_Id",
                schema: "flowengine",
                table: "Executions",
                columns: new[] { "Status", "UpdatedAt", "Id" },
                descending: new[] { false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_Executions_TenantId_Status_UpdatedAt_Id",
                schema: "flowengine",
                table: "Executions",
                columns: new[] { "TenantId", "Status", "UpdatedAt", "Id" },
                descending: new[] { false, false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_Executions_TenantId_UpdatedAt_Id",
                schema: "flowengine",
                table: "Executions",
                columns: new[] { "TenantId", "UpdatedAt", "Id" },
                descending: new[] { false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_Executions_TenantId_WorkflowId_UpdatedAt_Id",
                schema: "flowengine",
                table: "Executions",
                columns: new[] { "TenantId", "WorkflowId", "UpdatedAt", "Id" },
                descending: new[] { false, false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_Executions_TenantKey_EventKey_PairKey_Status",
                schema: "flowengine",
                table: "Executions",
                columns: new[] { "TenantKey", "EventKey", "PairKey", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Executions_UpdatedAt_Id",
                schema: "flowengine",
                table: "Executions",
                columns: new[] { "UpdatedAt", "Id" },
                descending: new[] { true, false });

            migrationBuilder.CreateIndex(
                name: "IX_Executions_WorkflowId_UpdatedAt_Id",
                schema: "flowengine",
                table: "Executions",
                columns: new[] { "WorkflowId", "UpdatedAt", "Id" },
                descending: new[] { false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_FlowEngineExecutionTagRow_Key_Value",
                schema: "flowengine",
                table: "FlowEngineExecutionTagRow",
                columns: new[] { "Key", "Value" });

            migrationBuilder.CreateIndex(
                name: "IX_HumanTasks_AssignmentKey_Status_CreatedKey",
                schema: "flowengine",
                table: "HumanTasks",
                columns: new[] { "AssignmentKey", "Status", "CreatedKey" });

            migrationBuilder.CreateIndex(
                name: "IX_HumanTasks_DueKey",
                schema: "flowengine",
                table: "HumanTasks",
                column: "DueKey",
                filter: "\"DueKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_HumanTasks_InstanceKey_AssignmentKey_Status_CreatedKey",
                schema: "flowengine",
                table: "HumanTasks",
                columns: new[] { "InstanceKey", "AssignmentKey", "Status", "CreatedKey" });

            migrationBuilder.CreateIndex(
                name: "IX_HumanTasks_InstanceKey_Status_CreatedKey",
                schema: "flowengine",
                table: "HumanTasks",
                columns: new[] { "InstanceKey", "Status", "CreatedKey" });

            migrationBuilder.CreateIndex(
                name: "IX_HumanTasks_TenantKey_AssignmentKey_Status_CreatedKey",
                schema: "flowengine",
                table: "HumanTasks",
                columns: new[] { "TenantKey", "AssignmentKey", "Status", "CreatedKey" });

            migrationBuilder.CreateIndex(
                name: "IX_HumanTasks_TenantKey_DueKey",
                schema: "flowengine",
                table: "HumanTasks",
                columns: new[] { "TenantKey", "DueKey" },
                filter: "\"DueKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_HumanTasks_TenantKey_InstanceKey_AssignmentKey_Status_Creat~",
                schema: "flowengine",
                table: "HumanTasks",
                columns: new[] { "TenantKey", "InstanceKey", "AssignmentKey", "Status", "CreatedKey" });

            migrationBuilder.CreateIndex(
                name: "IX_HumanTasks_TenantKey_InstanceKey_Status_CreatedKey",
                schema: "flowengine",
                table: "HumanTasks",
                columns: new[] { "TenantKey", "InstanceKey", "Status", "CreatedKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_InstanceId_NodeId",
                schema: "flowengine",
                table: "Outbox",
                columns: new[] { "InstanceId", "NodeId" });

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_PublishedAt_EnqueuedAt_NextRetryAt_AttemptCount",
                schema: "flowengine",
                table: "Outbox",
                columns: new[] { "PublishedAt", "EnqueuedAt", "NextRetryAt", "AttemptCount" });

            migrationBuilder.CreateIndex(
                name: "IX_Workflows_Status_CompositeKey",
                schema: "flowengine",
                table: "Workflows",
                columns: new[] { "Status", "CompositeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Workflows_WorkflowId_Status_Version",
                schema: "flowengine",
                table: "Workflows",
                columns: new[] { "WorkflowId", "Status", "Version" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChildSignals",
                schema: "flowengine");

            migrationBuilder.DropTable(
                name: "CircuitBreakers",
                schema: "flowengine");

            migrationBuilder.DropTable(
                name: "FlowEngineExecutionTagRow",
                schema: "flowengine");

            migrationBuilder.DropTable(
                name: "FlowEngineTerminalTaskCleanupReceipts",
                schema: "flowengine");

            migrationBuilder.DropTable(
                name: "FlowEngineWorkflowRevisions",
                schema: "flowengine");

            migrationBuilder.DropTable(
                name: "HumanTasks",
                schema: "flowengine");

            migrationBuilder.DropTable(
                name: "Outbox",
                schema: "flowengine");

            migrationBuilder.DropTable(
                name: "Workflows",
                schema: "flowengine");

            migrationBuilder.DropTable(
                name: "Executions",
                schema: "flowengine");
        }
    }
}
