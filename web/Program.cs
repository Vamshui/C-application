using Web.Components;
using Web.Services;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls($"http://0.0.0.0:{Environment.GetEnvironmentVariable("PORT") ?? "5000"}");

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddHttpClient("api", c =>
    c.BaseAddress = new Uri(Environment.GetEnvironmentVariable("API_URL") ?? "http://localhost:4000"));
builder.Services.AddScoped<SessionState>();
builder.Services.AddScoped<CartState>();
builder.Services.AddScoped<ApiClient>();

var app = builder.Build();

app.UseStaticFiles();
app.UseAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
