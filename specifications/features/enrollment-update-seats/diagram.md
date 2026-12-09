# Изменение числа мест в брони

`POST /enrollments/{id}/seats`

## EnrollmentUpdateSeatsRequest

| Поле | Тип | Источник | Ограничение |
| --- | --- | --- | --- |
| `UserId` | `long` | Серверный контекст запроса | Идентификатор текущего пользователя. |
| `EnrollmentId` | `long` | Параметр пути `{id}` | Обязательный идентификатор брони. |
| `Seats` | `int` | JSON `seats` | Обязательное итоговое число мест, не меньше 1. |

Обработчик берёт единый момент запроса в UTC из серверного контекста для проверки занятия и срока абонемента.

## EnrollmentUpdateSeatsResponse

| Вариант | HTTP | Внутренние данные и отображение в HTTP |
| --- | --- | --- |
| `EnrollmentUpdateSeatsResponse.Success` | `200` | `Card: EnrollmentCard`. Поля карточки передаются в корне тела JSON по таблице ниже. |
| `EnrollmentUpdateSeatsResponse.Invalid` | `400` | `Errors: IReadOnlyList<RequestValidationError>` содержит ошибки разбора или проверки запроса. |
| `EnrollmentUpdateSeatsResponse.NotFound` | `404` | Без дополнительных данных. Бронь отсутствует или принадлежит другому клиенту. |
| `EnrollmentUpdateSeatsResponse.Conflict` | `409` | `Reason: string` передаётся как поле `reason` верхнего уровня `ProblemDetails`. |

`RequestValidationError` содержит `Field: string` с указанием тела запроса, поля JSON, заголовка или параметра пути и `Message: string` с описанием ошибки.

| Поле `Card` в варианте `Success` | Тип | Поле JSON | Значение |
| --- | --- | --- | --- |
| `Id` | `long` | `id` | Идентификатор изменённой брони. |
| `Status` | `string` | `status` | `active`. |
| `Seats` | `int` | `seats` | Итоговое число мест. |
| `CreatedAt` | `DateTime` | `createdAt` | Исходный момент создания в ISO 8601 в UTC. |
| `Class` | `EnrollmentClassDetails` | `class` | Данные занятия. |
| `Class.Id` | `long` | `class.id` | Идентификатор занятия. |
| `Class.Title` | `string` | `class.title` | Название занятия. |
| `Class.StartsAt` | `DateTime` | `class.startsAt` | Момент начала в ISO 8601 в UTC. |
| `Class.DurationMinutes` | `int` | `class.durationMinutes` | Длительность в минутах. |
| `Class.IsCancelled` | `bool` | `class.isCancelled` | Признак отмены занятия клубом. |
| `Class.Room` | `RoomInfo` | `class.room` | Зал занятия. |
| `Class.Room.Id` | `long` | `class.room.id` | Идентификатор зала. |
| `Class.Room.Name` | `string` | `class.room.name` | Название зала. |
| `Pass` | `EnrollmentPassDetails` | `pass` | Текущий абонемент владельца. |
| `Pass.RemainingVisits` | `int` | `pass.remainingVisits` | Остаток посещений после завершения операции. |
| `Pass.ValidUntil` | `DateOnly` | `pass.validUntil` | Последний день действия в формате `YYYY-MM-DD`. |

| `Conflict.Reason` | Условие |
| --- | --- |
| `enrollment-cancelled` | Бронь уже отменена. |
| `class-cancelled` | Занятие отменено клубом. |
| `class-started` | Момент запроса достиг начала занятия. |
| `capacity-exceeded` | Свободных мест меньше запрошенного увеличения. |
| `pass-expired` | При увеличении дата запроса в UTC позже последнего дня действия абонемента. |
| `pass-exhausted` | При увеличении остаток посещений меньше разницы числа мест. |

## Validate

WebApi игнорирует неизвестные поля JSON. `IValidator<EnrollmentUpdateSeatsRequest>` проверяет ограничения входных данных до вызова обработчика.

```mermaid
flowchart TD
    Http["HTTP-запрос"] --> Parse["WebApi · разобрать id пути как long и тело как JSON<br/>Проверить наличие seats типа int"]
    Parse --> Parsed{"Разбор успешен?"}
    Parsed -->|Нет| Invalid["EnrollmentUpdateSeatsResponse.Invalid"]
    Parsed -->|Да| Input["Собрать входные данные с UserId из серверного контекста"]
    Input --> Validate["IValidator&lt;EnrollmentUpdateSeatsRequest&gt;<br/>Проверить seats не меньше 1"]
    Validate --> Valid{"Ограничения выполнены?"}
    Valid -->|Нет| Invalid
    Valid -->|Да| Ready["EnrollmentUpdateSeatsRequest"]
```

## Основной процесс

Блокировка занятия сериализует изменения числа мест и отмены. При повторе того же итогового размера активная бронь проходит проверки состояния и времени, после чего возвращается текущая карточка. Любой отказ после открытия транзакции откатывает её.

```mermaid
flowchart TD
    Request["EnrollmentUpdateSeatsRequest"] --> Find["Booking · открыть транзакцию PostgreSQL<br/>Найти ClassId брони по id"]
    Find --> Found{"Бронь найдена?"}
    Found -->|Нет| NotFound["EnrollmentUpdateSeatsResponse.NotFound"]
    Found -->|Да| LockClass["Блокировать строку занятия, включая отменённое.<br/>Перечитать бронь и её владельца"]
    LockClass --> Owned{"Бронь существует и принадлежит<br/>текущему пользователю?"}
    Owned -->|Нет| NotFound
    Owned -->|Да| ResizeRules

    subgraph ClassAggregate["Агрегат ClassBooking"]
        ResizeRules["Рассчитать разницу и проверить по порядку<br/>Бронь отменена → enrollment-cancelled<br/>Клуб отменил занятие → class-cancelled<br/>Момент запроса UTC достиг startsAt → class-started<br/>При увеличении мест не хватает на разницу → capacity-exceeded<br/>Занятость считается по активным броням"]
        ResizeRules --> ClassDecision{"Есть причина отказа?"}
    end

    ClassDecision -->|Первая причина| Abort
    ClassDecision -->|Нет| Difference{"Как изменилось итоговое число мест?"}
    Difference -->|Не изменилось| Card
    Difference -->|Увеличилось| LoadPass["Блокировать абонемент владельца"]
    LoadPass --> PassRules

    subgraph PassAggregate["Агрегат Pass"]
        PassRules["Проверки списания по порядку<br/>Дата запроса UTC позже validUntil → pass-expired<br/>Остаток меньше разницы → pass-exhausted"]
        PassRules --> PassDecision{"Есть причина отказа?"}
    end

    PassDecision -->|Первая причина| Abort["Booking · завершить транзакцию без записи"]
    Abort --> Conflict["EnrollmentUpdateSeatsResponse.Conflict"]
    PassDecision -->|Нет| Charge["Установить новый размер брони<br/>и списать разницу посещений"]
    Difference -->|Уменьшилось| LockPasses["Блокировать абонементы владельца<br/>и кандидатов из листа ожидания в порядке PassId"]
    LockPasses --> Refund["Установить новый размер брони и вернуть<br/>разницу, включая просроченный или исчерпанный абонемент"]
    Refund --> Allocation["Booking.Waitlist · решение черновика<br/>Синхронно распределить свободные места по FIFO"]
    Charge --> Save["Сохранить бронь, затронутые абонементы и записи<br/>ожидания, доставки outbox для подписчиков"]
    Allocation --> Save
    Save --> Card["EnrollmentCards · сформировать карточку<br/>с актуальным абонементом внутри транзакции"]
    Card --> Commit["Зафиксировать транзакцию"]
    Commit --> Success["EnrollmentUpdateSeatsResponse.Success"]
```

При распределении обрабатываются действующие записи по `(CreatedAt, Id)`. Запись с просроченным абонементом, недостатком посещений или запросом больше вместимости остаётся в ожидании, обход продолжается. Если подходящей группе не хватает свободных мест, обход останавливается. Подходящая группа, для которой мест хватает, получает активную бронь целиком со списанием посещений. Запись получает статус `promoted` в той же транзакции.

[Спецификация](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
