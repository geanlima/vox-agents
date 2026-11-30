using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace VoxAgents.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DomainEntities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "agent",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    professional_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    role = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    department = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    seniority = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    personality = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    language = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    demands_received = table.Column<int>(type: "integer", nullable: false),
                    demands_completed = table.Column<int>(type: "integer", nullable: false),
                    demands_cancelled = table.Column<int>(type: "integer", nullable: false),
                    demands_blocked = table.Column<int>(type: "integer", nullable: false),
                    demands_rejected_by_tester = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "agent_execution",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    demand_id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    objective = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_heartbeat_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancellation_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    iteration_count = table.Column<int>(type: "integer", nullable: false),
                    model_call_count = table.Column<int>(type: "integer", nullable: false),
                    total_input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    total_output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    total_cached_input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    total_estimated_cost = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    cost_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    failure_reason = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    checkpoint_json = table.Column<string>(type: "jsonb", nullable: true),
                    declared_progress = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_execution", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "agent_tool_execution",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    execution_id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    demand_id = table.Column<Guid>(type: "uuid", nullable: false),
                    step_id = table.Column<long>(type: "bigint", nullable: true),
                    tool_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    parameters_json = table.Column<string>(type: "jsonb", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    result_preview = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    result_truncated = table.Column<bool>(type: "boolean", nullable: false),
                    message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    is_write_operation = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_tool_execution", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "demand",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    complexity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    acceptance_criteria = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    previous_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    developer_agent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tester_agent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tech_lead_agent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    branch = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    workspace_path = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    is_approved = table.Column<bool>(type: "boolean", nullable: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    rework_cycles = table.Column<int>(type: "integer", nullable: false),
                    max_automatic_rework_cycles = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_demand", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "project",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    description = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    version_control = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    repository_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    default_branch = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    allow_external_ai_providers = table.Column<bool>(type: "boolean", nullable: false),
                    external_ai_authorized_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    external_ai_authorized_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    max_tokens_per_demand = table.Column<long>(type: "bigint", nullable: true),
                    max_cost_per_demand = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "token_usage",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    execution_id = table.Column<Guid>(type: "uuid", nullable: false),
                    demand_id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    model_id = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    cached_input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    estimated_cost = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    actual_cost = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    pricing_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_token_usage", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "agent_configuration",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    system_instructions = table.Column<string>(type: "character varying(40000)", maxLength: 40000, nullable: false),
                    max_concurrent_assignments = table.Column<int>(type: "integer", nullable: false),
                    max_iterations_per_execution = table.Column<int>(type: "integer", nullable: false),
                    max_model_calls_per_demand = table.Column<int>(type: "integer", nullable: false),
                    max_tokens_per_demand = table.Column<long>(type: "bigint", nullable: true),
                    max_cost_per_demand = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: true),
                    cost_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    execution_timeout = table.Column<TimeSpan>(type: "interval", nullable: false),
                    tool_timeout = table.Column<TimeSpan>(type: "interval", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_configuration", x => x.id);
                    table.ForeignKey(
                        name: "fk_agent_configuration_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agent",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_model_configuration",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    primary_model_id = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    fallback_model_id = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    reasoning_effort = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    max_output_tokens = table.Column<int>(type: "integer", nullable: false),
                    max_context_tokens = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_model_configuration", x => x.id);
                    table.ForeignKey(
                        name: "fk_agent_model_configuration_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agent",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_permission",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    granted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    granted_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_permission", x => x.id);
                    table.ForeignKey(
                        name: "fk_agent_permission_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agent",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_skill",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    category = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    proficiency_level = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_skill", x => x.id);
                    table.ForeignKey(
                        name: "fk_agent_skill_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agent",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_execution_step",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    execution_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    input_preview = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    output_preview = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    payload_truncated = table.Column<bool>(type: "boolean", nullable: false),
                    input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    estimated_cost = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    failure_reason = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_execution_step", x => x.id);
                    table.ForeignKey(
                        name: "fk_agent_execution_step_agent_execution_execution_id",
                        column: x => x.execution_id,
                        principalTable: "agent_execution",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "demand_analysis",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    demand_id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    execution_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    summary = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    investigation_summary = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    affected_objects_json = table.Column<string>(type: "jsonb", nullable: false),
                    dependencies_json = table.Column<string>(type: "jsonb", nullable: false),
                    implementation_steps_json = table.Column<string>(type: "jsonb", nullable: false),
                    risks_json = table.Column<string>(type: "jsonb", nullable: false),
                    assumptions_json = table.Column<string>(type: "jsonb", nullable: false),
                    blockers_json = table.Column<string>(type: "jsonb", nullable: false),
                    open_questions_json = table.Column<string>(type: "jsonb", nullable: false),
                    suspicious_content_json = table.Column<string>(type: "jsonb", nullable: false),
                    requires_approval = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_demand_analysis", x => x.id);
                    table.ForeignKey(
                        name: "fk_demand_analysis_demands_demand_id",
                        column: x => x.demand_id,
                        principalTable: "demand",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "demand_status_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    demand_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    to_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    actor_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    execution_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_demand_status_history", x => x.id);
                    table.ForeignKey(
                        name: "fk_demand_status_history_demands_demand_id",
                        column: x => x.demand_id,
                        principalTable: "demand",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "project_workspace",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    demand_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    root_path = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    purpose = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    branch = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    source_commit = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_workspace", x => x.id);
                    table.ForeignKey(
                        name: "fk_project_workspace_project_project_id",
                        column: x => x.project_id,
                        principalTable: "project",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "demand_estimate",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    analysis_id = table.Column<Guid>(type: "uuid", nullable: false),
                    demand_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    complexity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    human_effort_minutes_min = table.Column<int>(type: "integer", nullable: false),
                    human_effort_minutes_max = table.Column<int>(type: "integer", nullable: false),
                    estimated_agent_minutes_min = table.Column<int>(type: "integer", nullable: false),
                    estimated_agent_minutes_max = table.Column<int>(type: "integer", nullable: false),
                    confidence_level = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    actual_agent_minutes = table.Column<int>(type: "integer", nullable: true),
                    minutes_awaiting_approval = table.Column<int>(type: "integer", nullable: true),
                    minutes_awaiting_dependencies = table.Column<int>(type: "integer", nullable: true),
                    reported_human_effort_minutes = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_demand_estimate", x => x.id);
                    table.CheckConstraint("ck_demand_estimate_agent_range", "estimated_agent_minutes_min > 0 AND estimated_agent_minutes_max >= estimated_agent_minutes_min");
                    table.CheckConstraint("ck_demand_estimate_human_range", "human_effort_minutes_min > 0 AND human_effort_minutes_max >= human_effort_minutes_min");
                    table.ForeignKey(
                        name: "fk_demand_estimate_demand_analysis_analysis_id",
                        column: x => x.analysis_id,
                        principalTable: "demand_analysis",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_agent_status",
                table: "agent",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ux_agent_name",
                table: "agent",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_agent_configuration_agent",
                table: "agent_configuration",
                column: "agent_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_agent_execution_agent",
                table: "agent_execution",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_execution_demand",
                table: "agent_execution",
                column: "demand_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_execution_recovery",
                table: "agent_execution",
                columns: new[] { "status", "last_heartbeat_at" });

            migrationBuilder.CreateIndex(
                name: "ux_agent_execution_step_sequence",
                table: "agent_execution_step",
                columns: new[] { "execution_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_agent_model_configuration_agent",
                table: "agent_model_configuration",
                column: "agent_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_agent_permission_agent_kind",
                table: "agent_permission",
                columns: new[] { "agent_id", "kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_agent_skill_agent_name",
                table: "agent_skill",
                columns: new[] { "agent_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_agent_tool_execution_agent_status",
                table: "agent_tool_execution",
                columns: new[] { "agent_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_agent_tool_execution_demand",
                table: "agent_tool_execution",
                column: "demand_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_tool_execution_execution",
                table: "agent_tool_execution",
                column: "execution_id");

            migrationBuilder.CreateIndex(
                name: "ix_demand_developer_agent",
                table: "demand",
                column: "developer_agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_demand_project",
                table: "demand",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_demand_queue",
                table: "demand",
                columns: new[] { "status", "priority", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_demand_external_id",
                table: "demand",
                column: "external_id",
                unique: true,
                filter: "external_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_demand_analysis_agent",
                table: "demand_analysis",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_demand_analysis_demand",
                table: "demand_analysis",
                columns: new[] { "demand_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_demand_analysis_execution",
                table: "demand_analysis",
                column: "execution_id");

            migrationBuilder.CreateIndex(
                name: "ix_demand_estimate_demand",
                table: "demand_estimate",
                column: "demand_id");

            migrationBuilder.CreateIndex(
                name: "ux_demand_estimate_analysis",
                table: "demand_estimate",
                column: "analysis_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_demand_status_history_demand",
                table: "demand_status_history",
                columns: new[] { "demand_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_demand_status_history_execution",
                table: "demand_status_history",
                column: "execution_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_is_active",
                table: "project",
                column: "is_active");

            migrationBuilder.CreateIndex(
                name: "ux_project_code",
                table: "project",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_project_workspace_demand",
                table: "project_workspace",
                column: "demand_id");

            migrationBuilder.CreateIndex(
                name: "ux_project_workspace_project_root",
                table: "project_workspace",
                columns: new[] { "project_id", "root_path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_token_usage_agent",
                table: "token_usage",
                columns: new[] { "agent_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_token_usage_demand",
                table: "token_usage",
                columns: new[] { "demand_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_token_usage_execution",
                table: "token_usage",
                column: "execution_id");

            migrationBuilder.CreateIndex(
                name: "ix_token_usage_model",
                table: "token_usage",
                columns: new[] { "provider", "model_id", "occurred_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agent_configuration");

            migrationBuilder.DropTable(
                name: "agent_execution_step");

            migrationBuilder.DropTable(
                name: "agent_model_configuration");

            migrationBuilder.DropTable(
                name: "agent_permission");

            migrationBuilder.DropTable(
                name: "agent_skill");

            migrationBuilder.DropTable(
                name: "agent_tool_execution");

            migrationBuilder.DropTable(
                name: "demand_estimate");

            migrationBuilder.DropTable(
                name: "demand_status_history");

            migrationBuilder.DropTable(
                name: "project_workspace");

            migrationBuilder.DropTable(
                name: "token_usage");

            migrationBuilder.DropTable(
                name: "agent_execution");

            migrationBuilder.DropTable(
                name: "agent");

            migrationBuilder.DropTable(
                name: "demand_analysis");

            migrationBuilder.DropTable(
                name: "project");

            migrationBuilder.DropTable(
                name: "demand");
        }
    }
}
