# Создание брони

Блокировка ключа сериализует повторы. Блокировка занятия защищает последнее место, блокировка абонемента защищает последнее посещение даже при записи на разные занятия. Любой отказ после открытия транзакции откатывает её.

```mermaid
flowchart TD
    Request["POST /enrollments"] --> Auth{"JWT действителен?"}
    Auth -->|Нет| Unauthorized["401"]
    Auth -->|Да| Rate{"Уложились в общий лимит<br/>60 запросов в минуту по UserId из JWT?"}
    Rate -->|Нет| Throttled["429"]
    Rate -->|Да| Valid{"Корректный JSON, classId типа long, seats типа int от 1<br/>и Idempotency-Key содержит непробельный символ?"}
    Valid -->|Нет| BadRequest["400"]
    Valid -->|Да| Claim["Booking · открыть транзакцию PostgreSQL<br/>Сериализовать по UserId, операции и полному ключу"]
    Claim --> Replay{"У этого ключа есть сохранённый ответ?"}
    Replay -->|Да| SameBody{"Совпадают classId и seats?"}
    SameBody -->|Да| Original["Завершить транзакцию без изменений<br/>и вернуть исходные 201 и тело"]
    SameBody -->|Нет| KeyConflict["409 idempotency-key-conflict<br/>Решение черновика"]
    Replay -->|Нет| LoadClass["Блокировать строку занятия по classId,<br/>включая отменённые клубом занятия"]
    LoadClass --> Found{"Занятие найдено?"}
    Found -->|Нет| NotFound["404"]
    Found -->|Да| Cancelled{"Клуб отменил занятие?"}
    Cancelled -->|Да| ClassCancelled["409 class-cancelled"]
    Cancelled -->|Нет| Started{"Момент запроса UTC достиг startsAt?"}
    Started -->|Да| ClassStarted["409 class-started"]
    Started -->|Нет| Available{"Свободных мест хватает на seats?<br/>Занятость по активным броням"}
    Available -->|Нет| Capacity["409 capacity-exceeded"]
    Available -->|Да| LoadPass["Блокировать абонемент владельца"]
    LoadPass --> Expired{"Дата запроса UTC позже validUntil?"}
    Expired -->|Да| PassExpired["409 pass-expired"]
    Expired -->|Нет| Balance{"Остаток посещений покрывает seats?"}
    Balance -->|Нет| PassExhausted["409 pass-exhausted"]
    Balance -->|Да| Save["Booking создаёт отдельную активную бронь<br/>Passes списывает seats посещений<br/>Сохранить снимок 201 и доставки outbox для подписчиков"]
    Save --> Commit["Зафиксировать транзакцию"]
    Commit --> Created["201 · id, classId, seats, status=active, createdAt в UTC"]
```

Неизвестные поля JSON игнорируются. При отказе `409` код причины передаётся в поле `reason` верхнего уровня `ProblemDetails`.

[Спецификация](./README.md) · [Черновик архитектуры](../../architecture-draft.md)
