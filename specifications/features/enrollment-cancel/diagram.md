# Отмена брони

`POST /enrollments/{id}/cancel`

## EnrollmentCancelRequest

Запрос содержит идентификаторы брони и текущего клиента. `Booking` считывает один UTC-момент из серверных часов в начале обработки для расчёта возврата и проверки начала занятия.

| Поле | Тип | Источник и назначение |
| --- | --- | --- |
| `EnrollmentId` | `long` | Обязательный `{id}` из пути. Идентификатор отменяемой брони. |
| `UserId` | `long` | Серверный контекст текущего клиента. Используется при поиске брони владельца. |

## EnrollmentCancelResponse

| Вариант | Поля | HTTP |
| --- | --- | --- |
| `Success` | `Id`, `Status`, `RefundedVisits`. Повтор возвращает исходный сохранённый результат. | `200` |
| `Invalid` | `Errors` типа `IReadOnlyList<RequestValidationError>`. Для ошибки пути `Field` равно `id`, `Message` описывает ошибку разбора. | `400 ProblemDetails` |
| `NotFound` | Вариант без полей. Бронь отсутствует или принадлежит другому клиенту. | `404 ProblemDetails` |
| `Conflict` | `Reason` типа `string`. Значение `class-started`, если клуб проводит занятие, время начала наступило, а бронь ещё активна. | `409 ProblemDetails`, `reason` на верхнем уровне |

Поля `Success` образуют тело HTTP-ответа.

| Поле ответа | JSON | Тип | Значение |
| --- | --- | --- | --- |
| `Id` | `id` | `long` | Идентификатор отменённой брони. |
| `Status` | `status` | `string` | `cancelled`. |
| `RefundedVisits` | `refundedVisits` | `int` | Число посещений, возвращённых за эту отмену. |

## Validate

Единственное правило для входного `id` — разбор как `long`. После привязки пути `IValidator<EnrollmentCancelRequest>` принимает типизированное значение. Существование и принадлежность брони проверяет `Booking` в основном процессе.

```mermaid
flowchart TD
    Input["Параметр пути id и серверный контекст клиента"] --> Bind{"WebApi · id удалось разобрать как long?"}
    Bind -->|нет| Error["Сформировать ошибку поля id"]
    Error --> Invalid["EnrollmentCancelResponse.Invalid"]
    Bind -->|да| Validate["IValidator&lt;EnrollmentCancelRequest&gt;<br/>Принять типизированный идентификатор"]
    Validate --> Request["EnrollmentCancelRequest"]
```

## Основной процесс

Возврат посещений и выдача мест ожидающим завершаются до ответа API. Правила обхода очереди в диаграмме взяты из архитектурного черновика.

```mermaid
flowchart TD
    Request["EnrollmentCancelRequest"] --> Locate["Booking · определить ClassId брони по id и UserId"]
    Locate -->|нет своей брони| NotFound["EnrollmentCancelResponse.NotFound"]
    Locate -->|своя бронь найдена| Lock

    subgraph Tx["Booking · одна транзакция PostgreSQL"]
        Lock["Заблокировать строку занятия<br/>Перечитать бронь с проверкой владельца и включить отменённые занятия"] --> Owner{"Своя бронь найдена?"}
        subgraph CancelPolicy["ClassBooking · решение об отмене"]
            Replay{"Бронь уже отменена?"} -->|да| Saved["Вернуть сохранённый refundedVisits"]
            Replay -->|нет| Club{"Клуб отменил занятие?"}
            Club -->|да| Full["refund = seats в любое время<br/>Выдачу мест ожидающим отключить"]
            Club -->|нет| Started{"Момент запроса UTC<br/>достиг startsAt?"}
            Started -->|да| Denied["Отказ · class-started"]
            Started -->|нет| Refund["refund = seats, если до startsAt два часа или больше<br/>Иначе refund = 0"]
        end

        Owner -->|да| Replay
        Saved --> ReplayComplete["Завершить транзакцию без повторных изменений"]
        Denied --> Rollback["Завершить транзакцию без изменений"]
        Full --> PassLocks
        Refund --> PassLocks
        PassLocks["Определить абонементы владельца и кандидатов<br/>Заблокировать затронутые строки по возрастанию PassId"] --> Cancel["ClassBooking · отменить Enrollment с сохранением seats<br/>Освободить места и записать refundedVisits = refund"]
        Cancel --> Credit["Pass · вернуть refund посещений при refund > 0<br/>Возврат допустим и на просроченный абонемент"]
        Credit --> Allocate{"Занятие проводится?"}
        Allocate -->|нет| Commit
        Allocate -->|да| Queue

        subgraph Promotion["Booking.Waitlist · распределение мест"]
            Queue["Рассчитать все свободные места после отмены<br/>Читать только waiting по CreatedAt и Id"] --> Candidate{"Есть следующая запись<br/>и свободные места?"}
            Candidate -->|да| Eligible{"Запрос укладывается во всю вместимость?"}
            Eligible -->|да| CanDebit{"Pass · действует абонемент на дату запроса UTC<br/>и посещений хватает?"}
            Eligible -->|нет| Skip["Оставить запись waiting и перейти к следующей"]
            CanDebit -->|нет| Skip
            Skip --> Candidate
            CanDebit -->|да| Fits{"Весь запрос помещается<br/>в оставшиеся свободные места?"}
            Fits -->|да| Promote["Создать активную бронь на все запрошенные места<br/>Списать столько же посещений<br/>Связать запись с бронью и отметить promoted"]
            Promote --> Advance["Вычесть занятые места и перейти к следующей записи"]
            Advance --> Candidate
        end

        Candidate -->|нет| Commit
        Fits -->|нет, сохранить приоритет записи| Commit
        Commit["Сохранить бронь, возврат и результаты распределения<br/>Записать outbox при наличии подписчиков и выполнить COMMIT"]
    end

    Owner -->|нет| NotFound
    Rollback --> Conflict["EnrollmentCancelResponse.Conflict"]
    ReplayComplete --> Success["EnrollmentCancelResponse.Success"]
    Commit --> Success
```

`refundedVisits` показывает возврат именно за отменённую бронь. Если её владелец одновременно получил места из листа ожидания, списание за новую бронь отражается в балансе отдельно. Блокировка занятия защищает и параллельные повторы отмены. Любой отказ завершает транзакцию без изменений.

[Спецификация](README.md) · [Архитектурный черновик](../../architecture-draft.md)
