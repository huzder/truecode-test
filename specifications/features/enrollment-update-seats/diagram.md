# Изменение числа мест в брони

Блокировка занятия сериализует изменения числа мест и отмены. При повторе того же итогового размера активная бронь проходит проверки состояния и времени, после чего возвращается текущая карточка. Любой отказ после открытия транзакции откатывает её.

```mermaid
flowchart TD
    Request["POST /enrollments/{id}/seats"] --> Auth{"JWT действителен?"}
    Auth -->|Нет| Unauthorized["401"]
    Auth -->|Да| Rate{"Уложились в общий лимит<br/>60 запросов в минуту по UserId из JWT?"}
    Rate -->|Нет| Throttled["429"]
    Rate -->|Да| Valid{"id типа long, корректный JSON<br/>и seats типа int от 1?"}
    Valid -->|Нет| BadRequest["400"]
    Valid -->|Да| Find["Booking · открыть транзакцию PostgreSQL<br/>Найти ClassId брони по id"]
    Find --> Found{"Бронь найдена?"}
    Found -->|Нет| NotFound["404"]
    Found -->|Да| LockClass["Блокировать строку занятия, включая отменённое.<br/>Перечитать бронь и её владельца"]
    LockClass --> Owned{"Бронь существует и принадлежит<br/>пользователю из JWT?"}
    Owned -->|Нет| NotFound
    Owned -->|Да| EnrollmentCancelled{"Бронь отменена?"}
    EnrollmentCancelled -->|Да| CancelledEnrollment["409 enrollment-cancelled"]
    EnrollmentCancelled -->|Нет| Cancelled{"Клуб отменил занятие?"}
    Cancelled -->|Да| ClassCancelled["409 class-cancelled"]
    Cancelled -->|Нет| Started{"Момент запроса UTC достиг startsAt?"}
    Started -->|Да| ClassStarted["409 class-started"]
    Started -->|Нет| Difference{"Как изменилось итоговое число мест?"}
    Difference -->|Не изменилось| Card
    Difference -->|Увеличилось| Available{"Свободных мест хватает на разницу?<br/>Занятость по активным броням"}
    Available -->|Нет| Capacity["409 capacity-exceeded"]
    Available -->|Да| LoadPass["Блокировать абонемент владельца"]
    LoadPass --> Expired{"Дата запроса UTC позже validUntil?"}
    Expired -->|Да| PassExpired["409 pass-expired"]
    Expired -->|Нет| Balance{"Остаток посещений покрывает разницу?"}
    Balance -->|Нет| PassExhausted["409 pass-exhausted"]
    Balance -->|Да| Charge["Установить новый размер брони<br/>и списать разницу посещений"]
    Difference -->|Уменьшилось| LockPasses["Блокировать абонементы владельца<br/>и кандидатов из листа ожидания в порядке PassId"]
    LockPasses --> Refund["Установить новый размер брони и вернуть<br/>разницу, включая просроченный или исчерпанный абонемент"]
    Refund --> Allocation["Booking.Waitlist · решение черновика<br/>Синхронно распределить свободные места по FIFO"]
    Charge --> Save["Сохранить бронь, затронутые абонементы и записи<br/>ожидания, доставки outbox для подписчиков"]
    Allocation --> Save
    Save --> Card["EnrollmentCards · сформировать карточку<br/>с актуальным абонементом внутри транзакции"]
    Card --> Commit["Зафиксировать транзакцию"]
    Commit --> Success["200 · id, status = active, seats, createdAt<br/>class: id, title, startsAt, durationMinutes, isCancelled<br/>class.room: id, name<br/>pass: remainingVisits, validUntil"]
```

При распределении обрабатываются действующие записи по `(CreatedAt, Id)`. Запись с просроченным абонементом, недостатком посещений или запросом больше вместимости остаётся в ожидании, обход продолжается. Если подходящей группе не хватает свободных мест, обход останавливается. Подходящая группа, для которой мест хватает, получает активную бронь целиком со списанием посещений. Запись получает статус `promoted` в той же транзакции.

Моменты времени в ответе передаются в ISO 8601 в UTC, `pass.validUntil` — в формате `YYYY-MM-DD`. Неизвестные поля JSON игнорируются. При отказе `409` код причины передаётся в поле `reason` верхнего уровня `ProblemDetails`.

[Спецификация](./README.md) · [Черновик архитектуры](../../architecture-draft.md)
