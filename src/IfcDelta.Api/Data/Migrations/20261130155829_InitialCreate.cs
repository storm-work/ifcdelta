using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace IfcDelta.Api.Data.Migrations;

/// <inheritdoc />
public partial class InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "projects",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_projects", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "model_versions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                project_id = table.Column<Guid>(type: "uuid", nullable: false),
                label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                file_name = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                file_size = table.Column<long>(type: "bigint", nullable: false),
                storage_key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                error = table.Column<string>(type: "text", nullable: true),
                element_count = table.Column<int>(type: "integer", nullable: false),
                uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                parsed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_model_versions", x => x.id);
                table.ForeignKey(
                    name: "fk_model_versions_projects_project_id",
                    column: x => x.project_id,
                    principalTable: "projects",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "diff_runs",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                project_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                to_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                error = table.Column<string>(type: "text", nullable: true),
                added = table.Column<int>(type: "integer", nullable: false),
                removed = table.Column<int>(type: "integer", nullable: false),
                modified = table.Column<int>(type: "integer", nullable: false),
                unchanged = table.Column<int>(type: "integer", nullable: false),
                warnings = table.Column<List<string>>(type: "text[]", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_diff_runs", x => x.id);
                table.ForeignKey(
                    name: "fk_diff_runs_model_versions_from_version_id",
                    column: x => x.from_version_id,
                    principalTable: "model_versions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_diff_runs_model_versions_to_version_id",
                    column: x => x.to_version_id,
                    principalTable: "model_versions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_diff_runs_projects_project_id",
                    column: x => x.project_id,
                    principalTable: "projects",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "elements",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                version_id = table.Column<Guid>(type: "uuid", nullable: false),
                global_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ifc_class = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                name = table.Column<string>(type: "text", nullable: true),
                storey = table.Column<string>(type: "text", nullable: true),
                properties = table.Column<string>(type: "jsonb", nullable: false),
                numeric_keys = table.Column<List<string>>(type: "text[]", nullable: false),
                x = table.Column<double>(type: "double precision", nullable: true),
                y = table.Column<double>(type: "double precision", nullable: true),
                z = table.Column<double>(type: "double precision", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_elements", x => x.id);
                table.ForeignKey(
                    name: "fk_elements_model_versions_version_id",
                    column: x => x.version_id,
                    principalTable: "model_versions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "diff_items",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                diff_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                global_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                change_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ifc_class = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                name = table.Column<string>(type: "text", nullable: true),
                storey = table.Column<string>(type: "text", nullable: true),
                moved_by = table.Column<double>(type: "double precision", nullable: true),
                changes = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_diff_items", x => x.id);
                table.ForeignKey(
                    name: "fk_diff_items_diff_runs_diff_run_id",
                    column: x => x.diff_run_id,
                    principalTable: "diff_runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_diff_items_diff_run_id_change_type_ifc_class",
            table: "diff_items",
            columns: new[] { "diff_run_id", "change_type", "ifc_class" });

        migrationBuilder.CreateIndex(
            name: "ix_diff_items_diff_run_id_global_id",
            table: "diff_items",
            columns: new[] { "diff_run_id", "global_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_diff_runs_from_version_id",
            table: "diff_runs",
            column: "from_version_id");

        migrationBuilder.CreateIndex(
            name: "ix_diff_runs_project_id_from_version_id_to_version_id",
            table: "diff_runs",
            columns: new[] { "project_id", "from_version_id", "to_version_id" });

        migrationBuilder.CreateIndex(
            name: "ix_diff_runs_to_version_id",
            table: "diff_runs",
            column: "to_version_id");

        migrationBuilder.CreateIndex(
            name: "ix_elements_version_id_global_id",
            table: "elements",
            columns: new[] { "version_id", "global_id" });

        migrationBuilder.CreateIndex(
            name: "ix_model_versions_project_id_uploaded_at",
            table: "model_versions",
            columns: new[] { "project_id", "uploaded_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "diff_items");

        migrationBuilder.DropTable(
            name: "elements");

        migrationBuilder.DropTable(
            name: "diff_runs");

        migrationBuilder.DropTable(
            name: "model_versions");

        migrationBuilder.DropTable(
            name: "projects");
    }
}
