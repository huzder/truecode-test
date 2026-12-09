# Расписание занятий

Диаграмма показывает чтение одной страницы и вычисление курсора для следующей.

```mermaid
flowchart TD
    Request["GET /schedule<br/>from, to · необязательные roomId, limit, continuationToken"] --> Jwt{"JWT действителен?"}
    Jwt -->|нет| Unauthorized["401"]
    Jwt -->|да| Limit{"В пределах общего лимита?<br/>60 запросов в минуту по UserId из JWT"}
    Limit -->|нет| RateLimited["429"]
    Limit -->|да| Validate{"from и to заданы в ISO 8601?<br/>Если заданы roomId и limit, они имеют типы long и int?<br/>limit в пределах 1–100?"}
    Validate -->|нет| BadRequest["400"]
    Validate -->|да| Normalize["Значения без смещения считать UTC<br/>Обе границы привести к UTC · limit по умолчанию 20"]
    Normalize --> Range{"to строго позже from?"}
    Range -->|нет| BadRequest
    Range -->|да| Token{"Есть continuationToken?"}
    Token -->|да| Decode{"Курсор разбирается и относится<br/>к тому же периоду UTC и залу?"}
    Decode -->|нет| BadRequest
    Decode -->|да| Cursor["Извлечь позицию последнего занятия<br/>из курсора StartsAt, ClassId"]
    Token -->|нет| Read
    Cursor --> Read

    subgraph Query["Schedule · зафиксированные данные PostgreSQL"]
        Read["Взять неотменённые занятия с залами<br/>по времени начала в интервале [from, to)<br/>Если указан roomId, ограничить выборку этим залом"] --> Page["После позиции курсора, если он передан<br/>Сортировать по StartsAt, затем ClassId<br/>Выбрать до limit + 1 занятий"]
        Page --> Found{"Страница содержит занятия?"}
        Found -->|да| Seats["Для первых limit занятий суммировать места активных броней<br/>freeSeats = max(0, capacity − сумма активных мест)<br/>mySeats = сумма активных мест пользователя из JWT"]
    end

    Found -->|нет, в том числе неизвестный зал| Empty["200 · items = [], continuationToken = null"]
    Seats --> More{"Получена строка сверх limit?"}
    More -->|да| Next["Создать непрозрачный continuationToken<br/>по последнему возвращаемому занятию и фильтрам"]
    More -->|нет| Last["continuationToken = null"]
    Next --> Ok["200 · continuationToken и items<br/>classId, title, startsAt в UTC, durationMinutes<br/>room.id, room.name, capacity, freeSeats, mySeats"]
    Last --> Ok
```

Пара `(StartsAt, ClassId)` задаёт порядок и для занятий с одинаковым временем начала. При неизменной выборке последовательный обход страниц возвращает каждое занятие один раз.

[Спецификация](README.md) · [Архитектурный черновик](../../architecture-draft.md)
