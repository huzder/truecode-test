namespace WebApi.Auth;

public sealed class LoginResponse
{
    public string AccessToken { get; set; } = null!;

    public DateTime ExpiresAt { get; set; }
}
