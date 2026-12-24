using System.ComponentModel.DataAnnotations;
using DoctorSlot.Common;
using DoctorSlot.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DoctorSlot.Auth;

public record UserDto(int Id, string FullName, string Email, UserRole Role);

public record RegisterRequest(
    [property: Required, StringLength(100, MinimumLength = 2)] string FullName,
    [property: Required, EmailAddress, StringLength(200)] string Email,
    [property: Required, RegularExpression(@"^(\+?88)?01[3-9]\d{8}$", ErrorMessage = "Enter a Bangladeshi mobile number, such as 01712345678.")] string Phone,
    [property: Required, StringLength(100, MinimumLength = 8)] string Password);

public record LoginRequest(
    [property: Required, StringLength(200)] string Email,
    [property: Required, StringLength(100)] string Password);

public class AccountService(AppDbContext db, IPasswordHasher<User> hasher, TimeProvider time)
{
    private static readonly User UnknownUser = new() { FullName = "", Email = "" };
    private static string? _unknownUserHash;

    /// <summary>Checks the email and hashes the password. The caller adds the user and saves.</summary>
    public async Task<User> PrepareAsync(string fullName, string email, string phone, string password, UserRole role, CancellationToken ct = default)
    {
        email = Normalize(email);
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw new ConflictException("An account with this email already exists.");
        var user = new User
        {
            FullName = fullName.Trim(), Email = email, Phone = phone.Trim(), Role = role, CreatedAt = time.GetUtcNow().UtcDateTime
        };
        user.PasswordHash = hasher.HashPassword(user, password);
        return user;
    }

    /// <summary>Public registration always creates a patient.</summary>
    public async Task<UserDto> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var user = await PrepareAsync(request.FullName, request.Email, request.Phone, request.Password, UserRole.Patient, ct);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return ToDto(user);
    }

    /// <returns>Null when the email or password is wrong.</returns>
    public async Task<UserDto?> ValidateAsync(LoginRequest request, CancellationToken ct)
    {
        var email = Normalize(request.Email);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null)
        {
            // Do the same hashing work, so response time does not reveal which emails exist.
            _unknownUserHash ??= hasher.HashPassword(UnknownUser, Guid.NewGuid().ToString());
            hasher.VerifyHashedPassword(UnknownUser, _unknownUserHash, request.Password);
            return null;
        }
        return hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password)
            == PasswordVerificationResult.Failed ? null : ToDto(user);
    }

    private static string Normalize(string email) => email.Trim().ToLowerInvariant();
    private static UserDto ToDto(User u) => new(u.Id, u.FullName, u.Email, u.Role);
}

public static class AuthEndpoints
{
    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Accounts").AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/register", async (RegisterRequest request, AccountService accounts, TokenService tokens, CancellationToken ct) =>
            tokens.CreateToken(await accounts.RegisterAsync(request, ct)));

        group.MapPost("/login", async Task<IResult> (LoginRequest request, AccountService accounts, TokenService tokens, CancellationToken ct) =>
            await accounts.ValidateAsync(request, ct) is { } user
                ? TypedResults.Ok(tokens.CreateToken(user))
                : TypedResults.Problem("Wrong email or password.", statusCode: 401, title: "Sign-in failed"));
    }
}
