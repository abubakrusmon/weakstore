using Shop.Application.Common;
using Shop.Application.Features.Orders;

namespace Shop.Application.Features.Reports;

/// <summary>Типы значений в отчётах. Столбцы типа money без права reports.finance не отдаются.</summary>
public static class ColumnTypes
{
    public const string Text = "text";
    public const string Number = "number";
    public const string Money = "money";
    public const string Percent = "percent";
    public const string Date = "date";
}

public sealed record ReportColumn(string Key, string Title, string Type);
public sealed record ReportMetric(string Key, string Title, string Type, object? Value);
public sealed record ReportTable(string Key, string Title, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows);
public sealed record ReportDto(string Type, DateTime From, DateTime To, string Currency,
    IReadOnlyList<ReportMetric> Summary, IReadOnlyList<ReportTable> Tables);

internal static class ReportBuilder
{
    public static ReportMetric Count(string key, string title, int value) => new(key, title, ColumnTypes.Number, value);
    public static ReportMetric Amount(string key, string title, decimal value) => new(key, title, ColumnTypes.Money, Math.Round(value, 2));
    public static ReportMetric Share(string key, string title, int part, int total) => new(key, title, ColumnTypes.Percent, Percent(part, total));
    public static ReportMetric Value(string key, string title, double? value) => new(key, title, ColumnTypes.Number, value is { } v ? Math.Round(v, 1) : null);

    public static decimal? Percent(int part, int total) => total == 0 ? null : Math.Round(part * 100m / total, 1);

    public static ReportColumn TextColumn(string key, string title) => new(key, title, ColumnTypes.Text);
    public static ReportColumn NumberColumn(string key, string title) => new(key, title, ColumnTypes.Number);
    public static ReportColumn MoneyColumn(string key, string title) => new(key, title, ColumnTypes.Money);
    public static ReportColumn PercentColumn(string key, string title) => new(key, title, ColumnTypes.Percent);

    /// <summary>Строки задаются значениями в порядке столбцов.</summary>
    public static ReportTable Table(string key, string title, ReportColumn[] columns, IEnumerable<object?[]> rows) =>
        new(key, title, columns, rows.Select(values => (IReadOnlyDictionary<string, object?>)columns
            .Select((column, i) => (column.Key, Value: values[i] is decimal d ? Math.Round(d, 2) : values[i]))
            .ToDictionary(x => x.Key, x => x.Value)).ToList());

    public static ReportDto Report(string type, DateTime from, DateTime to, IReadOnlyList<ReportMetric> summary, params ReportTable[] tables) =>
        new(type, from, to, Money.Currency, summary, tables);

    /// <summary>Убирает денежные столбцы и показатели для тех, у кого нет права на финансы.</summary>
    public static ReportDto WithoutMoney(ReportDto report) => report with
    {
        Summary = report.Summary.Where(m => m.Type != ColumnTypes.Money).ToList(),
        Tables = report.Tables.Select(t =>
        {
            var hidden = t.Columns.Where(c => c.Type == ColumnTypes.Money).Select(c => c.Key).ToHashSet();
            return hidden.Count == 0 ? t : t with
            {
                Columns = t.Columns.Where(c => c.Type != ColumnTypes.Money).ToList(),
                Rows = t.Rows.Select(r => (IReadOnlyDictionary<string, object?>)r.Where(p => !hidden.Contains(p.Key))
                    .ToDictionary(p => p.Key, p => p.Value)).ToList()
            };
        }).ToList()
    };

    public static FileResult ToExcel(ISpreadsheet spreadsheet, ReportDto report)
    {
        var sheets = new List<SheetData>
        {
            new("Сводка", ["Показатель", "Значение"],
                [
                    ["Период с (UTC)", report.From],
                    ["Период по (UTC)", report.To],
                    ["Валюта", report.Currency],
                    .. report.Summary.Select(m => (IReadOnlyList<object?>)[m.Title, m.Value]),
                ])
        };
        sheets.AddRange(report.Tables.Select(t => new SheetData(t.Title, t.Columns.Select(c => c.Title).ToList(),
            t.Rows.Select(r => (IReadOnlyList<object?>)t.Columns.Select(c => r.GetValueOrDefault(c.Key)).ToList()).ToList())));
        return new FileResult(spreadsheet.Write(sheets), FileResult.Xlsx,
            $"report-{report.Type}-{StoreTime.DateOf(report.From):yyyyMMdd}-{StoreTime.DateOf(report.To.AddTicks(-1)):yyyyMMdd}.xlsx");
    }
}
