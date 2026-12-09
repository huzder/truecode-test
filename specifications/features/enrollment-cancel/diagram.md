# Отмена брони

Возврат посещений и выдача мест ожидающим завершаются до ответа API. Правила обхода очереди в диаграмме взяты из архитектурного черновика.

```mermaid
flowchart TD
    Request["POST /enrollments/{id}/cancel<br/>Тело запроса отсутствует"] --> Jwt{"JWT действителен?"}
    Jwt -->|нет| Unauthorized["401"]
    Jwt -->|да| Limit{"В пределах общего лимита?<br/>60 запросов в минуту по UserId из JWT"}
    Limit -->|нет| RateLimited["429"]
    Limit -->|да| Id{"id — целое число типа long?"}
    Id -->|нет| BadRequest["400"]
    Id -->|да| Locate["Booking · определить ClassId брони по id и UserId"]
    Locate -->|нет своей брони| NotFound["404"]
    Locate -->|своя бронь найдена| Lock

    subgraph Tx["Booking · одна транзакция PostgreSQL"]
        Lock["Заблокировать строку занятия<br/>Перечитать бронь с проверкой владельца и включить отменённые занятия"] --> Owner{"Своя бронь найдена?"}
        Owner -->|да| Replay{"Бронь уже отменена?"}
        Replay -->|да| Saved["Взять сохранённый refundedVisits<br/>Завершить транзакцию без повторных изменений"]
        Replay -->|нет| Club{"Клуб отменил занятие?"}
        Club -->|да| Full["refund = seats в любое время<br/>Выдачу мест ожидающим отключить"]
        Club -->|нет| Started{"Текущий момент UTC<br/>достиг startsAt?"}
        Started -->|нет| Refund["refund = seats, если до startsAt два часа или больше<br/>Иначе refund = 0"]
        Full --> PassLocks
        Refund --> PassLocks
        PassLocks["Определить абонементы владельца и кандидатов<br/>Заблокировать затронутые строки по возрастанию PassId"] --> Cancel["Enrollment · статус cancelled, seats сохраняется<br/>Освободить все места и записать refundedVisits = refund"]
        Cancel --> Credit["Passes · вернуть refund посещений при refund > 0<br/>Возврат допустим и на просроченный абонемент"]
        Credit --> Allocate{"Занятие проводится?"}
        Allocate -->|нет| Commit
        Allocate -->|да| Queue

        subgraph Promotion["Booking.Waitlist · распределение мест"]
            Queue["Рассчитать все свободные места после отмены<br/>Читать только waiting по CreatedAt и Id"] --> Candidate{"Есть следующая запись<br/>и свободные места?"}
            Candidate -->|да| Eligible{"Запрос укладывается во всю вместимость,<br/>абонемент действует на дату запроса UTC<br/>и посещений хватает?"}
            Eligible -->|нет, оставить waiting и перейти дальше| Candidate
            Eligible -->|да| Fits{"Весь запрос помещается<br/>в оставшиеся свободные места?"}
            Fits -->|да| Promote["Создать активную бронь на все запрошенные места<br/>Списать столько же посещений<br/>Связать запись с бронью и отметить promoted"]
            Promote --> Advance["Вычесть занятые места и перейти к следующей записи"]
            Advance --> Candidate
        end

        Candidate -->|нет| Commit
        Fits -->|нет, сохранить приоритет записи| Commit
        Commit["Сохранить бронь, возврат и результаты распределения<br/>Записать outbox при наличии подписчиков и выполнить COMMIT"]
    end

    Owner -->|нет| NotFound
    Started -->|да| Conflict["409 ProblemDetails<br/>reason = class-started"]
    Saved --> Ok["200 · id, status = cancelled, refundedVisits"]
    Commit --> Ok
```

`refundedVisits` показывает возврат именно за отменённую бронь. Если её владелец одновременно получил места из листа ожидания, списание за новую бронь отражается в балансе отдельно. Блокировка занятия защищает и параллельные повторы отмены. Любой отказ завершает транзакцию без изменений.

[Спецификация](README.md) · [Архитектурный черновик](../../architecture-draft.md)
