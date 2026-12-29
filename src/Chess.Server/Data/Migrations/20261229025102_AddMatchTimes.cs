using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Chess.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261229025102_AddMatchTimes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "BlackMsLeft",
            table: "Matches",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "InitialSeconds",
            table: "Matches",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MoveClocks",
            table: "Matches",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "WhiteMsLeft",
            table: "Matches",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "BlackMsLeft",
            table: "Matches");

        migrationBuilder.DropColumn(
            name: "InitialSeconds",
            table: "Matches");

        migrationBuilder.DropColumn(
            name: "MoveClocks",
            table: "Matches");

        migrationBuilder.DropColumn(
            name: "WhiteMsLeft",
            table: "Matches");
    }
}
