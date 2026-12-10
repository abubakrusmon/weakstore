# WeakStore

Интернет-магазин телефонов и аксессуаров с четырьмя панелями: покупатель, курьер, админ и супер-админ.
Учебный проект: backend на .NET, клиентская часть на React.

## Что внутри

| Папка | Что это |
|---|---|
| `backend/` | ASP.NET Core Web API (.NET 10), Clean Architecture, PostgreSQL, EF Core, JWT, SignalR |
| `frontend/` | React 19, TypeScript, Vite, TanStack Query, Vitest |
| `about/` | Техническое задание и материалы |

## Возможности

- Каталог, поиск, корзина, оформление заказа с доставкой курьером, бонусы и промокоды.
- Оплата в два этапа (холд, списание при вручении), возвраты, электронные чеки, идемпотентность запросов.
- Роли и права (RBAC): покупатель, курьер, админ, супер-админ; 2FA для сотрудников; журнал аудита.
- Панель курьера: смена, заказы, подтверждение вручения кодом, приём оплаты, итоги за период.
- Панель админа: заказы, курьеры, товары, склад, промокоды; панель супер-админа: админы и журнал действий.
- Уведомления (SMS, email, push), SignalR для статусов заказов и отслеживания курьера.
- Автотесты: более 380 тестов бэкенда и тесты клиентской части.

## Быстрый запуск

Нужны .NET 10 SDK, Node.js 20+ и PostgreSQL 17.

```bash
# backend
cd backend
dotnet test
dotnet run --project src/Shop.WebApi   # http://localhost:5080

# frontend
cd frontend
npm install
npm run dev                            # http://localhost:5173
```

Для разработки бэкенд может работать на базе в памяти (`Database:Provider = InMemory`, включено в `appsettings.Development.json`)
и с демо-данными. Для PostgreSQL создайте файл `backend/src/Shop.WebApi/appsettings.Local.json` со своей строкой
подключения (он в `.gitignore` и не публикуется) и см. подробности в `backend/README.md`.

> Ключи, пароли и токены в репозиторий не добавляются. Значения в `appsettings.Development.json` — только для локальной разработки.

## Автор

Абубакр Охундадаев, Junior .NET Backend Developer.
