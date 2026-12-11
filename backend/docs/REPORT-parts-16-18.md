# WeakStore: бэкенд, части 16–18

## 1. Что сделано: эндпоинты и права

Новых маршрутов нет, кроме проверки миграций внутри `/health/ready`. Менялись ответы, видимость данных и защита.

### Часть 16. Правки под фронт

| Метод и путь | Право | Что изменилось |
|---|---|---|
| `GET /api/admin/zones` | `delivery.zones.manage` | `districts` и `polygonGeoJson` отдаются (отдавались и раньше, см. 2); добавлен тест |
| `GET /api/admin/dashboard?from&to` | `orders.view`; деньги — с `reports.finance` | `byStatus` — массив `{status, count}`; учитываются склад и категории |
| `GET /api/admin/reviews?status&page&pageSize` | `reviews.moderate` | пустой `status=` — все статусы (раньше `400`) |
| `GET /api/admin/orders`, `…/{id}`, `…/{id}/photos`, `…/photos/{photoId}` | как раньше | область склада и категорий |
| `POST /api/admin/orders/{id}/status\|assign\|reassign\|refund`, `…/payments/{id}/status` | как раньше | то же, все позиции должны быть своими |
| `GET /api/admin/payments`, `…/orders/{id}/payments`, `…/orders/{id}/receipt` | `payments.view` | только заказы, целиком лежащие в области |
| `GET /api/admin/customers`, `…/{id}` | `customers.view` | заказы и суммы в пределах области |
| `GET /api/admin/couriers/live`, `…/delivery/auto-assign[/log]` | как раньше | область склада и категорий |
| `POST /api/admin/delivery/auto-assign/run` | `orders.assign_courier` | запрещён при любом ограничении (зоны, склады, категории) |
| `GET /api/admin/reports/{sales\|delivery\|couriers\|promo\|conversion}` | как раньше | то же |
| `POST /api/admin/orders/{orderId}/items/{itemId}/serials` | `orders.edit` | проверяется и категория позиции |

**Правила области** (супер-админа и админов без ограничений не касаются):

- Позиция «своя», если её склад входит в `warehouseIds` **и** категория товара — в `categoryIds` (пустой список — без
  ограничения). Категории сравниваются точно, подкатегории нужно перечислять.
- **Видно** заказ, где есть хотя бы одна своя позиция (и своя зона). В карточке такого заказа показываются все позиции.
- **Менять** заказ и видеть его деньги (платежи, чек, возврат, ручная смена оплаты) можно, только если свои **все**
  позиции: сумму заказа нельзя разделить между складами. Смешанный заказ обрабатывает админ без ограничения.

### Часть 17. Надёжность

| Метод и путь | Право | Что изменилось |
|---|---|---|
| `GET /api/store/products/{slug}` | вошедший | считает просмотр покупателя |
| `GET /api/admin/reports/conversion[/export]` | `reports.sales` (+ `reports.export`) | показатели и таблица по просмотрам |
| `GET /api/courier/route`, `PUT /api/courier/route/order` | курьер | поле `distanceSource` |
| `GET /api/store/orders/{id}/tracking` | покупатель | ETA считается через `IRouteProvider`, формат прежний |
| `GET /health/live`, `/health/ready`, `/health` | без токена | `ready` проверяет и миграции |
| все запросы | — | заголовок `X-Correlation-Id` |
| вход, коды, обновление токена | — | три раздельных лимита |

Новая таблица `product_views` (миграция `ProductViews`, обратимая: откат удаляет таблицу вместе с накопленными
просмотрами). Скрипты `scripts/backup.ps1`, `scripts/restore.ps1` — описаны в `README.md`.

### Часть 18. Проверка снаружи

`docker compose up` поднимает API и БД · `.github/workflows/ci.yml` (бэкенд, фронтенд, Docker) заменил `backend-ci.yml`.

## 2. Контракты для фронтенда

Ошибки — прежний ProblemDetails, код в поле `code`.

### Зоны

`GET /api/admin/zones` → массив:

```json
{ "id": "…", "name": "Центр", "price": 15, "freeFrom": 300, "minOrderAmount": 50, "expressEnabled": true,
  "isActive": true, "districts": ["Сино"], "polygonGeoJson": "{\"type\": \"Polygon\", …}" }
```

`PUT /api/admin/zones/{id}` — то же тело без `id`. Это **полная замена**: не переданные `polygonGeoJson` и `districts`
очищаются. `polygonGeoJson` может вернуться с другими пробелами и порядком ключей (хранится в `jsonb`).

`ZoneDto` содержал оба поля и до этой работы (с первого коммита), и форма на их основе контур не стирает. Если у вас
список приходит без них, запущена старая сборка API — перезапустите её. Предупреждение в `ZonesPage.tsx` про это
можно оставить как защиту.

Коды: `bad_zone` (400), `out_of_zone` (403), `zone_in_use` (409).

### Дашборд

`GET /api/admin/dashboard?from=2026-11-12&to=2026-12-11` (по умолчанию 30 дней, не больше года).

```json
{
  "from": "…Z", "to": "…Z", "currency": "TJS",
  "orders": 12, "delivered": 8, "cancelled": 1, "notDelivered": 0,
  "byStatus": [ { "status": "Confirmed", "count": 3 }, { "status": "Delivered", "count": 8 } ],
  "revenue": 4520.00, "averageCheck": 565.00, "onTimeShare": 0.875,
  "days": [ { "date": "2026-12-10", "orders": 2, "delivered": 1, "revenue": 790.00 } ],
  "topProducts": [ { "productId": "…", "name": "…", "quantity": 4, "revenue": 3160.00 } ],
  "problemOrders": [ { "id": "…", "number": 105, "status": "NotDelivered", "reason": "not_delivered",
                       "createdAt": "…Z", "dueAt": null } ],
  "couriersOnShift": [ { "id": "…", "name": "…", "status": "Free", "activeOrders": 0 } ],
  "lowStock": [ { "variantId": "…", "productId": "…", "product": "…", "variant": "…", "sku": "…",
                  "warehouseId": "…", "warehouse": "…", "available": 2, "threshold": 5 } ],
  "pendingReviews": 3
}
```

| Поле | Смысл | Когда `null` |
|---|---|---|
| `orders`, `delivered`, `cancelled`, `notDelivered` | по дате оформления в периоде; `delivered` включает частичную доставку | — |
| `byStatus` | только статусы, которые встречаются, в порядке `OrderStatus` | — |
| `revenue` | по дате вручения, за вычетом возвратов | без `reports.finance` |
| `averageCheck` | `revenue` / вручённые за период | без `reports.finance` или вручений нет |
| `onTimeShare` | доля 0…1 вручённых вовремя среди заказов со сроком | таких заказов нет |
| `days[]` | по каждому дню периода (сутки Душанбе) | `revenue` — без `reports.finance` |
| `topProducts[]` | до 10 по числу вручённых штук | `revenue` — без `reports.finance` |
| `problemOrders[]` | до 50, не зависят от периода; `reason`: `not_delivered`, `overdue`, `not_accepted`, `unpaid` | `dueAt` — без срока |
| `couriersOnShift` | | без `couriers.view` |
| `lowStock` | остаток не выше порога, до 50 | без `stock.view` |
| `pendingReviews` | | без `reviews.moderate` |

`OrderStatus`: `Created`, `AwaitingPayment`, `Paid`, `Confirmed`, `Assembling`, `ReadyForDelivery`, `AssignedToCourier`,
`PickedUp`, `OnTheWay`, `Delivered`, `PartiallyDelivered`, `NotDelivered`, `Cancelled`, `Returned`.
`CourierStatus`: `OffShift`, `Free`, `Busy`, `Break`.

Админу с ограничением по складам или категориям `revenue`, `days[].revenue` и `topProducts` считаются **только по своим
позициям**, без доставки, скидок на заказ и возвратов. Код ошибки: `bad_period` (400).

### Отзывы

`GET /api/admin/reviews?status=Pending&page=1&pageSize=30`. `ReviewStatus` — ровно три значения:

| Значение | Смысл |
|---|---|
| `Pending` | ждёт модерации (новый или изменённый покупателем) |
| `Published` | опубликован |
| `Rejected` | отклонён, причина в `rejectReason` |

**Статуса `Hidden` в коде нет**: скрыть опубликованный отзыв — отклонить его
(`POST /api/admin/reviews/{id}/moderate {"approve": false, "reason": "…"}`). Параметра нет или он пуст — все статусы.
Неизвестное значение — `400 bad_status`. Ответ: `{items: [{id, productId, productName, userId, userName, rating, text,
status, rejectReason, createdAt, photoUrls}], total, page, pageSize}`.

### Маршрут курьера

Ответ `GET /api/courier/route`:

```json
{ "isManual": false, "distanceSource": "straight",
  "stops": [ { "position": 1, "orderId": "…", "number": 105, "status": "AssignedToCourier", "addressText": "…",
               "lat": 38.57, "lng": 68.78, "slotDate": null, "slotFrom": null, "slotTo": null, "dueAt": null,
               "distanceFromPreviousMeters": 1420, "etaAt": "…Z", "isLate": false } ] }
```

`distanceSource`: `road` — расстояния и время от сервиса маршрутов, `straight` — по прямой (по умолчанию и при сбое
сервиса). Порядок объезда в обоих случаях выбирается по прямой.

### Просмотры и конверсия

Просмотр засчитывается покупателю при успешном `GET /api/store/products/{slug}`. Сессия: заголовок `X-Session-Id`
(16–64 символа `A–Z a–z 0–9 _ -`) или cookie `ws_vid`, которую сервер выдаёт сам (`HttpOnly`, `SameSite=Lax`,
`Path=/api/store`, до закрытия браузера). Веб-фронту ничего делать не нужно: запросы идут с `credentials: 'include'`
через тот же origin. Если API окажется на другом домене или это мобильное приложение — передавайте заголовок.

В базе — товар, хеш сессии, день, счётчик. Пользователя, адреса и устройства нет.

В `reports/conversion` добавлены показатели `productViews`, `viewSessions`, `ordersPerSession` и таблица `products`:
`{productId, product, views, sessions, orders, rate}`, до 200 строк. `rate` — заказов с этим товаром на 100 сессий.
Это суммарное сравнение, а не путь одного человека, поэтому `rate` может быть больше 100.

### Лимиты и корреляционный id

| Лимит (в минуту с IP) | Маршруты | Настройка |
|---|---|---|
| 5 | `otp/send`, `orders/phone-code`, `email/send-code`, `password/forgot` | `RateLimits__OtpPerMinute` |
| 10 | `register`, `login`, `otp/verify`, `2fa/*`, `email/confirm`, `password/reset` | `RateLimits__AuthPerMinute` |
| 30 | `refresh` | `RateLimits__RefreshPerMinute` |

Превышение — `429`, `code: "too_many_requests"`, заголовок `Retry-After` (секунды). Паузы на конкретный номер
(`otp_cooldown`, `otp_rate_limited`) и блокировка входа при переборе пароля работают как раньше.

Каждый ответ содержит `X-Correlation-Id`; можно прислать свой (8–64 символа `A–Z a–z 0–9 . _ -`). Показывайте его в
сообщении об ошибке: по нему запрос находится в журнале.

### Новые коды и ответы

| Код | HTTP | Когда |
|---|---|---|
| `out_of_scope` | 403 | заказ или позиция вне складов и категорий админа |
| `bad_status` | 400 | неизвестный статус отзыва |
| `too_many_requests` | 429 | превышен лимит запросов |

Заказ вне зоны, как и раньше, — `403` с кодом `forbidden`.

## 3. Проверки

- `dotnet build`: 0 ошибок, 3 прежних предупреждения. Сборка и тесты запускались после каждого пункта.
- Тесты на PostgreSQL 18: **451 из 451** (доменные 63, юнит 266, архитектурные 7, API 108, интеграционные 7).
  Без PostgreSQL и Docker интеграционные пропускаются.
- Уязвимых пакетов нет (`dotnet list package --vulnerable`).
- Миграция `ProductViews`: накат, откат и повторный накат на пустой временной базе.
- `backup.ps1` → `restore.ps1` на временном кластере: таблицы и строки на месте; повторное восстановление в непустую
  базу, недопустимое имя и отсутствующий файл отклоняются.
- Опубликованная сборка API с окружением из `docker-compose.yml` (среда Production, пустая база): миграции применились,
  `/health/ready` — `200`, вход и новые ответы работают.
- Фронтенд из последнего коммита (копия вне репозитория): `npm ci`, `npm run build`, `npm test` — 94 из 94.
  Незакоммиченные изменения фронта не проверялись.

### Docker — не проверено

На этой машине нет Docker: `docker compose up` и сборка образа **не запускались**. Проверить:

```bash
cd backend
# .env рядом с docker-compose.yml: JWT_KEY (≥ 32), SUPERADMIN_EMAIL, SUPERADMIN_PASSWORD (≥ 12)
docker compose up -d --build --wait
curl -i http://localhost:5080/health/ready     # 200 Healthy
docker compose ps                              # postgres и api — healthy
```

Подробнее — `docs/DEPLOY.md`. Это же делает задание `docker` в CI. Изменилось поведение: `docker compose up -d` теперь
поднимает и API; только базу для `dotnet run` — `docker compose up -d postgres`.

### CI — не проверено на GitHub

`ci.yml` проверен только как YAML; его шаги для бэкенда и фронтенда повторены локально на Windows, а на `ubuntu-latest`
не запускались. Статус прошлого прогона тоже неизвестен (`gh` не установлен). Проверить: после push открыть вкладку
Actions — должны пройти `backend`, `frontend`, `docker`.

Сохранённых секретов workflow не использует; пароли стенда в задании `docker` генерируются на время прогона. Всё, что
понадобится добавить (например, публикация образа), берётся из GitHub Secrets.

## 4. Что не проверено вживую: что настроить и какие ключи нужны

Ключи задаются переменными окружения или в `appsettings.Local.json`. В репозиторий их не добавляйте.

### SMS — нужен код и договор

Настоящей отправки нет: есть только `Sms__Provider=log`. Без него вход по SMS, код для дорогого заказа и
SMS-уведомления возвращают ошибку.

1. Выбрать SMS-провайдера с доставкой по Таджикистану, получить логин или API-ключ и согласовать имя отправителя.
2. Реализовать `ISmsSender` (один метод `SendAsync(phone, text)`) и зарегистрировать в `DependencyInjection`.
3. Добавить настройки, например `Sms__Provider=<имя>`, `Sms__ApiKey`, `Sms__Sender` — сейчас код их не читает.
4. Проверить: вход по коду на настоящий номер.

### Телефония (подменные номера) — нужен код и договор

Стоит заглушка: отдаёт номер из `PhoneMasking__ProxyNumber` и добавочный, звонки **не соединяет**.

1. Договор с оператором или сервисом, умеющим подменные номера: id аккаунта, API-токен, пул номеров.
2. Реализовать `IPhoneMasking.CreateSessionAsync(orderId, fromPhone, toPhone)` и заменить регистрацию заглушки.
3. Проверить: звонок курьера покупателю и обратно, номера друг другу не видны.

### Платёжный провайдер — настройки и подгонка адаптера

| Переменная | Что это |
|---|---|
| `Payments__Provider=gateway` | включить адаптер |
| `Payments__Gateway__BaseUrl` | адрес API провайдера, только HTTPS |
| `Payments__Gateway__ApiKey` | секретный ключ (уходит как `Authorization: Bearer`) |
| `Payments__Gateway__MerchantId` | id магазина, если нужен (`X-Merchant-Id`) |
| `Payments__Gateway__WebhookSecret` | секрет подписи вебхука |
| `Payments__Gateway__ReturnUrl` | страница возврата покупателя, можно с `{orderId}` |

1. Сверить `GatewayPayments.cs` с документацией банка: это **образец** (`POST payments`, `…/capture`, `…/cancel`,
   `GET payments/{id}`, возвраты). Пути, поля и подпись почти наверняка придётся поправить.
2. В кабинете провайдера указать вебхук `https://<домен>/api/payments/webhook/gateway`. Ожидается заголовок
   `X-Gateway-Signature: t=<unix>,v1=<hex HMAC-SHA256(t + "." + тело)>`, события `payment.waiting_for_capture`,
   `payment.succeeded`, `payment.canceled`, номер заказа в `object.metadata.order_id`.
3. В песочнице проверить: оплату, списание при вручении, отмену холда, частичный и полный возврат, сверку в
   финансовом отчёте.

### Web Push — настройки и работа на фронте

| Переменная | Что это |
|---|---|
| `Push__Vapid__Subject` | `mailto:` или `https:` для связи |
| `Push__Vapid__PublicKey`, `__PrivateKey` | пара ключей: `npx web-push generate-vapid-keys` |

Сайт должен открываться по HTTPS. **Во фронтенде нет service worker и подписки**: нужно получить ключ
`GET /api/me/push-subscriptions/key`, вызвать `pushManager.subscribe` и отправить результат в
`POST /api/me/push-subscriptions`. Проверить: уведомление о статусе заказа в Chrome, Firefox и Safari.

### Остальное

| Что | Что нужно |
|---|---|
| Письма | `Email__Provider=smtp`, `Email__Smtp__Host`, `__Port`, `__User`, `__Password` (для Gmail — пароль приложения), `__From` |
| Сервис маршрутов | `Routing__Provider=osrm`, `Routing__BaseUrl` (свой OSRM — без ключа) или `Routing__ApiKey` внешнего сервиса; для Mapbox ещё `Routing__PathTemplate=directions/v5/mapbox/{profile}/{coordinates}`. Проверен только на подставных ответах |
| Redis | `Redis__ConnectionString`; проверить на двух живых экземплярах |

## 5. Что не сделано и риски

- **Область склада и категорий действует не везде.** Не фильтруются: список отзывов и `pendingReviews`, брошенные
  корзины, воронка регистраций, выплаты курьерам и наличные в отчёте по курьерам (только по зонам), число активных
  заказов у курьера. SignalR-событие `orderChanged` приходит такому админу по всем заказам его зон (id, номер, статус;
  открыть чужой заказ он не может).
- **`product_views` не чистится**: строка на товар, сессию и день. Правило хранения — ваше решение, удаление без вашей
  команды не делается. Cookie `ws_vid` обезличена, но может требовать упоминания в политике сайта.
- Лимиты запросов считаются в памяти каждого экземпляра: при двух экземплярах они вдвое мягче. За прокси задайте
  `ForwardedHeaders__KnownNetworks__0`, иначе все клиенты делят один лимит.
- Пауза после сбоя сервиса маршрутов и кэш — тоже на экземпляр; маршрут длиннее 25 точек считается по прямой.
- В `appsettings.json` и `docker-compose.yml` остаётся пароль локальной базы по умолчанию (`shop_dev_password`),
  заведённый раньше. На сервере задайте свой `ConnectionStrings__Default` и `POSTGRES_PASSWORD`; если правило «паролей
  в репозитории нет» должно быть строгим, значение по умолчанию надо убрать.
