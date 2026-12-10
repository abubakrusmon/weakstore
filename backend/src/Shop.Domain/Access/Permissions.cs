namespace Shop.Domain.Access;

public sealed record PermissionInfo(string Code, string Module, string Description);

/// <summary>Все права системы. Формат кода: модуль.действие.</summary>
public static class Permissions
{
    public static class Orders
    {
        public const string View = "orders.view";
        public const string Edit = "orders.edit";
        public const string Cancel = "orders.cancel";
        public const string AssignCourier = "orders.assign_courier";
        public const string ChangeStatusManual = "orders.change_status_manual";
    }

    public static class Payments
    {
        public const string View = "payments.view";
        public const string Refund = "payments.refund";
        public const string ChangeStatusManual = "payments.change_status_manual";
    }

    public static class Products
    {
        public const string View = "products.view";
        public const string Create = "products.create";
        public const string Edit = "products.edit";
        public const string Delete = "products.delete";
        public const string Import = "products.import";
        public const string ManageCategories = "categories.manage";
        public const string EditPrices = "prices.edit";
    }

    public static class Stock
    {
        public const string View = "stock.view";
        public const string Adjust = "stock.adjust";
        public const string Inventory = "stock.inventory";
    }

    public static class Delivery
    {
        public const string ManageZones = "delivery.zones.manage";
        public const string ManageSlots = "delivery.slots.manage";
    }

    public static class Couriers
    {
        public const string View = "couriers.view";
        public const string Manage = "couriers.manage";
        public const string Tariffs = "couriers.tariffs";
        public const string Payouts = "couriers.payouts";
        public const string Chat = "couriers.chat";
    }

    public static class Marketing
    {
        public const string ManagePromo = "promo.manage";
        public const string ManageDiscounts = "discounts.manage";
        public const string ManageBonuses = "bonuses.manage";
        public const string ManageBanners = "banners.manage";
    }

    public static class Customers
    {
        public const string View = "customers.view";
        public const string Block = "customers.block";
        public const string ViewPersonalData = "customers.view_personal_data";
    }

    public static class Content
    {
        public const string ModerateReviews = "reviews.moderate";
        public const string ManagePages = "pages.manage";
        public const string ManageTemplates = "templates.manage";
    }

    public static class Reports
    {
        public const string Sales = "reports.sales";
        public const string Delivery = "reports.delivery";
        public const string Finance = "reports.finance";
        public const string Export = "reports.export";
    }

    public static readonly IReadOnlyList<PermissionInfo> All =
    [
        new(Orders.View, "Заказы", "Просмотр заказов"),
        new(Orders.Edit, "Заказы", "Редактирование заказов"),
        new(Orders.Cancel, "Заказы", "Отмена заказов"),
        new(Orders.AssignCourier, "Заказы", "Назначение курьеров на заказы"),
        new(Orders.ChangeStatusManual, "Заказы", "Ручная смена любого статуса заказа"),

        new(Payments.View, "Платежи", "Просмотр платежей"),
        new(Payments.Refund, "Платежи", "Возврат денег клиенту"),
        new(Payments.ChangeStatusManual, "Платежи", "Ручная смена статуса оплаты"),

        new(Products.View, "Каталог", "Просмотр товаров в админке"),
        new(Products.Create, "Каталог", "Создание товаров"),
        new(Products.Edit, "Каталог", "Редактирование товаров"),
        new(Products.Delete, "Каталог", "Удаление товаров"),
        new(Products.Import, "Каталог", "Импорт и экспорт товаров"),
        new(Products.ManageCategories, "Каталог", "Управление категориями"),
        new(Products.EditPrices, "Каталог", "Изменение цен"),

        new(Stock.View, "Склад", "Просмотр остатков"),
        new(Stock.Adjust, "Склад", "Приход и списание товара"),
        new(Stock.Inventory, "Склад", "Инвентаризация"),

        new(Delivery.ManageZones, "Доставка", "Управление зонами доставки"),
        new(Delivery.ManageSlots, "Доставка", "Управление слотами доставки"),

        new(Couriers.View, "Курьеры", "Просмотр курьеров"),
        new(Couriers.Manage, "Курьеры", "Создание и редактирование курьеров"),
        new(Couriers.Tariffs, "Курьеры", "Тарифы оплаты курьеров"),
        new(Couriers.Payouts, "Курьеры", "Выплаты курьерам"),
        new(Couriers.Chat, "Курьеры", "Чат с курьерами"),

        new(Marketing.ManagePromo, "Маркетинг", "Управление промокодами"),
        new(Marketing.ManageDiscounts, "Маркетинг", "Управление скидками и акциями"),
        new(Marketing.ManageBonuses, "Маркетинг", "Управление бонусной программой"),
        new(Marketing.ManageBanners, "Маркетинг", "Управление баннерами"),

        new(Customers.View, "Покупатели", "Просмотр покупателей"),
        new(Customers.Block, "Покупатели", "Блокировка покупателей"),
        new(Customers.ViewPersonalData, "Покупатели", "Просмотр телефонов и адресов без маскирования"),

        new(Content.ModerateReviews, "Контент", "Модерация отзывов"),
        new(Content.ManagePages, "Контент", "Управление страницами"),
        new(Content.ManageTemplates, "Контент", "Шаблоны уведомлений"),

        new(Reports.Sales, "Отчёты", "Отчёты по продажам"),
        new(Reports.Delivery, "Отчёты", "Отчёты по доставке"),
        new(Reports.Finance, "Отчёты", "Финансовые отчёты"),
        new(Reports.Export, "Отчёты", "Экспорт отчётов в Excel"),
    ];

    private static readonly HashSet<string> AllCodes = All.Select(p => p.Code).ToHashSet();

    public static bool IsValid(string code) => AllCodes.Contains(code);
}
