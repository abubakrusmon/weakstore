using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using Shop.Application.Common;

namespace Shop.Infrastructure.Services;

public sealed class ClosedXmlSpreadsheet : ISpreadsheet
{
    private const long MaxUncompressedBytes = 50 * 1024 * 1024;
    private const int MaxColumns = 50;

    public byte[] Write(IReadOnlyList<SheetData> sheets)
    {
        using var book = new XLWorkbook();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var data in sheets)
        {
            var sheet = book.Worksheets.Add(SheetName(data.Name, used));
            for (var c = 0; c < data.Headers.Count; c++) sheet.Cell(1, c + 1).SetValue(data.Headers[c]);
            sheet.Row(1).Style.Font.Bold = true;
            sheet.SheetView.FreezeRows(1);
            for (var r = 0; r < data.Rows.Count; r++)
                for (var c = 0; c < data.Rows[r].Count; c++)
                    Set(sheet.Cell(r + 2, c + 1), data.Rows[r][c]);
            // Ширина по содержимому первых строк: подгонка по всему большому листу слишком медленная.
            sheet.Columns(1, Math.Max(1, data.Headers.Count)).AdjustToContents(1, Math.Min(data.Rows.Count + 1, 200), 8, 60);
        }
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static string SheetName(string name, HashSet<string> used)
    {
        var clean = new string(name.Where(ch => ch is not ('\\' or '/' or '*' or '?' or ':' or '[' or ']')).ToArray()).Trim();
        if (clean.Length > 28) clean = clean[..28];
        if (clean.Length == 0) clean = "Лист";
        var result = clean;
        for (var i = 2; !used.Add(result); i++) result = $"{clean} {i}";
        return result;
    }

    // Строки пишутся именно значениями, а не формулами: текст, начинающийся с «=», не выполнится при открытии.
    private static void Set(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null: break;
            case string s: cell.SetValue(s); break;
            case bool b: cell.SetValue(b); break;
            case DateTime d: cell.SetValue(d); cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm"; break;
            case DateOnly d: cell.SetValue(d.ToDateTime(TimeOnly.MinValue)); cell.Style.DateFormat.Format = "yyyy-mm-dd"; break;
            case decimal m: cell.SetValue(m); break;
            case double d: cell.SetValue(d); break;
            case int i: cell.SetValue(i); break;
            case long l: cell.SetValue(l); break;
            default: cell.SetValue(Convert.ToString(value, CultureInfo.InvariantCulture)); break;
        }
    }

    public IReadOnlyList<IReadOnlyList<string>> ReadFirstSheet(byte[] content, int maxRows)
    {
        try
        {
            // XLSX — это zip: маленький файл может распаковаться в гигабайты и занять всю память.
            using (var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read))
            {
                if (zip.Entries.Count > 200 || zip.Entries.Sum(e => e.Length) > MaxUncompressedBytes)
                    throw new InvalidDataException("Файл слишком большой после распаковки.");
            }
            using var book = new XLWorkbook(new MemoryStream(content));
            var sheet = book.Worksheets.First();
            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
            var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
            if (lastRow > maxRows + 1) throw new InvalidDataException($"Строк больше {maxRows}.");
            if (lastColumn > MaxColumns) throw new InvalidDataException($"Столбцов больше {MaxColumns}.");

            var rows = new List<IReadOnlyList<string>>(lastRow);
            for (var r = 1; r <= lastRow; r++)
            {
                var row = new string[lastColumn];
                for (var c = 1; c <= lastColumn; c++)
                {
                    var cell = sheet.Cell(r, c);
                    // Формулы не вычисляются: берётся сохранённое в файле значение.
                    var value = cell.HasFormula ? cell.CachedValue : cell.Value;
                    row[c - 1] = value.ToString(CultureInfo.InvariantCulture);
                }
                rows.Add(row);
            }
            return rows;
        }
        catch (InvalidDataException) { throw; }
        catch (Exception ex)
        {
            throw new InvalidDataException("Не удалось прочитать файл Excel.", ex);
        }
    }
}
