# Загруженность залов

```mermaid
flowchart TD
    Request["GET /analytics/load<br/>Параметры from, to и необязательный roomId"] --> Auth{"JWT действителен?"}
    Auth -->|"Нет"| Unauthorized["401"]
    Auth -->|"Да"| Role{"Есть роль admin?"}
    Role -->|"Нет"| Forbidden["403"]
    Role -->|"Да"| Limit{"Исчерпан общий лимит<br/>60 запросов в минуту на UserId из JWT?"}
    Limit -->|"Да"| Limited["429"]
    Limit -->|"Нет"| Validate{"Обе даты заданы в формате YYYY-MM-DD,<br/>to не раньше from, roomId при наличии имеет тип long?"}
    Validate -->|"Нет"| BadRequest["400"]
    Validate -->|"Да"| Query["RoomLoad читает зафиксированное состояние PostgreSQL<br/>Неотменённые занятия с UTC-датой начала от from до to включительно<br/>Фильтр по залу, если передан roomId"]
    Query --> HasClasses{"Есть подходящие занятия?"}
    HasClasses -->|"Нет"| Empty["200<br/>Пустой массив items, в том числе для неизвестного зала"]
    HasClasses -->|"Да"| SeatTotals["Суммировать места активных броней отдельно по каждому занятию<br/>Для занятия без активных броней взять 0"]
    SeatTotals --> Groups["Сгруппировать по дате начала в UTC и залу<br/>Посчитать занятия, суммарную вместимость и занятые места"]
    Groups --> Sort["Отсортировать по дате и room.id по возрастанию"]
    Sort --> Response["200<br/>items с полями date, classesCount, totalCapacity, bookedSeats<br/>room: id, name"]
```

`items[].date` передаётся в формате `YYYY-MM-DD`. Чтение из PostgreSQL отражает зафиксированные изменения сразу после ответа команды.

[Спецификация фичи](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
