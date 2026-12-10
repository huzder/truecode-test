# Расписание занятий

`GET /schedule`

## ScheduleRequest

| Поле | Тип | Источник | Условия |
| --- | --- | --- | --- |
| `From` | `DateTime` | Query `from` | Обязательный момент в ISO 8601. Включающая граница, приведённая к UTC. |
| `To` | `DateTime` | Query `to` | Обязательный момент в ISO 8601. Исключающая граница, строго позже `From` после приведения к UTC. |
| `RoomId` | `long?` | Query `roomId` | Если задан, фильтрует по залу. Неизвестный зал даёт пустую выборку. |
| `Limit` | `int` | Query `limit` | От 1 до 100 включительно, по умолчанию 20. |
| `Cursor` | `ScheduleCursor?` | Непрозрачная строка из query `continuationToken` | Если токен передан, `WebApi` извлекает позицию и проверяет совпадение нормализованного периода и фильтра по залу с текущим запросом. |
| `Cursor.StartsAt` | `DateTime` | Декодированный токен | Время начала последнего возвращённого занятия в UTC. |
| `Cursor.ClassId` | `long` | Декодированный токен | Идентификатор последнего возвращённого занятия. |
| `UserId` | `long` | Серверный контекст текущего пользователя | Заполняется сервером и определяет, чьи активные места входят в `MySeats`. |

Моменты без смещения трактуются как UTC. Моменты со смещением приводятся к UTC до проверки периода и сравнения с фильтрами курсора.

## ScheduleResponse

| Вариант | Данные сценария | Отображение в HTTP |
| --- | --- | --- |
| `Success` | Страница расписания и токен следующей страницы | В теле `200` только поля из таблицы ниже. |
| `Invalid` | `Errors` типа `IReadOnlyList<RequestValidationError>` | `400 ProblemDetails`. `Errors` — данные серверного результата. |

`RequestValidationError` содержит `Field` (`string`, имя поля) и `Message` (`string`, описание ошибки).

| Поле `Success` | Тип | Поле JSON | Значение |
| --- | --- | --- | --- |
| `Items` | `IReadOnlyList<ScheduleItem>` | `items` | Занятия страницы. При отсутствии занятий массив пуст. |
| `Items[].ClassId` | `long` | `items[].classId` | Идентификатор занятия. |
| `Items[].Title` | `string` | `items[].title` | Название занятия. |
| `Items[].StartsAt` | `DateTime` | `items[].startsAt` | Момент начала, ISO 8601 в UTC. |
| `Items[].DurationMinutes` | `int` | `items[].durationMinutes` | Длительность в минутах. |
| `Items[].Room` | `RoomInfo` | `items[].room` | Зал занятия. |
| `Items[].Room.Id` | `long` | `items[].room.id` | Идентификатор зала. |
| `Items[].Room.Name` | `string` | `items[].room.name` | Название зала. |
| `Items[].Capacity` | `int` | `items[].capacity` | Вместимость занятия. |
| `Items[].FreeSeats` | `int` | `items[].freeSeats` | Вместимость за вычетом активных мест, минимум 0. |
| `Items[].MySeats` | `int` | `items[].mySeats` | Сумма мест по активным броням текущего пользователя. |
| `ContinuationToken` | `string?` | `continuationToken` | Непрозрачный токен следующей страницы. Равен `null`, если следующей страницы нет. |

## Validate

`WebApi` разбирает параметры, приводит границы к UTC и использует 20 при отсутствии `limit`. При наличии токена проверяет его формат и привязку к нормализованным `From`, `To` и `RoomId`. `IValidator<ScheduleRequest>` проверяет порядок границ и диапазон размера страницы.

```mermaid
flowchart TD
    Input["WebApi читает фильтры, limit и continuationToken из query<br/>UserId берёт из серверного контекста"] --> Bind{"Обе границы заданы как дата и время ISO 8601?<br/>Переданные roomId и limit разбираются как long и int?"}
    Bind -->|"Нет"| Invalid["ScheduleResponse.Invalid"]
    Bind -->|"Да"| Normalize["Привести границы к UTC<br/>Взять limit = 20, если он отсутствует"]
    Normalize --> Token{"Токен отсутствует или разбирается и совпадает<br/>с нормализованным периодом и фильтром по залу?"}
    Token -->|"Нет"| Invalid
    Token -->|"Да"| Validate{"IValidator&lt;ScheduleRequest&gt;<br/>To строго позже From и Limit от 1 до 100?"}
    Validate -->|"Нет"| Invalid
    Validate -->|"Да"| Valid["ScheduleRequest"]
```

## Основной процесс

```mermaid
flowchart TD
    Request["ScheduleRequest"] --> Read

    subgraph Query["Schedule · зафиксированные данные PostgreSQL"]
        Read["Взять неотменённые занятия с залами<br/>по времени начала в интервале UTC [from, to)<br/>Если указан roomId, ограничить выборку этим залом"] --> Page["После позиции курсора, если он передан<br/>Сортировать по StartsAt, затем ClassId<br/>Выбрать до limit + 1 занятий"]
        Page --> Found{"Страница содержит занятия?"}
        Found -->|да| Seats["Для первых limit занятий суммировать места активных броней<br/>freeSeats = max(0, capacity − сумма активных мест)<br/>mySeats = сумма активных мест текущего пользователя"]
    end

    Found -->|нет, в том числе неизвестный зал| Empty["Сформировать пустой список с continuationToken = null"]
    Seats --> More{"Получена строка сверх limit?"}
    More -->|да| Next["Создать непрозрачный continuationToken<br/>по последнему возвращаемому занятию и фильтрам"]
    More -->|нет| Last["continuationToken = null"]
    Next --> Success["ScheduleResponse.Success"]
    Last --> Success
    Empty --> Success
```

Пара `(StartsAt, ClassId)` задаёт порядок для занятий с одинаковым временем начала. При неизменной выборке последовательный обход страниц возвращает каждое занятие один раз.

[Спецификация](README.md) · [Архитектурный черновик](../../architecture-draft.md)
