namespace Shop.Application.Common;

public sealed record MaintenanceStatus(bool Enabled, string Message);

/// <summary>Режим обслуживания: значение настройки с коротким кэшем, чтобы не читать базу на каждый запрос.</summary>
public interface IMaintenanceMode
{
    ValueTask<MaintenanceStatus> GetAsync(CancellationToken ct = default);
    void Invalidate();
}
