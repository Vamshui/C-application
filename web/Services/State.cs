using System.Globalization;
using Web.Models;

namespace Web.Services;

public static class Fmt
{
    public static string Money(decimal v) =>
        "₹" + v.ToString(v % 1 == 0 ? "N0" : "N2", CultureInfo.InvariantCulture);

    public static string Date(DateTime d) =>
        d.ToUniversalTime().ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture) + " UTC";
}

public class SessionState
{
    public string? Token { get; private set; }
    public UserInfo? User { get; private set; }
    public bool IsLoggedIn => User is not null;
    public bool IsAdmin => User?.Role == "admin";
    public event Action? Changed;

    public void SignIn(AuthResult result)
    {
        Token = result.Token;
        User = result.User;
        Changed?.Invoke();
    }

    public void Restore(string token, UserInfo user)
    {
        Token = token;
        User = user;
        Changed?.Invoke();
    }

    public void SignOut()
    {
        Token = null;
        User = null;
        Changed?.Invoke();
    }
}

public class CartState
{
    private readonly List<CartLine> lines = new();

    public IReadOnlyList<CartLine> Lines => lines;
    public int Count => lines.Sum(l => l.Quantity);
    public decimal Total => lines.Sum(l => l.Price * l.Quantity);
    public event Action? Changed;

    public bool Add(ProductDto p)
    {
        var line = lines.FirstOrDefault(l => l.ProductId == p.Id);
        if (line is null)
        {
            if (p.Stock < 1) return false;
            lines.Add(new CartLine { ProductId = p.Id, Name = p.Name, Emoji = p.Emoji, Price = p.Price, Stock = p.Stock, Quantity = 1 });
        }
        else
        {
            if (line.Quantity >= p.Stock) return false;
            line.Quantity++;
        }
        Changed?.Invoke();
        return true;
    }

    public void SetQuantity(CartLine line, int quantity)
    {
        if (quantity <= 0) lines.Remove(line);
        else line.Quantity = Math.Min(quantity, line.Stock);
        Changed?.Invoke();
    }

    public void Clear()
    {
        lines.Clear();
        Changed?.Invoke();
    }

    public void Load(IEnumerable<CartLine> saved)
    {
        lines.Clear();
        lines.AddRange(saved);
        Changed?.Invoke();
    }
}
