using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Infrastructure.Data.Migrations.SqlServer.Migrations.FlowEngine
{
    /// <inheritdoc />
    public partial class AddFlowEngineRevisionHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FlowEngineTerminalTaskCleanupReceipts",
                schema: "flowengine",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    InstanceId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ReplayId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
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
                    Key = table.Column<string>(type: "nvarchar(65)", maxLength: 65, nullable: false),
                    Data = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FlowEngineWorkflowRevisions", x => x.Key);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Workflows_Status_CompositeKey",
                schema: "flowengine",
                table: "Workflows",
                columns: new[] { "Status", "CompositeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Workflows_WorkflowId_Status",
                schema: "flowengine",
                table: "Workflows",
                columns: new[] { "WorkflowId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Workflow revision history and pending task cleanup receipts must be retained.");
        }
    }
}
