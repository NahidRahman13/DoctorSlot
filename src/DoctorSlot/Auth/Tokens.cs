using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using DoctorSlot.Data;

namespace DoctorSlot.Auth;

public class JwtOptions
{
    public const string Section = "Jwt";
    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "DoctorSlot";
    public string Audience { get; set; } = "DoctorSlot";
    public int ExpiresInMinutes { get; set; } = 480;

    public SymmetricSecurityKey GetSigningKey() => new(Encoding.UTF8.GetBytes(Key));
}

public record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);

public class TokenService(IOptions<JwtOptions> options, TimeProvider clock)
{
    public LoginResponse CreateToken(UserDto user)
    {
        var jwt = options.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(jwt.ExpiresInMinutes);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", user.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim("role", user.Role.ToString())
            ]),
            SigningCredentials = new SigningCredentials(jwt.GetSigningKey(), SecurityAlgorithms.HmacSha256)
        });
        return new LoginResponse(token, expires, user);
    }
}

public static class Policies
{
    public const string Patient = nameof(Patient);
    public const string Doctor = nameof(Doctor);
    public const string Admin = nameof(Admin);
}

public static class AuthenticationExtensions
{
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var jwt = configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
        if (Encoding.UTF8.GetByteCount(jwt.Key) < 32)
            throw new InvalidOperationException(
                "Jwt:Key must be at least 32 bytes. Set it with the Jwt__Key environment variable or user secrets.");

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.AddSingleton<TokenService>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = jwt.Issuer,
                ValidAudience = jwt.Audience,
                IssuerSigningKey = jwt.GetSigningKey(),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = "sub",
                RoleClaimType = "role"
            };
        });

        services.AddAuthorizationBuilder()
            // Every endpoint needs a signed-in user unless it says otherwise.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.Patient, p => p.RequireRole(nameof(UserRole.Patient)))
            .AddPolicy(Policies.Doctor, p => p.RequireRole(nameof(UserRole.Doctor)))
            .AddPolicy(Policies.Admin, p => p.RequireRole(nameof(UserRole.Admin)));
        return services;
    }

    public static int GetId(this ClaimsPrincipal principal) =>
        int.Parse(principal.FindFirstValue("sub")!, CultureInfo.InvariantCulture);

    public static UserRole GetRole(this ClaimsPrincipal principal) =>
        Enum.Parse<UserRole>(principal.FindFirstValue("role")!);
}
