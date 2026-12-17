public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "customer";
    public DateTime CreatedAt { get; set; }
}

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public string Emoji { get; set; } = "";
    public bool Active { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class OrderItemRow
{
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
}

public class OrderDto
{
    public int Id { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string CustomerName { get; set; } = "";
    public string CustomerEmail { get; set; } = "";
    public long ItemCount { get; set; }
    public List<OrderItemRow> Items { get; set; } = new();
}

public class DayStat
{
    public string Label { get; set; } = "";
    public decimal Revenue { get; set; }
    public long Orders { get; set; }
}

public class TopProductStat
{
    public string Name { get; set; } = "";
    public long Quantity { get; set; }
    public decimal Revenue { get; set; }
}

public class CategoryStat
{
    public string Category { get; set; } = "";
    public decimal Revenue { get; set; }
}

public class StatsDto
{
    public decimal Revenue { get; set; }
    public long Orders { get; set; }
    public long Customers { get; set; }
    public long Products { get; set; }
    public decimal AverageOrder { get; set; }
    public List<DayStat> RevenueByDay { get; set; } = new();
    public List<TopProductStat> TopProducts { get; set; } = new();
    public List<CategoryStat> ByCategory { get; set; } = new();
    public List<Product> LowStock { get; set; } = new();
}

public record UserInfo(int Id, string Name, string Email, string Role);
public record AuthResult(string Token, UserInfo User);
public record RegisterRequest(string? Name, string? Email, string? Password);
public record LoginRequest(string? Email, string? Password);
public record ProductRequest(string? Name, string? Description, string? Category, decimal Price, int Stock, string? Emoji);
public record OrderLineRequest(int ProductId, int Quantity);
public record OrderRequest(List<OrderLineRequest>? Items);
public record StatusRequest(string? Status);
