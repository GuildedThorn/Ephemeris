#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ephemeris.Controllers;

// WebAuthn / FIDO2 (YubiKey) ceremonies. Credentials are registered as
// discoverable (resident) keys, so the same key works for BOTH passwordless
// login (assert with no username) and as a second factor (assert with username
// after a password check).
//
// NOTE: this targets Fido2NetLib v4 (the *Params object API). It is written
// from the library docs but has not been compiled here — verify the few spots
// marked "VERIFY:" against your installed Fido2 version, then test on HTTPS with
// a real key.
[ApiController]
[Route("/api/[controller]")]
public class WebAuthnController(
    IFido2 fido2,
    EphemerisStore store,
    WebAuthnChallengeStore challenges,
    JwtTokenService tokens) : ControllerBase {

    private string? CurrentUsername =>
        User.FindFirst("name")?.Value ?? User.Identity?.Name;

    // ───────────────────────── Registration ─────────────────────────

    public class RegisterFinishRequest {
        public string Id { get; set; } = string.Empty;
        public string? Nickname { get; set; }
        public AuthenticatorAttestationRawResponse Response { get; set; } = null!;
    }

    [Authorize]
    [HttpPost("register/begin")]
    public async Task<IActionResult> RegisterBegin() {
        var username = CurrentUsername;
        if (string.IsNullOrEmpty(username)) return Unauthorized();

        var user = await store.FindUserByUsernameAsync(username);
        if (user == null) return Unauthorized();

        var existing = await store.ListCredentialsAsync(user.Id);
        var excludeCredentials = existing
            .Select(c => new PublicKeyCredentialDescriptor(c.CredentialId))
            .ToList();

        var fidoUser = new Fido2User {
            Id = Encoding.UTF8.GetBytes(user.Id),
            Name = user.Username,
            DisplayName = string.IsNullOrWhiteSpace(user.FirstName)
                ? user.Username
                : $"{user.FirstName} {user.LastName}".Trim(),
        };

        var options = fido2.RequestNewCredential(new RequestNewCredentialParams {
            User = fidoUser,
            ExcludeCredentials = excludeCredentials,
            AuthenticatorSelection = new AuthenticatorSelection {
                ResidentKey = ResidentKeyRequirement.Required, // discoverable → passwordless
                UserVerification = UserVerificationRequirement.Preferred,
            },
            AttestationPreference = AttestationConveyancePreference.None,
        });

        var optionsJson = options.ToJson();
        var id = challenges.Put(optionsJson, username);
        return Ok(new { id, optionsJson });
    }

    [Authorize]
    [HttpPost("register/finish")]
    public async Task<IActionResult> RegisterFinish([FromBody] RegisterFinishRequest body) {
        var entry = challenges.Take(body.Id);
        if (entry is null) return BadRequest("Registration challenge expired — try again.");

        var username = CurrentUsername;
        var user = await store.FindUserByUsernameAsync(username ?? string.Empty);
        if (user == null) return Unauthorized();

        var options = CredentialCreateOptions.FromJson(entry.Value.OptionsJson);

        IsCredentialIdUniqueToUserAsyncDelegate isUnique = async (args, _) => {
            var exists = await store.CredentialExistsAsync(args.CredentialId);
            return !exists;
        };

        var result = await fido2.MakeNewCredentialAsync(new MakeNewCredentialParams {
            AttestationResponse = body.Response,
            OriginalOptions = options,
            IsCredentialIdUniqueToUserCallback = isUnique,
        });

        // Fido2 v4: MakeNewCredentialAsync returns RegisteredPublicKeyCredential
        // directly. The user handle is the Fido2User.Id we supplied at "begin"
        // (the user's id), which is what discoverable-credential login returns.
        var cred = new WebAuthnCredential {
            UserId = user.Id,
            Username = user.Username,
            CredentialId = result.Id,
            PublicKey = result.PublicKey,
            UserHandle = Encoding.UTF8.GetBytes(user.Id),
            SignCount = result.SignCount,
            CredType = "public-key",
            Nickname = string.IsNullOrWhiteSpace(body.Nickname)
                ? "Security key"
                : body.Nickname.Trim(),
        };
        await store.InsertCredentialAsync(cred);

        return Ok(new { ok = true });
    }

    // ───────────────────────── Assertion (login) ─────────────────────────

    public class AssertBeginRequest {
        public string? Username { get; set; } // omit/empty → passwordless (discoverable)
    }

    public class AssertFinishRequest {
        public string Id { get; set; } = string.Empty;
        public AuthenticatorAssertionRawResponse Response { get; set; } = null!;
    }

    [AllowAnonymous]
    [HttpPost("assert/begin")]
    public async Task<IActionResult> AssertBegin([FromBody] AssertBeginRequest? body) {
        var allowed = new List<PublicKeyCredentialDescriptor>();
        var username = body?.Username?.Trim();

        if (!string.IsNullOrEmpty(username)) {
            var user = await store.FindUserByUsernameAsync(username);
            if (user != null) {
                var creds = await store.ListCredentialsAsync(user.Id);
                allowed = creds
                    .Select(c => new PublicKeyCredentialDescriptor(c.CredentialId))
                    .ToList();
            }
        }

        var options = fido2.GetAssertionOptions(new GetAssertionOptionsParams {
            AllowedCredentials = allowed, // empty → any discoverable credential
            UserVerification = UserVerificationRequirement.Preferred,
        });

        var optionsJson = options.ToJson();
        var id = challenges.Put(optionsJson, username);
        return Ok(new { id, optionsJson });
    }

    [AllowAnonymous]
    [HttpPost("assert/finish")]
    public async Task<IActionResult> AssertFinish([FromBody] AssertFinishRequest body) {
        var entry = challenges.Take(body.Id);
        if (entry is null) return BadRequest("Login challenge expired — try again.");

        var options = AssertionOptions.FromJson(entry.Value.OptionsJson);

        // .Id is the base64url string; .RawId is the credential id bytes we stored.
        var stored = await store.FindCredentialByRawIdAsync(body.Response.RawId);
        if (stored == null) return Unauthorized("Unknown security key.");

        IsUserHandleOwnerOfCredentialIdAsync isOwner = async (args, _) => {
            var c = await store.FindCredentialByRawIdAsync(args.CredentialId);
            return c != null && c.UserHandle.SequenceEqual(args.UserHandle);
        };

        var result = await fido2.MakeAssertionAsync(new MakeAssertionParams {
            AssertionResponse = body.Response,
            OriginalOptions = options,
            StoredPublicKey = stored.PublicKey,
            StoredSignatureCounter = stored.SignCount,
            IsUserHandleOwnerOfCredentialIdCallback = isOwner,
        });

        // VERIFY: counter property may be `SignCount` or `Counter` in your version.
        stored.SignCount = result.SignCount;
        stored.LastUsedAt = DateTime.UtcNow;
        await store.UpdateCredentialAsync(stored);

        var user = await store.FindUserByIdAsync(stored.UserId);
        if (user == null) return Unauthorized();

        tokens.IssueCookie(Response, user);
        return Ok(new { ok = true });
    }

    // ───────────────────────── Key management ─────────────────────────

    [Authorize]
    [HttpGet("credentials")]
    public async Task<IActionResult> ListCredentials() {
        var user = await store.FindUserByUsernameAsync(CurrentUsername ?? string.Empty);
        if (user == null) return Unauthorized();

        var creds = await store.ListCredentialsAsync(user.Id);

        return Ok(creds.Select(c => new {
            id = c.Id,
            nickname = c.Nickname,
            createdAt = c.CreatedAt,
            lastUsedAt = c.LastUsedAt,
        }));
    }

    [Authorize]
    [HttpDelete("credentials/{id}")]
    public async Task<IActionResult> DeleteCredential(string id) {
        var user = await store.FindUserByUsernameAsync(CurrentUsername ?? string.Empty);
        if (user == null) return Unauthorized();

        if (!await store.DeleteCredentialAsync(id, user.Id)) return NotFound();

        // Never leave a user locked out: if that was their last key, turn 2FA off.
        if (user.TwoFactorEnabled) {
            var hasKeys = await store.HasCredentialsAsync(user.Id);
            if (!hasKeys) {
                user.TwoFactorEnabled = false;
                await store.UpdateUserAsync(user);
            }
        }

        return Ok(new { ok = true });
    }

    // ───────────────────────── Two-factor toggle ─────────────────────────

    public class TwoFactorRequest {
        public bool Enabled { get; set; }
    }

    [Authorize]
    [HttpGet("two-factor")]
    public async Task<IActionResult> GetTwoFactor() {
        var user = await store.FindUserByUsernameAsync(CurrentUsername ?? string.Empty);
        if (user == null) return Unauthorized();

        var hasKeys = await store.HasCredentialsAsync(user.Id);
        return Ok(new { enabled = user.TwoFactorEnabled, hasKeys });
    }

    [Authorize]
    [HttpPost("two-factor")]
    public async Task<IActionResult> SetTwoFactor([FromBody] TwoFactorRequest body) {
        var user = await store.FindUserByUsernameAsync(CurrentUsername ?? string.Empty);
        if (user == null) return Unauthorized();

        if (body.Enabled) {
            var hasKeys = await store.HasCredentialsAsync(user.Id);
            if (!hasKeys)
                return BadRequest("Register a security key before enabling 2FA.");
        }

        user.TwoFactorEnabled = body.Enabled;
        await store.UpdateUserAsync(user);

        return Ok(new { ok = true, enabled = body.Enabled });
    }
}
