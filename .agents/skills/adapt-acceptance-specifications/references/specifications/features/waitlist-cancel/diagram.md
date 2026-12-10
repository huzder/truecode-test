# Выход из листа ожидания

`POST /enrollments/waitlist/{id}/cancel`

## WaitlistCancelRequest

| Поле | Тип | Источник | Ограничения |
| --- | --- | --- | --- |
| `WaitlistEntryId` | `long` | Параметр пути `{id}` | Обязательное целое число в диапазоне `long`. |
| `UserId` | `long` | Серверный контекст запроса | Идентификатор текущего клиента. |

Тело запроса отсутствует.

## WaitlistCancelResponse

| Вариант | HTTP | Данные |
| --- | --- | --- |
| `Success` | `200` | `Id`, `Status`. |
| `Invalid` | `400` | `Errors` типа `IReadOnlyList<RequestValidationError>`. |
| `NotFound` | `404` | Без данных. Запись отсутствует или принадлежит другому клиенту. |
| `Conflict` | `409` | `Reason` типа `string`. По решению черновика `waitlist-already-promoted`, если запись уже переведена в бронь. |

| Поле `Success` | Тип | Поле JSON | Значение |
| --- | --- | --- | --- |
| `Id` | `long` | `id` | Идентификатор отменённой записи в листе ожидания. |
| `Status` | `string` | `status` | `cancelled`. |

`RequestValidationError` содержит `Field` (`string`) с именем поля или части запроса и `Message` (`string`) с описанием ошибки. WebApi преобразует прикладные ошибки в `ProblemDetails`. Для `Conflict` значение `Reason` передаётся в поле `reason` верхнего уровня.

## Validate

```mermaid
flowchart TD
    Input["WebApi · параметр пути id"] --> Parse{"id можно прочитать как long?"}
    Parse -->|Нет| Invalid["WaitlistCancelResponse.Invalid"]
    Parse -->|Да| Bind["Собрать запрос с UserId из серверного контекста"]
    Bind --> Check["IValidator&lt;WaitlistCancelRequest&gt;<br/>Дополнительных ограничений для WaitlistEntryId нет"]
    Check --> Request["WaitlistCancelRequest"]
```

## Основной процесс

Выход выполняется в транзакции `SERIALIZABLE`. При конфликте с переводом в бронь команда повторяет транзакцию на свежем снимке. Если первым зафиксирован выход, распределение пропускает запись. Если первым зафиксирован перевод, выход возвращает `WaitlistCancelResponse.Conflict` с причиной `waitlist-already-promoted`.

```mermaid
flowchart TD
    Request["WaitlistCancelRequest"] --> Lookup["Booking · открыть транзакцию SERIALIZABLE<br/>Прочитать запись по id и UserId текущего клиента"]
    Lookup --> Found{"Найдена запись этого клиента?"}
    Found -->|Нет| NotFound["WaitlistCancelResponse.NotFound"]

    subgraph Aggregate["Агрегат ClassBooking"]
        State{"Статус записи?"} -->|queue-cancelled| AlreadyCancelled["Вернуть исходный результат"]
        State -->|queue-promoted| Rejected["Вернуть waitlist-already-promoted (черновик)"]
        State -->|queued| Cancel["Пометить запись queue-cancelled<br/>Позиции вычисляются среди оставшихся queued"]
    end

    Found -->|Да| State
    AlreadyCancelled --> Replay["Завершить транзакцию без записи"]
    Rejected --> Abort["Booking · завершить транзакцию без записи"]
    Abort --> Conflict["WaitlistCancelResponse.Conflict"]
    Cancel --> Allocate["Перераспределить уже свободные места<br/>среди оставшихся queued"]
    Allocate --> Save["Зафиксировать выход, новые брони и списания"]
    Save --> Success["WaitlistCancelResponse.Success"]
    Replay --> Success
```

Выход меняет только лист ожидания. Повтор возвращает исходный результат и после начала занятия. При отказе открытая транзакция завершается без изменений.

[Спецификация выхода](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
