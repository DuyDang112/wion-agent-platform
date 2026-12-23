using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WionAgent.Database.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class ParallelActivations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "parallel_activations",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fork_id = table.Column<string>(type: "text", nullable: false),
                    join_id = table.Column<string>(type: "text", nullable: false),
                    predecessor_id = table.Column<string>(type: "text", nullable: true),
                    input_ref = table.Column<string>(type: "text", nullable: false),
                    activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("parallel_activations_pkey", x => new { x.org, x.project, x.run_id, x.fork_id });
                    table.ForeignKey(
                        name: "parallel_activations_org_project_run_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id },
                        principalSchema: "execution",
                        principalTable: "runs",
                        principalColumns: new[] { "org", "project", "run_id" });
                });

            migrationBuilder.Sql("""
                ALTER TABLE execution.parallel_activations ENABLE ROW LEVEL SECURITY;
                ALTER TABLE execution.parallel_activations FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_scope ON execution.parallel_activations
                    USING (org::text = current_setting('wion.org', true) AND
                           project::text = current_setting('wion.project', true))
                    WITH CHECK (org::text = current_setting('wion.org', true) AND
                                project::text = current_setting('wion.project', true));
                GRANT SELECT, INSERT ON execution.parallel_activations TO wion_runtime;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "parallel_activations",
                schema: "execution");
        }
    }
}
