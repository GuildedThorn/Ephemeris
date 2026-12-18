using System.Text.RegularExpressions;
using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;

namespace Ephemeris.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed partial class AuthController(
    EphemerisStore store,
    JwtTokenService tokens) : ControllerBase
{
    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9._-]{2,39}$")]
    private static partial Regex UsernamePattern();

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> GetMe(CancellationToken cancellationToken)
    {
        string? username = User.FindFirst("name")?.Value;
        if (string.IsNullOrEmpty(username)) return Unauthorized("Username is missing from the token.");

        User? user = await store.FindUserByUsernameAsync(username, cancellationToken);
        return user is null ? NotFound("User not found.") : Ok(ToSafeUser(user));
    }

    [Authorize]
    [HttpGet("check")]
    public IActionResult CheckAuthentication() => Ok(new { authenticated = true });

    [EnableRateLimiting("auth")]
    [HttpPost("login")]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken)
    {
        User? user = await store.FindUserByUsernameAsync(request.Username.Trim(), cancellationToken);
        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            return Unauthorized("Invalid credentials.");

        if (user.TwoFactorEnabled)
            return Ok(new { twoFactorRequired = true });

        tokens.IssueCookie(Response, user);
        return Ok(new { twoFactorRequired = false });
    }

    [EnableRateLimiting("auth")]
    [HttpPost("register")]
    public async Task<IActionResult> RegisterUser(
        [FromBody] RegisterRequest request,
        CancellationToken cancellationToken)
    {
        string username = request.Username.Trim();
        if (!UsernamePattern().IsMatch(username))
            return BadRequest("Username must be 3–40 characters and use letters, numbers, dots, dashes, or underscores.");
        if (request.Password.Length < 10 || request.Password.Length > 256)
            return BadRequest("Password must be between 10 and 256 characters.");
        if (await store.FindUserByUsernameAsync(username, cancellationToken) is not null)
            return Conflict("User already exists.");

        bool firstUser = await store.CountUsersAsync(cancellationToken) == 0;
        var user = new User
        {
            Id = Guid.NewGuid().ToString("N"),
            Username = username,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, workFactor: 12),
            Role = firstUser ? "owner" : "user",
            Permissions = ["projects.read", "projects.write", "proposals.review"],
            CreatedAt = DateTime.UtcNow,
        };

        try
        {
            await store.InsertUserAsync(user, cancellationToken);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            return Conflict("User already exists.");
        }

        return Ok(new
        {
            message = firstUser
                ? "Owner account created."
                : "User registered successfully.",
            role = user.Role,
        });
    }

    [Authorize(Roles = "owner")]
    [HttpGet("user/{id}")]
    public async Task<IActionResult> GetUser(string id, CancellationToken cancellationToken)
    {
        User? user = await store.FindUserByIdAsync(id, cancellationToken);
        return user is null ? NotFound() : Ok(ToSafeUser(user));
    }

    [Authorize]
    [HttpPost("logout")]
    public IActionResult Logout()
    {
        Response.Cookies.Delete("token", new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
        });
        return Ok(new { message = "Logged out successfully." });
    }

    private static object ToSafeUser(User user) => new
    {
        id = user.Id,
        name = user.Username,
        username = user.Username,
        role = user.Role,
        avatarUrl = user.AvatarUrl,
        firstName = user.FirstName,
        lastName = user.LastName,
        email = user.Email,
        permissions = user.Permissions,
        twoFactorEnabled = user.TwoFactorEnabled,
        createdAt = user.CreatedAt,
    };
}
