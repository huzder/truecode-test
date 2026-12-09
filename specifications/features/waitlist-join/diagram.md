# Постановка в лист ожидания

`POST /enrollments/waitlist`

## WaitlistJoinRequest

| Поле | Тип | Источник | Ограничения |
| --- | --- | --- | --- |
| `ClassId` | `long` | JSON `classId` | Обязательное целое число в диапазоне `long`. |
| `Seats` | `int` | JSON `seats` | Обязательное целое число в диапазоне `int`, от 1. |
| `IdempotencyKey` | `string` | Заголовок `Idempotency-Key` | Обязателен. Содержит хотя бы один непробельный символ. |
| `UserId` | `long` | Серверный контекст запроса | Идентификатор текущего клиента. |

WebApi игнорирует неизвестные поля JSON. Обработчик получает текущий момент UTC из часов приложения.

## WaitlistJoinResponse

| Вариант | HTTP | Данные |
| --- | --- | --- |
| `Success` | `201` | `Id`, `ClassId`, `Seats`, `Position`, `CreatedAt`. |
| `Invalid` | `400` | `Errors` типа `IReadOnlyList<RequestValidationError>`. |
| `NotFound` | `404` | Без данных. Занятие не найдено. |
| `Conflict` | `409` | `Reason` типа `string` со значением из таблицы причин. |

| Поле `Success` | Тип | Поле JSON | Значение |
| --- | --- | --- | --- |
| `Id` | `long` | `id` | Идентификатор записи в листе ожидания. |
| `ClassId` | `long` | `classId` | Идентификатор занятия. |
| `Seats` | `int` | `seats` | Запрошенное число мест. |
| `Position` | `int` | `position` | Позиция среди ожидающих от 1. При повторе возвращается позиция, сохранённая при постановке. |
| `CreatedAt` | `DateTime` | `createdAt` | Время постановки в UTC, передаётся в ISO 8601. |

`RequestValidationError` содержит `Field` (`string`) с именем поля или части запроса и `Message` (`string`) с описанием ошибки. WebApi преобразует прикладные ошибки в `ProblemDetails`. Для `Conflict` значение `Reason` передаётся в поле `reason` верхнего уровня.

| `Conflict.Reason` | Условие |
| --- | --- |
| `class-cancelled` | Занятие отменено клубом. |
| `class-started` | Момент запроса достиг начала занятия. |
| `already-waiting` | У клиента уже есть действующая запись ожидания на это занятие. |
| `seats-available` | Свободных мест хватает на весь запрос. |
| `idempotency-key-conflict` | По решению черновика ключ уже закреплён за успешным запросом с другим `ClassId` или `Seats`. |

## Validate

```mermaid
flowchart TD
    Input["WebApi · тело JSON и заголовок Idempotency-Key"] --> Parse{"Переданы заголовок и тело в виде объекта JSON?<br/>classId и seats присутствуют и читаются как long и int?"}
    Parse -->|Нет| Invalid["WaitlistJoinResponse.Invalid"]
    Parse -->|Да| Bind["Собрать запрос с UserId из серверного контекста"]
    Bind --> Check{"IValidator&lt;WaitlistJoinRequest&gt;<br/>Seats от 1, в ключе есть непробельный символ?"}
    Check -->|Нет| Invalid
    Check -->|Да| Request["WaitlistJoinRequest"]
```

## Основной процесс

Постановка и перевод из листа ожидания в бронь используют одну блокировку занятия в PostgreSQL. Команда, получившая её второй, проверяет состояние после коммита первой. По решению черновика повтор с тем же ключом и телом возвращает исходный `WaitlistJoinResponse.Success`. Повтор с другим `ClassId` или `Seats` возвращает `WaitlistJoinResponse.Conflict` с причиной `idempotency-key-conflict`.

```mermaid
flowchart TD
    Request["WaitlistJoinRequest"] --> KeyLock["Booking · открыть транзакцию PostgreSQL<br/>Сериализовать по UserId текущего клиента, операции и ключу"]
    KeyLock --> Existing{"Найден сохранённый ответ для ключа?"}
    Existing -->|Да| SameBody{"Совпадают classId и seats?"}
    SameBody -->|Да| Replay["Прочитать сохранённый результат с исходной позицией<br/>Завершить транзакцию без записи"]
    SameBody -->|Нет| KeyConflict["Booking · вернуть idempotency-key-conflict (черновик)"]
    Existing -->|Нет| ClassLock["Найти и блокировать занятие с учётом отменённых<br/>Прочитать актуальные брони и ожидающие записи"]
    ClassLock --> Found{"Занятие существует?"}
    Found -->|Нет| NotFound["WaitlistJoinResponse.NotFound"]

    subgraph Aggregate["Агрегат ClassBooking"]
        Cancelled{"Клуб отменил занятие?"} -->|Да · class-cancelled| Rejected["Вернуть причину отказа"]
        Cancelled -->|Нет| Started{"Текущий момент UTC достиг startsAt?"}
        Started -->|Да · class-started| Rejected
        Started -->|Нет| Waiting{"Есть запись клиента в состоянии waiting?"}
        Waiting -->|Да · already-waiting| Rejected
        Waiting -->|Нет| EnoughSeats{"Хватает мест на весь запрос?<br/>Занятость считается по активным броням"}
        EnoughSeats -->|Да · seats-available| Rejected
        EnoughSeats -->|Нет| Join["Создать запись waiting<br/>Вычислить position от 1 среди ожидающих по CreatedAt и Id"]
    end

    Found -->|Да| Cancelled
    Rejected --> Abort["Booking · завершить транзакцию без записи"]
    KeyConflict --> Abort
    Abort --> Conflict["WaitlistJoinResponse.Conflict"]
    Join --> Save["Сохранить запись, ответ повтора и outbox для подписчиков<br/>Зафиксировать транзакцию"]
    Save --> Success["WaitlistJoinResponse.Success"]
    Replay --> Success
```

Постановка меняет только лист ожидания. Любой отказ завершает транзакцию без изменений.

[Спецификация постановки](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
