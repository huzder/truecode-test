using System.ComponentModel.DataAnnotations;

namespace WebApi.Auth;

public sealed class LoginRequest
{
    [Required]
    public string Email { get; set; } = null!;

    [Required]
    public string Password { get; set; } = null!;
}
