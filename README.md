# Fitness Club API

Нужны .NET 9 SDK и Docker.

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

## Спецификации как submodule

Папка `specifications/` подключена из репозитория
`https://github.com/huzder/truecode-test-specs.git`. После клонирования проекта подтяните
её так:

```sh
git clone --recurse-submodules https://github.com/huzder/truecode-test.git
```

Для уже существующего clone:

```sh
git submodule update --init --recursive
sh .github/scripts/configure-submodules.sh
```

После настройки обычные `git fetch`, `git pull`, `git checkout` и `git merge` рекурсивно
обновляют submodule. Если репозиторий уже был клонирован раньше, достаточно один раз выполнить
скрипт настройки выше.

Файлы внутри `specifications/` можно редактировать непосредственно. Изменения принадлежат
репозиторию `truecode-test-specs`: создайте там ветку и PR, затем обновите указатель submodule
в основном репозитории:

```sh
git -C specifications switch -c specs/<name>
git -C specifications add .
git -C specifications commit -m "docs: update acceptance specifications"
git -C specifications push -u origin specs/<name>
git add specifications
git commit -m "chore: update specifications submodule"
```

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
