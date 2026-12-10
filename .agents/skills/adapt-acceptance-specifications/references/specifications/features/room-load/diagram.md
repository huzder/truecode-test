# Загруженность залов

`GET /analytics/load`

## RoomLoadRequest

| Поле | Тип | Источник | Условия |
| --- | --- | --- | --- |
| `From` | `DateOnly` | Query `from` | Обязательная включающая граница. Строго `YYYY-MM-DD`. |
| `To` | `DateOnly` | Query `to` | Обязательная включающая граница. Строго `YYYY-MM-DD`, `To >= From`. |
| `RoomId` | `long?` | Query `roomId` | Если задан, фильтрует по залу. Неизвестный зал даёт пустую выборку. |
| `IsAdmin` | `bool` | Серверный контекст текущего пользователя | Заполняется сервером по наличию роли `admin`. Проверяется в основном сценарии. |

## RoomLoadResponse

| Вариант | Данные сценария | Отображение в HTTP |
| --- | --- | --- |
| `Success` | Строки сводки | В теле `200` только поля из таблицы ниже. |
| `Forbidden` | Без данных фичи | `403`, если у пользователя нет роли `admin`. |
| `Invalid` | `Errors` типа `IReadOnlyList<RequestValidationError>` | `400 ProblemDetails`. `Errors` — данные серверного результата. |

`RequestValidationError` содержит `Field` (`string`, имя поля) и `Message` (`string`, описание ошибки).

| Поле `Success` | Тип | Поле JSON | Значение |
| --- | --- | --- | --- |
| `Items` | `IReadOnlyList<RoomLoadItem>` | `items` | Строки сводки. При отсутствии занятий массив пуст. |
| `Items[].Date` | `DateOnly` | `items[].date` | Дата начала занятий в UTC в формате `YYYY-MM-DD`. |
| `Items[].Room` | `RoomInfo` | `items[].room` | Зал группы. |
| `Items[].Room.Id` | `long` | `items[].room.id` | Идентификатор зала. |
| `Items[].Room.Name` | `string` | `items[].room.name` | Название зала. |
| `Items[].ClassesCount` | `int` | `items[].classesCount` | Число неотменённых занятий. |
| `Items[].TotalCapacity` | `int` | `items[].totalCapacity` | Суммарная вместимость этих занятий. |
| `Items[].BookedSeats` | `int` | `items[].bookedSeats` | Сумма мест в активных бронях этих занятий. |

## Validate

`WebApi` принимает календарные даты строго в формате `YYYY-MM-DD`. Значение со временем или несуществующая дата приводят к `Invalid`. `IValidator<RoomLoadRequest>` проверяет порядок дат. Обе границы включены.

```mermaid
flowchart TD
    Input["WebApi читает from, to и roomId из query<br/>IsAdmin берёт из серверного контекста"] --> Bind{"Обе даты заданы и разбираются как YYYY-MM-DD?<br/>roomId разбирается как long, если передан?"}
    Bind -->|"Нет"| Invalid["RoomLoadResponse.Invalid"]
    Bind -->|"Да"| Validate{"IValidator&lt;RoomLoadRequest&gt;<br/>To не раньше From?"}
    Validate -->|"Нет"| Invalid
    Validate -->|"Да"| Valid["RoomLoadRequest"]
```

## Основной процесс

```mermaid
flowchart TD
    Request["RoomLoadRequest"] --> Role{"IsAdmin = true?"}
    Role -->|"Нет"| Forbidden["RoomLoadResponse.Forbidden"]
    Role -->|"Да"| Query["RoomLoad читает зафиксированное состояние PostgreSQL<br/>Неотменённые занятия с UTC-датой начала от from до to включительно<br/>Фильтр по залу, если передан roomId"]
    Query --> HasClasses{"Есть подходящие занятия?"}
    HasClasses -->|"Нет"| Empty["Сформировать пустой список, в том числе для неизвестного зала"]
    HasClasses -->|"Да"| SeatTotals["Суммировать места активных броней отдельно по каждому занятию<br/>Для занятия без активных броней взять 0"]
    SeatTotals --> Groups["Сгруппировать по дате начала в UTC и залу<br/>Посчитать занятия, суммарную вместимость и занятые места"]
    Groups --> Sort["Отсортировать по дате и room.id по возрастанию"]
    Sort --> Success["RoomLoadResponse.Success"]
    Empty --> Success
```

Чтение из PostgreSQL отражает зафиксированные изменения сразу после ответа команды.

[Спецификация фичи](./README.md) · [Архитектурный черновик](../../architecture-draft.md)
