# Развёртывание и эксплуатация

## Запуск всего локально

Нужен Docker. Рядом с `docker-compose.yml` создайте файл `.env` (в git не попадает):

```
JWT_KEY=                 # случайная строка не короче 32 символов
SUPERADMIN_EMAIL=        # первый супер-админ
SUPERADMIN_PASSWORD=     # не короче 12 символов
```

```bash
docker compose --profile app up -d --build      # PostgreSQL + API на http://localhost:5080
curl http://localhost:5080/health/ready
```

`docker compose up -d` без профиля, как и раньше, поднимает только PostgreSQL. В этом compose включены демо-данные,
тестовая оплата и вывод SMS и писем в лог: это стенд, а не продакшен.

## Переменные окружения

Вложенные ключи пишутся через `__`. Переменные окружения сильнее `appsettings.Local.json`.

| Переменная | Зачем | По умолчанию |
|---|---|---|
| `ConnectionStrings__Default` | PostgreSQL | локальная база из `appsettings.json` |
| `Jwt__Key` | подпись токенов, ≥ 32 символа, **обязательна** | нет |
| `Database__AutoMigrate` | применять миграции при старте | `false` |
| `Seed__SuperAdmin__Email`, `__Password` | первый супер-админ (пароль ≥ 12) | нет |
| `Cors__Origins__0` | адрес фронтенда | нет |
| `DataProtection__KeysPath` | ключи шифрования секретов 2FA; постоянная и общая для экземпляров папка | профиль пользователя (в Docker — `/data/keys`) |
| `Storage__ProductImagesPath` | фото товаров и отзывов | `App_Data/products` (в Docker `/data/products`) |
| `Storage__DeliveryPhotosPath` | фото вручения, по прямой ссылке не отдаются | `App_Data/delivery-photos` (в Docker `/data/delivery-photos`) |
| `Storage__AvatarsPath` | фото профиля | `App_Data/avatars` (в Docker `/data/avatars`) |
| `Payments__Provider` | `fake`, `gateway` или `none` | `none` (онлайн-оплата выключена) |
| `Payments__WebhookSecret` | простой вебхук (`fake`) | нет |
| `Payments__Gateway__BaseUrl`, `__ApiKey`, `__MerchantId`, `__WebhookSecret`, `__ReturnUrl` | адаптер провайдера; `ReturnUrl` может содержать `{orderId}` | нет |
| `Push__Vapid__Subject`, `__PublicKey`, `__PrivateKey` | Web Push; без них push пишется в лог | нет |
| `Email__Provider`, `Email__Smtp__*` | `smtp` или `log` | письма не отправляются |
| `Sms__Provider` | пока только `log` | SMS не отправляются |
| `PhoneMasking__ProxyNumber` | номер заглушки подменных номеров | `+992000000000` |
| `Redis__ConnectionString` | нужен при двух и более экземплярах API | не используется |
| `RateLimits__AuthPerMinute` | попыток входа и регистрации с одного IP в минуту | `10` |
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

Восстановление — в новую пустую базу, затем переключить на неё API:

```bash
createdb shop_restored
pg_restore --no-owner -d shop_restored weakstore-ГГГГММДД-ЧЧММСС.dump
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

`/health/live` — процесс жив; `/health/ready` — отвечает база. Вне Development логи пишутся JSON-строками; на каждый запрос —
метод, путь, статус и длительность. Строка запроса не пишется; не пишите её и на прокси для `/hubs/*` (там токен).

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

Стенду задайте `RateLimits__AuthPerMinute=1000000`. NBomber бесплатен для личного использования; организации нужна лицензия.
