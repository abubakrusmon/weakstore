using Shop.Domain.Common;

namespace Shop.Domain.Reviews;

public enum ReviewStatus
{
    Pending = 0,
    Published = 1,
    Rejected = 2
}

/// <summary>Отзыв о товаре. Публикуется только после модерации.</summary>
public class Review : Entity
{
    private Review() { }

    public Guid ProductId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid OrderId { get; private set; }
    public int Rating { get; private set; }
    public string? Text { get; private set; }
    public ReviewStatus Status { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public Guid? ModeratedBy { get; private set; }
    public DateTime? ModeratedAt { get; private set; }
    public string? RejectReason { get; private set; }
    public List<string> PhotoUrls { get; private set; } = [];

    public const int MaxPhotos = 5;

    public void AddPhoto(string url)
    {
        if (PhotoUrls.Count >= MaxPhotos) throw new DomainException($"К отзыву можно приложить не больше {MaxPhotos} фото.");
        PhotoUrls = [.. PhotoUrls, url];
        ResetModeration();
    }

    public void RemovePhoto(string url) => PhotoUrls = PhotoUrls.Where(u => u != url).ToList();

    public void Edit(int rating, string? text)
    {
        var checkedValues = Create(ProductId, UserId, OrderId, rating, text);
        Rating = checkedValues.Rating;
        Text = checkedValues.Text;
        ResetModeration();
    }

    /// <summary>Изменённый отзыв снова проходит модерацию.</summary>
    private void ResetModeration()
    {
        Status = ReviewStatus.Pending;
        RejectReason = null;
        ModeratedBy = null;
        ModeratedAt = null;
    }

    public static Review Create(Guid productId, Guid userId, Guid orderId, int rating, string? text)
    {
        if (rating is < 1 or > 5) throw new DomainException("Оценка — от 1 до 5.");
        text = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (text is { Length: > 2000 }) throw new DomainException("Отзыв слишком длинный (максимум 2000 символов).");
        return new Review { ProductId = productId, UserId = userId, OrderId = orderId, Rating = rating, Text = text };
    }

    public void Moderate(bool approve, Guid moderatorId, string? reason)
    {
        Status = approve ? ReviewStatus.Published : ReviewStatus.Rejected;
        RejectReason = approve ? null : reason?.Trim();
        ModeratedBy = moderatorId;
        ModeratedAt = DateTime.UtcNow;
    }
}

/// <summary>Оценка доставки и курьера после заказа: видна только сотрудникам.</summary>
public class DeliveryRating : Entity
{
    private DeliveryRating() { }

    public Guid OrderId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid CourierId { get; private set; }
    public int Score { get; private set; }
    public string? Comment { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public static DeliveryRating Create(Guid orderId, Guid userId, Guid courierId, int score, string? comment)
    {
        if (score is < 1 or > 5) throw new DomainException("Оценка — от 1 до 5.");
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (comment is { Length: > 1000 }) throw new DomainException("Комментарий слишком длинный (максимум 1000 символов).");
        return new DeliveryRating { OrderId = orderId, UserId = userId, CourierId = courierId, Score = score, Comment = comment };
    }
}
