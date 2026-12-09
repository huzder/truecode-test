# Карточка брони

```mermaid
flowchart TD
    Request["GET /enrollments/{id}<br/>Идентификатор брони передан в пути"] --> Auth{"JWT действителен?"}
    Auth -->|"Нет"| Unauthorized["401"]
    Auth -->|"Да"| Actor["Определить UserId из JWT"]
    Actor --> Limit{"Исчерпан общий лимит<br/>60 запросов в минуту на UserId?"}
    Limit -->|"Да"| Limited["429"]
    Limit -->|"Нет"| Validate{"Значение id разбирается как long?"}
    Validate -->|"Нет"| BadRequest["400"]
    Validate -->|"Да"| Query["EnrollmentCards читает PostgreSQL одним запросом<br/>Бронь по id и UserId владельца, занятие, зал и текущий абонемент<br/>Включает отменённые брони и отменённые клубом занятия"]
    Query --> Found{"Найдена бронь владельца?"}
    Found -->|"Нет"| NotFound["404 для отсутствующей и чужой брони при любой роли"]
    Found -->|"Да"| Response["200<br/>id, status, seats, createdAt<br/>class: id, title, startsAt, durationMinutes, isCancelled<br/>class.room: id, name<br/>pass: remainingVisits, validUntil"]
```

Запрос читает зафиксированное состояние PostgreSQL, включая изменения абонемента по другим броням владельца. `status` имеет значение `active` или `cancelled`. `createdAt` и `class.startsAt` передаются в ISO 8601 в UTC, `pass.validUntil` — в формате `YYYY-MM-DD`.

[Спецификация фичи](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
