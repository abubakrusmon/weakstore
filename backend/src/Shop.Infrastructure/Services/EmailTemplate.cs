using System.Net;
using System.Text.RegularExpressions;

namespace Shop.Infrastructure.Services;

/// <summary>Делает из текстового письма аккуратное HTML-письмо: крупный 6-значный код и спокойная карточка.</summary>
public static class EmailTemplate
{
    private static readonly Regex Code = new(@"(?<![\d])(\d{6})(?![\d])", RegexOptions.Compiled);

    public static string Render(string subject, string body)
    {
        string E(string s) => WebUtility.HtmlEncode(s);
        var title = subject.Contains(':') ? subject[(subject.IndexOf(':') + 1)..].Trim() : subject;
        title = title.Length > 0 ? char.ToUpperInvariant(title[0]) + title[1..] : title;

        var m = Code.Match(body);
        var lines = body.Replace("\r", "").Split('\n');
        var paragraphs = new List<string>();
        var lead = "";
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (m.Success && line.Contains(m.Value) && lead.Length == 0) { lead = line.Replace(m.Value, "").TrimEnd(':', ' ').Trim(); continue; }
            paragraphs.Add(line);
        }

        var codeHtml = "";
        if (m.Success)
        {
            var cells = string.Concat(m.Value.Select(c =>
                $"<td style=\"width:46px;height:58px;background:#f1f4f9;border:1px solid #d9e0ec;border-radius:12px;text-align:center;font:700 30px/58px 'Segoe UI',Arial,sans-serif;color:#0d0d0d\">{c}</td><td style=\"width:8px\"></td>"));
            codeHtml = $"<p style=\"margin:0 0 14px;font-size:15px;color:#5b6472\">{E(lead.Length > 0 ? lead : "Ваш код")}</p>" +
                       $"<table role=\"presentation\" cellspacing=\"0\" cellpadding=\"0\" style=\"margin:0 0 22px\"><tr>{cells}</tr></table>";
        }
        var rest = string.Concat(paragraphs.Select(p => $"<p style=\"margin:0 0 8px;font-size:14px;line-height:1.5;color:#5b6472\">{E(p)}</p>"));

        return $@"<!doctype html><html><body style=""margin:0;padding:0;background:#eceef0"">
<table role=""presentation"" width=""100%"" cellspacing=""0"" cellpadding=""0"" style=""background:#eceef0;padding:32px 12px""><tr><td align=""center"">
<table role=""presentation"" width=""480"" cellspacing=""0"" cellpadding=""0"" style=""max-width:480px;width:100%;background:#ffffff;border-radius:24px;overflow:hidden;font-family:'Segoe UI',Arial,sans-serif"">
<tr><td style=""background:#0d0d0d;padding:22px 32px;font:900 24px 'Segoe UI',Arial,sans-serif;color:#ffffff;letter-spacing:.5px"">WeakStore</td></tr>
<tr><td style=""padding:32px"">
<h1 style=""margin:0 0 18px;font-size:22px;line-height:1.25;color:#0d0d0d"">{E(title)}</h1>
{codeHtml}{rest}
</td></tr>
<tr><td style=""padding:16px 32px;background:#f6f7f9;font-size:12px;color:#8a93a1"">Это автоматическое письмо, отвечать на него не нужно.</td></tr>
</table></td></tr></table></body></html>";
    }
}
