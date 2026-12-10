using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;
using Shop.Application.Common;

namespace Shop.Infrastructure.Services;

public sealed class SmtpOptions
{
    public const string Section = "Email:Smtp";
    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string User { get; set; } = "";
    /// <summary>Для Gmail — «пароль приложения». Пробелы в нём не важны.</summary>
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
    public string FromName { get; set; } = "WeakStore";
}

/// <summary>Отправка писем по SMTP (Gmail и любой другой сервер). Настройки и пароль берутся из конфигурации, не из кода.</summary>
public sealed class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.User) || string.IsNullOrWhiteSpace(o.Password))
            throw new InvalidOperationException("SMTP не настроен: задайте Email:Smtp:User и Email:Smtp:Password.");

        var from = string.IsNullOrWhiteSpace(o.From) ? o.User : o.From;
        using var message = new MailMessage { From = new MailAddress(from, o.FromName), Subject = subject, Body = body, IsBodyHtml = false };
        message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(EmailTemplate.Render(subject, body), null, "text/html"));
        message.To.Add(to);

        using var client = new SmtpClient(o.Host, o.Port)
        {
            EnableSsl = o.EnableSsl,
            Credentials = new NetworkCredential(o.User, o.Password.Replace(" ", "")),
            Timeout = 15_000
        };
        await client.SendMailAsync(message, ct);
    }
}
