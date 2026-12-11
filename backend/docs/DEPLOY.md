# Развёртывание и эксплуатация

## Запуск всего локально

Нужен Docker. Скопируйте `.env.example` в `.env` (в git не попадает) и заполните как минимум:

```
POSTGRES_PASSWORD=       # пароля по умолчанию нет; для уже созданного тома — прежний
JWT_KEY=                 # случайная строка не короче 32 символов
SUPERADMIN_EMAIL=        # первый супер-админ
SUPERADMIN_PASSWORD=     # не короче 12 символов, при первом входе меняется
```

```bash
docker compose up -d --build --wait      # PostgreSQL + API на http://localhost:5080
curl http://localhost:5080/health/ready  # Healthy
```

`docker compose up -d postgres` поднимает только базу — для разработки через `dotnet run` (порт 5080 тогда свободен).
Без `JWT_KEY` и `POSTGRES_PASSWORD` запуск не пройдёт. По умолчанию онлайн-оплата выключена, демо-данные не создаются,
2FA сотрудников обязательна, а SMS и письма пишутся в журнал — до боевого запуска подключите провайдеров
(раздел «Подключение провайдеров» в README).

**Как проверить запуск** (на машине разработки без Docker это не проверялось):

1. `docker compose ps` — оба сервиса `running`, у `postgres` и `api` статус `healthy`.
2. `curl -i http://localhost:5080/health/ready` — `200 Healthy`: база отвечает и миграции применены.
3. `docker compose logs api` — нет ошибок при старте.
4. Войти супер-админом: `POST http://localhost:5080/api/auth/login {"login": SUPERADMIN_EMAIL, "password": SUPERADMIN_PASSWORD}`.

Остановить — `docker compose down` (данные остаются в томах; ключ `-v` их удалит). Ту же проверку делает задание
`docker` в `.github/workflows/ci.yml`.

## Переменные окружения

Вложенные ключи пишутся через `__`. Переменные окружения сильнее `appsettings.Local.json`.

| Переменная | Зачем | По умолчанию |
|---|---|---|
| `ConnectionStrings__Default` | PostgreSQL | нет |
| `Jwt__Key` | подпись токенов, ≥ 32 символа, **обязательна** | нет |
| `Database__AutoMigrate` | применять миграции при старте | `false` |
| `Seed__SuperAdmin__Email`, `__Password` | первый супер-админ (пароль ≥ 12) | нет |
| `Cors__Origins__0` | адрес фронтенда | нет |
| `DataProtection__KeysPath` | ключи шифрования секретов 2FA; постоянная и общая для экземпляров папка | профиль пользователя (в Docker — `/data/keys`) |
| `Storage__ProductImagesPath` | фото товаров и отзывов | `App_Data/products` (в Docker `/data/products`) |
| `Storage__DeliveryPhotosPath` | фото вручения, по прямой ссылке не отдаются | `App_Data/delivery-photos` (в Docker `/data/delivery-photos`) |
| `Storage__AvatarsPath` | фото профиля | `App_Data/avatars` (в Docker `/data/avatars`) |
| `Payments__Provider` | `fake`, `gateway`, `http` или `none` | `none` (онлайн-оплата выключена) |
| `Payments__WebhookSecret` | простой вебхук (`fake`, `http`) | нет |
| `Payments__Http__*`, `Sms__Http__*`, `PhoneMasking__Http__*` | универсальные HTTP-провайдеры, см. `.env.example` | нет |
| `Auth__EnforcePasswordChange` | админ с временным паролем не работает, пока не сменит его | включено |
| `Payments__Gateway__BaseUrl`, `__ApiKey`, `__MerchantId`, `__WebhookSecret`, `__ReturnUrl` | адаптер провайдера; `ReturnUrl` может содержать `{orderId}` | нет |
| `Push__Vapid__Subject`, `__PublicKey`, `__PrivateKey` | Web Push; без них push пишется в лог | нет |
| `Email__Provider`, `Email__Smtp__*` | `smtp` или `log` | письма не отправляются |
| `Sms__Provider` | `http` или `log` | SMS не отправляются |
| `PhoneMasking__Provider`, `__ProxyNumber` | `http` или заглушка с этим номером | заглушка, `+992000000000` |
| `Redis__ConnectionString` | нужен при двух и более экземплярах API | не используется |
| `RateLimits__AuthPerMinute` | вход, регистрация, проверка кодов: запросов с одного IP в минуту | `10` |
| `RateLimits__OtpPerMinute` | отправка SMS и писем с кодами | `5` |
| `RateLimits__RefreshPerMinute` | обновление токена | `30` |
| `Routing__Provider` | `straight` (по прямой) или `osrm` | `straight` |
| `Routing__BaseUrl`, `__ApiKey` | адрес сервиса маршрутов и его ключ (если нужен) | нет |
| `Routing__PathTemplate`, `__ApiKeyParameter` | под API провайдера; для Mapbox `directions/v5/mapbox/{profile}/{coordinates}` | `route/v1/{profile}/{coordinates}`, `access_token` |
| `Routing__CarProfile`, `__BicycleProfile`, `__FootProfile` | имена профилей у провайдера | `driving`, `cycling`, `walking` |
| `Routing__TimeoutSeconds`, `__CacheSeconds`, `__CooldownSeconds` | таймаут, кэш и пауза после сбоя | `3`, `60`, `30` |
| `ForwardedHeaders__KnownNetworks__0` | сеть обратного прокси, например `10.0.0.0/8` | доверяем только localhost |
| `Auth__RequireTwoFactorForStaff` | обязательная 2FA сотрудников | включена |

Ключи VAPID — пара P-256 в base64url, например `npx web-push generate-vapid-keys`.

**За обратным прокси обязательно задайте `ForwardedHeaders__KnownNetworks__0`.** Иначе все клиенты будут для API одним
адресом: общий лимит входа и неработающие ограничения админов по IP.

## Миграции в продакшене

Перед обновлением снимите резервную копию. Затем один из вариантов:

```bash
# 1. SQL-скрипт: его можно прочитать перед применением; повторный запуск безопасен.
export ConnectionStrings__Default="Host=...;Database=...;Username=...;Password=..."
export Jwt__Key="любая-строка-не-короче-32-символов-только-для-сборки"
dotnet ef migrations script --idempotent -p src/Shop.Infrastructure -s src/Shop.WebApi -o migrate.sql
psql -v ON_ERROR_STOP=1 -f migrate.sql

# 2. Один запуск API с Database__AutoMigrate=true (не запускайте так сразу несколько экземпляров).
```

## Где лежат файлы

Фото товаров, отзывов, вручения и профиля — файлы на диске (пути в таблице выше). Это не часть базы: их нужно держать
на постоянном томе и копировать вместе с базой. При нескольких экземплярах API тома должны быть общими.

## Резервные копии

Раз в сутки, хранение 30 дней. Подключение задаётся переменными `PGHOST`, `PGPORT`, `PGUSER`, `PGDATABASE`
и `PGPASSWORD` или файлом паролей; в командной строке пароль не передаётся.

```bash
# Linux, crontab: каждый день в 03:00
0 3 * * * PGHOST=localhost PGUSER=shop PGDATABASE=shop BACKUP_DIR=/var/backups/weakstore DATA_DIR=/var/lib/weakstore /opt/weakstore/scripts/backup.sh
```

```powershell
# Windows, планировщик заданий
powershell -File scripts\backup.ps1 -BackupDir D:\backups -PgBin "C:\Program Files\PostgreSQL\18\bin" -DataDir D:\weakstore-data
```

Восстановление — только в новую или пустую базу, затем переключить на неё API.

```powershell
# Windows. Создаст базу, если её нет; в базу с таблицами не восстанавливает. -FilesTo — пустая папка для фото и ключей.
$env:PGHOST="localhost"; $env:PGUSER="shop"
.\scripts\restore.ps1 -BackupFile D:\backups\weakstore-ГГГГММДД-ЧЧММСС.dump -Database shop_restored `
    -PgBin "C:\Program Files\PostgreSQL\18\bin" -FilesTo D:\weakstore-data-restored
```

```bash
# Linux
createdb shop_restored
pg_restore --no-owner --single-transaction --exit-on-error -d shop_restored weakstore-ГГГГММДД-ЧЧММСС.dump
tar -xzf weakstore-ГГГГММДД-ЧЧММСС-files.tgz -C /var/lib/weakstore
```

Копии на том же диске, что и база, не спасают от его отказа: переносите их на другое устройство и раз в месяц
проверяйте восстановление.

## Несколько экземпляров API

- `Redis__ConnectionString`: события SignalR и разрыв соединений заблокированных пользователей доходят до всех экземпляров.
- Фоновые задачи и очередь уведомлений защищены advisory-блокировками PostgreSQL и не выполняются дважды.
- Общие `DataProtection__KeysPath` и папки файлов.
- Балансировщику нужны «липкие» сессии для `/hubs/*`.
- Кэш прав и режима обслуживания локальный: права сбрасываются командой через Redis, режим обслуживания доходит за 5 секунд.

## Проверки и логи

| Адрес | Что значит `200` |
|---|---|
| `/health/live` (и `/health`) | процесс жив; база не проверяется — по этой пробе перезапускают |
| `/health/ready` | база отвечает **и** применены все миграции этой версии — по этой пробе пускают трафик |

Не готовый экземпляр отвечает `503`; причина (в том числе названия непримененных миграций) — в журнале.

Вне Development логи пишутся JSON-строками. У каждого запроса есть корреляционный id: берётся из заголовка
`X-Correlation-Id` (8–64 символа `A–Z a–z 0–9 . _ -`) или создаётся; он возвращается в том же заголовке и стоит
в поле `CorrelationId` всех записей этого запроса. Прокси стоит передавать свой id в этом заголовке.
На каждый запрос пишутся метод, путь, статус и длительность. Строка запроса не пишется; не пишите её и на прокси
для `/hubs/*` (там токен).

Превышение лимита запросов — `429` с кодом `too_many_requests` и заголовком `Retry-After`.

## Тесты

```bash
dotnet test Shop.slnx
```

Интеграционные тесты (`tests/Shop.IntegrationTests`) требуют Docker (Testcontainers) или готовый сервер:
`WEAKSTORE_TEST_PG="Host=localhost;Port=5432;Username=postgres;Password=...;Database=postgres"`. Они создают и удаляют
временные базы, поэтому не указывайте сервер с рабочими данными. Без того и другого они помечаются пропущенными.
С той же переменной на PostgreSQL идут и все API-тесты.

## Нагрузка

```bash
# API должен быть тестовым стендом: сценарий создаёт покупателей, заказы и пополняет склад.
LOAD_URL=http://localhost:5099 LOAD_ADMIN=... LOAD_PASSWORD=... dotnet run -c Release --project tests/Shop.LoadTests
```

Стенду задайте `RateLimits__AuthPerMinute=1000000` и `RateLimits__OtpPerMinute=1000000`. NBomber бесплатен для личного использования; организации нужна лицензия.
