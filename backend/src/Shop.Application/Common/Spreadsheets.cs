namespace Shop.Application.Common;

/// <param name="Rows">Значения ячеек: string, decimal, int, double, bool, DateTime, DateOnly или null.</param>
public sealed record SheetData(string Name, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<object?>> Rows);

/// <summary>Работа с таблицами Excel (реализация — в Infrastructure).</summary>
public interface ISpreadsheet
{
    byte[] Write(IReadOnlyList<SheetData> sheets);
    /// <summary>
    /// Первый лист книги как строки текста (первая — заголовки). Бросает InvalidDataException, если файл не читается
    /// или в нём больше <paramref name="maxRows"/> строк данных.
    /// </summary>
    IReadOnlyList<IReadOnlyList<string>> ReadFirstSheet(byte[] content, int maxRows);
}

public sealed record FileResult(byte[] Content, string ContentType, string FileName)
{
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string Csv = "text/csv; charset=utf-8";
}
