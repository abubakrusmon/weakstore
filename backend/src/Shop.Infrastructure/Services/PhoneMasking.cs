using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Shop.Application.Common;

namespace Shop.Infrastructure.Services;

/// <summary>
/// Заглушка подменных номеров: отдаёт один номер сервиса (PhoneMasking:ProxyNumber) и добавочный по заказу.
/// Реально соединять звонки она не может — для этого нужен провайдер телефонии (своя реализация IPhoneMasking).
/// Настоящие номера не возвращаются и не пишутся в лог.
/// </summary>
public sealed class StubPhoneMasking(IConfiguration config, ILogger<StubPhoneMasking> logger) : IPhoneMasking
{
    public Task<MaskedCall> CreateSessionAsync(Guid orderId, string fromPhone, string toPhone, CancellationToken ct)
    {
        var number = config["PhoneMasking:ProxyNumber"] is { Length: > 0 } configured ? configured : "+992000000000";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{orderId:N}|{fromPhone}|{toPhone}"));
        var extension = (BitConverter.ToUInt32(hash) % 10000).ToString("D4");
        logger.LogInformation("Подменный номер выдан по заказу {OrderId}", orderId);
        return Task.FromResult(new MaskedCall(number, extension, DateTime.UtcNow.AddMinutes(30)));
    }
}
