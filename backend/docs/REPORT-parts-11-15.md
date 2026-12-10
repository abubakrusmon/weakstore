# WeakStore: бэкенд, части 11–15

## 1. Что сделано: эндпоинты и права

«курьер», «покупатель», «вошедший», «супер-админ» — по роли, без отдельного права. Для всех новых админских маршрутов есть
проверка 403 (общий тест обходит все `/api/admin` и `/api/superadmin`), изменения пишутся в журнал аудита.

### Часть 11. Доставка+

| Метод и путь | Право |
|---|---|
| `GET /api/admin/delivery/auto-assign`, `GET …/auto-assign/log?orderId&page&pageSize`, `POST …/auto-assign/run` | `orders.assign_courier` |
| `GET /api/admin/orders/{id}/photos`, `GET …/photos/{photoId}` | `orders.view`; сам файл — ещё `customers.view_personal_data` |
| `GET /api/admin/couriers/{id}/schedule?from&to` | `couriers.view` |
| `POST /api/admin/couriers/{id}/schedule`, `PUT`/`DELETE …/schedule/{entryId}` | `couriers.manage` |
| `GET /api/admin/couriers/chats`, `GET`/`POST /api/admin/couriers/{id}/chat` | `couriers.chat` (новое) |
| `GET /api/courier/route`, `PUT /api/courier/route/order` | курьер |
| `POST /api/courier/orders/{id}/photo` | курьер |
| `GET /api/courier/orders/{id}/call-number` | курьер |
| `GET /api/courier/schedule?from&to`, `GET`/`POST /api/courier/chat` | курьер |
| `GET /api/store/orders/{id}/call-courier-number` | покупатель |
| `GET /api/store/orders/{id}/tracking` (добавлен ETA) | покупатель |

Автоназначение выключено по умолчанию, фоновая задача раз в 30 с. Правила: курьер на смене и не на перерыве, свежая
геопозиция, подходящая зона, лимит активных заказов, ограничения по расстоянию и весу для пешего и велосипеда.
Ручное назначение и переназначение работают как раньше.

### Часть 12. Маркетинг и контент

| Метод и путь | Право |
|---|---|
| `GET`, `POST /api/admin/pages`; `GET`, `PUT`, `DELETE /api/admin/pages/{id}` | `pages.manage` |
| `GET /api/admin/notification-templates`; `PUT`, `DELETE …/{key}/{channel}` | `templates.manage` (новое) |
| `GET`, `POST /api/admin/discounts`; `GET`, `PUT`, `DELETE …/{id}` | `discounts.manage` |
| `GET`, `POST /api/admin/banners`; `PUT`, `DELETE …/{id}` | `banners.manage` |
| `GET`, `POST /api/admin/collections`; `PUT`, `DELETE …/{id}` | `banners.manage` |
| `PUT`, `DELETE /api/store/reviews/{id}`; `POST`, `DELETE …/{id}/photos`; `GET /api/store/reviews/mine` | покупатель |
| `GET /api/store/pages`, `GET /api/store/pages/{slug}` | без токена |
| `GET /api/store/banners`, `GET /api/store/collections[/{slug}]` | вошедший |

Уже существовали и не менялись: `GET`/`POST`/`DELETE /api/store/favorites[/{productId}]`, `GET`/`PUT /api/admin/bonuses/settings`
(проценты начисления и списания, срок жизни баллов), `/api/admin/promotions`.

### Часть 13. Отчёты

| Метод и путь | Право |
|---|---|
| `GET /api/admin/reports/{sales\|promo\|abandoned-carts\|conversion}` | `reports.sales` |
| `GET /api/admin/reports/{delivery\|couriers}` | `reports.delivery` |
| `GET /api/admin/reports/{type}/export` (.xlsx) | то же + `reports.export` |
| `GET /api/admin/couriers/payouts`, `…/payouts/export` | `couriers.payouts` |
| `GET /api/superadmin/reports/finance`, `…/finance/export` | супер-админ |

Деньги в отчётах — только с `reports.finance`.

### Часть 14. Импорт, обслуживание, безопасность

| Метод и путь | Право |
|---|---|
| `POST /api/admin/products/import?apply=true` | `products.import`; новые товары — `products.create`, изменения — `products.edit`, цены — `prices.edit` |
| `GET /api/admin/products/export?format=xlsx\|csv` | `products.import` |
| `GET /api/admin/couriers/{id}/locations?from&to&onlySuspicious` | `couriers.view` |
| `GET /api/me/push-subscriptions/key`; `POST`, `DELETE /api/me/push-subscriptions` | вошедший |
| `GET /api/system/status` | без токена |
| `POST /api/payments/webhook/gateway` | подпись провайдера |
| `PUT /api/superadmin/settings` (режим обслуживания, автоназначение, комиссии) | супер-админ |

Также: часы входа, IP и срок аккаунта проверяются на каждом запросе; ограничения по складам действуют на склады, остатки,
движения и номера; по зонам — на зоны, слоты, платежи, курьеров, их координаты, статистику, деньги и отчёты. Блокировка,
смена пароля, прав, ролей и ограничений разрывает открытые соединения SignalR. Redis включается настройкой. Фоновые задачи
защищены advisory-блокировками. Обновлены уязвимые пакеты.

### Часть 15. Выпуск

`/health/live`, `/health/ready` (`/health` сохранён) · `tests/Shop.IntegrationTests` · `tests/Shop.LoadTests` ·
`scripts/backup.sh`, `backup.ps1` · `.github/workflows/backend-ci.yml` · `Dockerfile`, `.dockerignore`,
`docker-compose.yml` · JSON-логи · [DEPLOY.md](DEPLOY.md) · `PLAN.md`.

## 2. Контракты для фронтенда

### Общее

- JSON в camelCase, перечисления строками.
- Даты-время — UTC, ISO 8601 (`2026-05-01T09:30:00Z`). `DateOnly` — `2026-05-01`, `TimeOnly` — `09:30:00` (принимается и `09:30`).
  Смены и слоты — местное время Душанбе. `from`/`to` отчётов — дни по Душанбе.
- Ошибка — ProblemDetails с полем `code`: 400 проверка, 401, 403, 404, 409 конфликт, 503.
- Файлы загружаются `multipart/form-data`, поле `file`. Картинки: JPEG, PNG, WebP до 5 МБ.
- Страницы списков: `{items, total, page, pageSize}`.

### Изменения в старых ответах (важно)

- `CourierOrderDto.contactPhone` теперь **всегда замаскирован**; добавлено `photoCount`. Звонить через `call-number`.
- `CourierAdminDto` и курьер в `/couriers/live`: добавлены `locationAccuracy`, `locationSuspicious`.
- `POST /api/courier/location`: необязательное `accuracy` (метры) — присылайте его.
- Отзывы: `photoUrls[]`; в «моих» ещё `productImageUrl`.
- Тело отзыва редактируется `PUT`; после правки статус снова `Pending`.
- Списки складов, зон, слотов, курьеров и платежей у ограниченного админа отфильтрованы.

### Доставка

```
GET  /api/admin/delivery/auto-assign       → {enabled, maxOrders, waiting}
POST …/auto-assign/run                     → {assigned, noCourier, conflict}
GET  …/auto-assign/log                     → страница {id, orderId, orderNumber, courierId?, courierName?,
                                              outcome: Assigned|NoCourier|Conflict, summary, candidates?, createdAt}
GET  /api/courier/route                    → {isManual, stops:[{position, orderId, number, status, addressText, lat, lng,
                                              slotDate, slotFrom, slotTo, dueAt, distanceFromPreviousMeters, etaAt, isLate}]}
PUT  /api/courier/route/order  {orderIds}  → то же (нужны ровно все активные заказы)
фото (POST …/photo и список админа)        → {id, orderId, courierId, contentType, size, createdAt, url?}
call-number / call-courier-number          → {number, extension?, expiresAt}
график                                     → [{id, courierId, date, from, to, zoneId?, zoneName?, note?}]
     тело POST/PUT                           {date, from, to, zoneId?, note?}
чат: GET ?before=<createdAt>&limit=50      → [{id, courierId, fromStaff, senderName?, text, createdAt, readAt?}]
     POST {text}                           → сообщение
     GET /api/admin/couriers/chats         → [{courierId, courierName, lastText, lastFromStaff, lastAt, unread}]
tracking                                   → прежние поля + {etaAt?, etaMinutes?, etaSource?: "route"|"slot", stopsBefore?}
```

Настройки (строки, `PUT /api/superadmin/settings {values:{…}}`): `delivery.auto_assign_enabled` (0/1),
`delivery.auto_assign_max_orders`, `delivery.location_ttl_minutes`, `delivery.on_foot_max_km`, `delivery.bicycle_max_km`,
`delivery.on_foot_max_kg`, `delivery.bicycle_max_kg`, `payments.commission_percent`, `payments.terminal_commission_percent`,
`system.maintenance` (0/1), `system.maintenance_message`.

### Маркетинг и контент

```
скидка (тело)      {name, percent, startsAt?, endsAt?, categoryIds?, productIds?, isActive?}
скидка (ответ)     + {id, isRunning}
баннер             {title, imageUrl, linkUrl?, sortOrder, startsAt?, endsAt?, isActive?}
подборка           {title, slug, description?, sortOrder, productIds?, isActive?}
страница (тело)    {slug, title, body, isPublished}
/api/store/pages   → [{slug, title}];  /{slug} → {slug, title, body, updatedAt}
шаблон             → {key, channel: Sms|Email|Push, description, title, body, defaultTitle, defaultBody,
                      isCustomized, placeholders[], required[], updatedAt?};  PUT {title, body}
фото отзыва        POST multipart → мой отзыв целиком (не больше 5);  DELETE ?url=<адрес фото>
```

Скидки уже учтены в ценах каталога, корзины и заказа: фронтенд считать ничего не должен.

### Отчёты

```
{type, from, to, currency:"TJS",
 summary:[{key, title, type, value}],
 tables:[{key, title, columns:[{key, title, type}], rows:[{<column.key>: value}]}]}
type: text | number | money | percent | date
```

Рисуйте по описанию колонок: без `reports.finance` денежные колонки и метрики отсутствуют. `from`/`to` необязательны
(30 дней). Экспорт — файл, скачивать запросом с токеном.

```
выплаты → {from, to, currency, totalEarnings,
           couriers:[{courierId, name, phone?, delivered, failed, earnings, cashToHandOver}]}
```

### Импорт

```
POST /api/admin/products/import            предпросмотр; с ?apply=true — применить
→ {applied, rows, productsCreated, variantsCreated, variantsUpdated, unchanged, errors:[{row, column?, message}]}
```

Столбцы: `sku` (обязателен), `product_slug`, `product_name`, `category_slug`, `brand`, `variant_name`, `price`, `old_price`,
`weight_grams`, `status` (Draft|Published|Hidden). Пустая ячейка — «не менять». Любая ошибка отменяет весь файл.
До 5 МБ и 5000 строк; CSV в UTF-8 с `;` или `,`.

### Режим обслуживания, push, координаты

- Покупатели и гости получают `503 {code:"maintenance", detail}` с `Retry-After` на `/api/store`, `/api/account`,
  `/api/avatar`, `/api/me`, `/api/auth/register`, `/hubs`. Вход, сотрудники и курьеры работают.
  `GET /api/system/status → {maintenance, message?}`.
- `GET …/push-subscriptions/key → {publicKey}` (`null` — push не настроен, подписку не предлагать).
  `POST` — то, что вернул `PushSubscription.toJSON()`: `{endpoint, keys:{p256dh, auth}}`. `DELETE` с телом `{endpoint}`,
  вызывайте и при выходе. Service worker получает `{title, body}`.
- `…/locations → [{lat, lng, accuracy?, at, suspicious, reason?: "speed_jump"|"low_accuracy"}]`.

### SignalR

| Хаб | Событие | Поля |
|---|---|---|
| `/hubs/notifications` | `chatMessage` (новое) | `{id, courierId, fromStaff, text, at}` |
| `/hubs/notifications` | `notification` | без изменений |
| `/hubs/tracking` | `courierLocation` диспетчеру | `{courierId, lat, lng, at, suspicious}` |
| `/hubs/tracking` | `courierLocation` покупателю | `{orderId, lat, lng, at}` |
| `/hubs/orders` | `orderChanged` | без изменений |

Сервер может сам закрыть соединение (блокировка, смена прав): переподключайтесь через `withAutomaticReconnect` и при
закрытии с ошибкой стартуйте заново; если новое подключение отклонено, отправляйте на вход. Админ нескольких зон может
получить одно событие дважды — убирайте повторы по `id`.

### Новые коды ошибок

`auto_assign_busy`, `route_mismatch`, `photo_not_allowed`, `image_too_large`, `image_bad_format`, `too_many_images`,
`call_unavailable`, `bad_range`, `date_in_past`, `zone_not_found`, `courier_wrong_zone`, `shift_overlap`, `bad_message`,
`bad_coordinates`, `personal_data_forbidden`, `out_of_zone`, `out_of_scope`, `discount_limit_exceeded`, `slug_taken`,
`template_unknown_placeholder`, `template_missing_placeholder`, `file_too_large`, `bad_file`, `bad_columns`, `bad_format`,
`bad_subscription`, `bad_webhook`, `maintenance`.

## 3. Проверки

`dotnet build`: 0 ошибок, 3 предупреждения (были до этой работы). Уязвимых пакетов нет.

| Набор | Тестов | Прошло |
|---|---|---|
| Domain | 63 | 63 |
| Unit | 259 | 259 |
| Architecture | 7 | 7 |
| API | 97 | 97 (на InMemory и на PostgreSQL 18) |
| Integration (PostgreSQL) | 6 | 6; без PostgreSQL и Docker пропускаются |
| **Всего** | **432** | **432** |

### Нагрузка

NBomber, 60 с, все сценарии одновременно, API в Release, PostgreSQL и генератор на одном ноутбуке (4 логических ядра),
50 товаров.

| Сценарий | Запросов/с | p50, мс | p95, мс | p99, мс | Ошибки |
|---|---|---|---|---|---|
| Список каталога | 100 | 60 | 210 | 337 | 0 |
| Карточка товара | 100 | 57 | 207 | 337 | 0 |
| Поиск | 30 | 61 | 212 | 358 | 0 |
| Корзина: добавить, прочитать, убрать | 30 | 179 | 484 | 770 | 0 |
| Оформление: добавить и заказать | 10 | 141 | 400 | 638 | 16 из 600 |

Ошибки оформления ожидаемы: 12 × `min_order` (дешёвый товар меньше минимальной суммы зоны), 4 × `409` (одновременная
покупка одного остатка).

Узкие места:
- Процессор API: около 3,4 ядра из 4. Каталог делает несколько запросов к базе на каждое обращение, акции и дерево
  категорий читаются заново каждый раз — первые кандидаты на кэш.
- Поиск без точного совпадения перебирает в памяти до 5000 названий, обычный поиск идёт по `LIKE` без индекса.
  На большом каталоге нужен `pg_trgm` или полнотекстовый индекс; на 50 товарах это не проявляется.

Это не прогноз для сервера: машина общая и каталог маленький.

## 4. Что не сделано и риски

**Перед следующим запуском API на вашей базе.** Добавлена миграция `DeliveryPlusMarketingSecurity`. При
`Database:AutoMigrate = true` она применится сама. Сначала снимите копию (`scripts/backup.ps1`). Обновление с прежней
схемы с отзывами проверено тестом на временной базе.

Не проверено (нет нужного окружения): сборка Docker-образа и compose, CI на GitHub, Redis с двумя экземплярами, доставка
Web Push в настоящие браузеры, адаптер платежей с настоящим банком.

Не сделано:
- Телефония для подменных номеров — заглушка. Реальные номера клиенту и курьеру не отдаются, поэтому **позвонить друг
  другу они сейчас не могут**.
- SMS-провайдера нет (`Sms:Provider = log`).
- Конверсия считается от регистрации: посещения не учитываются.
- Маршруты по прямой, без дорог и пробок.
- Мониторинг и оповещения.

Риски и принятые решения:
- Адаптер `gateway` — образец: пути и поля нужно сверить с документацией банка. Ключ идемпотентности возврата случайный:
  после таймаута проверьте состояние у провайдера, прежде чем повторять возврат.
- Ограничения по складам и категориям не фильтруют заказы, платежи и дашборд по выручке — их режет только зона.
- Админ с зонами видит курьера без зон, но не может менять его и принимать у него деньги.
- За прокси без `ForwardedHeaders__KnownNetworks__0` не работают ограничения по IP и общий лимит входа.
- Режим обслуживания доходит до других экземпляров за 5 с; истёкшие часы доступа закрывают соединение SignalR до минуты.
- Фото отзыва доступно по неугадываемой ссылке ещё до модерации.
- Текст статических страниц сервер не очищает: фронтенд обязан экранировать или санировать его при выводе.
- NBomber бесплатен только для личного использования.
- Во время работы был запущен чужой `Shop.WebApi`; я его не останавливал и собирал в отдельную папку. Ему нужен
  перезапуск, чтобы появились новые эндпоинты. Папку `frontend` я не трогал.
