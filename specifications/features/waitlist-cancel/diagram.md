# Выход из листа ожидания

Выход и перевод в бронь используют одну блокировку занятия в PostgreSQL. Если первым зафиксирован выход, распределение пропускает запись. Если первым зафиксирован перевод, черновик возвращает `409 waitlist-already-promoted` и сохраняет созданную бронь.

```mermaid
flowchart TD
    Route["POST /enrollments/waitlist/{id}/cancel<br/>Тело запроса отсутствует"] --> Jwt{"JWT действителен?"}
    Jwt -->|Нет| Unauthorized["401"]
    Jwt -->|Да| Rate{"Лимит клиента исчерпан?<br/>60 запросов в минуту на все восемь маршрутов"}
    Rate -->|Да| RateLimited["429"]
    Rate -->|Нет| Validate{"Параметр id имеет тип long?"}
    Validate -->|Нет| BadRequest["400"]
    Validate -->|Да| Lookup["Найти ClassId записи по id и клиенту из JWT"]
    Lookup --> Found{"Найдена запись этого клиента?"}
    Found -->|Нет| NotFound["404 · чужая или отсутствующая запись"]
    Found -->|Да| ClassLock["Booking · открыть транзакцию PostgreSQL<br/>Блокировать занятие, включая отменённое клубом<br/>Перечитать запись и проверить владельца"]
    ClassLock --> Owned{"Запись по-прежнему принадлежит клиенту?"}
    Owned -->|Нет| NotFound
    Owned -->|Да| State{"Статус записи?"}
    State -->|cancelled| Replay["Завершить транзакцию без записи<br/>200 · исходные id и status = cancelled"]
    State -->|promoted| Conflict["409 · waitlist-already-promoted<br/>Черновик"]
    State -->|waiting| Cancel["Booking.Waitlist · пометить запись cancelled<br/>Позиции вычисляются среди оставшихся waiting"]
    Cancel --> Save["Сохранить запись и outbox для подписчиков<br/>Зафиксировать транзакцию"]
    Save --> Cancelled["200 · id, status = cancelled"]
```

Выход меняет только лист ожидания. Повтор возвращает исходный ответ и после начала занятия. Любой отказ завершает транзакцию без изменений. В ответе `409` код причины передаётся в поле `reason` верхнего уровня `ProblemDetails`.

[Спецификация выхода](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
