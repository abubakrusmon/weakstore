# WeakStore — бэкенд (.NET, Clean Architecture)

Интернет-магазин телефонов и аксессуаров.

Бэкенд по ТЗ (`../about/tz.md`). Четыре панели обслуживаются одним API:

| Панель | Маршруты | Кто допущен |
|---|---|---|
| Пользователь | `/api/store/*` | только вошедшие: покупатель, курьер, админ (гость получает `401 auth_required`) |
| Вход и аккаунт | `/api/auth/*`, `/health*`, `/api/payments/webhook` | публично (вебхук — по секрету) |
| Курьер | `/api/courier/*` | пользователи типа Courier |
| Админ | `/api/admin/*` | Admin и SuperAdmin; каждый маршрут требует своего права |
| Супер-админ | `/api/superadmin/*` | только SuperAdmin |

> Сборка и тесты проверены: `dotnet test Shop.slnx` (юнит-, доменные, архитектурные и API-тесты).

## Быстрый старт

Нужны .NET 10 SDK и Docker (для PostgreSQL). Если стоит только .NET 9 — в `Directory.Build.props` поставьте `net9.0`,
а в `Directory.Packages.props` версии `10.0.0` замените на `9.0.x`.

```bash
cd backend
cp .env.example .env                      # впишите POSTGRES_PASSWORD: паролей по умолчанию нет
docker compose up -d postgres             # PostgreSQL на localhost:5432 (без слова postgres поднимется и API)
dotnet build
dotnet test
dotnet run --project src/Shop.WebApi      # http://localhost:5080
```

Документация API (Scalar): http://localhost:5080/scalar/v1

По умолчанию в Development база в памяти (`Database:Provider = InMemory`). Чтобы `dotnet run` работал с PostgreSQL,
в `appsettings.Local.json` задайте `Database:Provider = Postgres` и `ConnectionStrings:Default` со своим паролем.

В режиме Development при первом запуске автоматически создаются схема БД, демо-данные (категория, товар, зона доставки, слоты)
и **супер-админ**: `superadmin@weakstore.local` / `ChangeMe-Dev-12345` (меняется в `appsettings.Development.json`).

Для продакшена секреты задаются переменными окружения: `Jwt__Key` (≥ 32 символа), `ConnectionStrings__Default`,
`Seed__SuperAdmin__Email`, `Seed__SuperAdmin__Password` (≥ 12 символов), `Payments__WebhookSecret`.
Локальные секреты (пароль почты и т. п.) кладите в `appsettings.Local.json` — этот файл нельзя коммитить.

### Миграции БД

Схема PostgreSQL описана миграциями EF Core (`src/Shop.Infrastructure/Persistence/Migrations`). При `Database:AutoMigrate = true`
(по умолчанию в Development) API применяет их при старте и сам создаёт базу, если её нет. В продакшене автоприменение выключено —
миграции накатывает отдельный шаг развёртывания. При `Database:Provider = InMemory` миграции не нужны, данные живут до остановки API.

**База, созданная раньше через `EnsureCreated`,** не содержит журнала миграций, и API не стартует с сообщением об этом. Для разработки
пересоздайте её (**все данные базы удаляются**; если они нужны, сначала снимите копию `pg_dump`):

- PostgreSQL в Docker: `docker compose down -v`, затем `docker compose up -d postgres`;
- PostgreSQL, установленный в системе: удалите базу в pgAdmin (или `DROP DATABASE <имя базы>;` в psql).

Потом запустите API — база и таблицы создадутся заново, демо-данные засеются.

Команды `dotnet ef` берут строку подключения только из переменной окружения `ConnectionStrings__Default`
(`appsettings.Local.json` они не читают):

```bash
dotnet tool install --global dotnet-ef
export ConnectionStrings__Default="Host=localhost;Database=...;Username=...;Password=..."   # PowerShell: $env:ConnectionStrings__Default="..."
dotnet ef database update -p src/Shop.Infrastructure -s src/Shop.WebApi          # накатить вручную
dotnet ef database drop   -p src/Shop.Infrastructure -s src/Shop.WebApi          # удалить базу
# после изменения модели:
dotnet ef migrations add <Имя> -p src/Shop.Infrastructure -s src/Shop.WebApi -o Persistence/Migrations
```

## Архитектура

```
Shop.Domain          сущности и бизнес-правила (статусы заказа, склад, права). Ни от чего не зависит.
Shop.Application     сценарии (команды/запросы), интерфейсы, Result-паттерн. Зависит от Domain.
Shop.Infrastructure  EF Core + PostgreSQL, JWT, хеш паролей, кэш прав, сидер, платёжный провайдер-заглушка. Зависит от Application.
Shop.WebApi          эндпоинты, авторизация, Program.cs.
```

- Каждый сценарий — класс `IHandler<TRequest, TResponse>`; регистрируются автоматически (`AddApplication`).
- Ошибки бизнес-логики возвращаются как `Result` → HTTP ProblemDetails (400/401/403/404/409), исключения не используются.
- Склад: резерв при оформлении, списание при вручении, снятие резерва при отмене; защита от гонок через `xmin`.

## Как работают права (главное отличие супер-админа)

- Права — строки вида `orders.refund` (`Shop.Domain/Access/Permissions.cs`). Итог для админа = права его шаблонов ролей
  + индивидуальные разрешения − индивидуальные запреты (запрет сильнее).
- Каждый маршрут админа защищён `.RequirePermission(...)`; проверка идёт на сервере при каждом запросе (кэш 5 минут, сбрасывается при изменении прав).
- Супер-админ может: создавать админов (`POST /api/superadmin/admins`, пароль выдаётся один раз), блокировать/удалять, сбрасывать пароль,
  завершать сессии, назначать шаблоны ролей и права (`PUT .../permissions`), ставить ограничения (`PUT .../restrictions`):
  склады/зоны/категории, лимит возврата и скидки, срок доступа, часы и IP входа; решать запросы на подтверждение; смотреть журнал аудита.
- Админ **не может** создавать админов и менять права. Последнего супер-админа нельзя удалить или заблокировать.
- Превышение лимита возврата создаёт запрос на подтверждение; после одобрения админ повторяет действие (одобрение одноразовое).

## Что уже сделано

Авторизация (регистрация, вход по паролю и по SMS-коду, refresh-токен в httpOnly-cookie с ротацией, блокировка при переборе пароля, 2FA (TOTP + резервные коды) для админов, сброс пароля по email, смена пароля) · личный кабинет (профиль, адреса, удаление аккаунта) · каталог и поиск · корзина (гость/пользователь, слияние при входе,
промокоды, проверка остатков) · оформление заказа и оплата (часть 7, ниже) · статусы заказа и история · панель курьера (смена, геопозиция, заказы, вручение по коду,
частичная доставка, недоставка, наличные) · админка (заказы, назначение курьера, возвраты, товары, цены, склад, зоны/слоты, промокоды, курьеры) ·
супер-админка (админы, права с проверкой зависимостей, шаблоны ролей, ограничения, подтверждения, аудит с фильтрами и выгрузкой в CSV, предпросмотр «глазами админа», копирование прав, уведомления админам об изменениях) · маскирование телефонов/адресов без права `customers.view_personal_data`.

## Части 11–15

Доставка+ (автоназначение, маршруты, фото вручения, подменные номера, график смен, чат, ETA), маркетинг и контент, отчёты
и экспорт, импорт товаров, режим обслуживания, ограничения админов, Web Push, адаптер платёжного провайдера, выпуск.
Эндпоинты, права и форматы — [docs/REPORT-parts-11-15.md](docs/REPORT-parts-11-15.md).
Развёртывание, переменные окружения, миграции, резервные копии — [docs/DEPLOY.md](docs/DEPLOY.md).

## Части 16–18

Правки под фронт, область склада и категорий, учёт просмотров, маршруты по дорогам, health-проверки, корреляционный id,
лимиты, резервные копии, CI. Эндпоинты, права и форматы — [docs/REPORT-parts-16-18.md](docs/REPORT-parts-16-18.md).

## Резервные копии и восстановление (PostgreSQL, Windows)

Подключение — стандартные переменные `PGHOST`, `PGPORT`, `PGUSER`, `PGDATABASE`; пароль — в `PGPASSWORD` или
`%APPDATA%\postgresql\pgpass.conf`, не в командной строке.

```powershell
cd backend
$env:PGHOST="localhost"; $env:PGUSER="shop"; $env:PGDATABASE="shop"
$bin = "C:\Program Files\PostgreSQL\18\bin"     # не нужен, если pg_dump есть в PATH

.\scripts\backup.ps1 -BackupDir D:\backups -PgBin $bin -DataDir D:\weakstore-data
.\scripts\restore.ps1 -BackupFile D:\backups\weakstore-ГГГГММДД-ЧЧММСС.dump -Database shop_restored -PgBin $bin
```

- `backup.ps1` пишет копию базы (и архив папки файлов, если задан `-DataDir`), проверяет, что она читается, и после этого
  удаляет **файлы копий** старше `-KeepDays` (30) дней. Базу он не меняет.
- `restore.ps1` ничего не удаляет и не перезаписывает: восстанавливает одной транзакцией в новую или пустую базу
  (`-FilesTo` — пустая папка для файлов). Чтобы перейти на восстановленную базу, поменяйте имя базы
  в `ConnectionStrings__Default`.

Расписание и вариант для Linux — [docs/DEPLOY.md](docs/DEPLOY.md#резервные-копии).

## Развёртывание

Подробности (хранение файлов, несколько экземпляров, логи) — [docs/DEPLOY.md](docs/DEPLOY.md).

### Первый запуск

```bash
cd backend
cp .env.example .env                  # заполните; каждая переменная описана в самом файле
docker compose --profile https up -d --build --wait
curl -fk https://localhost/health/ready      # Healthy; с настоящим доменом без -k
```

Без профиля `https` поднимаются только API и PostgreSQL (`http://localhost:5080`). Для настоящего домена задайте
`SITE_ADDRESS`, направьте DNS на сервер и откройте порты 80 и 443: сертификат Caddy получит сам.

### Переменные окружения

Полный список с пояснениями — [.env.example](.env.example). Обязательны `POSTGRES_PASSWORD`, `JWT_KEY`,
`SUPERADMIN_EMAIL`, `SUPERADMIN_PASSWORD`. Без Docker те же значения задаются как `ConnectionStrings__Default`,
`Jwt__Key`, `Seed__SuperAdmin__Email`, `Seed__SuperAdmin__Password`.

В среде Production приложение **не стартует**, если `Jwt:Key`, пароль базы или секрет вебхука оставлены значениями
из примеров; пароль супер-админа принимается только из переменной окружения.

**Временный пароль** (первый супер-админ, новый админ, сброс): до его смены всё, кроме входа, смены пароля, выхода
и `/api/me`, отвечает `403 password_change_required`.
Экрана принудительной смены на фронтенде пока нет, поэтому через API:

1. `POST /api/auth/login {"login": "...", "password": "..."}`. При обязательной 2FA ответ потребует настроить её —
   это делается на странице `/2fa/setup` или `POST /api/auth/2fa/setup` и `/2fa/enable`.
2. `POST /api/auth/change-password {"currentPassword": "...", "newPassword": "..."}` с полученным токеном.
3. Продолжайте работу: текущая сессия остаётся, остальные завершаются.

### Миграции

`docker compose` применяет их при старте (`Database__AutoMigrate=true`). Без Docker или при нескольких экземплярах —
отдельным шагом, SQL-скриптом, который можно прочитать заранее:

```bash
export ConnectionStrings__Default="Host=...;Database=...;Username=...;Password=..."
export Jwt__Key="любая-строка-не-короче-32-символов-только-для-сборки"
dotnet ef migrations script --idempotent -p src/Shop.Infrastructure -s src/Shop.WebApi -o migrate.sql
psql -v ON_ERROR_STOP=1 -f migrate.sql
```

### Резервное копирование и восстановление

Копию снимайте раз в сутки и перед каждым обновлением; фото и ключи шифрования (`/data`) копируются вместе с базой.

```bash
# из Docker
docker compose exec -T postgres pg_dump -U shop -Fc shop > shop-$(date +%F).dump
docker compose cp api:/data ./data-$(date +%F)
# восстановление — в новую базу, рабочая не затрагивается
docker compose exec -T postgres createdb -U shop shop_restored
docker compose exec -T postgres pg_restore -U shop --no-owner --single-transaction --exit-on-error -d shop_restored < shop-ГГГГ-ММ-ДД.dump
```

Без Docker — скрипты `scripts/backup.sh`, `backup.ps1`, `restore.ps1` (раздел «Резервные копии» выше).

### Обновление

```bash
docker compose exec -T postgres pg_dump -U shop -Fc shop > before-update.dump
git pull
docker compose --profile https up -d --build --wait
curl -fk https://localhost/health/ready      # база отвечает и все миграции применены
```

### Откат

1. Если новая версия не добавляла миграций — вернитесь на прежний коммит (`git checkout <коммит>`) и пересоберите.
2. Если добавляла — сначала откатите схему, пока в коде есть эти миграции:
   `dotnet ef migrations script <новая> <прежняя> -p src/Shop.Infrastructure -s src/Shop.WebApi -o down.sql`,
   прочитайте скрипт и примените `psql`. Откат миграции удаляет её таблицы и столбцы **вместе с данными**
   (например, откат `ProductViews` удаляет накопленные просмотры), поэтому нужна копия.
3. Либо восстановите копию в новую базу и переключите API на неё; изменения после копии будут потеряны.

### Проверка Docker, если он ещё не проверялся

```bash
docker compose --profile https --profile redis config --quiet   # настройки разбираются
docker compose --profile https up -d --build --wait
docker compose ps                                   # postgres и api — healthy, caddy — running
curl -i  http://localhost:5080/health/ready         # 200 Healthy
curl -ik https://localhost/health/ready             # 200 через прокси
curl -i  http://localhost:5080/api/push/public-key  # {"publicKey":…}
docker compose run --rm --no-deps api --generate-vapid
docker compose logs api                             # нет ошибок старта
```

## Подключение провайдеров

Ключи задаются только в `.env` или переменных окружения. Адреса — HTTPS (HTTP разрешён для `localhost`).
Значения подстановок экранируются по `ContentType` (JSON или `application/x-www-form-urlencoded`) и для адреса.

**SMS** (`Sms__Provider=http`):

1. Возьмите у провайдера адрес метода отправки, ключ и пример тела запроса.
2. Заполните `Sms__Http__Url`, `__ApiKey` и `__Body`, подставив `{phone}` (или `{phoneDigits}` без «+»), `{text}`, `{sender}`.
3. Ключ не в заголовке `Authorization: Bearer`: поменяйте `__AuthHeader` и `__AuthPrefix`, либо оставьте заголовок пустым
   и вставьте `{key}` в адрес или тело.
4. Если провайдер отвечает `200` и на отказ, задайте `__SuccessPath` (например `result.status`) и `__SuccessValue`.
5. Проверьте входом по SMS-коду на настоящий номер.

**Подменные номера** (`PhoneMasking__Provider=http`): `PhoneMasking__Http__Url`, `__ApiKey`, `__Body` с `{from}`, `{to}`,
`{ttlMinutes}`; `__NumberPath` и `__ExtensionPath` — где в ответе номер и добавочный. Проверьте звонок в обе стороны.

**Платежи** (`Payments__Provider=http`):

1. Заполните `Payments__Http__Create__Url`, `__Capture__Url`, `__Void__Url`, `__Refund__Url` и их `__Body`;
   `__Status__Url` — по желанию (сверка).
2. Укажите, где в ответах лежат id, ссылка на оплату и статус (`__IdPath`, `__RedirectPath`, `__StatusPath`),
   и как провайдер называет статусы (`__PendingValues`, `__AuthorizedValues`, `__CapturedValues`, `__CanceledValues`, `__FailedValues`).
3. Уведомления: `POST /api/payments/webhook`, тело `{"orderId","providerPaymentId","event","amount"}`
   (`event`: `Authorized`, `Captured`, `Failed`), заголовок `X-Signature: sha256=<hex HMAC-SHA256 тела>` на
   `Payments__WebhookSecret`. **Если провайдер присылает другой формат или подпись, одних настроек мало** —
   нужен свой эндпоинт, как у `gateway` (`/api/payments/webhook/gateway`).
4. В песочнице проверьте оплату, списание при вручении, отмену холда, возврат.

## Не сделано

Конкретные договоры с SMS-, телефонным и платёжным провайдерами (адаптеры готовы, на настоящих не проверены) ·
комплекты товаров.

## Доставка, реальное время, уведомления (части 8–10)

Все даты и время в API — UTC. «Сутки магазина» и параметры `from`/`to` считаются по Душанбе (UTC+5); дата без времени в `to` включается целиком.
Чужой заказ отвечает `404`, чужая роль — `403`.

### Курьер (`/api/courier`, только роль Courier)

| Метод и путь | Что делает |
|---|---|
| `GET /shift` · `POST /shift/start {transport?}` · `POST /shift/end` · `POST /shift/break {onBreak}` | смена и перерыв |
| `POST /location {lat,lng}` | геопозиция, раз в 30–60 с, только на смене |
| `GET /orders?tab=new\|active\|done` · `GET /orders/{id}` · `POST /orders/{id}/accept` | заказы |
| `POST /orders/{id}/status` | `picked_up`, `on_the_way`, `arrived`, `delivered`, `partial`, `failed` |
| `POST /orders/{id}/payment {method: cash\|card}` | деньги приняты |
| `GET /stats?from&to` | доставлено, заработок, наличные к сдаче |
| `GET /notifications` · `POST /notifications/read` | лента |

Повтор любого действия после обрыва связи возвращает текущее состояние и ничего не делает второй раз.
`delivered` и `partial` требуют 4-значный код покупателя; после 5 неверных попыток — `code_locked`.

### Покупатель (`/api/store`)

`GET /orders/{id}/tracking` · `GET /orders/{id}/payment-status` · `POST /orders/{id}/rate-delivery {score,comment}` ·
`GET|POST /products/{slug}/reviews` · `GET /reviews/mine` · `GET /notifications` · `POST /notifications/read` ·
`GET|PUT /notification-settings` · `GET /info`. Картинки товаров — `GET /api/media/products/{file}` без токена.

### Админ и супер-админ

| Метод и путь | Право |
|---|---|
| `GET /api/admin/dashboard?from&to` | `orders.view` (выручка — только с `reports.finance`) |
| `POST /api/admin/orders/{id}/reassign {courierId,reason}` | `orders.assign_courier` |
| `GET /api/admin/couriers/live`, `GET /api/admin/couriers/{id}/stats` | `couriers.view` |
| `PUT /api/admin/couriers/{id}` | `couriers.manage` |
| `GET\|PUT /api/admin/couriers/tariffs` | `couriers.tariffs` |
| `POST /api/admin/couriers/{id}/cash-handover {amount}` | `couriers.payouts` |
| `PUT\|DELETE /api/admin/zones/{id}` | `delivery.zones.manage` |
| `GET\|POST /api/admin/slots`, `PUT\|DELETE /api/admin/slots/{id}` | `delivery.slots.manage` |
| `POST /api/admin/products/{id}/images` (multipart, поле `file`), `DELETE …/images?url=` | `products.edit` |
| `GET /api/admin/customers`, `GET /api/admin/customers/{id}` | `customers.view` |
| `POST /api/admin/customers/{id}/block {block}` | `customers.block` |
| `GET /api/admin/reviews?status=`, `POST /api/admin/reviews/{id}/moderate {approve,reason}` | `reviews.moderate` |
| `GET\|PUT /api/superadmin/settings` | супер-админ |

### SignalR

Хабы `/hubs/orders` (событие `orderChanged`), `/hubs/tracking` (`courierLocation`; покупатель вызывает `Subscribe(orderId)`),
`/hubs/notifications` (`notification`). Токен — в `access_token` строки запроса (клиент SignalR делает это сам через `accessTokenFactory`).
Не логируйте строку запроса `/hubs/*` на прокси.

### Уведомления

Сообщения пишутся в очередь `outbox_messages` вместе с событием и отправляются фоновой службой каждые 10 с (до 5 попыток).
Раз в 5 минут — напоминания о брошенных корзинах (только с согласием) и «снова в наличии». Push уходит через Web Push, если заданы
ключи VAPID, иначе пишется в лог. Фоновые задачи защищены блокировкой и не дублируются при нескольких экземплярах API.

### Тестовые платежи

`POST /api/payments/webhook` принимает подпись `X-Signature: sha256=<hex HMAC-SHA256 тела>` или прежний `X-Webhook-Secret`;
поле `amount`, если передано, сверяется с суммой заказа (`409 amount_mismatch`). В Development есть
`GET /api/dev/payments/{orderId}/succeed` и `/fail`.

### Настройки хранения

`Storage:ProductImagesPath` — папка фото (по умолчанию `App_Data/products`); в продакшене вынесите на постоянный том.

## Часть 7. Оформление заказа и оплата

Валюта — сомони (**TJS**). Фискальной системы нет: вместо чека — внутренняя квитанция заказа.

**Оформление** (`POST /api/store/orders`, только вошедший покупатель). Адрес — из личного кабинета (`addressId`) или новый (`addressText`);
телефон получателя строго `+992XXXXXXXXX`; `slotId` — окно доставки; `comment`. Способы оплаты: `CashOnDelivery`, `CardOnDelivery`
(терминал курьера), `Online`. Заголовок `Idempotency-Key` защищает от дубля: тот же ключ и те же данные вернут тот же заказ, другие данные — `409 idempotency_key_reused`.
Адрес проверяется `IDeliveryZoneChecker` (по полигону зоны GeoJSON, если он задан — тогда нужны координаты, иначе `coordinates_required`; без полигона — по названиям районов), вне зоны — `409 out_of_zone`.

**Дорогие заказы.** Если итог больше `Payments:HighValueThreshold` (по умолчанию 5000 сомони), то при оплате курьеру нужен код из SMS
(`POST /api/store/orders/phone-code`, затем поле `phoneCode`); онлайн-оплата кода не требует. Без кода — `400 phone_verification_required`.

**Двухстадийная оплата** (`Payments:TwoStage`, по умолчанию включена): вебхук `Authorized` блокирует деньги (холд), заказ подтверждается;
при вручении деньги списываются (`capture`), при отмене холд снимается (`void`). Состояния платежа и допустимые переходы — `Shop.Domain/Payments/Payment.cs`:
`Pending → Authorized → Captured → PartiallyRefunded → Refunded`, а также `Voided` и `Failed`; запрещённые переходы отвергаются.
Если провайдер не смог снять холд, заказ **не отменяется** (деньги не должны потеряться): `409 void_failed`.

**Провайдер.** Интерфейс `IPaymentProvider` (Application), заглушка `FakePaymentProvider` (Infrastructure, `Payments:Provider = fake`).
Чтобы подключить настоящего: реализуйте интерфейс в Infrastructure (ключи — только из конфигурации/переменных окружения) и зарегистрируйте его в
`DependencyInjection.AddInfrastructure` вместо заглушки. Вебхук `POST /api/payments/webhook` (заголовок `X-Webhook-Secret`, тело `{ orderId, providerPaymentId, event }`,
`event` = `Authorized` | `Captured` | `Failed`) — для реального провайдера замените проверку секрета проверкой подписи.

**Возвраты.** `POST /api/admin/orders/{id}/refund { amount?, reason }` — без `amount` возвращается остаток; причина обязательна; каждая операция пишется в журнал
(`payment_refunds`: сумма, причина, кто, роль, статус). Лимит возврата админа и подтверждение супер-админом работают как раньше. При полном возврате списанные баллы возвращаются,
начисленные — аннулируются; при отмене заказа возвращаются баллы и промокод, а оплаченное — деньгами.

**Автоотмена.** Фоновая задача раз в минуту отменяет онлайн-заказы, не оплаченные за `Payments:UnpaidTimeoutMinutes` (30): резерв склада/слота снимается, платёж закрывается.

**Права.** `payments.view`, `payments.refund`, новое `payments.change_status_manual` (ручная смена состояния платежа; нужен комментарий, запись в аудит).

| Эндпоинт | Права | Что делает |
|---|---|---|
| `POST /api/store/orders` | покупатель | оформление (`Idempotency-Key`) |
| `POST /api/store/orders/phone-code` | покупатель | SMS-код для дорогого заказа |
| `POST /api/store/orders/{id}/pay` | покупатель | повторно создать онлайн-платёж |
| `GET /api/store/orders/{id}/receipt` | покупатель | квитанция заказа |
| `GET /api/store/delivery/check?address=` | вошедший | зона и цена доставки для адреса |
| `POST /api/payments/webhook` | секрет | событие платёжной системы |
| `GET /api/admin/payments` | `payments.view` | список платежей (фильтры: `state`, `method`, `orderNumber`, даты) |
| `GET /api/admin/orders/{id}/payments` | `payments.view` | платежи и журнал возвратов заказа |
| `GET /api/admin/orders/{id}/receipt` | `payments.view` | квитанция заказа |
| `POST /api/admin/orders/{id}/refund` | `payments.refund` | полный или частичный возврат |
| `POST /api/admin/payments/{id}/status` | `payments.change_status_manual` | ручная смена состояния платежа |

Настройки (секция `Payments`): `Provider`, `Currency`, `TwoStage`, `UnpaidTimeoutMinutes`, `HighValueThreshold`, `WebhookSecret`.

## Закрытие каталога для гостей

Все маршруты `/api/store/*` требуют входа (политика `Authenticated`: покупатель, курьер, админ, супер-админ). Без токена или с плохим токеном — `401` с кодом `auth_required`.
Корзина тоже только для вошедших; заголовок `X-Guest-Token` остаётся в коде, но гостю доступ не даёт.

## Вход, 2FA и разработка

- В разработке (`appsettings.Development.json`) SMS-коды и письма сброса пароля печатаются в консоль API, 2FA для админов выключена (`Auth:RequireTwoFactorForStaff=false`). В продакшене 2FA обязательна, а провайдеры SMS/почты нужно подключить, иначе отправка вернёт ошибку.
- Ключи шифрования секретов 2FA (Data Protection) в продакшене нужно хранить вне контейнера (том или хранилище ключей), иначе после перезапуска секреты станут нечитаемыми.
- Схема базы меняется миграциями, см. «Миграции БД».
- Автотесты API (`tests/Shop.ApiTests`) поднимают приложение в среде `Testing`: она не читает `appsettings.Local.json` и использует EF InMemory.
- Запуск тестов: `dotnet test Shop.slnx` (остановите запущенный API, иначе DLL заблокированы) (в VS Code также задача `npm: test` из `package.json`, результат в `test-run2.txt`).
