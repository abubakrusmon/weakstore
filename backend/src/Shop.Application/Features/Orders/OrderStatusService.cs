using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Marketing;
using Shop.Application.Features.Notifications;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Orders;

/// <summary>Смена статуса заказа вместе с побочными эффектами: склад, слот, курьер.</summary>
public sealed class OrderStatusService(IAppDbContext db, PaymentService payments)
{
    public async Task<Result<Unit>> ApplyAsync(Order order, OrderStatus next, Guid changedBy, string? comment, bool force, CancellationToken ct)
    {
        try { order.CheckTransition(next, force); }
        catch (DomainException ex) { return Errors.Conflict(ex.Message, "bad_status_transition"); }

        // Деньги двигаем до смены статуса: если провайдер отказал, заказ остаётся как был.
        var money = await ApplyPaymentAsync(order, next, changedBy, ct);
        if (!money.IsSuccess) return money.Error!;

        order.ChangeStatus(next, changedBy, comment, force);

        switch (next)
        {
            case OrderStatus.Cancelled:
            case OrderStatus.Returned:
                await ReleaseStockAsync(order, ct);
                await ReleaseSerialsAsync(order, ct);
                await ReleaseSlotAsync(order, ct);
                await FreeCourierAsync(order, ct);
                await ReleaseMarketingAsync(order, next == OrderStatus.Returned, ct);
                break;

            case OrderStatus.Delivered:
                foreach (var item in order.Items) item.DeliveredQuantity = item.Quantity;
                await CommitStockAsync(order, changedBy, ct);
                await FreeCourierAsync(order, ct);
                await new BonusService(db).AccrueAsync(order, ct);
                break;

            case OrderStatus.PartiallyDelivered:
                await CommitStockAsync(order, changedBy, ct);
                await FreeCourierAsync(order, ct);
                break;

            case OrderStatus.NotDelivered:
                await FreeCourierAsync(order, ct);
                break;
        }
        await new Notifier(db).OrderStatusChangedAsync(order, next, ct);
        return Unit.Value;
    }

    /// <summary>Отмена или возврат: баллы возвращаются, а использование промокода освобождается (для отменённого заказа).</summary>
    private async Task ReleaseMarketingAsync(Order order, bool returned, CancellationToken ct)
    {
        var bonuses = new BonusService(db);
        await bonuses.RefundSpentAsync(order, ct);
        if (returned) await bonuses.RevokeAccrualAsync(order, ct);

        if (!returned && order.PromoCodeId is { } promoId)
        {
            var usage = await db.PromoUsages.FirstOrDefaultAsync(u => u.PromoCodeId == promoId && u.OrderId == order.Id, ct);
            if (usage is not null)
            {
                db.PromoUsages.Remove(usage);
                var promo = await db.PromoCodes.FirstOrDefaultAsync(p => p.Id == promoId, ct);
                promo?.ReleaseUse();
            }
        }
    }

    private async Task<Dictionary<(Guid Variant, Guid Warehouse), Stock>> LoadStocksAsync(Order order, CancellationToken ct)
    {
        var variantIds = order.Items.Select(i => i.VariantId).Distinct().ToList();
        var stocks = await db.Stocks.Where(s => variantIds.Contains(s.VariantId)).ToListAsync(ct);
        return stocks.ToDictionary(s => (s.VariantId, s.WarehouseId));
    }

    /// <summary>Отмена или возврат: резерв снимается, остаток не меняется.</summary>
    private async Task ReleaseStockAsync(Order order, CancellationToken ct)
    {
        var stocks = await LoadStocksAsync(order, ct);
        foreach (var item in order.Items)
            if (stocks.TryGetValue((item.VariantId, item.WarehouseId), out var s)) s.ReleaseReserve(item.Quantity);
    }

    /// <summary>Доставка: доставленное списывается с остатка, недоставленное возвращается в свободный остаток.</summary>
    private async Task CommitStockAsync(Order order, Guid changedBy, CancellationToken ct)
    {
        var stocks = await LoadStocksAsync(order, ct);
        foreach (var item in order.Items)
        {
            if (!stocks.TryGetValue((item.VariantId, item.WarehouseId), out var s)) continue;
            s.CommitReserved(item.DeliveredQuantity);
            if (item.Quantity > item.DeliveredQuantity) s.ReleaseReserve(item.Quantity - item.DeliveredQuantity);
            if (item.DeliveredQuantity > 0)
                db.StockMovements.Add(StockMovement.Create(item.VariantId, item.WarehouseId, MovementType.Sale, -item.DeliveredQuantity, s.Quantity, "Доставка заказа", changedBy, order.Id));
        }

        // Закреплённые номера: доставленные уходят в «продано», остальные возвращаются на склад.
        var units = await db.SerialUnits.Where(u => u.OrderId == order.Id).ToListAsync(ct);
        foreach (var group in units.GroupBy(u => u.OrderItemId))
        {
            var item = order.Items.FirstOrDefault(i => i.Id == group.Key);
            var sold = item?.DeliveredQuantity ?? 0;
            foreach (var u in group.OrderBy(u => u.Number))
            {
                if (u.Status != SerialStatus.Reserved) continue;
                if (sold > 0) { u.MarkSold(); sold--; }
                else u.Release();
            }
        }
    }

    /// <summary>Отмена или возврат: закреплённые номера снова свободны.</summary>
    private async Task ReleaseSerialsAsync(Order order, CancellationToken ct)
    {
        var units = await db.SerialUnits.Where(u => u.OrderId == order.Id && u.Status == SerialStatus.Reserved).ToListAsync(ct);
        foreach (var u in units) u.Release();
    }

    private async Task ReleaseSlotAsync(Order order, CancellationToken ct)
    {
        if (order.SlotId is not { } slotId) return;
        var slot = await db.DeliverySlots.FirstOrDefaultAsync(s => s.Id == slotId, ct);
        slot?.Release();
    }

    private async Task FreeCourierAsync(Order order, CancellationToken ct)
    {
        if (order.CourierId is not { } courierId) return;
        var hasOther = await db.Orders.AnyAsync(o => o.Id != order.Id && o.CourierId == courierId
            && (o.Status == OrderStatus.AssignedToCourier || o.Status == OrderStatus.PickedUp || o.Status == OrderStatus.OnTheWay), ct);
        if (hasOther) return;
        var courier = await db.Couriers.FirstOrDefaultAsync(c => c.Id == courierId, ct);
        if (courier is { Status: CourierStatus.Busy }) courier.Status = CourierStatus.Free;
    }

    /// <summary>Побочные действия с деньгами: списание при вручении, снятие холда или возврат при отмене.</summary>
    private async Task<Result<Unit>> ApplyPaymentAsync(Order order, OrderStatus next, Guid changedBy, CancellationToken ct)
    {
        switch (next)
        {
            case OrderStatus.Delivered:
                return await payments.CaptureOnDeliveryAsync(order, order.Total, ct);

            case OrderStatus.PartiallyDelivered:
                // Та же сумма, что курьер фиксирует в смене: вручённые позиции плюс доставка (но не больше заказа).
                var partial = order.Items.Sum(i => i.UnitPrice * i.DeliveredQuantity) + order.DeliveryPrice;
                return await payments.CaptureOnDeliveryAsync(order, Math.Min(order.Total, partial), ct);

            case OrderStatus.Cancelled:
                return await payments.ReleaseOnCancelAsync(order, changedBy, await RoleOfAsync(changedBy, ct), ct);

            default:
                return Unit.Value;
        }
    }

    internal async Task<string> RoleOfAsync(Guid userId, CancellationToken ct)
    {
        if (userId == Guid.Empty) return "System";
        var type = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (Domain.Access.UserType?)u.Type).FirstOrDefaultAsync(ct);
        return type?.ToString() ?? "Unknown";
    }
}
