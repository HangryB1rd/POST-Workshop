CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;
CREATE EXTENSION IF NOT EXISTS btree_gist;

CREATE TABLE service_posts (
    id uuid NOT NULL,
    name character varying(100) NOT NULL,
    description character varying(2000),
    is_active boolean NOT NULL,
    CONSTRAINT "PK_service_posts" PRIMARY KEY (id),
    CONSTRAINT ck_post_name CHECK (length(btrim(name)) > 0)
);

CREATE TABLE users (
    id uuid NOT NULL,
    full_name character varying(200) NOT NULL,
    email character varying(254) NOT NULL,
    password_hash text NOT NULL,
    role character varying(20) NOT NULL,
    is_active boolean NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT "PK_users" PRIMARY KEY (id),
    CONSTRAINT ck_user_email CHECK (email = lower(btrim(email)) AND length(email) > 3),
    CONSTRAINT ck_user_name CHECK (length(btrim(full_name)) > 0),
    CONSTRAINT ck_user_role CHECK (role IN ('admin','manager'))
);

CREATE TABLE vehicles (
    id uuid NOT NULL,
    plate_number character varying(32),
    vin character varying(17),
    brand character varying(100) NOT NULL,
    model character varying(100) NOT NULL,
    year integer,
    is_active boolean NOT NULL,
    CONSTRAINT "PK_vehicles" PRIMARY KEY (id),
    CONSTRAINT ck_vehicle_name CHECK (length(btrim(brand)) > 0 AND length(btrim(model)) > 0),
    CONSTRAINT ck_vehicle_plate CHECK (plate_number IS NULL OR (plate_number = upper(btrim(plate_number)) AND length(plate_number) > 0)),
    CONSTRAINT ck_vehicle_vin CHECK (vin IS NULL OR vin ~ '^[A-HJ-NPR-Z0-9]{17}$'),
    CONSTRAINT ck_vehicle_year CHECK (year IS NULL OR year BETWEEN 1886 AND 2200)
);

CREATE TABLE work_types (
    id uuid NOT NULL,
    name character varying(200) NOT NULL,
    description character varying(2000),
    default_duration_minutes integer NOT NULL,
    is_active boolean NOT NULL,
    CONSTRAINT "PK_work_types" PRIMARY KEY (id),
    CONSTRAINT ck_work_duration CHECK (default_duration_minutes BETWEEN 1 AND 1440),
    CONSTRAINT ck_work_name CHECK (length(btrim(name)) > 0)
);

CREATE TABLE post_working_hours (
    id uuid NOT NULL,
    post_id uuid NOT NULL,
    day_of_week integer NOT NULL,
    start_time time without time zone NOT NULL,
    end_time time without time zone NOT NULL,
    CONSTRAINT "PK_post_working_hours" PRIMARY KEY (id),
    CONSTRAINT ck_hours_day CHECK (day_of_week BETWEEN 1 AND 7),
    CONSTRAINT ck_hours_range CHECK (start_time < end_time),
    CONSTRAINT "FK_post_working_hours_service_posts_post_id" FOREIGN KEY (post_id) REFERENCES service_posts (id) ON DELETE RESTRICT
);

CREATE TABLE maintenance_sessions (
    id uuid NOT NULL,
    vehicle_id uuid NOT NULL,
    status character varying(20) NOT NULL,
    comment character varying(2000),
    created_by uuid NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    version integer NOT NULL,
    CONSTRAINT "PK_maintenance_sessions" PRIMARY KEY (id),
    CONSTRAINT "AK_maintenance_sessions_id_vehicle_id" UNIQUE (id, vehicle_id),
    CONSTRAINT ck_session_status CHECK (status IN ('draft','planned','in_progress','completed','cancelled')),
    CONSTRAINT ck_session_timestamps CHECK (updated_at >= created_at),
    CONSTRAINT ck_session_version CHECK (version > 0),
    CONSTRAINT "FK_maintenance_sessions_users_created_by" FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_maintenance_sessions_vehicles_vehicle_id" FOREIGN KEY (vehicle_id) REFERENCES vehicles (id) ON DELETE RESTRICT
);

CREATE TABLE post_work_types (
    post_id uuid NOT NULL,
    work_type_id uuid NOT NULL,
    CONSTRAINT "PK_post_work_types" PRIMARY KEY (post_id, work_type_id),
    CONSTRAINT "FK_post_work_types_service_posts_post_id" FOREIGN KEY (post_id) REFERENCES service_posts (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_post_work_types_work_types_work_type_id" FOREIGN KEY (work_type_id) REFERENCES work_types (id) ON DELETE RESTRICT
);

CREATE TABLE reservations (
    id uuid NOT NULL,
    post_id uuid NOT NULL,
    kind character varying(10) NOT NULL,
    session_id uuid,
    vehicle_id uuid,
    starts_at timestamp with time zone NOT NULL,
    ends_at timestamp with time zone NOT NULL,
    reason character varying(2000),
    created_by uuid NOT NULL,
    created_at timestamp with time zone NOT NULL,
    cancelled_at timestamp with time zone,
    CONSTRAINT "PK_reservations" PRIMARY KEY (id),
    CONSTRAINT ck_reservation_kind CHECK ((kind = 'slot' AND session_id IS NOT NULL AND vehicle_id IS NOT NULL AND reason IS NULL) OR (kind = 'block' AND session_id IS NULL AND vehicle_id IS NULL AND length(btrim(reason)) > 0 AND reason IS NOT NULL)),
    CONSTRAINT ck_reservation_range CHECK (starts_at < ends_at),
    CONSTRAINT "FK_reservations_maintenance_sessions_session_id_vehicle_id" FOREIGN KEY (session_id, vehicle_id) REFERENCES maintenance_sessions (id, vehicle_id) ON DELETE RESTRICT,
    CONSTRAINT "FK_reservations_service_posts_post_id" FOREIGN KEY (post_id) REFERENCES service_posts (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_reservations_users_created_by" FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT
);

CREATE TABLE session_works (
    id uuid NOT NULL,
    session_id uuid NOT NULL,
    work_type_id uuid NOT NULL,
    name_snapshot character varying(200) NOT NULL,
    planned_duration_minutes integer NOT NULL,
    reservation_id uuid,
    CONSTRAINT "PK_session_works" PRIMARY KEY (id),
    CONSTRAINT ck_session_work_duration CHECK (planned_duration_minutes BETWEEN 1 AND 1440),
    CONSTRAINT ck_session_work_name CHECK (length(btrim(name_snapshot)) > 0),
    CONSTRAINT "FK_session_works_maintenance_sessions_session_id" FOREIGN KEY (session_id) REFERENCES maintenance_sessions (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_session_works_work_types_work_type_id" FOREIGN KEY (work_type_id) REFERENCES work_types (id) ON DELETE RESTRICT
);

CREATE INDEX "IX_maintenance_sessions_created_by" ON maintenance_sessions (created_by);

CREATE INDEX "IX_maintenance_sessions_vehicle_id" ON maintenance_sessions (vehicle_id);

CREATE INDEX "IX_post_work_types_work_type_id" ON post_work_types (work_type_id);

CREATE INDEX "IX_post_working_hours_post_id_day_of_week" ON post_working_hours (post_id, day_of_week);

CREATE INDEX "IX_reservations_created_by" ON reservations (created_by);

CREATE INDEX "IX_reservations_post_id_starts_at" ON reservations (post_id, starts_at);

CREATE UNIQUE INDEX "IX_reservations_session_id_id" ON reservations (session_id, id);

CREATE INDEX "IX_reservations_session_id_vehicle_id" ON reservations (session_id, vehicle_id);

CREATE INDEX "IX_reservations_vehicle_id_starts_at" ON reservations (vehicle_id, starts_at);

CREATE UNIQUE INDEX "IX_service_posts_name" ON service_posts (name);

CREATE INDEX "IX_session_works_session_id_reservation_id" ON session_works (session_id, reservation_id);

CREATE UNIQUE INDEX "IX_session_works_session_id_work_type_id" ON session_works (session_id, work_type_id);

CREATE INDEX "IX_session_works_work_type_id" ON session_works (work_type_id);

CREATE UNIQUE INDEX "IX_users_email" ON users (email);

CREATE INDEX "IX_vehicles_plate_number" ON vehicles (plate_number);

CREATE UNIQUE INDEX "IX_vehicles_vin" ON vehicles (vin);

CREATE UNIQUE INDEX "IX_work_types_name" ON work_types (name);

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

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261115201031_InitialPlanning', '10.0.15');

COMMIT;

