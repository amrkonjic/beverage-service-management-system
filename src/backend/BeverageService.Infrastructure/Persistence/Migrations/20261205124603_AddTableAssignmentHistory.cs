using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BeverageService.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTableAssignmentHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TableAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TableId = table.Column<Guid>(type: "uuid", nullable: false),
                    WaiterId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TableAssignments", x => x.Id);
                    table.CheckConstraint("CK_TableAssignments_EndAfterStart", "\"EndedAt\" IS NULL OR \"EndedAt\" >= \"AssignedAt\"");
                    table.ForeignKey(
                        name: "FK_TableAssignments_Tables_TableId",
                        column: x => x.TableId,
                        principalTable: "Tables",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql(
                """
                INSERT INTO "TableAssignments" ("Id", "TableId", "WaiterId", "AssignedAt", "EndedAt")
                SELECT gen_random_uuid(), table_row."Id", table_row."AssignedWaiterId", CURRENT_TIMESTAMP, NULL
                FROM "Tables" AS table_row
                WHERE table_row."AssignedWaiterId" IS NOT NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_TableAssignments_WaiterId",
                table: "TableAssignments",
                column: "WaiterId");

            migrationBuilder.CreateIndex(
                name: "UX_TableAssignments_Active_TableId",
                table: "TableAssignments",
                column: "TableId",
                unique: true,
                filter: "\"EndedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TableAssignments");
        }
    }
}
