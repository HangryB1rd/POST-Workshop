# Финальная реляционная схема

Точное исполняемое описание всех типов, FK, CHECK и индексов — [schema.sql](schema.sql), полученное из initial migration. В этой таблице `?` означает NULL, остальные поля NOT NULL. Все UUID генерируются приложением. Timestamps имеют тип `timestamp with time zone`, time — `time without time zone`. SQL defaults намеренно не дублируют инициализацию сущностей.

| TABLE | Поля (PostgreSQL types) |
|---|---|
| users | id uuid PK; full_name varchar(200); email varchar(254); password_hash text; role varchar(20); is_active boolean; created_at timestamptz |
| vehicles | id uuid PK; plate_number varchar(32)?; vin varchar(17)?; brand varchar(100); model varchar(100); year integer?; is_active boolean |
| service_posts | id uuid PK; name varchar(100); description varchar(2000)?; is_active boolean |
| work_types | id uuid PK; name varchar(200); description varchar(2000)?; default_duration_minutes integer; is_active boolean |
| post_work_types | post_id uuid PK/FK; work_type_id uuid PK/FK |
| post_working_hours | id uuid PK; post_id uuid FK; day_of_week integer; start_time time; end_time time |
| maintenance_sessions | id uuid PK; vehicle_id uuid FK; status varchar(20); comment varchar(2000)?; created_by uuid FK; created_at timestamptz; updated_at timestamptz; version integer |
| session_works | id uuid PK; session_id uuid FK; work_type_id uuid FK; name_snapshot varchar(200); planned_duration_minutes integer; reservation_id uuid? (часть составного FK) |
| reservations | id uuid PK; post_id uuid FK; kind varchar(10); session_id uuid?; vehicle_id uuid?; starts_at timestamptz; ends_at timestamptz; reason varchar(2000)?; created_by uuid FK; created_at timestamptz; cancelled_at timestamptz? |

## Ключи и ограничения по таблицам

| TABLE | FK / ON DELETE | UNIQUE / CHECK | Индексы помимо PK |
|---|---|---|---|
| users | — | UNIQUE email; role IN admin/manager; email lowercase+trim, длина>3; непустое имя | unique email |
| vehicles | — | UNIQUE vin с обычной семантикой NULL; VIN `[A-HJ-NPR-Z0-9]{17}`; номер uppercase+trim непустой или NULL; year 1886..2200 или NULL; непустые brand/model | unique vin; plate_number неуникальный |
| service_posts | — | UNIQUE name, непустой name | unique name |
| work_types | — | UNIQUE name, непустой name; duration 1..1440 | unique name |
| post_work_types | post_id → service_posts.id RESTRICT; work_type_id → work_types.id RESTRICT | составной PK(post_id,work_type_id) | work_type_id |
| post_working_hours | post_id → service_posts.id RESTRICT | weekday 1..7; start<end; EXCLUDE(post,day,local_range) | (post_id,day_of_week); GiST ex_working_hours |
| maintenance_sessions | vehicle_id → vehicles.id RESTRICT; created_by → users.id RESTRICT | UNIQUE(id,vehicle_id) для composite FK; status из пяти значений; version>0; updated_at>=created_at | vehicle_id; created_by; unique(id,vehicle_id) |
| session_works | session_id → maintenance_sessions.id RESTRICT; work_type_id → work_types.id RESTRICT; (session_id,reservation_id) → reservations(session_id,id) RESTRICT, MATCH SIMPLE | UNIQUE(session_id,work_type_id); duration 1..1440; непустой snapshot | unique(session_id,work_type_id); (session_id,reservation_id); work_type_id |
| reservations | post_id → service_posts.id RESTRICT; created_by → users.id RESTRICT; (session_id,vehicle_id) → maintenance_sessions(id,vehicle_id) RESTRICT, MATCH SIMPLE | UNIQUE(session_id,id); start<end; kind=slot требует session/vehicle NOT NULL, reason NULL; kind=block требует session/vehicle NULL и непустой reason; EXCLUDE по посту и автомобилю | (post_id,starts_at); (vehicle_id,starts_at); (session_id,vehicle_id); created_by; unique(session_id,id); два частичных GiST |

Отдельная nullable связь slot→session не нужна: composite FK плюс CHECK не позволяет частично заполнить пару session/vehicle. FK work→slot тоже не позволяет сослаться на блок: у блока session_id NULL, у work он всегда NOT NULL.

Две exclusion constraints резервирований DEFERRABLE INITIALLY IMMEDIATE; только операция переноса откладывает их до COMMIT. `cancelled_at IS NULL` определяет блокирующий интервал, `kind='slot'` дополнительно ограничивает проверку автомобиля. Пересечения соседних `[a,b)` и `[b,c)` разрешены. UNIQUE и EXCLUDE автоматически создают индексы; не создаём их дубликаты вручную.

В EF нет навигации Work.Reservation: nullable session_id у блокировки несовместим с требованием EF к non-null alternate key. Поэтому этот составной FK явно добавляется SQL миграции. Код сохраняет slot до назначения work, а перенос сохраняет ID. Об этом решении важно помнить при будущих миграциях; `HasPendingModelChanges()` не проверяет handwritten SQL. Интеграционные тесты отдельно проверяют FK и exclusion.

Длина слота, соответствие возможностей поста, полнота назначения работ и попадание в календарь — транзакционные инварианты PlanningService. Изменение справочника не переписывает историю. Физического удаления обслуживания/слотов через REST нет. SQL rollback миграции предназначен для пустых учебных окружений, для рабочих данных используйте forward migrations.
