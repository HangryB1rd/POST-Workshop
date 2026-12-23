using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Workshop.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialPlanning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,");

            migrationBuilder.CreateTable(
                name: "service_posts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_posts", x => x.id);
                    table.CheckConstraint("ck_post_name", "length(btrim(name)) > 0");
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    full_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                    table.CheckConstraint("ck_user_email", "email = lower(btrim(email)) AND length(email) > 3");
                    table.CheckConstraint("ck_user_name", "length(btrim(full_name)) > 0");
                    table.CheckConstraint("ck_user_role", "role IN ('admin','manager')");
                });

            migrationBuilder.CreateTable(
                name: "vehicles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plate_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    vin = table.Column<string>(type: "character varying(17)", maxLength: 17, nullable: true),
                    brand = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    year = table.Column<int>(type: "integer", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vehicles", x => x.id);
                    table.CheckConstraint("ck_vehicle_name", "length(btrim(brand)) > 0 AND length(btrim(model)) > 0");
                    table.CheckConstraint("ck_vehicle_plate", "plate_number IS NULL OR (plate_number = upper(btrim(plate_number)) AND length(plate_number) > 0)");
                    table.CheckConstraint("ck_vehicle_vin", "vin IS NULL OR vin ~ '^[A-HJ-NPR-Z0-9]{17}$'");
                    table.CheckConstraint("ck_vehicle_year", "year IS NULL OR year BETWEEN 1886 AND 2200");
                });

            migrationBuilder.CreateTable(
                name: "work_types",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    default_duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_work_types", x => x.id);
                    table.CheckConstraint("ck_work_duration", "default_duration_minutes BETWEEN 1 AND 1440");
                    table.CheckConstraint("ck_work_name", "length(btrim(name)) > 0");
                });

            migrationBuilder.CreateTable(
                name: "post_working_hours",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    post_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day_of_week = table.Column<int>(type: "integer", nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_working_hours", x => x.id);
                    table.CheckConstraint("ck_hours_day", "day_of_week BETWEEN 1 AND 7");
                    table.CheckConstraint("ck_hours_range", "start_time < end_time");
                    table.ForeignKey(
                        name: "FK_post_working_hours_service_posts_post_id",
                        column: x => x.post_id,
                        principalTable: "service_posts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "maintenance_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_maintenance_sessions", x => x.id);
                    table.UniqueConstraint("AK_maintenance_sessions_id_vehicle_id", x => new { x.id, x.vehicle_id });
                    table.CheckConstraint("ck_session_status", "status IN ('draft','planned','in_progress','completed','cancelled')");
                    table.CheckConstraint("ck_session_timestamps", "updated_at >= created_at");
                    table.CheckConstraint("ck_session_version", "version > 0");
                    table.ForeignKey(
                        name: "FK_maintenance_sessions_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_maintenance_sessions_vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "post_work_types",
                columns: table => new
                {
                    post_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_type_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_work_types", x => new { x.post_id, x.work_type_id });
                    table.ForeignKey(
                        name: "FK_post_work_types_service_posts_post_id",
                        column: x => x.post_id,
                        principalTable: "service_posts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_post_work_types_work_types_work_type_id",
                        column: x => x.work_type_id,
                        principalTable: "work_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reservations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    post_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: true),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reservations", x => x.id);
                    table.CheckConstraint("ck_reservation_kind", "(kind = 'slot' AND session_id IS NOT NULL AND vehicle_id IS NOT NULL AND reason IS NULL) OR (kind = 'block' AND session_id IS NULL AND vehicle_id IS NULL AND length(btrim(reason)) > 0 AND reason IS NOT NULL)");
                    table.CheckConstraint("ck_reservation_range", "starts_at < ends_at");
                    table.ForeignKey(
                        name: "FK_reservations_maintenance_sessions_session_id_vehicle_id",
                        columns: x => new { x.session_id, x.vehicle_id },
                        principalTable: "maintenance_sessions",
                        principalColumns: new[] { "id", "vehicle_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservations_service_posts_post_id",
                        column: x => x.post_id,
                        principalTable: "service_posts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reservations_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "session_works",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name_snapshot = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    planned_duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_session_works", x => x.id);
                    table.CheckConstraint("ck_session_work_duration", "planned_duration_minutes BETWEEN 1 AND 1440");
                    table.CheckConstraint("ck_session_work_name", "length(btrim(name_snapshot)) > 0");
                    table.ForeignKey(
                        name: "FK_session_works_maintenance_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "maintenance_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_session_works_work_types_work_type_id",
                        column: x => x.work_type_id,
                        principalTable: "work_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_sessions_created_by",
                table: "maintenance_sessions",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_sessions_vehicle_id",
                table: "maintenance_sessions",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "IX_post_work_types_work_type_id",
                table: "post_work_types",
                column: "work_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_post_working_hours_post_id_day_of_week",
                table: "post_working_hours",
                columns: new[] { "post_id", "day_of_week" });

            migrationBuilder.CreateIndex(
                name: "IX_reservations_created_by",
                table: "reservations",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_reservations_post_id_starts_at",
                table: "reservations",
                columns: new[] { "post_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "IX_reservations_session_id_id",
                table: "reservations",
                columns: new[] { "session_id", "id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reservations_session_id_vehicle_id",
                table: "reservations",
                columns: new[] { "session_id", "vehicle_id" });

            migrationBuilder.CreateIndex(
                name: "IX_reservations_vehicle_id_starts_at",
                table: "reservations",
                columns: new[] { "vehicle_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "IX_service_posts_name",
                table: "service_posts",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_session_works_session_id_reservation_id",
                table: "session_works",
                columns: new[] { "session_id", "reservation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_session_works_session_id_work_type_id",
                table: "session_works",
                columns: new[] { "session_id", "work_type_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_session_works_work_type_id",
                table: "session_works",
                column: "work_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_users_email",
                table: "users",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_plate_number",
                table: "vehicles",
                column: "plate_number");

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_vin",
                table: "vehicles",
                column: "vin",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_work_types_name",
                table: "work_types",
                column: "name",
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE reservations ADD CONSTRAINT ex_post_time
                  EXCLUDE USING gist (post_id WITH =, tstzrange(starts_at, ends_at, '[)') WITH &&)
                  WHERE (cancelled_at IS NULL) DEFERRABLE INITIALLY IMMEDIATE;
                ALTER TABLE reservations ADD CONSTRAINT ex_vehicle_time
                  EXCLUDE USING gist (vehicle_id WITH =, tstzrange(starts_at, ends_at, '[)') WITH &&)
                  WHERE (cancelled_at IS NULL AND kind = 'slot') DEFERRABLE INITIALLY IMMEDIATE;
                ALTER TABLE session_works ADD CONSTRAINT fk_work_own_slot
                  FOREIGN KEY (session_id, reservation_id) REFERENCES reservations(session_id, id)
                  ON DELETE RESTRICT;
                ALTER TABLE post_working_hours ADD CONSTRAINT ex_working_hours
                  EXCLUDE USING gist (post_id WITH =, day_of_week WITH =,
                    numrange(extract(epoch FROM start_time), extract(epoch FROM end_time), '[)') WITH &&);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE session_works DROP CONSTRAINT fk_work_own_slot;");
            migrationBuilder.DropTable(
                name: "post_work_types");

            migrationBuilder.DropTable(
                name: "post_working_hours");

            migrationBuilder.DropTable(
                name: "reservations");

            migrationBuilder.DropTable(
                name: "session_works");

            migrationBuilder.DropTable(
                name: "service_posts");

            migrationBuilder.DropTable(
                name: "maintenance_sessions");

            migrationBuilder.DropTable(
                name: "work_types");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "vehicles");
        }
    }
}
