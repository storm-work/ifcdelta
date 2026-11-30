using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IfcDelta.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddStoredFiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "stored_files",
            columns: table => new
            {
                key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                content = table.Column<byte[]>(type: "bytea", nullable: false),
                size = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_stored_files", x => x.key);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "stored_files");
    }
}
