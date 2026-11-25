using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace LozefMessageCatalogService.Adapter.WebAPI.Infrastructure;

public static class AuthenticationSetup
{
    public const string DevelopmentScheme = "DevelopmentHeader";

    /// <summary>
    /// Configures JWT bearer authentication from trusted issuer metadata. In Development, when no
    /// signing key is configured, a header-based scheme stands in for the identity provider; it is
    /// rejected outside Development so production cannot silently run without authentication.
    /// </summary>
    public static IServiceCollection AddCatalogAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var security = configuration.GetSection("Security").Get<SecurityOptions>() ?? new SecurityOptions();
        var jwt = security.Jwt;

        bool hasJwt = !string.IsNullOrWhiteSpace(jwt.SigningKey)
                      && !string.IsNullOrWhiteSpace(jwt.Issuer)
                      && !string.IsNullOrWhiteSpace(jwt.Audience);

        if (hasJwt)
        {
            services
                .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = jwt.Issuer,
                        ValidateAudience = true,
                        ValidAudience = jwt.Audience,
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey!)),
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.FromSeconds(30),
                        NameClaimType = "sub",
                        RoleClaimType = "role"
                    };
                });
        }
        else if (environment.IsDevelopment())
        {
            services
                .AddAuthentication(DevelopmentScheme)
                .AddScheme<AuthenticationSchemeOptions, DevelopmentHeaderAuthenticationHandler>(
                    DevelopmentScheme, _ => { });
        }
        else
        {
            throw new InvalidOperationException(
                "Security:Jwt:SigningKey, Security:Jwt:Issuer and Security:Jwt:Audience must be configured outside Development.");
        }

        services.AddAuthorization();
        return services;
    }

    private sealed class DevelopmentHeaderAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var subject = Request.Headers["X-Dev-Subject"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(subject))
                return Task.FromResult(AuthenticateResult.NoResult());

            var claims = new List<Claim> { new("sub", subject) };

            foreach (var role in Split(Request.Headers["X-Dev-Roles"].FirstOrDefault()))
                claims.Add(new Claim("role", role));

            foreach (var department in Split(Request.Headers["X-Dev-Departments"].FirstOrDefault()))
                claims.Add(new Claim("department_ids", department));

            var customer = Request.Headers["X-Dev-Customer"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(customer))
                claims.Add(new Claim("customer_id", customer));

            // Match JWT's claim mapping so ASP.NET role authorization and IIdentityProvider agree.
            var identity = new ClaimsIdentity(claims, DevelopmentScheme, "sub", "role");
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), DevelopmentScheme);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }

        private static IEnumerable<string> Split(string? value) =>
            (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}