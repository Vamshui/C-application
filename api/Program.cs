using Dapper;
using Npgsql;

DefaultTypeMap.MatchNamesWithUnderscores = true;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls($"http://0.0.0.0:{Environment.GetEnvironmentVariable("PORT") ?? "4000"}");

var dataSource = NpgsqlDataSource.Create(
    ConnectionStringFromUrl(Environment.GetEnvironmentVariable("DATABASE_URL")
        ?? "postgres://postgres:postgres@localhost:5432/appdb"));
builder.Services.AddSingleton(dataSource);

var app = builder.Build();

await Database.InitAsync(dataSource, app.Logger);

app.MapGet("/health", async (NpgsqlDataSource db) =>
{
    await using var conn = await db.OpenConnectionAsync();
    await conn.ExecuteScalarAsync("SELECT 1");
    return Results.Ok(new { status = "ok" });
});

// ---------- Auth ----------
var auth = app.MapGroup("/api/auth");

auth.MapPost("/register", async (RegisterRequest r, NpgsqlDataSource db) =>
{
    if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.Email) || !r.Email.Contains('@'))
        return Results.BadRequest(new { error = "A valid name and email are required" });
    if ((r.Password?.Length ?? 0) < 6)
        return Results.BadRequest(new { error = "Password must be at least 6 characters" });

    var email = r.Email.Trim().ToLowerInvariant();
    await using var conn = await db.OpenConnectionAsync();
    if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM users WHERE email = @email)", new { email }))
        return Results.Conflict(new { error = "That email is already registered" });

    var user = new User { Email = email, Name = r.Name.Trim(), Role = "customer" };
    user.Id = await conn.ExecuteScalarAsync<int>(
        "INSERT INTO users (email, name, password_hash) VALUES (@email, @name, @hash) RETURNING id",
        new { email, name = user.Name, hash = Auth.Hash(r.Password!) });
    return Results.Ok(await Auth.IssueTokenAsync(conn, user));
});

auth.MapPost("/login", async (LoginRequest r, NpgsqlDataSource db) =>
{
    var email = (r.Email ?? "").Trim().ToLowerInvariant();
    await using var conn = await db.OpenConnectionAsync();
    var user = await conn.QuerySingleOrDefaultAsync<User>("SELECT * FROM users WHERE email = @email", new { email });
    if (user is null || !Auth.Verify(r.Password ?? "", user.PasswordHash))
        return Results.Json(new { error = "Invalid email or password" }, statusCode: 401);
    return Results.Ok(await Auth.IssueTokenAsync(conn, user));
});

auth.MapGet("/me", async (HttpContext ctx, NpgsqlDataSource db) =>
{
    var (user, error) = await Auth.RequireAsync(ctx, db);
    return error ?? Results.Ok(new UserInfo(user!.Id, user.Name, user.Email, user.Role));
});

// ---------- Products ----------
var products = app.MapGroup("/api/products");

products.MapGet("/", async (string? q, string? category, string? sort, NpgsqlDataSource db) =>
{
    var sql = new System.Text.StringBuilder("SELECT * FROM products WHERE active");
    var args = new DynamicParameters();
    if (!string.IsNullOrWhiteSpace(q))
    {
        sql.Append(" AND (name ILIKE @q OR description ILIKE @q OR category ILIKE @q)");
        args.Add("q", $"%{q.Trim()}%");
    }
    if (!string.IsNullOrWhiteSpace(category))
    {
        sql.Append(" AND category = @category");
        args.Add("category", category);
    }
    sql.Append(sort switch
    {
        "price_asc" => " ORDER BY price ASC, id",
        "price_desc" => " ORDER BY price DESC, id",
        "name" => " ORDER BY name ASC",
        _ => " ORDER BY id DESC",
    });

    await using var conn = await db.OpenConnectionAsync();
    return Results.Ok(await conn.QueryAsync<Product>(sql.ToString(), args));
});

products.MapGet("/categories", async (NpgsqlDataSource db) =>
{
    await using var conn = await db.OpenConnectionAsync();
    return Results.Ok(await conn.QueryAsync<string>(
        "SELECT DISTINCT category FROM products WHERE active ORDER BY category"));
});

products.MapPost("/", async (ProductRequest r, HttpContext ctx, NpgsqlDataSource db) =>
{
    var (_, error) = await Auth.RequireAsync(ctx, db, admin: true);
    if (error is not null) return error;
    if (ValidateProduct(r) is { } problem) return Results.BadRequest(new { error = problem });

    await using var conn = await db.OpenConnectionAsync();
    var product = await conn.QuerySingleAsync<Product>(
        """
        INSERT INTO products (name, description, category, price, stock, emoji)
        VALUES (@Name, @Description, @Category, @Price, @Stock, @Emoji) RETURNING *
        """,
        ProductArgs(r));
    return Results.Created($"/api/products/{product.Id}", product);
});

products.MapPut("/{id:int}", async (int id, ProductRequest r, HttpContext ctx, NpgsqlDataSource db) =>
{
    var (_, error) = await Auth.RequireAsync(ctx, db, admin: true);
    if (error is not null) return error;
    if (ValidateProduct(r) is { } problem) return Results.BadRequest(new { error = problem });

    await using var conn = await db.OpenConnectionAsync();
    var product = await conn.QuerySingleOrDefaultAsync<Product>(
        """
        UPDATE products SET name = @Name, description = @Description, category = @Category,
               price = @Price, stock = @Stock, emoji = @Emoji
        WHERE id = @id AND active RETURNING *
        """,
        new { id, Name = r.Name!.Trim(), Description = r.Description?.Trim() ?? "", Category = r.Category!.Trim(), r.Price, r.Stock, Emoji = ProductEmoji(r) });
    return product is null ? Results.NotFound() : Results.Ok(product);
});

products.MapDelete("/{id:int}", async (int id, HttpContext ctx, NpgsqlDataSource db) =>
{
    var (_, error) = await Auth.RequireAsync(ctx, db, admin: true);
    if (error is not null) return error;

    // Soft delete keeps old orders intact.
    await using var conn = await db.OpenConnectionAsync();
    var rows = await conn.ExecuteAsync("UPDATE products SET active = FALSE WHERE id = @id AND active", new { id });
    return rows > 0 ? Results.NoContent() : Results.NotFound();
});

// ---------- Orders ----------
var orders = app.MapGroup("/api/orders");

orders.MapPost("/", async (OrderRequest r, HttpContext ctx, NpgsqlDataSource db) =>
{
    var (user, error) = await Auth.RequireAsync(ctx, db);
    if (error is not null) return error;

    var wanted = (r.Items ?? new())
        .Where(i => i.Quantity > 0)
        .GroupBy(i => i.ProductId)
        .Select(g => (ProductId: g.Key, Quantity: g.Sum(i => i.Quantity)))
        .ToList();
    if (wanted.Count == 0)
        return Results.BadRequest(new { error = "Your cart is empty" });

    await using var conn = await db.OpenConnectionAsync();
    await using var tx = await conn.BeginTransactionAsync();

    var lines = new List<(Product Product, int Quantity)>();
    foreach (var (productId, quantity) in wanted.OrderBy(w => w.ProductId))
    {
        var product = await conn.QuerySingleOrDefaultAsync<Product>(
            "SELECT * FROM products WHERE id = @productId AND active FOR UPDATE", new { productId }, tx);
        if (product is null)
            return Results.BadRequest(new { error = "A product in your cart is no longer available" });
        if (product.Stock < quantity)
            return Results.BadRequest(new { error = $"Only {product.Stock} of \"{product.Name}\" left in stock" });
        lines.Add((product, quantity));
    }

    var total = lines.Sum(l => l.Product.Price * l.Quantity);
    var orderId = await conn.ExecuteScalarAsync<int>(
        "INSERT INTO orders (user_id, total) VALUES (@userId, @total) RETURNING id",
        new { userId = user!.Id, total }, tx);

    foreach (var (product, quantity) in lines)
    {
        await conn.ExecuteAsync(
            "INSERT INTO order_items (order_id, product_id, product_name, unit_price, quantity) VALUES (@orderId, @productId, @name, @price, @quantity)",
            new { orderId, productId = product.Id, name = product.Name, price = product.Price, quantity }, tx);
        await conn.ExecuteAsync("UPDATE products SET stock = stock - @quantity WHERE id = @id",
            new { quantity, id = product.Id }, tx);
    }

    await tx.CommitAsync();
    var created = (await Orders.QueryAsync(conn, "WHERE o.id = @orderId", new { orderId })).Single();
    return Results.Created($"/api/orders/{orderId}", created);
});

orders.MapGet("/", async (HttpContext ctx, NpgsqlDataSource db) =>
{
    var (user, error) = await Auth.RequireAsync(ctx, db);
    if (error is not null) return error;

    await using var conn = await db.OpenConnectionAsync();
    return Results.Ok(await Orders.QueryAsync(conn, "WHERE o.user_id = @userId", new { userId = user!.Id }));
});

// ---------- Admin ----------
var admin = app.MapGroup("/api/admin");

admin.MapGet("/orders", async (HttpContext ctx, NpgsqlDataSource db) =>
{
    var (_, error) = await Auth.RequireAsync(ctx, db, admin: true);
    if (error is not null) return error;

    await using var conn = await db.OpenConnectionAsync();
    return Results.Ok(await Orders.QueryAsync(conn, "", null, limit: 100));
});

admin.MapPut("/orders/{id:int}/status", async (int id, StatusRequest r, HttpContext ctx, NpgsqlDataSource db) =>
{
    var (_, error) = await Auth.RequireAsync(ctx, db, admin: true);
    if (error is not null) return error;

    var allowed = new[] { "Placed", "Shipped", "Delivered", "Cancelled" };
    if (r.Status is null || !allowed.Contains(r.Status))
        return Results.BadRequest(new { error = "Invalid status" });

    await using var conn = await db.OpenConnectionAsync();
    await using var tx = await conn.BeginTransactionAsync();
    var current = await conn.QuerySingleOrDefaultAsync<string>(
        "SELECT status FROM orders WHERE id = @id FOR UPDATE", new { id }, tx);
    if (current is null) return Results.NotFound();
    if (current == "Cancelled") return Results.BadRequest(new { error = "Cancelled orders cannot be changed" });

    await conn.ExecuteAsync("UPDATE orders SET status = @status WHERE id = @id", new { status = r.Status, id }, tx);
    if (r.Status == "Cancelled")
        await conn.ExecuteAsync(
            "UPDATE products p SET stock = p.stock + oi.quantity FROM order_items oi WHERE oi.order_id = @id AND oi.product_id = p.id",
            new { id }, tx);
    await tx.CommitAsync();
    return Results.NoContent();
});

admin.MapGet("/stats", async (HttpContext ctx, NpgsqlDataSource db) =>
{
    var (_, error) = await Auth.RequireAsync(ctx, db, admin: true);
    if (error is not null) return error;

    await using var conn = await db.OpenConnectionAsync();
    var stats = await conn.QuerySingleAsync<StatsDto>(
        """
        SELECT COALESCE(SUM(total), 0) AS revenue,
               COUNT(*) AS orders,
               (SELECT COUNT(*) FROM users WHERE role = 'customer') AS customers,
               (SELECT COUNT(*) FROM products WHERE active) AS products,
               COALESCE(AVG(total), 0) AS average_order
        FROM orders WHERE status <> 'Cancelled'
        """);

    stats.RevenueByDay = (await conn.QueryAsync<DayStat>(
        """
        SELECT to_char(d, 'DD Mon') AS label,
               COALESCE(SUM(o.total), 0) AS revenue,
               COUNT(o.id) AS orders
        FROM generate_series(((now() AT TIME ZONE 'UTC')::date - 13)::timestamp,
                             (now() AT TIME ZONE 'UTC')::date::timestamp, interval '1 day') d
        LEFT JOIN orders o ON (o.created_at AT TIME ZONE 'UTC')::date = d::date AND o.status <> 'Cancelled'
        GROUP BY d ORDER BY d
        """)).ToList();

    stats.TopProducts = (await conn.QueryAsync<TopProductStat>(
        """
        SELECT oi.product_name AS name, SUM(oi.quantity) AS quantity, SUM(oi.quantity * oi.unit_price) AS revenue
        FROM order_items oi JOIN orders o ON o.id = oi.order_id
        WHERE o.status <> 'Cancelled'
        GROUP BY oi.product_name ORDER BY revenue DESC LIMIT 5
        """)).ToList();

    stats.ByCategory = (await conn.QueryAsync<CategoryStat>(
        """
        SELECT p.category, SUM(oi.quantity * oi.unit_price) AS revenue
        FROM order_items oi
        JOIN orders o ON o.id = oi.order_id
        JOIN products p ON p.id = oi.product_id
        WHERE o.status <> 'Cancelled'
        GROUP BY p.category ORDER BY revenue DESC
        """)).ToList();

    stats.LowStock = (await conn.QueryAsync<Product>(
        "SELECT * FROM products WHERE active AND stock <= 5 ORDER BY stock, name")).ToList();

    return Results.Ok(stats);
});

app.Run();

static string? ValidateProduct(ProductRequest r)
{
    if (string.IsNullOrWhiteSpace(r.Name)) return "Name is required";
    if (string.IsNullOrWhiteSpace(r.Category)) return "Category is required";
    if (r.Price < 0) return "Price cannot be negative";
    if (r.Stock < 0) return "Stock cannot be negative";
    return null;
}

static string ProductEmoji(ProductRequest r) => string.IsNullOrWhiteSpace(r.Emoji) ? "📦" : r.Emoji.Trim();

static object ProductArgs(ProductRequest r) => new
{
    Name = r.Name!.Trim(),
    Description = r.Description?.Trim() ?? "",
    Category = r.Category!.Trim(),
    r.Price,
    r.Stock,
    Emoji = ProductEmoji(r),
};

static string ConnectionStringFromUrl(string url)
{
    if (!url.StartsWith("postgres://") && !url.StartsWith("postgresql://"))
        return url;

    var uri = new Uri(url);
    var userInfo = uri.UserInfo.Split(':', 2);
    return new NpgsqlConnectionStringBuilder
    {
        Host = uri.Host,
        Port = uri.Port > 0 ? uri.Port : 5432,
        Username = Uri.UnescapeDataString(userInfo[0]),
        Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
        Database = uri.AbsolutePath.TrimStart('/')
    }.ConnectionString;
}
