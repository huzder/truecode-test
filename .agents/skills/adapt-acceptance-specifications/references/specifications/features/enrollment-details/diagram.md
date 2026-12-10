# Карточка брони

`GET /enrollments/{id}`

## EnrollmentDetailsRequest

| Поле | Тип | Источник | Условия |
| --- | --- | --- | --- |
| `EnrollmentId` | `long` | Сегмент пути `{id}` | Обязательный. Подходит любое значение, представимое типом `long`. |
| `UserId` | `long` | Серверный контекст текущего пользователя | Заполняется сервером. По этому идентификатору ограничивается поиск брони. |

## EnrollmentDetailsResponse

| Вариант | Данные сценария | Отображение в HTTP |
| --- | --- | --- |
| `Success` | `Card: EnrollmentCard`. | В теле `200` поля карточки из таблицы ниже передаются в корне JSON. |
| `NotFound` | Без данных фичи | `404` для отсутствующей или чужой брони. |
| `Invalid` | `Errors` типа `IReadOnlyList<RequestValidationError>` | `400 ProblemDetails`. `Errors` — данные серверного результата. |

`RequestValidationError` содержит `Field` (`string`, имя поля) и `Message` (`string`, описание ошибки).

| Поле `Card` в варианте `Success` | Тип | Поле JSON | Значение |
| --- | --- | --- | --- |
| `Id` | `long` | `id` | Идентификатор брони. |
| `Status` | `string` | `status` | `active` или `cancelled`. |
| `Seats` | `int` | `seats` | Число мест в брони, в том числе после отмены. |
| `CreatedAt` | `DateTime` | `createdAt` | Момент создания, ISO 8601 в UTC. |
| `Class` | `EnrollmentClassDetails` | `class` | Данные занятия. |
| `Class.Id` | `long` | `class.id` | Идентификатор занятия. |
| `Class.Title` | `string` | `class.title` | Название занятия. |
| `Class.StartsAt` | `DateTime` | `class.startsAt` | Момент начала, ISO 8601 в UTC. |
| `Class.DurationMinutes` | `int` | `class.durationMinutes` | Длительность в минутах. |
| `Class.IsCancelled` | `bool` | `class.isCancelled` | Признак отмены занятия клубом. |
| `Class.Room` | `RoomInfo` | `class.room` | Зал занятия. |
| `Class.Room.Id` | `long` | `class.room.id` | Идентификатор зала. |
| `Class.Room.Name` | `string` | `class.room.name` | Название зала. |
| `Pass` | `EnrollmentPassDetails` | `pass` | Текущий абонемент владельца. |
| `Pass.RemainingVisits` | `int` | `pass.remainingVisits` | Остаток посещений. |
| `Pass.ValidUntil` | `DateOnly` | `pass.validUntil` | Дата окончания срока в формате `YYYY-MM-DD`. |

## Validate

`WebApi` разбирает значение маршрута и добавляет серверный `UserId`. У `IValidator<EnrollmentDetailsRequest>` нет ограничений на `EnrollmentId` сверх типа `long`. Наличие брони и её владелец проверяются при чтении.

```mermaid
flowchart TD
    Input["WebApi связывает EnrollmentId из маршрута и UserId из серверного контекста"] --> Bind{"Значение id разбирается как long?"}
    Bind -->|"Нет"| Invalid["EnrollmentDetailsResponse.Invalid"]
    Bind -->|"Да"| Validate["IValidator&lt;EnrollmentDetailsRequest&gt;<br/>Принять типизированный EnrollmentId"]
    Validate --> Valid["EnrollmentDetailsRequest"]
```

## Основной процесс

```mermaid
flowchart TD
    Request["EnrollmentDetailsRequest"] --> Query["EnrollmentCards читает PostgreSQL одним запросом<br/>Бронь по EnrollmentId и UserId, занятие, зал и текущий абонемент<br/>Включает отменённые брони и отменённые клубом занятия"]
    Query --> Found{"Найдена бронь владельца?"}
    Found -->|"Нет"| NotFound["EnrollmentDetailsResponse.NotFound"]
    Found -->|"Да"| Success["EnrollmentDetailsResponse.Success"]
```

Запрос читает зафиксированное состояние PostgreSQL, включая изменения абонемента по другим броням владельца. Проверка владельца действует для любой роли.

[Спецификация фичи](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
