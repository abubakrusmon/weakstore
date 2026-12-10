using System.Text.Json;

namespace Shop.Domain.Delivery;

/// <summary>
/// Полигон зоны из GeoJSON (Polygon, MultiPolygon или Feature с такой геометрией), с «дырами».
/// Координаты в GeoJSON идут как [долгота, широта]. Для городских зон плоской геометрии достаточно.
/// </summary>
public sealed class GeoPolygon
{
    private readonly List<List<(double Lng, double Lat)[]>> _polygons;

    private GeoPolygon(List<List<(double, double)[]>> polygons) => _polygons = polygons;

    public static bool TryParse(string? geoJson, out GeoPolygon? polygon)
    {
        polygon = null;
        if (string.IsNullOrWhiteSpace(geoJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(geoJson);
            var root = doc.RootElement;
            if (root.GetProperty("type").GetString() == "Feature") root = root.GetProperty("geometry");
            var coordinates = root.GetProperty("coordinates");

            var polygons = new List<List<(double, double)[]>>();
            switch (root.GetProperty("type").GetString())
            {
                case "Polygon":
                    polygons.Add(Rings(coordinates));
                    break;
                case "MultiPolygon":
                    foreach (var p in coordinates.EnumerateArray()) polygons.Add(Rings(p));
                    break;
                default:
                    return false;
            }
            if (polygons.Count == 0 || polygons.Any(p => p.Count == 0 || p.Any(r => r.Length < 3))) return false;
            polygon = new GeoPolygon(polygons);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    private static List<(double, double)[]> Rings(JsonElement polygon) =>
        polygon.EnumerateArray().Select(ring => ring.EnumerateArray().Select(point =>
        {
            var lng = point[0].GetDouble();
            var lat = point[1].GetDouble();
            if (lng is < -180 or > 180 || lat is < -90 or > 90) throw new FormatException("Координаты вне диапазона.");
            return (lng, lat);
        }).ToArray()).ToList();

    public bool Contains(double lat, double lng) =>
        _polygons.Any(rings => InRing(rings[0], lat, lng) && !rings.Skip(1).Any(hole => InRing(hole, lat, lng)));

    // Метод луча: нечётное число пересечений границы — точка внутри.
    private static bool InRing((double Lng, double Lat)[] ring, double lat, double lng)
    {
        var inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            var (xi, yi) = ring[i];
            var (xj, yj) = ring[j];
            if ((yi > lat) != (yj > lat) && lng < (xj - xi) * (lat - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }
}
