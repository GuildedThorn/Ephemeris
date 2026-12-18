using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ephemeris.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class UserController(EphemerisStore store) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("me")]
    public async Task<IActionResult> GetUserData(CancellationToken cancellationToken)
    {
        string? username = User.FindFirst("name")?.Value;
        if (string.IsNullOrEmpty(username)) return NoContent();

        User? user = await store.FindUserByUsernameAsync(username, cancellationToken);
        if (user is null) return NoContent();
        return Ok(new
        {
            name = user.Username,
            role = user.Role,
            avatarUrl = user.AvatarUrl,
            firstName = user.FirstName,
            lastName = user.LastName,
            email = user.Email,
        });
    }

    [Authorize(Policy = "PrivilegedOnly")]
    [HttpPost("updateData")]
    public async Task<IActionResult> UpdateUserData(
        [FromBody] UpdateUserRequest request,
        CancellationToken cancellationToken)
    {
        string? username = User.FindFirst("name")?.Value;
        if (string.IsNullOrEmpty(username)) return Unauthorized("Username is missing from the token.");

        User? user = await store.FindUserByUsernameAsync(username, cancellationToken);
        if (user is null) return NotFound("User not found.");

        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            string email = request.Email.Trim();
            try
            {
                var address = new System.Net.Mail.MailAddress(email);
                if (!string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase))
                    return BadRequest("Invalid email format.");
            }
            catch (FormatException)
            {
                return BadRequest("Invalid email format.");
            }
            user.Email = email;
        }

        if (!string.IsNullOrWhiteSpace(request.FirstName))
            user.FirstName = NormalizeName(request.FirstName);
        if (!string.IsNullOrWhiteSpace(request.LastName))
            user.LastName = NormalizeName(request.LastName);

        await store.UpdateUserAsync(user, cancellationToken);
        return Ok(new { message = "User data updated successfully." });
    }

    private static string NormalizeName(string value)
    {
        string trimmed = value.Trim();
        return trimmed.Length == 0
            ? string.Empty
            : char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
    }
}
