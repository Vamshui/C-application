using Dapper;
using Npgsql;

public static class Orders
{
    public static async Task<List<OrderDto>> QueryAsync(
        NpgsqlConnection conn, string where, object? args, int limit = 200)
    {
        var orders = (await conn.QueryAsync<OrderDto>(
            $"""
            SELECT o.id, o.total, o.status, o.created_at,
                   u.name AS customer_name, u.email AS customer_email,
                   (SELECT COALESCE(SUM(quantity), 0) FROM order_items WHERE order_id = o.id) AS item_count
            FROM orders o JOIN users u ON u.id = o.user_id
            {where}
            ORDER BY o.id DESC LIMIT {limit}
            """, args)).ToList();

        if (orders.Count == 0) return orders;

        var items = await conn.QueryAsync<OrderItemRow>(
            "SELECT * FROM order_items WHERE order_id = ANY(@ids) ORDER BY id",
            new { ids = orders.Select(o => o.Id).ToArray() });
        var byOrder = items.ToLookup(i => i.OrderId);
        foreach (var order in orders)
            order.Items = byOrder[order.Id].ToList();
        return orders;
    }
}
