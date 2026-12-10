# Доменная спецификация Fitness Club

## Назначение и источники

Документ нормализует предметную область и контракты восьми операций записи на групповые занятия. Основные источники: [индекс](../../specifications/INDEX.md), [описание предметной области](../../specifications/domain-descriptions.md), [доменные сценарии](../../specifications/domain-scenarios.md), [архитектурный черновик](../../specifications/architecture-draft.md), [правила реализации](../../specifications/code-rules.md), [заметки к реализации](../../specifications/implementation-notes.md) и спецификации маршрутов из `../../specifications/features/`.

## Канонический словарь

- **Клиент** — владелец абонемента, броней и записей ожидания; идентифицируется `UserId` из JWT.
- **Администратор** — клиент с ролью `admin`, которому доступна аналитика загруженности.
- **Занятие** (`Class`) — тренировка с `ClassId`, залом, названием, `StartsAt` (момент UTC), длительностью, `Capacity` (места) и признаком отмены клубом.
- **Зал** (`Room`) — справочная сущность места проведения занятия.
- **Абонемент** (`Pass`) — единственный абонемент клиента; содержит `RemainingVisits` (посещения, целое неотрицательное число) и `ValidUntil` (календарная дата UTC включительно).
- **Бронь** (`Enrollment`) — запись клиента на занятие с `Seats` (места, целое от 1), статусом `active` или `cancelled`; места включают клиента и гостей. Один клиент может иметь несколько броней на одно занятие.
- **Запись ожидания** — запрос `Seats` мест со статусом `queued`, `queue-cancelled` или `queue-promoted`; на занятие допускается не более одной действующей записи клиента.
- **Момент запроса** — `DateTime` в UTC, используемый для проверки начала занятия, срока абонемента и порога возврата.

## Границы агрегатов и инварианты

### Агрегат `ClassBooking` (по `ClassId`)

Включает состояние занятия, активные/отменённые брони и записи ожидания этого занятия. Он обязан:

1. считать занятость как сумму `Seats` только активных броней и не превышать `Capacity`;
2. запрещать запись и изменение мест с момента `StartsAt` включительно;
3. различать `class-cancelled` и `class-started`; отменённое клубом занятие сохраняет оформленные брони доступными владельцам;
4. разрешать одну действующую запись ожидания клиента на занятие, включая клиента с активной бронью;
5. при освобождении мест распределять их по очереди, создавая отдельные активные брони и соблюдая вместимость.

### Агрегат `Pass` (по `PassId`)

Списание разрешено, если `RemainingVisits >= списываемые места` и дата момента запроса UTC не позже `ValidUntil`; одно место стоит одно посещение. Возврат разрешён также при нулевом остатке и после окончания срока. Остаток не бывает отрицательным. Создание/перевод брони списывает один раз, увеличение — только разницу, уменьшение/допустимая отмена — возвращает разницу.

Отмена брони клиентом отличается от отмены занятия клубом: первая переводит бронь в `cancelled`, освобождает места и применяет правила возврата; вторая является внешним изменением занятия, не отменяет бронь и не возвращает посещения сама по себе. Выход из очереди переводит запись в `queue-cancelled` и исключает её из будущего распределения; это не отмена брони.

## Команды, запросы и устойчивые ключи

| Ключ | Маршрут | Вход и результат |
|---|---|---|
| `booking.create` | `POST /enrollments` | `UserId` из JWT, `ClassId: long`, `Seats: int >= 1`, `Idempotency-Key`; создаёт активную бронь, списывает посещения, ответ `201`. |
| `booking.updateSeats` | `POST /enrollments/{id}/seats` | Владелец, `EnrollmentId: long`, итоговый `Seats >= 1`; возвращает актуальную карточку, ответ `200`. |
| `booking.cancel` | `POST /enrollments/{id}/cancel` | Владелец и `EnrollmentId`; отменяет активную бронь, возвращает `refundedVisits`, распределяет места в той же транзакции, ответ `200`. |
| `booking.details` | `GET /enrollments/{id}` | Владелец и `EnrollmentId`; читает карточку брони, занятия, зала и текущего абонемента. |
| `schedule.list` | `GET /schedule` | `from/to: момент UTC`, `[from,to)`, `roomId?`, `limit 1..100`, `continuationToken?`; возвращает неотменённые занятия, `freeSeats` и `mySeats`. |
| `roomLoad.list` | `GET /analytics/load` | `admin`, `from/to: календарные даты UTC` включительно, `roomId?`; возвращает группировку по дате начала и залу. |
| `waitlist.join` | `POST /enrollments/waitlist` | `ClassId: long`, `Seats: int >= 1`, `Idempotency-Key`; создаёт `queued`, не списывает посещения, ответ `201` с позицией. |
| `waitlist.cancel` | `POST /enrollments/waitlist/{id}/cancel` | Владелец и `WaitlistEntryId: long`; исключает запись из распределения, ответ `200`. |

Внутренние операции: `pass.debit`, `pass.refund`, `waitlist.promote`. Команды записи выполняются одной транзакцией `SERIALIZABLE`; конкурентная ошибка повторяет транзакцию целиком с исходным моментом UTC. Повторы с тем же пользователем, операцией и ключом возвращают сохранённый исходный результат; другое тело даёт `idempotency-key-conflict`. Ошибка отклонённого запроса не меняет доменное состояние.

## Правила операций

### Создание и изменение брони

Создание возможно только для существующего будущего неотменённого занятия, при свободных местах и действующем абонементе. Отказы: `class-cancelled`, `class-started`, `capacity-exceeded`, `pass-expired`, `pass-exhausted`. При равном новом размере изменение всё равно проверяет статус брони и занятия, затем возвращает карточку без изменения. Увеличение проверяет вместимость и абонемент; уменьшение разрешено даже для просроченного/исчерпанного абонемента и возвращает разницу.

### Отмена брони и распределение

Активную бронь будущего неотменённого занятия можно отменить. Если до начала осталось не менее двух часов, возвращаются все места; если меньше двух часов — `refundedVisits: 0`. В момент начала отмена даёт `class-started` и ничего не меняет. Для занятия, отменённого клубом, владелец может отменить бронь в любое время и получает полный возврат. Освобождённые места распределяются по `(CreatedAt, Id)`; подходящий ожидающий получает отдельную бронь и списание в той же транзакции. Отмена уже отменённой брони возвращает сохранённый результат.

### Очередь

Встать можно до начала неотменённого занятия, если свободных мест строго меньше запрошенных; наличие свободных мест ровно на весь запрос даёт `seats-available`. Запись не списывает посещения. Повторная действующая запись даёт `already-waiting`. Выход сдвигает позиции и не меняет брони/абонементы. Повтор выхода возвращает исходный результат; чужая или отсутствующая запись — `404`. Если запись уже переведена в бронь, проектное решение — `waitlist-already-promoted` (см. открытые вопросы).

### Чтение

Карточка доступна владельцу для активной и отменённой брони, включая бронь на отменённом клубом занятии; показывает исходный размер, статус, текущий остаток абонемента и срок. Расписание исключает отменённые занятия, использует полуоткрытый UTC-интервал, пагинацию по `(StartsAt, ClassId)`, `freeSeats = max(0, Capacity - active.Seats)` и `mySeats` по всем активным броням клиента. Загруженность включает занятия без броней, группирует по UTC-дате начала и `RoomId`, обе даты периода включены.

## Доменные события

| Событие | Условие возникновения | Наблюдаемые данные |
|---|---|---|
| `Бронь создана` | Создана активная бронь напрямую или при продвижении | `EnrollmentId`, `ClassId`, `UserId`, места, момент UTC. |
| `Число мест в брони изменено` | Итоговый размер отличается от прежнего | бронь, старое/новое число мест, момент UTC. |
| `Бронь отменена` | Активная бронь впервые стала `cancelled` | бронь, занятие, клиент, освобождённые места, возврат, момент UTC. |
| `Посещения списаны` | Создание/продвижение или увеличение брони | абонемент, клиент, бронь, число посещений. |
| `Посещения возвращены` | Уменьшение или успешная отмена с положительным возвратом | абонемент, клиент, бронь, число посещений. |
| `Клиент встал в очередь` | Создана запись `queued` | запись, занятие, клиент, места, момент UTC; позиция вычисляется для ответа. |
| `Клиент ушёл из очереди` | Действующая запись стала `queue-cancelled` | запись, занятие, клиент, момент UTC. |
| `Ожидание переведено в бронь` | Записи выделены места и создана активная бронь | запись, бронь, занятие, клиент, выделенные места, момент UTC. |
| `Занятие отменено клубом` | Внешняя операция установила `IsCancelled` | занятие, признак отмены. |

## Типизированные Given/When/Then

### Канонические формы Given

```text
given.nowUtc(moment: InstantUtc)
given.client(user: ParticipantRef, role: Client|Admin, authenticated: bool)
given.pass(user: ParticipantRef, remainingVisits: int visits, validUntil: CalendarDateUtc)
given.class(class: ClassRef, room: RoomRef, startsAt: InstantUtc, capacity: int seats, cancelled: bool)
given.booking(booking: EnrollmentRef, owner: ParticipantRef, class: ClassRef, seats: int seats, status: active|cancelled)
given.waitlist(entry: WaitlistRef, owner: ParticipantRef, class: ClassRef, seats: int seats, status: queued|queue-cancelled|queue-promoted, createdAt: InstantUtc)
given.idempotency(user: ParticipantRef, operation: OperationKey, key: string, request: TypedRequest, response: TypedResponse)
given.missing(entity: ClassRef|RoomRef|EnrollmentRef|WaitlistRef)
given.rateLimit(user: ParticipantRef, requestsInWindow: int requests, window: Duration)
```

### Канонические формы When/Then

```text
when booking.create(user: ParticipantRef, class: ClassRef, seats: int seats, key: string, at: InstantUtc)
when booking.updateSeats(user: ParticipantRef, booking: EnrollmentRef, seats: int seats, at: InstantUtc)
when booking.cancel(user: ParticipantRef, booking: EnrollmentRef, at: InstantUtc)
when booking.details(user: ParticipantRef, booking: EnrollmentRef)
when schedule.list(user: ParticipantRef, from: InstantUtc, to: InstantUtc, room: RoomRef?, limit: int items, cursor: string?)
when roomLoad.list(admin: ParticipantRef, from: CalendarDateUtc, to: CalendarDateUtc, room: RoomRef?)
when waitlist.join(user: ParticipantRef, class: ClassRef, seats: int seats, key: string, at: InstantUtc)
when waitlist.cancel(user: ParticipantRef, entry: WaitlistRef, at: InstantUtc)
then http.status(code: int)
then reason(value: string)
then booking.exists(booking: EnrollmentRef, owner: ParticipantRef, class: ClassRef, seats: int seats, status: BookingStatus)
then waitlist.exists(entry: WaitlistRef, owner: ParticipantRef, class: ClassRef, seats: int seats, status: WaitlistStatus, position: int position)
then pass.remaining(user: ParticipantRef, visits: int visits)
then class.freeSeats(class: ClassRef, seats: int seats)
then response.equals(saved: TypedResponse)
```

### Пример сценария

```text
Дано given.nowUtc(2026-10-01T09:00:00Z)
Дано given.class(З, зал Р, 2026-10-01T12:00:00Z, 5 места, false)
Дано given.booking(Б1, Б, З, 3 места, active)
Дано given.pass(А, 4 посещения, 2026-10-01)
Когда booking.create(А, З, 3 места, K, 2026-10-01T09:00:00Z)
Тогда http.status(409)
Тогда reason(capacity-exceeded)
Тогда pass.remaining(А, 4 посещения)
```

## Покрытие маршрутов и сценариев

Канонический набор сценариев сохранён по исходным идентификаторам: общие `GEN-01..11`; создание `ECR-01..17`; изменение мест `EUS-01..15`; отмена брони `ECA-01..14`; карточка `EDE-01..13`; расписание `SCH-01..15`; загруженность `RLD-01..11`; постановка в очередь `WJO-01..17`; выход `WCA-01..11`. Эти сценарии покрывают успешные исходы, каждую таблицу причин, границы времени и чисел, идемпотентность, авторизацию, лимит 60 запросов/минуту, конкуренцию и отсутствие частичных изменений. Подробные предусловия и ожидаемые ответы находятся в соответствующих README и диаграммах из [каталога фич](../../specifications/features/README.md).

## Решения проекта и нерешённые вопросы

Зафиксированные решения проекта: транзакции `SERIALIZABLE`; единое распределение при отмене и уменьшении мест; порядок `(CreatedAt, Id)`; пропуск кандидата с неподходящим абонементом или запросом больше вместимости; остановка распределения, если подходящему кандидату не хватает текущих мест; `waitlist-already-promoted` при гонке выхода и продвижения; Redis хранит резерв и исходный ответ идемпотентности, а состояние данных является PostgreSQL-источником истины. См. [архитектурные решения](../../specifications/architecture-draft.md#решения-для-открытых-случаев) и [заметки](../../specifications/implementation-notes.md).

Нерешённые вопросы, которые нельзя превращать в ожидаемые результаты без отдельного решения:

1. Какой ответ возвращать при отмене записи, уже переведённой в бронь: явно закреплено только наличие `waitlist-already-promoted`; точный HTTP-контракт и тело требуют решения ([WCA-11 и вопросы фичи](../../specifications/features/waitlist-cancel/README.md#открытые-вопросы)).
2. Что возвращать при повторе `waitlist.join` с тем же ключом после изменения позиции или после выхода клиента; контракт исходного `201` явно задан для обычного создания брони, но не полностью для очереди ([WJO открытые вопросы](../../specifications/features/waitlist-join/README.md#открытые-вопросы)).
3. Как поступать при совпадении `CreatedAt` очереди, при недостатке мест первой записи и при переводе кандидата с просроченным или исчерпанным абонементом; инварианты вместимости и отсутствия двойного списания обязательны, конкретная политика оставлена реализации ([заметки к реализации](../../specifications/implementation-notes.md)).
4. Требуется сверка с исходным `ЗАДАНИЕ.md`, если внешний хук предоставит его и он будет расходиться с каталогом; в текущей копии отдельный файл `ЗАДАНИЕ.md` отсутствует, поэтому расхождения, не разрешимые по локальным спецификациям, не замалчивались.

<!-- specifications-sha256: df29a703ea9a8c6387f0d73dc6eadace10462669f2454e6f9ab12c6a09908412 -->
