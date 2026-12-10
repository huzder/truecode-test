# Индекс спецификаций

Источник: [ЗАДАНИЕ.md](../ЗАДАНИЕ.md). Комплект описывает восемь самостоятельных HTTP-процессов записи на групповые занятия. Общие правила авторизации, времени, ошибок, идемпотентности и ограничения частоты применяются ко всем спецификациям.

| ID | Процесс | Эндпоинт | Спецификация | Зависимости |
|---|---|---|---|---|
| S-01 | Создать бронь | `POST /enrollments` | [enrollment-create](features/enrollment-create/README.md) | общие правила; лист ожидания не создаётся автоматически |
| S-02 | Изменить число мест | `POST /enrollments/{id}/seats` | [enrollment-update-seats](features/enrollment-update-seats/README.md) | S-01; абонемент; занятие |
| S-03 | Отменить бронь | `POST /enrollments/{id}/cancel` | [enrollment-cancel](features/enrollment-cancel/README.md) | S-01; лист ожидания; возврат посещений |
| S-04 | Получить карточку брони | `GET /enrollments/{id}` | [enrollment-details](features/enrollment-details/README.md) | S-01–S-03; кэш |
| S-05 | Получить расписание | `GET /schedule` | [schedule](features/schedule/README.md) | активные брони; залы и занятия |
| S-06 | Получить загруженность залов | `GET /analytics/load` | [room-load](features/room-load/README.md) | активные брони; роль `admin` |
| S-07 | Встать в очередь | `POST /enrollments/waitlist` | [waitlist-join](features/waitlist-join/README.md) | S-01; очередь |
| S-08 | Уйти из очереди | `POST /enrollments/waitlist/{id}/cancel` | [waitlist-cancel](features/waitlist-cancel/README.md) | S-07; S-03 |

## Границы и участники

- Участник всех процессов — авторизованный клиент, определяемый по JWT.
- Дополнительный участник S-06 — пользователь с ролью `admin`.
- Занятия, залы и абонементы создаются и изменяются вне этих маршрутов.
- Автоматический фоновой обработчик очереди не входит в границы; перевод ожидающих выполняется в операции отмены брони.

## Покрытие источника

| Раздел источника | Покрытие |
|---|---|
| Предметная область | [domain-descriptions](domain-descriptions.md) и [domain-scenarios](domain-scenarios.md) |
| Что уже есть в проекте | Контекст реализации в [domain-descriptions](domain-descriptions.md) |
| Требования к решению | Общие проверки в [features/README.md](features/README.md) и [code-rules](code-rules.md) |
| Общие правила | Общие проверки в [features/README.md](features/README.md) |
| Эндпоинты 1–8 | S-01–S-08 и отдельные таблицы приёмочных сценариев |
| О листе ожидания в целом | [domain-scenarios](domain-scenarios.md), раздел «Лист ожидания», и [implementation-notes](implementation-notes.md) |
| Как сдавать | [implementation-notes](implementation-notes.md) |

Открытые решения и места, где исходник оставляет выбор реализации, помечены в соответствующих спецификациях и заметках. Идентификаторы сценариев уникальны внутри фич; общие сценарии имеют префикс `GEN-`.
