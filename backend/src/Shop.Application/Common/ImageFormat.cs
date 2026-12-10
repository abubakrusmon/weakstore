namespace Shop.Application.Common;

/// <summary>Тип картинки по содержимому, а не по имени файла: так не загрузить под видом картинки что-то другое.</summary>
public sealed record ImageFormat(string Extension, string ContentType)
{
    public static ImageFormat? Detect(byte[] b)
    {
        if (b.Length <= 12) return null;
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return new(".jpg", "image/jpeg");
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return new(".png", "image/png");
        if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return new(".webp", "image/webp");
        return null;
    }
}
