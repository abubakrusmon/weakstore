using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Marketing;
using Shop.Application.Features.Notifications;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Shop.Domain.Access;

namespace Shop.Application.Features.Orders;

public sealed record OrderItemDto(Guid VariantId, string Sku, string Name, decimal UnitPrice, int Quantity, int DeliveredQuantity, decimal LineTotal, Guid Id);
public sealed record OrderHistoryDto(OrderStatus Status, Guid ChangedBy, string? Comment, DateTime CreatedAt);

public sealed record OrderDto(
    Guid Id, long Number, OrderStatus Status, DeliveryType DeliveryType, PaymentMethod PaymentMethod, PaymentStatus PaymentStatus,
    string ContactName, string ContactPhone, string? AddressText, string? Comment,
    decimal Subtotal, decimal Discount, decimal DeliveryPrice, decimal Total, Guid? CourierId,
    DateTime CreatedAt, string? DeliveryCode, IReadOnlyList<OrderItemDto> Items, IReadOnlyList<OrderHistoryDto> History);

internal static class OrderMapper
{
    public static OrderDto ToDto(Order o, bool showDeliveryCode, bool maskPersonal)
    {
        var showCode = showDeliveryCode && o.Status is OrderStatus.AssignedToCourier or OrderStatus.PickedUp or OrderStatus.OnTheWay;
        return new OrderDto(
            o.Id, o.Number, o.Status, o.DeliveryType, o.PaymentMethod, o.PaymentStatus,
            o.ContactName,
            maskPersonal ? PersonalData.MaskPhone(o.ContactPhone) : o.ContactPhone,
            maskPersonal ? PersonalData.MaskAddress(o.AddressText) : o.AddressText,
            o.Comment, o.Subtotal, o.Discount, o.DeliveryPrice, o.Total, o.CourierId, o.CreatedAt,
            showCode ? o.DeliveryCode : null,
            o.Items.Select(i => new OrderItemDto(i.VariantId, i.Sku, i.NameSnapshot, i.UnitPrice, i.Quantity, i.DeliveredQuantity, i.LineTotal, i.Id)).ToList(),
            o.History.OrderBy(h => h.CreatedAt).Select(h => new OrderHistoryDto(h.Status, h.ChangedBy, h.Comment, h.CreatedAt)).ToList());
    }
}

/// <summary>
/// Оформление заказа. Адрес — из личного кабинета (AddressId) или новый (AddressText). Телефон получателя — +992XXXXXXXXX.
/// SlotId — окно доставки. PhoneCode нужен для дорогих заказов с оплатой курьеру. IdempotencyKey приходит из заголовка Idempotency-Key.
/// </summary>
public sealed record CheckoutCommand(
    DeliveryType DeliveryType, PaymentMethod PaymentMethod, string ContactName, string ContactPhone,
    string? AddressText, double? Lat, double? Lng, string? Comment, Guid? SlotId, Guid? ZoneId,
    Guid? AddressId = null, string? PhoneCode = null, string? IdempotencyKey = null);

/// <summary>PaymentUrl — куда отправить покупателя при онлайн-оплате. Если платёжный сервис недоступен, PaymentUrl пуст, а PaymentError объясняет причину (оплату можно повторить через /pay).</summary>
public sealed record CheckoutResult(OrderDto Order, string? PaymentUrl, string? PaymentError = null);

/// <summary>Код подтверждения телефона для дорогих заказов. Хранится как OtpCode, но с отдельным «солёным» хешем, чтобы не путать с кодом входа.</summary>
internal static class OrderPhoneCode
{
    public static string Hash(ITokenService tokens, Guid userId, string phone, string code) => tokens.HashToken($"order:{userId}:{phone}:{code}");

    public static bool IsTajik(string? phone) => phone is not null && phone.StartsWith("+992", StringComparison.Ordinal);
}

public sealed class CheckoutHandler(
    IAppDbContext db, ICurrentUser current, PaymentService payments, OrderStatusService statuses,
    IDeliveryZoneChecker zoneChecker, ITokenService tokens) : IHandler<CheckoutCommand, CheckoutResult>
{
    public async Task<Result<CheckoutResult>> Handle(CheckoutCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } userId) return Errors.Unauthorized("Для оформления заказа войдите в аккаунт.");
        var highValueThreshold = await db.NumberAsync(SettingKeys.HighValueThreshold, ct, payments.Options.HighValueThreshold);

        // 0. Данные получателя
        if (string.IsNullOrWhiteSpace(c.ContactName)) return Errors.Validation("Укажите имя получателя.", "contact_name_required");
        var phone = PhoneNormalizer.Normalize(c.ContactPhone);
        if (!OrderPhoneCode.IsTajik(phone)) return Errors.Validation("Укажите телефон получателя в формате +992XXXXXXXXX.", "bad_phone");
        if (!Enum.IsDefined(c.PaymentMethod)) return Errors.Validation("Неизвестный способ оплаты.", "bad_payment_method");

        // 1. Идемпотентность: повтор с тем же ключом возвращает тот же заказ и ничего не создаёт и не списывает.
        var key = string.IsNullOrWhiteSpace(c.IdempotencyKey) ? null : c.IdempotencyKey.Trim();
        if (key is { Length: > 100 }) return Errors.Validation("Idempotency-Key слишком длинный (максимум 100 символов).", "bad_idempotency_key");
        var requestHash = Hash(c, phone!);
        if (key is not null)
        {
            var previous = await db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(r => r.UserId == userId && r.Key == key, ct);
            if (previous is not null)
            {
                if (previous.RequestHash != requestHash)
                    return Errors.Conflict("Этот Idempotency-Key уже использован для другого заказа.", "idempotency_key_reused");
                var existing = await db.Orders.AsNoTracking().Include(o => o.Items).Include(o => o.History).FirstOrDefaultAsync(o => o.Id == previous.OrderId, ct);
                if (existing is not null) return new CheckoutResult(OrderMapper.ToDto(existing, true, false), null);
            }
        }

        var cart = await db.Carts.Include(x => x.Items).FirstOrDefaultAsync(x => x.UserId == userId, ct);
        var selected = cart?.Items.Where(i => i.IsSelected).ToList() ?? [];
        if (cart is null || selected.Count == 0) return Errors.Validation("В корзине нет выбранных товаров.", "cart_empty");

        // 1. Актуальные цены и остатки
        var variantIds = selected.Select(i => i.VariantId).ToList();
        var variants = await db.ProductVariants.Where(v => variantIds.Contains(v.Id) && v.IsActive).ToListAsync(ct);
        var productIds = variants.Select(v => v.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id) && p.Status == ProductStatus.Published).ToDictionaryAsync(p => p.Id, ct);
        var stocks = await db.Stocks.Where(s => variantIds.Contains(s.VariantId)).ToListAsync(ct);

        foreach (var item in selected)
        {
            var variant = variants.FirstOrDefault(v => v.Id == item.VariantId);
            if (variant is null || !products.ContainsKey(variant.ProductId))
                return Errors.Conflict("Один из товаров больше недоступен. Обновите корзину.", "item_unavailable");
            var available = stocks.Where(s => s.VariantId == item.VariantId).Sum(s => s.Available);
            if (item.Quantity > available)
                return Errors.Conflict($"Товара «{products[variant.ProductId].Name}» осталось {Math.Max(0, available)} шт.", "not_enough_stock");
        }

        var book = await new PricingService(db).LoadAsync(ct);
        decimal PriceOf(Guid variantId)
        {
            var v = variants.First(x => x.Id == variantId);
            return book.For(products[v.ProductId], v).Price;
        }
        var subtotal = selected.Sum(i => PriceOf(i.VariantId) * i.Quantity);
        var lines = selected.Select(i =>
        {
            var v = variants.First(x => x.Id == i.VariantId);
            return new PromoLine(v.ProductId, products[v.ProductId].CategoryId, PriceOf(i.VariantId) * i.Quantity);
        }).ToList();

        // 2. Адрес, зона, слот и стоимость доставки
        DeliveryZone? zone = null;
        DeliverySlot? slot = null;
        decimal deliveryPrice = 0;
        var addressText = c.AddressText;
        var lat = c.Lat;
        var lng = c.Lng;

        if (c.DeliveryType == DeliveryType.Courier)
        {
            if (c.AddressId is { } addressId)
            {
                var saved = await db.Addresses.AsNoTracking().FirstOrDefaultAsync(a => a.Id == addressId && a.UserId == userId, ct);
                if (saved is null) return Errors.NotFound("Адрес не найден в вашем личном кабинете.", "address_not_found");
                addressText = saved.Text; lat = saved.Lat; lng = saved.Lng;
            }
            if (string.IsNullOrWhiteSpace(addressText)) return Errors.Validation("Укажите адрес доставки.", "address_required");

            if (c.SlotId is { } slotId)
            {
                slot = await db.DeliverySlots.FirstOrDefaultAsync(s => s.Id == slotId, ct);
                if (slot is null) return Errors.NotFound("Слот доставки не найден.");
                if (!slot.HasFreePlaces) return Errors.Conflict("В выбранном слоте нет мест.", "slot_full");
                if (slot.Date.ToDateTime(slot.From, DateTimeKind.Utc) < DateTime.UtcNow.AddHours(-12))
                    return Errors.Conflict("Выбранный слот уже прошёл.", "slot_expired");
            }

            var checkedZone = await zoneChecker.CheckAsync(new ZoneCheckRequest(addressText, lat, lng, slot?.ZoneId ?? c.ZoneId), ct);
            if (!checkedZone.IsSuccess) return checkedZone.Error!;
            zone = checkedZone.Value!;
            if (subtotal < zone.MinOrderAmount) return Errors.Validation($"Минимальная сумма заказа для доставки — {zone.MinOrderAmount:0.##} сомони.", "min_order");

            deliveryPrice = zone.CalculatePrice(subtotal);
        }

        // 3. Промокод и бонусные баллы
        decimal discount = 0;
        Guid? promoId = null;
        PromoEvaluation? applied = null;
        if (cart.PromoCode is not null)
        {
            applied = await new PromoService(db).EvaluateAsync(cart.PromoCode, userId, lines, await CategoryTree.LoadAsync(db, ct), ct);
            if (applied.Error is not null) return Errors.Conflict(applied.Error, "promo_invalid");
            discount = applied.Discount;
            if (applied.FreeDelivery) deliveryPrice = 0;
            promoId = applied.Promo!.Id;
        }

        var bonuses = new BonusService(db);
        var bonusSettings = await bonuses.GetSettingsAsync(ct);
        var bonusBalance = await bonuses.GetBalanceAsync(userId, ct);
        var bonusSpent = BonusService.MaxSpendable(bonusSettings, bonusBalance, cart.BonusToSpend, subtotal - discount);
        discount += bonusSpent;

        // 3a. Дорогие заказы: онлайн-оплата (холд) либо подтверждение телефона кодом. Наличными без проверки — нельзя.
        var total = Math.Max(0, subtotal - discount) + deliveryPrice;
        OtpCode? phoneCode = null;
        if (total > highValueThreshold && c.PaymentMethod != PaymentMethod.Online)
        {
            var verified = await VerifyPhoneAsync(userId, phone!, c.PhoneCode, ct);
            if (verified.Error is not null) { await db.SaveChangesAsync(ct); return verified.Error; } // сохраняем счётчик неверных попыток
            phoneCode = verified.Code;
        }

        applied?.Promo?.RegisterUse();

        // 4. Заказ + резерв товара (по складам, пока не наберём нужное количество)
        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        Order order;
        try
        {
            order = Order.Create(userId, c.DeliveryType, c.PaymentMethod, c.ContactName, phone!,
                addressText, lat, lng, c.Comment, zone?.Id, slot?.Id, subtotal, discount, deliveryPrice, promoId, code);

            foreach (var item in selected)
            {
                var variant = variants.First(v => v.Id == item.VariantId);
                var left = item.Quantity;
                foreach (var stock in stocks.Where(s => s.VariantId == item.VariantId && s.Available > 0).OrderByDescending(s => s.Available))
                {
                    if (left == 0) break;
                    var take = Math.Min(left, stock.Available);
                    stock.Reserve(take);
                    order.AddItem(variant.Id, stock.WarehouseId, variant.Sku, $"{products[variant.ProductId].Name} — {variant.Name}", PriceOf(variant.Id), take);
                    left -= take;
                }
            }
            slot?.Book();
            if (slot is not null) order.SetDueAt(StoreTime.SlotToUtc(slot.Date, slot.To));
        }
        catch (DomainException ex) { return Errors.Conflict(ex.Message); }

        db.Orders.Add(order);
        phoneCode?.MarkUsed();
        if (applied?.Promo is { } usedPromo)
            db.PromoUsages.Add(new Domain.Marketing.PromoUsage { PromoCodeId = usedPromo.Id, OrderId = order.Id, UserId = userId, Discount = applied.Discount });
        if (bonusSpent > 0)
        {
            order.RecordBonusSpent(bonusSpent);
            await bonuses.SpendAsync(userId, bonusSpent, order.Id, ct);
        }

        var next = c.PaymentMethod == PaymentMethod.Online ? OrderStatus.AwaitingPayment : OrderStatus.Confirmed;
        var moved = await statuses.ApplyAsync(order, next, userId, null, false, ct);
        if (!moved.IsSuccess) return moved.Error!;

        // Из корзины убираем только оформленные позиции; если корзина пуста — удаляем её.
        foreach (var i in selected) cart.Remove(i.VariantId);
        if (cart.Items.Count == 0) db.Carts.Remove(cart); else { cart.ApplyPromo(null); cart.SetBonusToSpend(0); }

        var payment = payments.NewFor(order);
        db.Payments.Add(payment);
        if (key is not null) db.IdempotencyRecords.Add(IdempotencyRecord.Create(userId, key, requestHash, order.Id));

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (key is not null)
        {
            // Параллельный запрос с тем же ключом успел раньше: второй заказ не создаём.
            return Errors.Conflict("Запрос с этим Idempotency-Key уже обрабатывается. Повторите чуть позже.", "request_in_progress");
        }

        // Номер заказа выдаёт база, поэтому уведомления — после сохранения.
        await new Notifier(db).OrderPlacedAsync(order, ct);
        await db.SaveChangesAsync(ct);

        string? url = null;
        string? paymentError = null;
        if (c.PaymentMethod == PaymentMethod.Online)
        {
            var started = await payments.StartOnlineAsync(order, payment, ct);
            if (started.Success) url = started.PaymentUrl;
            else paymentError = started.Error ?? "Не удалось начать оплату. Повторите попытку позже.";
            await db.SaveChangesAsync(ct);
        }

        return new CheckoutResult(OrderMapper.ToDto(order, showDeliveryCode: true, maskPersonal: false), url, paymentError);
    }

    private async Task<(OtpCode? Code, Error? Error)> VerifyPhoneAsync(Guid userId, string phone, string? code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code))
            return (null, Errors.Validation("Сумма заказа выше порога: подтвердите телефон кодом из SMS или оплатите заказ онлайн.", "phone_verification_required"));

        var now = DateTime.UtcNow;
        var active = (await db.OtpCodes.Where(x => x.Phone == phone && x.Purpose == OtpCode.OrderPurpose && x.UsedAt == null && x.ExpiresAt > now).ToListAsync(ct))
            .Where(x => x.IsActive(now)).OrderByDescending(x => x.CreatedAt).FirstOrDefault();
        if (active is null) return (null, Errors.Validation("Код не найден или просрочен. Запросите новый.", "phone_code_invalid"));

        active.RegisterAttempt();
        var expected = Encoding.UTF8.GetBytes(active.CodeHash);
        var given = Encoding.UTF8.GetBytes(OrderPhoneCode.Hash(tokens, userId, phone, code.Trim()));
        if (!CryptographicOperations.FixedTimeEquals(expected, given))
            return (null, Errors.Validation("Неверный код подтверждения.", "phone_code_invalid"));
        return (active, null);
    }

    private static string Hash(CheckoutCommand c, string phone)
    {
        var raw = string.Join('|', c.DeliveryType, c.PaymentMethod, c.ContactName.Trim(), phone, c.AddressText, c.AddressId, c.Lat, c.Lng,
            c.Comment, c.SlotId, c.ZoneId);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }
}
