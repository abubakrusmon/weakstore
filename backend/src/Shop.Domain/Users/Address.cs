using Shop.Domain.Common;

namespace Shop.Domain.Users;

public class Address : Entity
{
    private Address() { }

    public Guid UserId { get; private set; }
    public string Text { get; private set; } = default!;
    public double? Lat { get; private set; }
    public double? Lng { get; private set; }
    public string? Entrance { get; private set; }
    public string? Floor { get; private set; }
    public string? Apartment { get; private set; }
    public string? Intercom { get; private set; }
    public string? Comment { get; private set; }
    public bool IsDefault { get; private set; }

    public static Address Create(Guid userId, string text, double? lat, double? lng, string? entrance, string? floor,
        string? apartment, string? intercom, string? comment, bool isDefault)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new DomainException("Адрес обязателен.");
        return new Address { UserId = userId, Text = text.Trim(), Lat = lat, Lng = lng, Entrance = entrance, Floor = floor, Apartment = apartment, Intercom = intercom, Comment = comment, IsDefault = isDefault };
    }

    public void SetDefault(bool value) => IsDefault = value;

    public void Update(string text, double? lat, double? lng, string? entrance, string? floor, string? apartment, string? intercom, string? comment)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new DomainException("Адрес обязателен.");
        Text = text.Trim();
        Lat = lat;
        Lng = lng;
        Entrance = entrance;
        Floor = floor;
        Apartment = apartment;
        Intercom = intercom;
        Comment = comment;
    }
}
