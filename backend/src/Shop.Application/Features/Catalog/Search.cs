using System.Text;

namespace Shop.Application.Features.Catalog;

/// <summary>
/// Поиск по каталогу с учётом русской морфологии и опечаток.
/// «телефоны» и «телефону» → основа «телефон»; «самсунг» ≈ «самсунк» (расстояние Левенштейна ≤ 1–2).
/// Лёгкий стеммер без внешних словарей: отсекает типичные окончания, этого хватает для названий товаров.
/// </summary>
public static class SearchText
{
    private static readonly string[] Endings =
    [
        "ами", "ями", "ого", "его", "ому", "ему", "ыми", "ими", "ией", "ией",
        "ах", "ях", "ов", "ев", "ей", "ом", "ем", "ам", "ям", "ую", "юю", "ая", "яя", "ое", "ее", "ые", "ие", "ый", "ий", "ой",
        "а", "я", "ы", "и", "у", "ю", "е", "о", "ь"
    ];

    public static string Normalize(string s) =>
        s.Trim().ToLowerInvariant().Replace('ё', 'е');

    /// <summary>Слова запроса без знаков препинания; короткие (1 символ) отбрасываются, кроме цифр.</summary>
    public static IReadOnlyList<string> Tokens(string query)
    {
        var sb = new StringBuilder();
        foreach (var ch in Normalize(query)) sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 1 || char.IsDigit(t[0])).Distinct().ToList();
    }

    public static string Stem(string word)
    {
        word = Normalize(word);
        // Слова с цифрами и латиница (iphone15, 128gb) не трогаем; латинские слова — только множественное число.
        if (word.Any(char.IsDigit)) return word;
        if (word.All(c => c is >= 'a' and <= 'z')) return word.Length > 3 && word.EndsWith('s') ? word[..^1] : word;
        if (word.Length <= 3) return word;

        foreach (var end in Endings)
            if (word.EndsWith(end, StringComparison.Ordinal) && word.Length - end.Length >= 3)
                return word[..^end.Length];
        return word;
    }

    public static IReadOnlyList<string> Stems(string query) => Tokens(query).Select(Stem).Distinct().ToList();

    /// <summary>Расстояние Левенштейна с ранним выходом, если оно заведомо больше предела.</summary>
    public static int Distance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            var min = cur[0];
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                min = Math.Min(min, cur[j]);
            }
            if (min > limit) return limit + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>Допустимое число опечаток зависит от длины основы.</summary>
    public static int TypoLimit(string stem) => stem.Length switch { <= 3 => 0, <= 6 => 1, _ => 2 };

    /// <summary>
    /// Совпадает ли каждое слово запроса с каким-то словом названия: по основе (префикс) или с опечаткой.
    /// </summary>
    public static bool Matches(string name, IReadOnlyList<string> queryStems, bool allowTypos)
    {
        var words = Tokens(name).Select(Stem).ToList();
        foreach (var q in queryStems)
        {
            var ok = words.Any(w => w.StartsWith(q, StringComparison.Ordinal) || q.StartsWith(w, StringComparison.Ordinal) && w.Length >= 4);
            if (!ok && allowTypos)
            {
                var limit = TypoLimit(q);
                ok = limit > 0 && words.Any(w => Distance(w.Length > q.Length ? w[..Math.Min(w.Length, q.Length)] : w, q, limit) <= limit);
            }
            if (!ok) return false;
        }
        return true;
    }
}
