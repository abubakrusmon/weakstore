namespace Shop.Domain.Settings;

/// <summary>Настройка магазина, которую меняет супер-админ. Список допустимых ключей — в Application.</summary>
public class AppSetting
{
    public string Key { get; set; } = default!;
    public string Value { get; set; } = default!;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedBy { get; set; }
}
