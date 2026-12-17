using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Web.Models;

namespace Web.Services;

public class ApiException(string message, HttpStatusCode status) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

public class ApiClient(IHttpClientFactory factory, SessionState session)
{
    private sealed record Empty;

    private async Task<T?> SendAsync<T>(HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (session.Token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        HttpResponseMessage response;
        try
        {
            response = await factory.CreateClient("api").SendAsync(request);
        }
        catch (HttpRequestException)
        {
            throw new ApiException("Cannot reach the API server", HttpStatusCode.ServiceUnavailable);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var message = $"{(int)response.StatusCode} {response.ReasonPhrase}";
                try
                {
                    using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
                    if (doc.RootElement.TryGetProperty("error", out var e) && e.GetString() is { } text)
                        message = text;
                }
                catch (JsonException) { }
                throw new ApiException(message, response.StatusCode);
            }

            if (typeof(T) == typeof(Empty) || response.StatusCode == HttpStatusCode.NoContent)
                return default;
            return await response.Content.ReadFromJsonAsync<T>();
        }
    }

    private Task SendAsync(HttpMethod method, string url, object? body = null) =>
        SendAsync<Empty>(method, url, body);

    public Task<AuthResult?> LoginAsync(string email, string password) =>
        SendAsync<AuthResult>(HttpMethod.Post, "/api/auth/login", new { email, password });

    public Task<AuthResult?> RegisterAsync(string name, string email, string password) =>
        SendAsync<AuthResult>(HttpMethod.Post, "/api/auth/register", new { name, email, password });

    public Task<UserInfo?> MeAsync() => SendAsync<UserInfo>(HttpMethod.Get, "/api/auth/me");

    public async Task<List<ProductDto>> GetProductsAsync(string? q, string? category, string? sort)
    {
        var url = $"/api/products?q={Uri.EscapeDataString(q ?? "")}&category={Uri.EscapeDataString(category ?? "")}&sort={sort}";
        return await SendAsync<List<ProductDto>>(HttpMethod.Get, url) ?? new();
    }

    public async Task<List<string>> GetCategoriesAsync() =>
        await SendAsync<List<string>>(HttpMethod.Get, "/api/products/categories") ?? new();

    public Task SaveProductAsync(int? id, ProductDto p)
    {
        var body = new { p.Name, p.Description, p.Category, p.Price, p.Stock, p.Emoji };
        return id is null
            ? SendAsync(HttpMethod.Post, "/api/products", body)
            : SendAsync(HttpMethod.Put, $"/api/products/{id}", body);
    }

    public Task DeleteProductAsync(int id) => SendAsync(HttpMethod.Delete, $"/api/products/{id}");

    public Task<OrderDto?> PlaceOrderAsync(IEnumerable<CartLine> lines) =>
        SendAsync<OrderDto>(HttpMethod.Post, "/api/orders",
            new { items = lines.Select(l => new { productId = l.ProductId, quantity = l.Quantity }) });

    public async Task<List<OrderDto>> GetMyOrdersAsync() =>
        await SendAsync<List<OrderDto>>(HttpMethod.Get, "/api/orders") ?? new();

    public async Task<List<OrderDto>> GetAllOrdersAsync() =>
        await SendAsync<List<OrderDto>>(HttpMethod.Get, "/api/admin/orders") ?? new();

    public Task UpdateOrderStatusAsync(int id, string status) =>
        SendAsync(HttpMethod.Put, $"/api/admin/orders/{id}/status", new { status });

    public async Task<StatsDto> GetStatsAsync() =>
        await SendAsync<StatsDto>(HttpMethod.Get, "/api/admin/stats") ?? new();
}
