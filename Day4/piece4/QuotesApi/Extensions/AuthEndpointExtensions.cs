using QuotesApi.DTOs;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

public static class AuthEndpointExtensions
{
    private const int MaxEmailLength = 254;
    private const int MaxPasswordLength = 128;

    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth");

        // POST: /api/auth/login
        group.MapPost("/login", async (
            LoginRequest request,
            IAuthService authService,
            CancellationToken cancellationToken) =>
        {
            var errors = new Dictionary<string, string[]>();

            if (string.IsNullOrWhiteSpace(request.Email) ||
                request.Email.Length > MaxEmailLength)
            {
                errors["email"] = ["Email is required."];
            }

            if (string.IsNullOrEmpty(request.Password) ||
                request.Password.Length > MaxPasswordLength)
            {
                errors["password"] = ["Password is required."];
            }

            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            var tokens = await authService.LoginAsync(
                request.Email, request.Password, cancellationToken);

            // Same answer for a wrong email and a wrong password, so emails can't be discovered.
            if (tokens is null)
            {
                return Results.Problem(
                    title: "Invalid email or password.",
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            return Results.Ok(ToResponse(tokens));
        });

        // POST: /api/auth/refresh
        group.MapPost("/refresh", async (
            RefreshTokenRequest request,
            IAuthService authService,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.RefreshToken))
                return Results.ValidationProblem(RefreshTokenRequired());

            var tokens = await authService.RefreshAsync(
                request.RefreshToken, cancellationToken);

            if (tokens is null)
            {
                return Results.Problem(
                    title: "Invalid refresh token.",
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            return Results.Ok(ToResponse(tokens));
        });

        // POST: /api/auth/logout
        group.MapPost("/logout", async (
            RefreshTokenRequest request,
            IAuthService authService,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.RefreshToken))
                return Results.ValidationProblem(RefreshTokenRequired());

            await authService.LogoutAsync(request.RefreshToken, cancellationToken);

            return Results.NoContent();
        });

        return app;
    }

    private static TokenResponse ToResponse(TokenResult tokens) =>
        new(tokens.AccessToken, tokens.RefreshToken, tokens.ExpiresIn);

    private static Dictionary<string, string[]> RefreshTokenRequired() =>
        new() { ["refresh_token"] = ["Refresh token is required."] };
}
