# ПОСТ — планирование загрузки постов ТО

Веб-приложение для записи автомобилей на обслуживание и управления загрузкой постов. Интерфейс на React и TypeScript, API на ASP.NET Core 10, база данных PostgreSQL 17.

![Дневное расписание постов в демонстрационном режиме](docs/screenshots/f89ab45/desktop.png)

[Вход](docs/screenshots/f89ab45/login.png) · [Шкала времени](docs/screenshots/f89ab45/timeline-detail.png) · [Карточка поста](docs/screenshots/f89ab45/post-details.png) · [Мобильная форма записи](docs/screenshots/f89ab45/mobile-form.png)

## Как запустить

1. Установите Git и запустите Docker Desktop в режиме Linux-контейнеров. На Linux подойдёт Docker Engine с плагином Docker Compose. При запуске через Docker отдельно устанавливать Node.js, .NET и PostgreSQL не нужно.
2. Скачайте проект и создайте локальный файл настроек.

   ```powershell
   git clone https://github.com/HangryB1rd/POST-Workshop.git
   cd POST-Workshop
   Copy-Item .env.example .env
   ```

   В Bash вместо `Copy-Item` выполните `cp .env.example .env`.

3. Откройте `.env` в редакторе и замените оба значения `replace-with-…`.

   | Переменная | Что указать |
   | --- | --- |
   | `POSTGRES_PASSWORD` | Уникальный пароль базы. Для локального запуска подойдёт случайная строка из букв и цифр. |
   | `BOOTSTRAP_EMAIL` | Почта первого администратора. Можно оставить `admin@example.test`. |
   | `BOOTSTRAP_PASSWORD` | Придумайте отдельный пароль для входа, от 12 до 256 символов. |

4. Из корня проекта запустите контейнеры.

   ```text
   docker compose up --build -d
   docker compose ps
   ```

   При первом запуске Docker скачивает образы, применяет миграции и создаёт администратора. Сервис `migrate` завершает работу после успешной миграции.

## Как войти

Откройте [экран входа](http://localhost:18081). Введите почту из `BOOTSTRAP_EMAIL` и пароль из `BOOTSTRAP_PASSWORD` в вашем `.env`. Общего пароля в репозитории нет. Если вы поменяли `FRONTEND_PORT`, откройте указанный порт.

Администратор создаётся только при первом запуске с пустой таблицей пользователей. Изменение `BOOTSTRAP_PASSWORD` в `.env` не сбрасывает пароль уже созданной учётной записи.

После входа переключатель «Демо / Рабочие данные» находится в верхней панели. В режиме «Демо» можно попробовать расписание на примерах, изменения сохраняются в браузере. Режим «Рабочие данные» использует базу сервера.

Для остановки выполните `docker compose down`. Рабочие данные сохранятся в томе PostgreSQL.

## Если приложение не открылось

Проверьте [готовность API](http://localhost:18080/health/ready) и логи командой `docker compose logs --tail 100 database migrate api frontend`.

Если Docker Desktop на Windows сообщает об ошибке `x-docker-expose-session-sharedkey … non-printable ASCII`, клонируйте проект в папку с латинским путём или используйте Python 3 из текущей папки.

```powershell
python scripts/docker-build.py
docker compose up --no-build -d
```

Compose предназначен для локального запуска, порты привязаны к localhost. [Описание API](docs/api.md) · [архитектура](docs/architecture.md) · [схема БД](docs/schema.md) · [разработка фронтенда](frontend/README.md).

## Первая сквозная операция

```powershell
./scripts/smoke.ps1
```

Скрипт входит через реальный cookie/CSRF flow, создаёт новый пост, вид работы, автомобиль, график, обслуживание на завтра и проверяет его в расписании. Он оставляет демонстрационные записи; повторный запуск создаёт новый набор с уникальными именами.

## Локальная разработка

Нужен .NET 10 SDK. Если вы установили локальный SDK в `.tools/`, этот каталог исключается из Git.

```powershell
docker compose up -d database
dotnet tool restore
$env:ConnectionStrings__Database = 'Host=localhost;Port=54329;Database=workshop;Username=workshop;Password=<из .env>'
$env:Bootstrap__Email = 'admin@example.test'
$env:Bootstrap__Password = '<из .env>'
dotnet run --project src/Workshop.Api -- --migrate
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/Workshop.Api --urls http://localhost:18080
```

Environment variables: `ConnectionStrings__Database`, `Scheduling__TimeZone` (Europe/Moscow), `Bootstrap__Email`, `Bootstrap__Password` (только migrator), `ASPNETCORE_ENVIRONMENT`, `ASPNETCORE_HTTP_PORTS`. Не меняйте timezone после начала планирования без проверки существующих записей.

## Проверки

```powershell
dotnet build Workshop.slnx
./scripts/test.ps1
# Если используется установленный в проект SDK:
./scripts/test.ps1 -Dotnet ./.tools/dotnet/dotnet.exe
```

Тестовый скрипт берёт пароль БД из `.env`, либо использует `TEST_DATABASE`. Интеграционные тесты создают отдельную БД `workshop_test_<uuid>` и удаляют только её после выполнения. Нужен CREATEDB. Без `TEST_DATABASE` обычный `dotnet test` запускает unit tests, а integration tests явно помечаются skipped. Набор покрывает API, права/CSRF, календарь, снимки нормативов, перенос/отмену, optimistic concurrency, конкурентные HTTP-запросы и прямые SQL-конфликты без прикладной блокировки.

```powershell
dotnet ef migrations add Name --project src/Workshop.Api --output-dir Persistence/Migrations
dotnet ef migrations script --project src/Workshop.Api --output docs/schema.sql
```

В initial migration есть ручной SQL для exclusion и составного FK work→slot; сохраняйте эти ограничения при дальнейших изменениях. Не используйте `EnsureCreated()` вместо миграций.

## Граница готовности

Готовы расписание, подбор свободного времени, создание/планирование/перенос/отмена обслуживания, блокировки, авторизация и минимальная настройка справочников. React timeline и дневной обзор загрузки добавлены. Следующие задачи: полное редактирование справочников, команды выполнения обслуживания и расширенная аналитика. Расширенный аудит, клиенты, склад и платежи не входят в проект.

### Регистрация менеджера

Откройте http://localhost:18081/ и нажмите «Регистрация». Укажите имя и почту, дважды введите пароль длиной от 12 символов. После создания аккаунта войдите с той же почтой и паролем. Для восстановления доступа обратитесь к администратору. Кнопка «Забыли пароль?» показывает эту подсказку.
