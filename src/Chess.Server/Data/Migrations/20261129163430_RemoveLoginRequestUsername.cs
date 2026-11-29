using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Chess.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261129163430_RemoveLoginRequestUsername : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Username",
            table: "LoginRequests");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Username",
            table: "LoginRequests",
            type: "TEXT",
            maxLength: 16,
            nullable: true);
    }
}
