using System.Security.Cryptography;
using Dapper;
using Npgsql;

public static class Auth
{
    private const int Iterations = 100_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split(':');
        if (parts.Length != 2) return false;
        var salt = Convert.FromBase64String(parts[0]);
        var expected = Convert.FromBase64String(parts[1]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public static async Task<AuthResult> IssueTokenAsync(NpgsqlConnection conn, User user)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await conn.ExecuteAsync("INSERT INTO sessions (token, user_id) VALUES (@token, @userId)",
            new { token, userId = user.Id });
        return new AuthResult(token, new UserInfo(user.Id, user.Name, user.Email, user.Role));
    }

    public static async Task<(User? User, IResult? Error)> RequireAsync(
        HttpContext ctx, NpgsqlDataSource db, bool admin = false)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return (null, Results.Json(new { error = "Please log in first" }, statusCode: 401));

        var token = header["Bearer ".Length..].Trim();
        await using var conn = await db.OpenConnectionAsync();
        var user = await conn.QuerySingleOrDefaultAsync<User>(
            "SELECT u.* FROM sessions s JOIN users u ON u.id = s.user_id WHERE s.token = @token", new { token });

        if (user is null)
            return (null, Results.Json(new { error = "Session expired, please log in again" }, statusCode: 401));
        if (admin && user.Role != "admin")
            return (null, Results.Json(new { error = "Admin access only" }, statusCode: 403));
        return (user, null);
    }
}
