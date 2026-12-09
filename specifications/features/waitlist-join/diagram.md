# Постановка в лист ожидания

Постановка и перевод из листа ожидания в бронь используют одну блокировку занятия в PostgreSQL. Команда, получившая её второй, проверяет состояние после коммита первой. Черновик сохраняет исходный ответ `201` вместе с первоначальной позицией. Если успешно использованный ключ передан с другим `classId` или `seats`, черновик возвращает `409 idempotency-key-conflict`.

```mermaid
flowchart TD
    Route["POST /enrollments/waitlist"] --> Jwt{"JWT действителен?"}
    Jwt -->|Нет| Unauthorized["401"]
    Jwt -->|Да| Rate{"Лимит клиента исчерпан?<br/>60 запросов в минуту на все восемь маршрутов"}
    Rate -->|Да| RateLimited["429"]
    Rate -->|Нет| Validate{"Корректны JSON, classId типа long, seats типа int от 1<br/>и Idempotency-Key с непробельным символом?"}
    Validate -->|Нет| BadRequest["400"]
    Validate -->|Да| KeyLock["Booking · открыть транзакцию PostgreSQL<br/>Сериализовать по UserId из JWT, операции и ключу"]
    KeyLock --> Existing{"Найден сохранённый ответ для ключа?"}
    Existing -->|Да| SameBody{"Совпадают classId и seats?"}
    SameBody -->|Да| Replay["Завершить транзакцию без записи<br/>201 · исходный ответ и исходная position (черновик)"]
    SameBody -->|Нет| KeyConflict["409 · idempotency-key-conflict<br/>Черновик"]
    Existing -->|Нет| ClassLock["Найти и блокировать занятие с учётом отменённых<br/>Прочитать актуальные брони и ожидающие записи"]
    ClassLock --> Found{"Занятие существует?"}
    Found -->|Нет| NotFound["404"]
    Found -->|Да| Cancelled{"Клуб отменил занятие?"}
    Cancelled -->|Да| ClassCancelled["409 · class-cancelled"]
    Cancelled -->|Нет| Started{"Текущий момент UTC достиг startsAt?"}
    Started -->|Да| ClassStarted["409 · class-started"]
    Started -->|Нет| Waiting{"Есть запись клиента в состоянии waiting?"}
    Waiting -->|Да| AlreadyWaiting["409 · already-waiting"]
    Waiting -->|Нет| EnoughSeats{"Хватает мест на весь запрос?<br/>Занятость считается по активным броням"}
    EnoughSeats -->|Да| SeatsAvailable["409 · seats-available"]
    EnoughSeats -->|Нет| Join["Booking.Waitlist · создать запись waiting<br/>Вычислить position от 1 среди ожидающих по CreatedAt и Id"]
    Join --> Save["Сохранить запись, ответ повтора и outbox для подписчиков<br/>Зафиксировать транзакцию"]
    Save --> Created["201 · id, classId, seats, position, createdAt в UTC"]
```

Постановка меняет только лист ожидания. Любой отказ завершает транзакцию без изменений. Неизвестные поля JSON игнорируются. В ответе `409` код причины передаётся в поле `reason` верхнего уровня `ProblemDetails`.

[Спецификация постановки](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
