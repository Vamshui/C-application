using Dapper;
using Npgsql;

public static class Database
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS users (
            id            SERIAL PRIMARY KEY,
            email         TEXT NOT NULL UNIQUE,
            name          TEXT NOT NULL,
            password_hash TEXT NOT NULL,
            role          TEXT NOT NULL DEFAULT 'customer',
            created_at    TIMESTAMPTZ NOT NULL DEFAULT now()
        );
        CREATE TABLE IF NOT EXISTS sessions (
            token      TEXT PRIMARY KEY,
            user_id    INT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
            created_at TIMESTAMPTZ NOT NULL DEFAULT now()
        );
        CREATE TABLE IF NOT EXISTS products (
            id          SERIAL PRIMARY KEY,
            name        TEXT NOT NULL,
            description TEXT NOT NULL DEFAULT '',
            category    TEXT NOT NULL,
            price       NUMERIC(10,2) NOT NULL CHECK (price >= 0),
            stock       INT NOT NULL DEFAULT 0 CHECK (stock >= 0),
            emoji       TEXT NOT NULL DEFAULT '📦',
            active      BOOLEAN NOT NULL DEFAULT TRUE,
            created_at  TIMESTAMPTZ NOT NULL DEFAULT now()
        );
        CREATE TABLE IF NOT EXISTS orders (
            id         SERIAL PRIMARY KEY,
            user_id    INT NOT NULL REFERENCES users(id),
            total      NUMERIC(10,2) NOT NULL,
            status     TEXT NOT NULL DEFAULT 'Placed',
            created_at TIMESTAMPTZ NOT NULL DEFAULT now()
        );
        CREATE TABLE IF NOT EXISTS order_items (
            id           SERIAL PRIMARY KEY,
            order_id     INT NOT NULL REFERENCES orders(id) ON DELETE CASCADE,
            product_id   INT NOT NULL REFERENCES products(id),
            product_name TEXT NOT NULL,
            unit_price   NUMERIC(10,2) NOT NULL,
            quantity     INT NOT NULL CHECK (quantity > 0)
        );
        """;

    private static readonly (string Name, string Description, string Category, decimal Price, int Stock, string Emoji)[] Products =
    {
        ("Wireless Headphones", "Noise-cancelling over-ear headphones with 30h battery.", "Electronics", 2499, 25, "🎧"),
        ("Smart Watch", "Track steps, heart rate and notifications on your wrist.", "Electronics", 4999, 12, "⌚"),
        ("Bluetooth Speaker", "Portable waterproof speaker with deep bass.", "Electronics", 1799, 30, "🔊"),
        ("Mechanical Keyboard", "RGB backlit keyboard with tactile blue switches.", "Electronics", 3299, 4, "⌨️"),
        ("Power Bank 20000mAh", "Fast-charging power bank with dual USB ports.", "Electronics", 1299, 40, "🔋"),
        ("Classic Sneakers", "Comfortable everyday sneakers in white.", "Fashion", 2199, 18, "👟"),
        ("Denim Jacket", "Timeless medium-wash denim jacket.", "Fashion", 1999, 10, "🧥"),
        ("Travel Backpack", "35L backpack with laptop sleeve and rain cover.", "Fashion", 1499, 22, "🎒"),
        ("Coffee Maker", "Programmable drip coffee maker, 12 cups.", "Home", 2799, 8, "☕"),
        ("LED Desk Lamp", "Dimmable desk lamp with USB charging port.", "Home", 899, 35, "💡"),
        ("Scented Candle Set", "Set of 3 soy candles: lavender, vanilla, sandalwood.", "Home", 599, 50, "🕯️"),
        ("The C# Handbook", "Practical guide to modern C# and .NET.", "Books", 1599, 15, "📘"),
        ("Easy Home Cooking", "100 quick recipes for busy weeknights.", "Books", 799, 3, "📗"),
        ("Yoga Mat", "Non-slip 6mm yoga mat with carry strap.", "Sports", 799, 28, "🧘"),
        ("Dumbbell Set", "Adjustable dumbbells, 2 x 10 kg.", "Sports", 2999, 9, "🏋️"),
        ("Steel Water Bottle", "Insulated 750ml bottle keeps drinks cold for 24h.", "Sports", 499, 60, "🍶"),
    };

    public static async Task InitAsync(NpgsqlDataSource db, ILogger logger)
    {
        // Postgres may still be starting when the API boots, so retry for a while.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var conn = await db.OpenConnectionAsync();
                await conn.ExecuteAsync(Schema);
                await SeedAsync(conn);
                return;
            }
            catch (Exception ex) when (attempt < 30)
            {
                logger.LogWarning("Database not ready (attempt {Attempt}): {Message}", attempt, ex.Message);
                await Task.Delay(2000);
            }
        }
    }

    private static async Task SeedAsync(NpgsqlConnection conn)
    {
        if (await conn.ExecuteScalarAsync<long>("SELECT count(*) FROM users") == 0)
        {
            var users = new[]
            {
                ("Admin", "admin@shop.com", "admin123", "admin"),
                ("Demo Customer", "demo@shop.com", "demo123", "customer"),
                ("Aarav Sharma", "aarav@example.com", "password", "customer"),
                ("Priya Reddy", "priya@example.com", "password", "customer"),
                ("Rahul Verma", "rahul@example.com", "password", "customer"),
                ("Sneha Iyer", "sneha@example.com", "password", "customer"),
            };
            foreach (var (name, email, password, role) in users)
                await conn.ExecuteAsync(
                    "INSERT INTO users (email, name, password_hash, role) VALUES (@email, @name, @hash, @role)",
                    new { email, name, hash = Auth.Hash(password), role });
        }

        if (await conn.ExecuteScalarAsync<long>("SELECT count(*) FROM products") == 0)
        {
            foreach (var p in Products)
                await conn.ExecuteAsync(
                    "INSERT INTO products (name, description, category, price, stock, emoji) VALUES (@Name, @Description, @Category, @Price, @Stock, @Emoji)",
                    new { p.Name, p.Description, p.Category, p.Price, p.Stock, p.Emoji });
        }

        if (await conn.ExecuteScalarAsync<long>("SELECT count(*) FROM orders") == 0)
            await SeedOrdersAsync(conn);
    }

    // Past orders so the admin charts have something to show.
    private static async Task SeedOrdersAsync(NpgsqlConnection conn)
    {
        var rnd = new Random(42);
        var customerIds = (await conn.QueryAsync<int>("SELECT id FROM users WHERE role = 'customer'")).ToList();
        var products = (await conn.QueryAsync<Product>("SELECT * FROM products")).ToList();

        for (var i = 0; i < 45; i++)
        {
            var daysAgo = rnd.Next(0, 14);
            var created = DateTime.UtcNow.AddDays(-daysAgo).AddMinutes(-rnd.Next(0, 600));
            var status = daysAgo > 5 ? "Delivered" : daysAgo > 2 ? "Shipped" : "Placed";
            var picks = products.OrderBy(_ => rnd.Next()).Take(rnd.Next(1, 4))
                .Select(p => (Product: p, Qty: rnd.Next(1, 4))).ToList();
            var total = picks.Sum(x => x.Product.Price * x.Qty);

            var orderId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO orders (user_id, total, status, created_at) VALUES (@userId, @total, @status, @created) RETURNING id",
                new { userId = customerIds[rnd.Next(customerIds.Count)], total, status, created });

            foreach (var (product, qty) in picks)
                await conn.ExecuteAsync(
                    "INSERT INTO order_items (order_id, product_id, product_name, unit_price, quantity) VALUES (@orderId, @productId, @name, @price, @qty)",
                    new { orderId, productId = product.Id, name = product.Name, price = product.Price, qty });
        }
    }
}
