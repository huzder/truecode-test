# Создание брони

`POST /enrollments`

## EnrollmentCreateRequest

| Поле | Тип | Источник | Ограничение |
| --- | --- | --- | --- |
| `UserId` | `long` | Серверный контекст запроса | Идентификатор текущего пользователя. |
| `ClassId` | `long` | JSON `classId` | Обязательное поле. |
| `Seats` | `int` | JSON `seats` | Обязательное поле, не меньше 1. |
| `IdempotencyKey` | `string` | Заголовок `Idempotency-Key` | Обязателен хотя бы один непробельный символ. Контракт не ограничивает длину. |

Обработчик берёт единый момент запроса в UTC из серверного контекста для проверки занятия и срока абонемента.

## EnrollmentCreateResponse

| Вариант | HTTP | Данные |
| --- | --- | --- |
| `EnrollmentCreateResponse.Success` | `201` | `Id`, `ClassId`, `Seats`, `Status`, `CreatedAt`. При повторе возвращаются исходные значения. |
| `EnrollmentCreateResponse.Invalid` | `400` | `Errors: IReadOnlyList<RequestValidationError>` содержит ошибки разбора или проверки запроса. |
| `EnrollmentCreateResponse.NotFound` | `404` | Без дополнительных данных. Занятие отсутствует. |
| `EnrollmentCreateResponse.Conflict` | `409` | `Reason: string` передаётся как поле `reason` верхнего уровня `ProblemDetails`. |

`RequestValidationError` содержит `Field: string` с указанием тела запроса, поля JSON, заголовка или параметра пути и `Message: string` с описанием ошибки.

| Поле `Success` | Тип | Поле JSON | Значение |
| --- | --- | --- | --- |
| `Id` | `long` | `id` | Идентификатор новой брони. |
| `ClassId` | `long` | `classId` | Идентификатор занятия. |
| `Seats` | `int` | `seats` | Число забронированных мест. За каждое место списано одно посещение. |
| `Status` | `string` | `status` | `active`. |
| `CreatedAt` | `DateTime` | `createdAt` | Момент создания в ISO 8601 в UTC. |

| `Conflict.Reason` | Условие |
| --- | --- |
| `class-cancelled` | Занятие отменено клубом. |
| `class-started` | Момент запроса достиг начала занятия. |
| `capacity-exceeded` | Свободных мест меньше запрошенного числа. |
| `pass-expired` | Дата запроса в UTC позже последнего дня действия абонемента. |
| `pass-exhausted` | Остаток посещений меньше запрошенного числа мест. |
| `idempotency-key-conflict` | По решению черновика ключ уже закреплён за успешным запросом с другим `ClassId` или `Seats`. |

## Validate

WebApi игнорирует неизвестные поля JSON. `IValidator<EnrollmentCreateRequest>` проверяет ограничения входных данных до вызова обработчика.

```mermaid
flowchart TD
    Http["HTTP-запрос"] --> Parse["WebApi · разобрать обязательное тело как объект JSON<br/>Прочитать classId как long, seats как int и заголовок Idempotency-Key"]
    Parse --> Parsed{"Разбор успешен?"}
    Parsed -->|Нет| Invalid["EnrollmentCreateResponse.Invalid"]
    Parsed -->|Да| Input["Собрать входные данные с UserId из серверного контекста"]
    Input --> Validate["IValidator&lt;EnrollmentCreateRequest&gt;<br/>Проверить Seats от 1 и обязательный IdempotencyKey<br/>с хотя бы одним непробельным символом"]
    Validate --> Valid{"Ограничения выполнены?"}
    Valid -->|Нет| Invalid
    Valid -->|Да| Ready["EnrollmentCreateRequest"]
```

## Основной процесс

Блокировка ключа сериализует повторы. Блокировка занятия защищает последнее место, блокировка абонемента защищает последнее посещение даже при записи на разные занятия. Любой отказ после открытия транзакции откатывает её.

```mermaid
flowchart TD
    Request["EnrollmentCreateRequest"] --> Claim["Booking · открыть транзакцию PostgreSQL<br/>Сериализовать по текущему UserId, операции и полному ключу"]
    Claim --> Replay{"У этого ключа есть сохранённый ответ?"}
    Replay -->|Да| SameBody{"Совпадают classId и seats?"}
    SameBody -->|Да| Original["Завершить транзакцию без изменений<br/>и вернуть сохранённый снимок успешного ответа"]
    SameBody -->|Нет| KeyConflict["Booking · вернуть idempotency-key-conflict<br/>Решение черновика"]
    Replay -->|Нет| LoadClass["Блокировать строку занятия по classId,<br/>включая отменённые клубом занятия"]
    LoadClass --> Found{"Занятие найдено?"}
    Found -->|Нет| NotFound["EnrollmentCreateResponse.NotFound"]
    Found -->|Да| ClassRules

    subgraph ClassAggregate["Агрегат ClassBooking"]
        ClassRules["Проверки по порядку<br/>Клуб отменил занятие → class-cancelled<br/>Момент запроса UTC достиг startsAt → class-started<br/>Свободных мест меньше seats → capacity-exceeded<br/>Занятость считается по активным броням"]
        ClassRules --> ClassDecision{"Есть причина отказа?"}
    end

    ClassDecision -->|Первая причина| Abort
    ClassDecision -->|Нет| LoadPass["Блокировать абонемент владельца"]
    LoadPass --> PassRules

    subgraph PassAggregate["Агрегат Pass"]
        PassRules["Проверки по порядку<br/>Дата запроса UTC позже validUntil → pass-expired<br/>Остаток меньше seats → pass-exhausted"]
        PassRules --> PassDecision{"Есть причина отказа?"}
    end

    PassDecision -->|Первая причина| Abort
    KeyConflict --> Abort["Booking · завершить транзакцию без записи"]
    Abort --> Conflict["EnrollmentCreateResponse.Conflict"]
    PassDecision -->|Нет| Save["ClassBooking создаёт отдельную активную бронь<br/>Pass списывает seats посещений<br/>Сохранить снимок успешного ответа и доставки outbox для подписчиков"]
    Save --> Commit["Зафиксировать транзакцию"]
    Commit --> Success["EnrollmentCreateResponse.Success"]
    Original --> Success
```

[Спецификация](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
