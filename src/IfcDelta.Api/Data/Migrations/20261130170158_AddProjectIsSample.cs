using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IfcDelta.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddProjectIsSample : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "is_sample",
            table: "projects",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "is_sample",
            table: "projects");
    }
}
