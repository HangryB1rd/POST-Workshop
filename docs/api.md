# REST API v1

Base URL: `http://localhost:18080`. JSON camelCase, UUID, даты `2030-01-07T09:00:00Z` или с явным `+03:00`. В query символ `+` кодируйте `%2B`; проще отправлять UTC/Z. Интервалы `[from,to)`, не более 31 дня. Слоты выдаются с исходными границами, даже если пересекают край окна; клиент обрезает их визуально. `freeIntervals` и `workingIntervals` обрезаются окном запроса.

## Вход и права

1. `GET /api/auth/csrf` → `{token}` и antiforgery cookie.
2. `POST /api/auth/login` с cookie, заголовком `X-CSRF-TOKEN` и `{email,password}` → auth cookie.
3. Ещё раз `GET /api/auth/csrf`: после входа identity изменилась, нужен новый token.
4. Все последующие POST/PUT/DELETE отправляют cookie и новый CSRF header. Browser fetch: `credentials:'include'`; клиент и API должны работать на одном origin через dev proxy/reverse proxy.

`GET /api/auth/me`, `POST /api/auth/logout`. Manager и admin имеют доступ к планированию; admin дополнительно управляет настройками. Прямые запросы без cookie получают 401, чужая роль — 403. Login ограничен 10 запросами в минуту с одного IP. Bootstrap создаёт первого администратора только в пустой БД, не сбрасывает пароли при повторном запуске.

## Реализованные endpoints

| Метод/путь | Назначение | Права |
|---|---|---|
| GET /api/catalog | Посты, автомобили (до 1000), виды работ, возможности, графики, timezone | обе роли |
| POST /api/vehicles | `{brand,model,vin?,plateNumber?,year?}` | обе роли |
| GET /api/vehicles/{id} | Автомобиль | обе роли |
| POST /api/work-types | `{name,description?,defaultDurationMinutes}` | admin |
| POST /api/posts | `{name,description?}` | admin |
| PUT /api/posts/{id}/settings | `{isActive,workTypeIds:[],workingHours:[{dayOfWeek,startTime,endTime}]}`; weekday ISO 1..7 | admin |
| GET /api/users | Пользователи без password_hash | admin |
| POST /api/users | `{fullName,email,password,role}` | admin |
| PUT /api/users/{id} | `{role,isActive}` | admin |
| GET /api/schedule?from=…&to=… | Посты → slots, blocks, workingIntervals, freeIntervals | обе роли |
| GET /api/availability?from=…&to=…&workTypeIds=UUID&workTypeIds=UUID | Подходящие посты и максимальные свободные интервалы | обе роли |
| POST /api/maintenance | Создать черновик или сразу запланировать | обе роли |
| GET /api/maintenance/{id} | `{session,slots}` включая отменённые слоты | обе роли |
| POST /api/maintenance/{id}/plan | Запланировать черновик | обе роли |
| PUT /api/maintenance/{id}/schedule | Атомарно перенести все слоты | обе роли |
| POST /api/maintenance/{id}/cancel | `{version}`; отменить и освободить слоты | обе роли |
| POST /api/post-blocks | `{postId,startsAt,endsAt,reason}` | admin |
| DELETE /api/post-blocks/{id} | Отменить будущую блокировку, сохранив запись | admin |
| GET /health/live, /health/ready | Процесс / доступность мигрированной БД | публично |

Availability дополнительно принимает `vehicleId` и `durationMinutes`. По умолчанию длительность равна сумме нормативов. Если используются overrides работ, клиент передаёт их сумму. Ответ содержит максимальные окна, в которые помещается длительность, а не дискретный список стартов. Ответ — подсказка: POST всегда повторяет проверки внутри транзакции.

## Создание и планирование

```json
{
  "vehicleId": "<vehicle-uuid>",
  "comment": "Диагностика, затем замена масла",
  "works": [
    {"workTypeId": "<diagnostics-uuid>", "durationMinutes": 90},
    {"workTypeId": "<oil-uuid>", "durationMinutes": null}
  ],
  "slots": [
    {"postId": "<post-2-uuid>", "startsAt": "2030-01-07T07:00:00Z", "workTypeIds": ["<diagnostics-uuid>"]},
    {"postId": "<post-1-uuid>", "startsAt": "2030-01-07T08:30:00Z", "workTypeIds": ["<oil-uuid>"]}
  ]
}
```

Ответ 201: session с id, status, version=1 и works, включая reservationId. Один слот может содержать оба workTypeIds. Конец рассчитывает сервер. `slots:[]` создаёт draft; затем `/plan` принимает `{version,slots:[...]}`. Длительности ограничены 1..1440 минут, один слот должен помещаться в непрерывный рабочий интервал. Порядок выполнения работ внутри общего слота не моделируется.

Перенос `/schedule` принимает:

```json
{"version":1,"slots":[{"slotId":"<reservation-uuid>","postId":"<post-uuid>","startsAt":"2030-01-07T10:00:00Z"}]}
```

Нужно передать все активные слоты обслуживания. Успех возвращает session с увеличенной version. Изменить состав работ, дробить/объединять слоты переносом пока нельзя. Повтор команды с предыдущей version вернёт 409; клиент перечитывает обслуживание.

## Ошибки и ограничения первого инкремента

Ошибки в формате ProblemDetails: `status`, `title`, `traceId` (у ошибок домена/БД). 400 — вход/рабочий график/совместимость; 404 — сущность не найдена; 409 — пересечение, устаревшая версия или запрещённый переход; 429 — лимит входа. Детали SQL и пароли не выдаются.

Пост с будущими резервированиями нельзя перенастроить до их переноса/отмены. Перенос/отмена уже начавшихся слотов запрещены. Праздничный выходной задаётся блокировкой; дополнительное открытие сверх недельного графика пока не поддерживается. Изменение timezone действующей инсталляции требует отдельной миграции расписания.

Следующие версии: UI React timeline, пагинация/поиск автомобилей, редактирование/деактивация остальных справочников, команды in_progress/completed, расширенная статистика загрузки, date-specific overrides графика при реальной потребности. Endpoint версии v1 логический: префикс `/v1` пока не добавляем, пока нет второй версии контракта.

