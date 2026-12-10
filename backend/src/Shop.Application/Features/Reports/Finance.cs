using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Couriers;
using Shop.Application.Features.Orders;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;
using Shop.Domain.Payments;
using static Shop.Application.Features.Reports.ReportBuilder;

namespace Shop.Application.Features.Reports;

// ================= Финансовый отчёт супер-админа =================

public sealed record FinanceReportQuery(DateTime? From, DateTime? To);

public sealed class FinanceReportHandler(IAppDbContext db, IPaymentProvider provider) : IHandler<FinanceReportQuery, ReportDto>
{
    private const int ReconcileLimit = 200;

    public async Task<Result<ReportDto>> Handle(FinanceReportQuery q, CancellationToken ct)
    {
        var (from, to) = StoreTime.Range(q.From, q.To, 30);
        if (to <= from || (to - from).TotalDays > 400) return Errors.Validation("Период — от одного дня до 400.", "bad_range");

        var onlinePercent = await db.NumberAsync(SettingKeys.CommissionPercent, ct);
        var terminalPercent = await db.NumberAsync(SettingKeys.TerminalCommissionPercent, ct);

        // Датой поступления денег считается вручение заказа; если он ещё не вручён — создание платежа.
        var rows = await (from p in db.Payments.AsNoTracking()
                          join o in db.Orders.AsNoTracking() on p.OrderId equals o.Id
                          where p.CapturedAmount > 0
                          select new { p.Provider, p.Method, p.CapturedAmount, At = o.DeliveredAt ?? p.CreatedAt }).ToListAsync(ct);
        var captured = rows.Where(r => r.At >= from && r.At < to).ToList();
        var refunds = await db.PaymentRefunds.AsNoTracking()
            .Where(r => r.Status == RefundStatus.Succeeded && r.CreatedAt >= from && r.CreatedAt < to).ToListAsync(ct);
        var earnings = (await db.DeliveryAttempts.AsNoTracking().Where(a => a.CreatedAt >= from && a.CreatedAt < to)
            .Select(a => a.Earning).ToListAsync(ct)).Sum();
        var shifts = await db.CourierShifts.AsNoTracking().Where(s => s.StartedAt >= from && s.StartedAt < to).ToListAsync(ct);

        decimal Commission(string name, PaymentMethod method, decimal amount) =>
            name != "cod" ? amount * onlinePercent / 100
            : method == PaymentMethod.CardOnDelivery ? amount * terminalPercent / 100
            : 0;

        var byMethod = captured.GroupBy(r => (r.Provider, r.Method)).Select(g => new
        {
            g.Key.Provider, g.Key.Method, Count = g.Count(), Amount = g.Sum(x => x.CapturedAmount),
            Commission = Math.Round(g.Sum(x => Commission(x.Provider, x.Method, x.CapturedAmount)), 2)
        }).OrderByDescending(x => x.Amount).ToList();

        var revenue = byMethod.Sum(x => x.Amount);
        var refunded = refunds.Sum(r => r.Amount);
        var commissions = byMethod.Sum(x => x.Commission);

        var (checkedCount, unsupported, mismatches) = await ReconcileAsync(from, to, ct);

        return Report("finance", from, to,
            [
                Amount("revenue", "Получено денег", revenue),
                Amount("refunds", "Возвращено покупателям", refunded),
                Amount("commissions", "Комиссии платёжных систем (расчётные)", commissions),
                Amount("courierPayouts", "Начислено курьерам", earnings),
                Amount("net", "Итого: получено − возвраты − комиссии − курьеры", revenue - refunded - commissions - earnings),
                Amount("cashCollected", "Наличные, принятые курьерами", shifts.Sum(s => s.CashCollected)),
                Amount("cashHandedOver", "Из них сдано", shifts.Sum(s => s.CashHandedOver)),
                Amount("cashOutstanding", "Остаётся у курьеров", shifts.Sum(s => s.CashCollected - s.CashHandedOver)),
                Count("reconciled", "Платежей сверено с провайдером", checkedCount),
                Count("notReconcilable", "Платежей без сверки (провайдер не поддерживает или недоступен)", unsupported),
                Count("mismatches", "Расхождений", mismatches.Count),
            ],
            Table("methods", "По способам оплаты",
                [TextColumn("provider", "Провайдер"), TextColumn("method", "Способ"), NumberColumn("count", "Платежей"),
                 MoneyColumn("amount", "Сумма"), MoneyColumn("commission", "Комиссия")],
                byMethod.Select(x => new object?[] { x.Provider, x.Method.ToString(), x.Count, x.Amount, x.Commission })),
            Table("reconciliation", "Расхождения с провайдером",
                [TextColumn("orderId", "Заказ"), TextColumn("providerPaymentId", "Платёж у провайдера"), TextColumn("ourState", "У нас"),
                 MoneyColumn("ourAmount", "Сумма у нас"), TextColumn("providerState", "У провайдера"), MoneyColumn("providerAmount", "Сумма у провайдера")],
                mismatches));
    }

    private async Task<(int Checked, int Unsupported, List<object?[]> Mismatches)> ReconcileAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.Provider == provider.Name && p.ProviderPaymentId != null && p.CreatedAt >= from && p.CreatedAt < to)
            .OrderByDescending(p => p.CreatedAt).Take(ReconcileLimit).ToListAsync(ct);

        int checkedCount = 0, unsupported = 0;
        var mismatches = new List<object?[]>();
        foreach (var p in payments)
        {
            var status = await provider.GetStatusAsync(p.ProviderPaymentId!, ct);
            if (!status.Success)
            {
                unsupported++;
                continue;
            }
            checkedCount++;
            var captured = p.State is PaymentState.Captured or PaymentState.PartiallyRefunded or PaymentState.Refunded;
            var agrees = status.State switch
            {
                ProviderPaymentState.Pending => p.State == PaymentState.Pending,
                ProviderPaymentState.Authorized => p.State == PaymentState.Authorized,
                ProviderPaymentState.Captured => captured && status.CapturedAmount == p.CapturedAmount,
                ProviderPaymentState.Canceled => p.State is PaymentState.Voided or PaymentState.Failed,
                _ => false
            };
            if (!agrees)
                mismatches.Add([p.OrderId, p.ProviderPaymentId, p.State.ToString(), p.CapturedAmount, status.State.ToString(), status.CapturedAmount]);
        }
        return (checkedCount, unsupported, mismatches);
    }
}

public sealed record ExportFinanceReportQuery(DateTime? From, DateTime? To);

public sealed class ExportFinanceReportHandler(IHandler<FinanceReportQuery, ReportDto> reports, ISpreadsheet spreadsheet,
    IAppDbContext db, IAuditLogger audit) : IHandler<ExportFinanceReportQuery, FileResult>
{
    public async Task<Result<FileResult>> Handle(ExportFinanceReportQuery q, CancellationToken ct)
    {
        var report = await reports.Handle(new FinanceReportQuery(q.From, q.To), ct);
        if (!report.IsSuccess) return report.Error!;
        var file = ReportBuilder.ToExcel(spreadsheet, report.Value!);
        audit.Log("reports.export", "Report", "finance", after: new { report.Value!.From, report.Value.To });
        await db.SaveChangesAsync(ct);
        return file;
    }
}

// ================= Начисления курьерам =================

public sealed record CourierPayoutDto(Guid CourierId, string Name, string? Phone, int Delivered, int Failed, decimal Earnings,
    decimal CashToHandOver);

public sealed record CourierPayoutsDto(DateTime From, DateTime To, string Currency, decimal TotalEarnings, IReadOnlyList<CourierPayoutDto> Couriers);

public sealed record CourierPayoutsQuery(DateTime? From, DateTime? To);

public sealed class CourierPayoutsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<CourierPayoutsQuery, CourierPayoutsDto>
{
    public async Task<Result<CourierPayoutsDto>> Handle(CourierPayoutsQuery q, CancellationToken ct)
    {
        var (mask, zones) = await OrderScope.GetAsync(permissions, current, ct);
        var (from, to) = StoreTime.Range(q.From, q.To, 30);
        if (to <= from || (to - from).TotalDays > 400) return Errors.Validation("Период — от одного дня до 400.", "bad_range");

        var couriers = (await db.Couriers.AsNoTracking().ToListAsync(ct)).Where(c => CourierScope.CanManage(zones, c)).ToList();
        var ids = couriers.Select(c => c.Id).ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var attempts = await db.DeliveryAttempts.AsNoTracking()
            .Where(a => ids.Contains(a.CourierId) && a.CreatedAt >= from && a.CreatedAt < to).ToListAsync(ct);
        var debts = (await db.CourierShifts.AsNoTracking().Where(s => ids.Contains(s.CourierId))
                .Select(s => new { s.CourierId, Debt = s.CashCollected - s.CashHandedOver }).ToListAsync(ct))
            .GroupBy(s => s.CourierId).ToDictionary(g => g.Key, g => g.Sum(x => x.Debt));

        var rows = couriers.Where(c => users.ContainsKey(c.Id)).Select(c =>
        {
            var mine = attempts.Where(a => a.CourierId == c.Id).ToList();
            var user = users[c.Id];
            return new CourierPayoutDto(c.Id, user.Name, mask ? PersonalData.MaskPhone(user.Phone) : user.Phone,
                mine.Count(a => a.Result != DeliveryResult.Failed), mine.Count(a => a.Result == DeliveryResult.Failed),
                mine.Sum(a => a.Earning), debts.GetValueOrDefault(c.Id));
        }).Where(r => r.Delivered + r.Failed > 0 || r.CashToHandOver != 0).OrderBy(r => r.Name).ToList();

        return new CourierPayoutsDto(from, to, Money.Currency, rows.Sum(r => r.Earnings), rows);
    }
}

public sealed record ExportCourierPayoutsQuery(DateTime? From, DateTime? To);

public sealed class ExportCourierPayoutsHandler(IHandler<CourierPayoutsQuery, CourierPayoutsDto> payouts, ISpreadsheet spreadsheet,
    IAppDbContext db, IAuditLogger audit) : IHandler<ExportCourierPayoutsQuery, FileResult>
{
    public async Task<Result<FileResult>> Handle(ExportCourierPayoutsQuery q, CancellationToken ct)
    {
        var result = await payouts.Handle(new CourierPayoutsQuery(q.From, q.To), ct);
        if (!result.IsSuccess) return result.Error!;
        var data = result.Value!;
        var content = spreadsheet.Write(
        [
            new SheetData("Выплаты", ["Id курьера", "Курьер", "Телефон", "Доставлено", "Не доставлено", "Начислено, TJS", "Долг по наличным, TJS"],
                data.Couriers.Select(c => (IReadOnlyList<object?>)[c.CourierId.ToString(), c.Name, c.Phone, c.Delivered, c.Failed, c.Earnings, c.CashToHandOver])
                    .ToList())
        ]);
        audit.Log("couriers.payouts_export", "Report", "payouts", after: new { data.From, data.To, data.TotalEarnings });
        await db.SaveChangesAsync(ct);
        return new FileResult(content, FileResult.Xlsx,
            $"courier-payouts-{StoreTime.DateOf(data.From):yyyyMMdd}-{StoreTime.DateOf(data.To.AddTicks(-1)):yyyyMMdd}.xlsx");
    }
}
