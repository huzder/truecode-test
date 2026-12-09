# Fitness Club API

Нужны .NET 9 SDK и Docker.

## Спецификации

- [Code rules](specifications/code-rules.md) — правила реализации и тестирования.
- [Domain descriptions](specifications/domain-descriptions.md) — предметная область и сценарии API.
- [Спецификации эндпоинтов](specifications/features/README.md) — бизнес-процессы, контракты и приёмочные тесты.
- [Архитектурный черновик](specifications/architecture-draft.md) — агрегаты, события, взаимодействия модулей и фоновые очереди.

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
