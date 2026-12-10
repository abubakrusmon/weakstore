namespace Shop.Domain.Orders;

public enum OrderStatus
{
    Created = 0,
    AwaitingPayment = 1,
    Paid = 2,
    Confirmed = 3,
    Assembling = 4,
    ReadyForDelivery = 5,
    AssignedToCourier = 6,
    PickedUp = 7,
    OnTheWay = 8,
    Delivered = 9,
    PartiallyDelivered = 10,
    NotDelivered = 11,
    Cancelled = 12,
    Returned = 13
}

public enum DeliveryType
{
    Courier = 0,
    Pickup = 1
}

public enum PaymentMethod
{
    Online = 0,
    CardOnDelivery = 1,
    CashOnDelivery = 2
}

public enum PaymentStatus
{
    Pending = 0,
    Paid = 1,
    Refunded = 2,
    PartiallyRefunded = 3,
    /// <summary>Деньги заблокированы на карте (холд), списание — при вручении.</summary>
    Authorized = 4,
    /// <summary>Холд снят, деньги не списывались.</summary>
    Voided = 5
}
