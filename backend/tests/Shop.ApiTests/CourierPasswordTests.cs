using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shop.Domain.Access;

namespace Shop.ApiTests;

[Collection("api")]
public class CourierPasswordTests(ApiFactory factory)
{
    [Fact]
    public async Task Reset_replaces_courier_password()
    {
        var admin = factory.As(await factory.AdminTokenAsync());
        var phone = "+99290" + Random.Shared.Next(1_000_000, 9_999_999);
        var created = await admin.PostAsJsonAsync("/api/admin/couriers", new { name = "Курьер сброса", phone, transport = "Car" });
        created.EnsureSuccessStatusCode();
        var json = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = json.GetProperty("courier").GetProperty("id").GetGuid();
        var oldPassword = json.GetProperty("temporaryPassword").GetString();

        var reset = await admin.PostAsJsonAsync($"/api/admin/couriers/{id}/reset-password", new { });
        reset.EnsureSuccessStatusCode();
        var newPassword = (await reset.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("temporaryPassword").GetString();

        var anonymous = factory.Anonymous();
        var withOld = await anonymous.PostAsJsonAsync("/api/auth/login", new { login = phone, password = oldPassword });
        Assert.False(withOld.IsSuccessStatusCode);
        var withNew = await anonymous.PostAsJsonAsync("/api/auth/login", new { login = phone, password = newPassword });
        Assert.Equal(HttpStatusCode.OK, withNew.StatusCode);
    }

    [Fact]
    public async Task Reset_of_non_courier_is_not_found()
    {
        var admin = factory.As(await factory.AdminTokenAsync());
        var (other, _) = await factory.NewUserAsync(UserType.Customer);
        var response = await admin.PostAsJsonAsync($"/api/admin/couriers/{other}/reset-password", new { });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
