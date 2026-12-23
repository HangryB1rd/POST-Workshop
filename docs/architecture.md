# Архитектура и ревью модели

## 1. Аудит: что оставить и что исправить

Система планирует использование ресурсов, а не обрабатывает коммерческие заявки. Оставляем модульный монолит, две роли, отдельные предметные справочники, нормативы работ, недельный график каждого поста. Не нужны брокеры, универсальные dictionaries, репозитории поверх EF и отдельный сервис для каждой таблицы.

Проблемы исходной схемы:

* Отдельные `post_blocks` и `schedule_slots` не позволяют одним exclusion constraint запретить пересечение между ними. Две независимые проверки SELECT не защищают от гонки.
* Связь slot/session/work не запрещает привязку работы одного обслуживания к слоту другого. Нужен составной FK, а не два независимых FK.
* Один автомобиль тоже является эксклюзивным ресурсом: разные посты не должны обслуживать его одновременно.
* «Нет записи = свободен» неверно: пост может быть вне рабочих часов, отключён либо не поддерживать выбранную работу.
* Нормативы нельзя пересчитывать задним числом. Длительность и название работы фиксируются в составе обслуживания.
* Дублирующий статус слота расходится со статусом обслуживания. Освобождение интервала задаётся `cancelled_at`, жизненный цикл — у обслуживания.

### Ревью каждой исходной таблицы

| Таблица | Решение и изменения |
|---|---|
| users | Нужна. UUID PK, нормализованный lowercase email UNIQUE, full_name, password_hash, role CHECK manager/admin, is_active, created_at. Отдельный справочник двух ролей не нужен. Исторические FK RESTRICT. Пароль только через PasswordHasher. |
| vehicles | Нужна. UUID PK, brand/model, nullable year, nullable VIN и номер, is_active. VIN нормализован, nullable UNIQUE (PostgreSQL допускает несколько NULL). Номер не UNIQUE: может повторно выдаваться, быть из другой страны, меняться; это поисковый атрибут, не идентичность машины. Строки из пробелов не допускаются. FK истории RESTRICT. |
| service_posts | Нужна. UUID PK, уникальное name, nullable description, is_active. busy/free не храним. Деактивация в MVP запрещена при будущих резервированиях. |
| work_types | Нужна. UUID PK, name UNIQUE, description, default_duration_minutes CHECK 1..1440, is_active. Изменение норматива не меняет существующие работы. |
| post_work_types | Нужна. PK(post_id,work_type_id), оба FK RESTRICT; индекс work_type_id для поиска подходящих постов. |
| post_working_hours | Нужна, по посту. UUID PK, post_id FK RESTRICT, ISO weekday 1..7, local time start/end, CHECK start<end. Несколько интервалов в день; GiST запрещает пересечения. Ночные смены в MVP делятся по датам; граница 24:00 пока не поддерживается. Общий график сервиса с overrides здесь усложняет разрешение приоритетов без доказанной пользы. |
| post_blocks | Отдельная таблица удаляется; это reservation(kind=block), reason обязателен, session/vehicle NULL. Блок разрешён вне рабочих часов, но не поверх действующего обслуживания. Для аварийной остановки сначала явно переносим/отменяем затронутые записи. |
| maintenance_sessions | Нужна: группа работ одного автомобиля, не заказ-наряд. UUID PK, vehicle FK RESTRICT, status CHECK draft/planned/in_progress/completed/cancelled, comment, created_by FK RESTRICT, timestamps, version concurrency token. Название оставляем: понятное, без смысла коммерческого заказа. |
| session_works | Нужна. UUID PK, session_id, work_type_id, snapshot названия и длительности, nullable reservation_id. Один work исполняется целиком в одном слоте, слот может содержать несколько работ, последовательное выполнение. UNIQUE(session_id,work_type_id) в MVP: повтор одной операции оформляется новым обслуживанием. FK(session_id,reservation_id) гарантирует принадлежность слота тому же обслуживанию. |
| schedule_slots | Отдельная таблица заменена reservations(kind=slot). Пост, интервал, session/vehicle, автор, created_at, cancelled_at. end вычисляется как сумма работ, не принимается с клиента. vehicle_id — контролируемая денормализация ради exclusion по автомобилю, согласована составным FK к session. |

`is_active` применяется к справочникам и пользователям, но не ко всем таблицам. Рабочие интервалы и связи возможностей можно заменять; историю резервирований и состав обслуживания физически не удаляем через API. Полный аудит не добавляем: timestamps не являются журналом изменений.

## 2. Финальная концепция

MaintenanceSession → SessionWorks. MaintenanceSession → Reservations(kind=slot). SessionWork → 0..1 Reservation. Reservation → 1..N SessionWorks для слота, 0 для блока. Работа не дробится и не исполняется параллельно. Если в будущем потребуется делить одну работу, вводим отдельную сущность операции, а не скрытое M:N.

Создание без slots даёт draft. Создание со slots требует назначить каждую работу ровно один раз и даёт planned. Перепланирование заменяет расположение существующих слотов целиком, сохраняя их ID и состав. Отмена освобождает все слоты атомарно. Перенос требует текущую version. Выполнение/завершение зарезервировано моделью, команды для них вне первой вертикали.

```mermaid
erDiagram
  USERS ||--o{ MAINTENANCE_SESSIONS : creates
  VEHICLES ||--o{ MAINTENANCE_SESSIONS : serviced
  MAINTENANCE_SESSIONS ||--|{ SESSION_WORKS : includes
  WORK_TYPES ||--o{ SESSION_WORKS : describes
  MAINTENANCE_SESSIONS ||--o{ RESERVATIONS : scheduled
  RESERVATIONS o|--o{ SESSION_WORKS : groups
  SERVICE_POSTS ||--o{ RESERVATIONS : occupies
  USERS ||--o{ RESERVATIONS : creates
  SERVICE_POSTS ||--o{ POST_WORK_TYPES : supports
  WORK_TYPES ||--o{ POST_WORK_TYPES : supported
  SERVICE_POSTS ||--o{ POST_WORKING_HOURS : opens
```

1:1 связей нет; M:N посты/виды работ реализована связующей таблицей. У блокировки нет обслуживания. Составные FK не образуют цикл: session создаётся раньше slot, slot раньше назначения works.

## 3. Время, пересечения и конкуренция

Все реальные интервалы — UTC `timestamptz`, полуоткрытые `[start,end)`, строго start<end. Входные значения требуют ISO 8601 со смещением; преобразуются в UTC. Недельный график — локальное время в единой IANA-зоне сервиса `Scheduling__TimeZone` (по умолчанию Europe/Moscow). Зона должна быть фиксирована после начала эксплуатации. При переводе часов неоднозначные/несуществующие локальные границы отвергаются, а не угадываются. Запись помещается целиком в один рабочий интервал; переход через обед, ночь или выходной запрещён.

PostgreSQL предпочтительнее SQL Server: `btree_gist` + `EXCLUDE USING gist (post_id WITH =, tstzrange(starts_at,ends_at,'[)') WITH &&) WHERE (cancelled_at IS NULL)` даёт гарантию даже для конкурентных транзакций. Аналогично vehicle_id для слотов. Завершённые интервалы сохраняются как историческая занятость; отменённые не блокируют.

Бизнес-проверка даёт понятную ошибку, БД — окончательную гарантию. Все команды планирования и изменения возможностей/графика используют одну transaction-scoped PostgreSQL advisory lock. Для небольшой команды это простое и проверяемое решение: сериализуются только записи, чтения не блокируются. Оно намеренно ограничивает throughput; при росте перейти к упорядоченным блокировкам постов/автомобилей, сохранив DB constraints. Административные изменения графика/возможностей пока консервативно запрещены при будущих резервированиях поста.

Version обслуживания — optimistic concurrency, 409 при устаревшем клиенте. SQLSTATE 23P01/23505/23503/23514 и EF concurrency преобразуются в ProblemDetails. Перенос нескольких слотов выполняется в одной транзакции; exclusion constraints DEFERRABLE и откладываются до COMMIT, поэтому перестановка двух своих интервалов не даёт ложного конфликта.

Реляционная БД гарантирует ссылки, диапазоны, отсутствие пересечений, согласованность session/vehicle и session/slot. Прикладная транзакция дополнительно гарантирует совместимость работ, сумму длительностей, полноту распределения и рабочий график. Прямые произвольные SQL-записи в прикладные таблицы запрещены эксплуатационным контрактом; SQL ограничения не подменяют все бизнес-правила.

## 4. C1/C2/C3 и технологии

C1: менеджер и администратор → система планирования. БД — внутренний контейнер системы, не внешний актор. Внешних интеграций нет.

C2: React + TypeScript (будущий клиент, удобная типизация DTO и экосистема timeline) → REST/JSON ASP.NET Core 10 → PostgreSQL 17. Docker Compose: database, одноразовый migrator, API. HTTPS завершается reverse proxy в production; localhost использует HTTP.

C3: HTTP endpoints (auth/catalog/scheduling) → один PlanningService для команд и CalendarRules для чистых расчётов → EF Core DbContext → PostgreSQL. Запрос расписания — прямой AsNoTracking projection. Отдельные репозитории, MediatR и 4 проекта слоёв не нужны. Папки создают границы в одном API assembly; тесты — отдельный проект.

* ORM: EF Core 10 + Npgsql 10; точная схема через Fluent API, PostgreSQL-specific ограничения в миграции.
* Auth: HttpOnly cookie, SameSite=Strict, CSRF header для изменяющих команд, проверка активности/роли в БД на каждом запросе. Роли admin/manager. Admin также имеет права менеджера. PasswordHasher из ASP.NET Core Identity без лишних Identity-таблиц.
* Validation: явные типизированные проверки доменных команд + ProblemDetails. Дополнительная FluentValidation для текущего масштаба не нужна.
* API docs: встроенный OpenAPI `/openapi/v1.json` в Development и `docs/api.md` с сценариями.
* Миграции: EF migrations, отдельный `--migrate` процесс; не применять автоматически каждым API экземпляром. `schema.sql` — проверяемый SQL артефакт начальной миграции.
* Тесты: xUnit, WebApplicationFactory, настоящий PostgreSQL; EF InMemory не проверяет ограничения PostgreSQL.

```
src/Workshop.Api/
  Domain/Entities.cs
  Persistence/ (DbContext, Fluent API, migrations)
  Scheduling/ (CalendarRules, PlanningService, DTO)
  Features/ (Auth, Catalog, Schedule endpoints)
  Program.cs
tests/Workshop.Tests/
docs/ (architecture, schema, API)
```

## 5. Объём первого инкремента

Реализуются backend, миграция, авторизация, минимальные команды справочников для подготовки данных, расписание, создание draft/planned обслуживания, планирование draft, перенос, отмена, блокировки, поиск свободных интервалов. Frontend timeline, полноценные экраны администрирования, изменение состава уже созданного обслуживания, переходы выполнения и расширенная аналитика остаются следующими инкрементами. Это сознательная граница первой сквозной backend-функциональности, а не заявление о готовности всех user stories.

Официальные основания: [PostgreSQL range/exclusion](https://www.postgresql.org/docs/17/rangetypes.html), [Npgsql EF 10](https://www.npgsql.org/efcore/release-notes/10.0.html), [ASP.NET Core cookie API authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/api-endpoint-auth?view=aspnetcore-10.0).

## UI-инкремент (16 ноября 2026)

После backend-инкремента реализован React/TypeScript интерфейс в `frontend`: дневное/недельное расписание, свободные интервалы, создание/перенос/отмена, блокировки, автомобили, обзор постов и дневная загрузка. Есть явно обозначенный browser-local demo и подключение к реальному cookie/CSRF API. Полное редактирование справочников и первичное многоэтапное планирование через UI остаются за пределами этого инкремента.
