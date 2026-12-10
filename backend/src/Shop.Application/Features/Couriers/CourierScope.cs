using Shop.Application.Common;
using Shop.Domain.Delivery;

namespace Shop.Application.Features.Couriers;

/// <summary>
/// Ограничение админа по зонам применительно к курьерам. Видеть можно курьера своей зоны (или без зон);
/// деньги, статистика и изменения — только если все зоны курьера входят в зоны админа.
/// </summary>
internal static class CourierScope
{
    public static bool CanSee(IReadOnlyList<Guid> adminZones, Courier courier) =>
        adminZones.Count == 0 || courier.ZoneIds.Count == 0 || courier.ZoneIds.Any(adminZones.Contains);

    public static bool CanManage(IReadOnlyList<Guid> adminZones, Courier courier) =>
        adminZones.Count == 0 || (courier.ZoneIds.Count > 0 && courier.ZoneIds.All(adminZones.Contains));

    public static Error OutOfZone => Errors.Forbidden("Курьер вне вашей зоны.", "out_of_zone");
}
