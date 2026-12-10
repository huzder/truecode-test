# Fitness Club API

Нужны .NET 9 SDK и Docker.

## Спецификации

- [Code rules](specifications/code-rules.md) — правила реализации и тестирования.
- [Domain descriptions](specifications/domain-descriptions.md) — предметная область и сценарии API.
- [Спецификации эндпоинтов](specifications/features/README.md) — бизнес-процессы, контракты и приёмочные тесты.
- [Архитектурный черновик](specifications/architecture-draft.md) — агрегаты, события, взаимодействия модулей и фоновые очереди.

## Локальный Git-хук для спецификаций

Хуку нужны Python 3 и авторизованный Codex CLI. В новом клоне включите его командой `git config --local core.hooksPath .githooks`.

После обычного `git commit` с изменениями в `specifications/` хук запускает фоновую задачу. Она создаёт от сохранённого коммита ветку `<исходная-ветка>-<короткий-хэш-коммита>-review`, последовательно запускает в изолированной копии три скилла Codex и сохраняет текстовые результаты коммитом `драфт`. Проверки хука ограничены структурой каталога и повторяемостью генерации. Сборка, запуск тестов и подключение к сервисам выполняются отдельно. Затем хук сливает ветку ревью обратно в исходную отдельным merge-коммитом. Пользовательский коммит сохраняется, а незастейдженные правки остаются в рабочем дереве.

Путь к журналу фоновой задачи выводится после `git commit`. После сбоя можно повторить работу командой `python3 .githooks/acceptance.py retry <хэш-исходного-коммита>`. Если драфт уже создан, повтор запускает только слияние. При конфликте драфт остаётся в ветке ревью. Если за время генерации в исходной ветке изменились спецификации, устаревший результат туда не сливается. Если Codex CLI установлен вне `PATH`, задайте полный путь к нему в `FITNESS_CODEX_BIN`.

`GIT_TRACE=1 git commit …` включает трассировку методов хука. Записи фонового процесса попадут в его `worker.log`. Для общего файла с трассировкой Git и хука задайте абсолютный путь, например `GIT_TRACE=/tmp/fitness-acceptance.trace git commit …`.

Обёртка хука выводит stdout и stderr Python в терминал и одновременно дописывает их в журнал по пути `git rev-parse --git-path acceptance-hook/post-commit.log`. Чтобы вручную обработать текущий коммит в исходной ветке и видеть вывод Codex в реальном времени, запустите `GIT_TRACE=1 .githooks/post-commit --foreground`. При прямом запуске Python используйте `python3 .githooks/acceptance.py after-commit --foreground`. Журналы отдельных скиллов сохраняются и при ручном запуске.

## Запуск

```
docker compose up -d
dotnet run --project WebApi
```

Приложение слушает `http://localhost:5080`, Swagger — `http://localhost:5080/swagger`,
проверка живости — `http://localhost:5080/health`. Миграции и начальные данные применяются
при старте.

Занятия в начальных данных расставлены относительно момента первого запуска. Чтобы получить
свежий набор, пересоздайте базу:

```
docker compose down -v
docker compose up -d
```

## Миграции

```
dotnet tool restore
dotnet dotnet-ef migrations add <Name> --project DataAccessLayer --startup-project WebApi
```

Применяются при следующем запуске приложения.

## Тесты

```
dotnet test
```

Тестам нужны запущенные Postgres и Redis из `docker compose`. База для прогона создаётся
отдельная и удаляется после.

Для прогона с покрытием используйте:

```sh
dotnet test FitnessClub.sln --configuration Release --collect "XPlat Code Coverage" --results-directory TestResults
```

Отчёт Cobertura сохраняется в `TestResults/<идентификатор прогона>/coverage.cobertura.xml`.
В GitHub Actions он доступен как артефакт `test-coverage`.

В pull request и очереди слияния CI сравнивает покрытие результата слияния с целевой веткой.
Каждая добавленная или изменённая исполняемая строка и все измеренные ветви на ней должны быть
покрыты. Для сохранившихся строк CI отклоняет потерю покрытия строки или снижение числа
покрытых ветвей. В отчёте проверки указаны файл и номер каждой проблемной строки.

## Учётные данные

Пароль у всех пользователей — `Password123!`.

| Роль | Логины |
|---|---|
| `user` | `user001@club.test` … `user200@club.test` |
| `admin` | `admin001@club.test` … `admin005@club.test` |

Вход — `POST /auth/login` с телом `{ "email": "...", "password": "..." }`,
в ответе `accessToken`.
