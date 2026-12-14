using Shop.Domain.Common;

namespace Shop.Domain.Orders;

public class Order : Entity
{
    private Order() { }

    /// <summary>Человекочитаемый номер, выдаётся базой данных (sequence).</summary>
    public long Number { get; private set; }
    public Guid UserId { get; private set; }
    public OrderStatus Status { get; private set; }
    public DeliveryType DeliveryType { get; private set; }
    public PaymentMethod PaymentMethod { get; private set; }
    public PaymentStatus PaymentStatus { get; private set; }

    public string ContactName { get; private set; } = default!;
    public string ContactPhone { get; private set; } = default!;
    public string? AddressText { get; private set; }
    public double? Lat { get; private set; }
    public double? Lng { get; private set; }
    public string? Comment { get; private set; }

    public Guid? DeliveryZoneId { get; private set; }
    public Guid? SlotId { get; private set; }

    public decimal Subtotal { get; private set; }
    public decimal Discount { get; private set; }
    public decimal DeliveryPrice { get; private set; }
    public decimal Total { get; private set; }
    public Guid? PromoCodeId { get; private set; }
    /// <summary>Сколько баллов списано в этом заказе (входит в Discount).</summary>
    public int BonusSpent { get; private set; }
    /// <summary>Сколько баллов начислено за этот заказ после доставки.</summary>
    public int BonusAccrued { get; private set; }

    public Guid? CourierId { get; private set; }
    /// <summary>4-значный код, который клиент называет курьеру при получении.</summary>
    public string DeliveryCode { get; private set; } = default!;

    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? DeliveredAt { get; private set; }
    /// <summary>Конец выбранного слота (UTC): по нему считается «доставлено вовремя».</summary>
    public DateTime? DueAt { get; private set; }

    // ---- Ход доставки (сбрасывается при назначении другому курьеру) ----
    public DateTime? CourierAcceptedAt { get; private set; }
    public DateTime? PickedUpAt { get; private set; }
    public DateTime? ArrivedAt { get; private set; }
    /// <summary>Чем клиент фактически расплатился с курьером.</summary>
    public PaymentMethod? CollectedMethod { get; private set; }
    public decimal? CollectedAmount { get; private set; }
    public DateTime? CollectedAt { get; private set; }
    /// <summary>Неверные попытки ввода кода получения (защита от перебора 4 цифр).</summary>
    public int CodeAttempts { get; private set; }
    /// <summary>Место заказа в маршруте курьера, если порядок задан вручную.</summary>
    public int? RoutePosition { get; private set; }
    /// <summary>Защита от гонок: два одновременных действия по заказу не проходят оба.</summary>
    public int Version { get; private set; }

    public const int MaxCodeAttempts = 5;

    public List<OrderItem> Items { get; private set; } = [];
    public List<OrderStatusHistory> History { get; private set; } = [];

    public static Order Create(Guid userId, DeliveryType deliveryType, PaymentMethod paymentMethod,
        string contactName, string contactPhone, string? addressText, double? lat, double? lng, string? comment,
        Guid? zoneId, Guid? slotId, decimal subtotal, decimal discount, decimal deliveryPrice, Guid? promoCodeId,
        string deliveryCode)
    {
        if (string.IsNullOrWhiteSpace(contactName)) throw new DomainException("Укажите имя получателя.");
        if (string.IsNullOrWhiteSpace(contactPhone)) throw new DomainException("Укажите телефон получателя.");
        if (deliveryType == DeliveryType.Courier && string.IsNullOrWhiteSpace(addressText))
            throw new DomainException("Для доставки курьером нужен адрес.");

        var order = new Order
        {
            UserId = userId,
            DeliveryType = deliveryType,
            PaymentMethod = paymentMethod,
            PaymentStatus = PaymentStatus.Pending,
            ContactName = contactName.Trim(),
            ContactPhone = contactPhone.Trim(),
            AddressText = addressText,
            Lat = lat,
            Lng = lng,
            Comment = comment,
            DeliveryZoneId = zoneId,
            SlotId = slotId,
            Subtotal = subtotal,
            Discount = discount,
            DeliveryPrice = deliveryPrice,
            Total = Math.Max(0, subtotal - discount) + deliveryPrice,
            PromoCodeId = promoCodeId,
            DeliveryCode = deliveryCode,
            Status = OrderStatus.Created
        };
        order.AddHistory(OrderStatus.Created, userId, null);
        return order;
    }

    public void RecordBonusSpent(int amount) => BonusSpent = amount;
    public void RecordBonusAccrued(int amount) => BonusAccrued = amount;

    public OrderItem AddItem(Guid variantId, Guid warehouseId, string sku, string name, decimal unitPrice, int quantity)
    {
        var item = new OrderItem
        {
            OrderId = Id,
            VariantId = variantId,
            WarehouseId = warehouseId,
            Sku = sku,
            NameSnapshot = name,
            UnitPrice = unitPrice,
            Quantity = quantity
        };
        Items.Add(item);
        return item;
    }

    /// <summary>
    /// Сколько стоит вручённое: цены позиций (уже с их скидками) плюс доставка, но не больше суммы заказа.
    /// Если вручено всё — сумма заказа. Одна формула для расчёта заранее, списания и кассы курьера.
    /// </summary>
    public decimal AmountFor(Func<OrderItem, int> delivered) =>
        Items.All(i => delivered(i) == i.Quantity) ? Total : Math.Min(Total, Items.Sum(i => i.UnitPrice * delivered(i)) + DeliveryPrice);

    private static readonly Dictionary<OrderStatus, OrderStatus[]> Transitions = new()
    {
        [OrderStatus.Created] = [OrderStatus.AwaitingPayment, OrderStatus.Confirmed, OrderStatus.Cancelled],
        [OrderStatus.AwaitingPayment] = [OrderStatus.Paid, OrderStatus.Cancelled],
        [OrderStatus.Paid] = [OrderStatus.Confirmed, OrderStatus.Cancelled],
        [OrderStatus.Confirmed] = [OrderStatus.Assembling, OrderStatus.Cancelled],
        [OrderStatus.Assembling] = [OrderStatus.ReadyForDelivery, OrderStatus.Cancelled],
        [OrderStatus.ReadyForDelivery] = [OrderStatus.AssignedToCourier, OrderStatus.Delivered, OrderStatus.Cancelled],
        [OrderStatus.AssignedToCourier] = [OrderStatus.PickedUp, OrderStatus.ReadyForDelivery, OrderStatus.Cancelled],
        [OrderStatus.PickedUp] = [OrderStatus.OnTheWay],
        [OrderStatus.OnTheWay] = [OrderStatus.Delivered, OrderStatus.PartiallyDelivered, OrderStatus.NotDelivered],
        [OrderStatus.NotDelivered] = [OrderStatus.AssignedToCourier, OrderStatus.Returned],
    };

    public bool CanTransitionTo(OrderStatus next) =>
        Transitions.TryGetValue(Status, out var allowed) && allowed.Contains(next)
        && !(next == OrderStatus.Delivered && Status == OrderStatus.ReadyForDelivery && DeliveryType != DeliveryType.Pickup);

    public bool IsFinal => Status is OrderStatus.Delivered or OrderStatus.PartiallyDelivered
        or OrderStatus.Cancelled or OrderStatus.Returned;

    /// <summary>Заказ ещё можно отменить покупателю (до передачи курьеру).</summary>
    public bool CanBeCancelledByCustomer => Status is OrderStatus.Created or OrderStatus.AwaitingPayment
        or OrderStatus.Paid or OrderStatus.Confirmed or OrderStatus.Assembling or OrderStatus.ReadyForDelivery;

    /// <summary>Проверяет, что смена статуса допустима, ничего не меняя. Бросает DomainException.</summary>
    public void CheckTransition(OrderStatus next, bool force = false)
    {
        if (!force && !CanTransitionTo(next))
            throw new DomainException($"Нельзя перевести заказ из статуса «{Status}» в «{next}».");
        if (force && IsFinal && next != Status)
            throw new DomainException("Завершённый заказ нельзя перевести в другой статус.");
    }

    public void ChangeStatus(OrderStatus next, Guid changedBy, string? comment = null, bool force = false)
    {
        CheckTransition(next, force);

        Status = next;
        Version++;
        if (next == OrderStatus.PickedUp) PickedUpAt = DateTime.UtcNow;
        if (next is OrderStatus.Delivered or OrderStatus.PartiallyDelivered) DeliveredAt = DateTime.UtcNow;
        if (next == OrderStatus.Paid && PaymentStatus == PaymentStatus.Pending) PaymentStatus = PaymentStatus.Paid;
        AddHistory(next, changedBy, comment);
    }

    /// <param name="handover">Передача заказа, который курьер уже забрал (переназначение из диспетчерской).</param>
    public void AssignCourier(Guid courierId, Guid changedBy, bool handover = false, string? comment = null)
    {
        if (DeliveryType != DeliveryType.Courier) throw new DomainException("Курьера можно назначить только на заказ с доставкой.");
        var inTransit = Status is OrderStatus.PickedUp or OrderStatus.OnTheWay;
        if (!(Status is OrderStatus.ReadyForDelivery or OrderStatus.NotDelivered or OrderStatus.AssignedToCourier || (handover && inTransit)))
            throw new DomainException("Назначить курьера можно на заказ, готовый к выдаче.");
        if (CourierId == courierId && Status == OrderStatus.AssignedToCourier) return;

        var changed = CourierId is not null && CourierId != courierId;
        CourierId = courierId;
        CourierAcceptedAt = null;
        PickedUpAt = null;
        ArrivedAt = null;
        RoutePosition = null;
        CodeAttempts = 0;
        Version++;
        if (Status != OrderStatus.AssignedToCourier)
            ChangeStatus(OrderStatus.AssignedToCourier, changedBy, comment ?? "Назначен курьер", force: inTransit);
        else if (changed)
            AddHistory(Status, changedBy, comment ?? "Переназначен другому курьеру");
    }

    /// <summary>Правка получателя и адреса оператором. После передачи курьеру изменить нельзя.</summary>
    public void EditContact(string contactName, string contactPhone, string? addressText, string? comment)
    {
        if (IsFinal || Status is OrderStatus.PickedUp or OrderStatus.OnTheWay)
            throw new DomainException("Заказ уже у курьера или закрыт: изменить его нельзя.");
        if (string.IsNullOrWhiteSpace(contactName)) throw new DomainException("Укажите имя получателя.");
        if (DeliveryType == DeliveryType.Courier && string.IsNullOrWhiteSpace(addressText))
            throw new DomainException("Для доставки курьером нужен адрес.");

        ContactName = contactName.Trim();
        ContactPhone = contactPhone;
        if (DeliveryType == DeliveryType.Courier && addressText!.Trim() != AddressText)
        {
            AddressText = addressText.Trim();
            Lat = null; // старая точка на карте больше не соответствует адресу
            Lng = null;
        }
        Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        Version++;
    }

    public void SetRoutePosition(int? position) => RoutePosition = position;

    public void Accept()
    {
        if (CourierAcceptedAt is not null) return;
        CourierAcceptedAt = DateTime.UtcNow;
        Version++;
    }

    public void MarkArrived()
    {
        if (Status != OrderStatus.OnTheWay) throw new DomainException("Отметить прибытие можно только по заказу в пути.");
        if (ArrivedAt is not null) return;
        ArrivedAt = DateTime.UtcNow;
        Version++;
    }

    public void RecordCollection(PaymentMethod method, decimal amount)
    {
        CollectedMethod = method;
        CollectedAmount = amount;
        CollectedAt = DateTime.UtcNow;
        Version++;
    }

    public void ClearCollection()
    {
        CollectedMethod = null;
        CollectedAmount = null;
        CollectedAt = null;
        Version++;
    }

    public void RegisterWrongCode()
    {
        CodeAttempts++;
        Version++;
    }

    public void SetDueAt(DateTime? dueAtUtc) => DueAt = dueAtUtc;

    public void MarkPaidOnDelivery() => PaymentStatus = PaymentStatus.Paid;

    public void SetPaymentStatus(PaymentStatus status) => PaymentStatus = status;

    public decimal RefundedAmount { get; private set; }

    public void MarkRefunded(decimal amount)
    {
        RefundedAmount += amount;
        PaymentStatus = RefundedAmount >= Total ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
    }

    private void AddHistory(OrderStatus status, Guid changedBy, string? comment) =>
        History.Add(new OrderStatusHistory { OrderId = Id, Status = status, ChangedBy = changedBy, Comment = comment });
}

public class OrderItem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrderId { get; set; }
    public Guid VariantId { get; set; }
    public Guid WarehouseId { get; set; }
    public string Sku { get; set; } = default!;
    public string NameSnapshot { get; set; } = default!;
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public int DeliveredQuantity { get; set; }
    public decimal LineTotal => UnitPrice * Quantity;
}

public class OrderStatusHistory
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrderId { get; set; }
    public OrderStatus Status { get; set; }
    public Guid ChangedBy { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
