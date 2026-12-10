# Формат приёмочных сценариев

Все пути отсчитываются от корня FitnessClub.

| Артефакт | Путь |
| --- | --- |
| Исходные материалы | `specifications/` |
| Доменный документ | `.agents/skills/generate-domain-specification/references/domain.md` |
| Адаптированные материалы | `.agents/skills/adapt-acceptance-specifications/references/specifications/` |
| Каталог | `.agents/skills/adapt-acceptance-specifications/references/acceptance-cases.json` |
| Привязки шагов | `WebApi.Tests/AcceptanceTests/GeneratedAcceptanceTest.cs` |
| Генерируемые тесты | `WebApi.Tests/AcceptanceTests/GeneratedAcceptanceCases.g.cs` |

Адаптированные документы зеркалируют относительные пути исходников. Идентификаторы приёмки остаются в первом столбце Markdown-таблиц того же файла. Каталог содержит ровно одну запись на исходный ID. Варианты внутри записи покрывают все предусмотренные проверки. Путь `source` отсчитывается от `specifications/`. ID варианта пишется строчными латинскими буквами, цифрами и дефисами. Сохраняй его при изменении формулировки, пока смысл варианта сохраняется.

```json
{
  "version": 1,
  "inputDigests": {
    "source": "<отпечаток исходников>",
    "domain": "<отпечаток доменного документа>",
    "adapted": "<отпечаток адаптированных спецификаций>"
  },
  "scenarios": [
    {
      "id": "ECR-04",
      "source": "features/enrollment-create/README.md",
      "variants": [
        {
          "id": "one-seat-short",
          "given": [
            {"step": "clock.fix", "args": {"utc": "2026-10-01T09:00:00Z"}},
            {"step": "class.create", "args": {"id": "З", "capacity": 5, "startsAt": "2026-10-01T12:00:00Z"}},
            {"step": "customer.create", "args": {"id": "А", "visits": 4, "validUntil": "2026-10-01"}},
            {"step": "customer.create", "args": {"id": "Б", "visits": 4, "validUntil": "2026-10-01"}},
            {"step": "booking.seed-active", "args": {"customer": "Б", "class": "З", "seats": 3}},
            {"step": "booking-state.capture", "args": {"class": "З", "customer": "А"}}
          ],
          "when": [
            {"step": "booking.create", "args": {"customer": "А", "class": "З", "seats": 3}}
          ],
          "then": [
            {"step": "http.status", "args": {"code": 409}},
            {"step": "http.problem-reason", "args": {"reason": "capacity-exceeded"}},
            {"step": "booking-state.unchanged", "args": {"class": "З", "customer": "А"}}
          ]
        }
      ]
    }
  ]
}
```

Ключ шага обозначает одну операцию, предустановку или проверку. Имена и типы аргументов определяются в доменном документе и привязках. Используй символические имена сущностей вместо конкретных ID тестовой базы. Для нескольких ответов вводи явные имена в аргументах соответствующих шагов. Параллельный вызов обозначай одним шагом с массивом запросов. Варианты гонки должны описывать допустимые исходы и общие проверки, применимые при любом исходе. Ожидания в `then` проверяют наблюдаемые факты, включая изменения в БД там, где это требует исходный сценарий.

Сохраняй порядок шагов внутри каждой фазы. `given` может быть пустым, если сценарий не требует предустановок. В `when` и `then` нужен хотя бы один шаг. Аргументы представляются JSON-значениями. UTC-моменты записываются с `Z`, календарные даты в формате `YYYY-MM-DD`. Для значений, которые приложение должно отклонить как синтаксически неверный JSON, передавай сырой текст запроса строкой.

## Команды

`source-digest` печатает SHA-256 дерева исходных материалов. Запиши его в маркер `<!-- specifications-sha256: … -->` доменного документа. После адаптации `fingerprints` печатает объект для `inputDigests`.

```sh
python3 .agents/skills/generate-acceptance-tests/scripts/generate.py source-digest
python3 .agents/skills/generate-acceptance-tests/scripts/generate.py fingerprints
python3 .agents/skills/generate-acceptance-tests/scripts/generate.py validate
python3 .agents/skills/generate-acceptance-tests/scripts/generate.py write
python3 .agents/skills/generate-acceptance-tests/scripts/generate.py check
```

`validate` выполняет структурную проверку JSON, сверяет исходные и адаптированные пути и ID, а также проверяет актуальность входов. Связь смысла шагов с исходным условием проверяется при адаптации. `write` создаёт один метод MSTest на вариант. `check` сравнивает существующий файл с повторно рассчитанным выводом без записи. Отпечатки Markdown и проверка C# одинаково обрабатывают LF и CRLF. Генератор записывает файл с LF.

## Контракт привязок MSTest

Создай в пространстве имён `WebApi.Tests.AcceptanceTests` внутренний абстрактный класс `GeneratedAcceptanceTest : AcceptanceTest` с методом `protected Task RunScenarioAsync(string scenarioId, string variantId, string stepsJson)`. Генератор передаёт в `stepsJson` объект с фазами `given`, `when`, `then` из варианта.

Выполняй фазы по порядку в отдельном контексте сценария. Разрешай шаги по каноническому ключу и типизированным аргументам. Действия HTTP идут через существующий тестовый клиент. Каждое утверждение должно завершаться проверкой с диагностикой ID, варианта и ключа шага. Для сложных сценариев выноси конкретную бизнес-проверку в именованный обработчик шага. Неизвестный шаг, неверный набор аргументов и непроверенный ожидаемый исход приводят к провалу теста.
