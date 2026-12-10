using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Chess.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261210131622_AddMatches : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Matches",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                WhiteId = table.Column<int>(type: "INTEGER", nullable: false),
                BlackId = table.Column<int>(type: "INTEGER", nullable: false),
                Result = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                Reason = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                StartFen = table.Column<string>(type: "TEXT", nullable: true),
                Moves = table.Column<string>(type: "TEXT", nullable: false),
                StartedAt = table.Column<long>(type: "INTEGER", nullable: false),
                EndedAt = table.Column<long>(type: "INTEGER", nullable: false),
                WhiteEloBefore = table.Column<int>(type: "INTEGER", nullable: false),
                BlackEloBefore = table.Column<int>(type: "INTEGER", nullable: false),
                WhiteEloAfter = table.Column<int>(type: "INTEGER", nullable: false),
                BlackEloAfter = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Matches", x => x.Id);
                table.ForeignKey(
                    name: "FK_Matches_Users_BlackId",
                    column: x => x.BlackId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Matches_Users_WhiteId",
                    column: x => x.WhiteId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Matches_BlackId",
            table: "Matches",
            column: "BlackId");

        migrationBuilder.CreateIndex(
            name: "IX_Matches_WhiteId",
            table: "Matches",
            column: "WhiteId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Matches");
    }
}
