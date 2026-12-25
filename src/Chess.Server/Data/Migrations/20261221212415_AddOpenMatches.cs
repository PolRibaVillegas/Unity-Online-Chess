using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Chess.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261221212415_AddOpenMatches : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OpenMatches",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                WhiteId = table.Column<int>(type: "INTEGER", nullable: false),
                BlackId = table.Column<int>(type: "INTEGER", nullable: false),
                StartedAt = table.Column<long>(type: "INTEGER", nullable: false),
                WhiteTold = table.Column<bool>(type: "INTEGER", nullable: false),
                BlackTold = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OpenMatches", x => x.Id);
                table.ForeignKey(
                    name: "FK_OpenMatches_Users_BlackId",
                    column: x => x.BlackId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_OpenMatches_Users_WhiteId",
                    column: x => x.WhiteId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OpenMatches_BlackId",
            table: "OpenMatches",
            column: "BlackId");

        migrationBuilder.CreateIndex(
            name: "IX_OpenMatches_WhiteId",
            table: "OpenMatches",
            column: "WhiteId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OpenMatches");
    }
}
