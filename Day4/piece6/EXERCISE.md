# Day 4 – Piece 6: Configuration done right

## Goal

Read the JWT settings through one strongly typed, validated options object instead of
loose configuration strings, keep secrets out of `appsettings.json`, and rely on .NET's
configuration precedence so each environment can override what it needs.

This piece is a copy of `Day4/piece5`. Pieces 1–5, Day 3 and CI are unchanged.

## What changed compared to Piece 5

Piece 5 already used a typed `JwtSettings` class with `IOptions<JwtSettings>`. Piece 6
replaces it with a `JwtOptions` record and clearer setting names. The behaviour stays the same
(same default lifetimes, same signing and validation):

| Piece 5 (`JwtSettings`) | Piece 6 (`JwtOptions`) | Default |
|---|---|---|
| `Key` (string) | `SigningKey` (string) | none – must come from a secret |
| `Issuer`, `Audience` | `Issuer`, `Audience` | from `appsettings.json` |
| `AccessTokenMinutes` (int) | `AccessTokenLifetime` (`TimeSpan`) | `00:15:00` (15 minutes) |
| `RefreshTokenDays` (int) | `RefreshTokenLifetime` (`TimeSpan`) | `7.00:00:00` (7 days) |

Because the names changed, a local user secret or environment variable must use the new
name: `Jwt:SigningKey` / `Jwt__SigningKey` (see "User Secrets" below).

## `JwtOptions` class

`QuotesApi/Services/JwtOptions.cs`:

```csharp
public sealed record JwtOptions
{
    public const string SectionName = "Jwt";

    public string SigningKey { get; init; } = string.Empty;
    public string Issuer { get; init; } = string.Empty;
    public string Audience { get; init; } = string.Empty;
    public TimeSpan AccessTokenLifetime { get; init; } = TimeSpan.FromMinutes(15);
    public TimeSpan RefreshTokenLifetime { get; init; } = TimeSpan.FromDays(7);
}
```

- A **record with `init` properties**: the configuration binder fills it at startup, and no
  code can change it afterwards.
- **`TimeSpan`** instead of "minutes" and "days" integers: the unit is part of the type, and
  configuration uses the standard `d.hh:mm:ss` format.

## `appsettings.json` section

```json
"Jwt": {
  "Issuer": "QuotesApi",
  "Audience": "QuotesApiClients",
  "SigningKey": "",
  "AccessTokenLifetime": "00:15:00",
  "RefreshTokenLifetime": "7.00:00:00"
}
```

`SigningKey` is an empty placeholder. The real key is never stored in any
`appsettings*.json` file; it comes from user-secrets locally and from an environment
variable or Key Vault in Azure.

## DI registration

`QuotesApi/Extensions/InfrastructureExtensions.cs`:

```csharp
services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));

services.AddOptions<JwtOptions>()
    .Validate(
        s => Encoding.UTF8.GetByteCount(s.SigningKey) >= 32,
        "Jwt:SigningKey must be at least 32 bytes (256 bits).")
    .Validate(
        s => !string.IsNullOrWhiteSpace(s.Issuer) &&
             !string.IsNullOrWhiteSpace(s.Audience),
        "Jwt:Issuer and Jwt:Audience are required.")
    .Validate(
        s => s.AccessTokenLifetime > TimeSpan.Zero && s.RefreshTokenLifetime > TimeSpan.Zero,
        "Jwt:AccessTokenLifetime and Jwt:RefreshTokenLifetime must be positive.")
    .ValidateOnStart();
```

- `Configure<JwtOptions>` binds the `Jwt` section.
- `ValidateOnStart()` checks the values once when the app starts. A missing or short
  signing key stops the app immediately with a clear message, instead of failing on the
  first login.
- The JWT bearer validation reads the same `IOptions<JwtOptions>`, so issuing and checking
  tokens always use the same key, issuer and audience.

## Service injection example

`QuotesApi/Services/AuthService.cs` (refresh-token lifetime):

```csharp
public class AuthService(
    IUserRepository users,
    IRefreshTokenRepository refreshTokens,
    ITokenService tokens,
    IClock clock,
    IOptions<JwtOptions> options,
    ILogger<AuthService> logger,
    QuotesApiTelemetry telemetry) : IAuthService
{
    private readonly JwtOptions _settings = options.Value;

    // ...
    ExpiresAt = now.Add(_settings.RefreshTokenLifetime)
}
```

`QuotesApi/Services/TokenService.cs` (access token):

```csharp
public class TokenService(IOptions<JwtOptions> options, IClock clock) : ITokenService
{
    private readonly JwtOptions _settings = options.Value;

    // ...
    var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_settings.SigningKey));
    // ...
    Expires = now.Add(_settings.AccessTokenLifetime),
    // ...
    return new TokenResult(accessToken, refreshToken, (int)_settings.AccessTokenLifetime.TotalSeconds);
}
```

No service reads configuration strings directly.

## Configuration precedence

`WebApplication.CreateBuilder` adds the sources in this order. **A later source overrides
an earlier one** for the same key:

1. `appsettings.json`
2. `appsettings.{Environment}.json` (for example `appsettings.Development.json`)
3. User secrets (only in the Development environment)
4. Environment variables (`Jwt__AccessTokenLifetime` → `Jwt:AccessTokenLifetime`)
5. Command-line arguments

So **environment variables > appsettings.{Environment}.json > appsettings.json**. In
Piece 5's Azure setup, Key Vault is added after these, so its secrets win over all of them.

This is tested in `Quotes.Tests.Integration/ConfigurationTests.cs` against the real API:

| Test | What it proves |
|---|---|
| `AccessTokenLifetime_FromAppsettings_Is15Minutes` | With no override, `expires_in` is 900 and the issued JWT is valid for exactly 15 minutes (`exp - iat`). |
| `AccessTokenLifetime_EnvironmentVariable_OverridesAppsettings` | With `Jwt__AccessTokenLifetime=00:05:00`, `expires_in` is 300 and the JWT is valid for exactly 5 minutes. |

## User Secrets (local development)

The project already has a `UserSecretsId`. From the `QuotesApi` folder:

```powershell
cd Day4/piece6/QuotesApi
dotnet user-secrets set "Jwt:SigningKey" "<local-secret, at least 32 characters>"
dotnet user-secrets list
```

- User secrets are stored in your user profile
  (`%APPDATA%\Microsoft\UserSecrets\<UserSecretsId>\secrets.json`), outside the
  repository, so they can never be committed.
- They are only loaded in the **Development** environment.
- The earlier pieces share the same `UserSecretsId` and still read `Jwt:Key`. Adding
  `Jwt:SigningKey` does not affect them.
- In Azure, use an App Service setting `Jwt__SigningKey` or a Key Vault secret named
  `Jwt--SigningKey`, never `appsettings.json`.

## IOptions, IOptionsSnapshot and IOptionsMonitor

| Interface | Lifetime | Reloads when the configuration changes | Use when |
|---|---|---|---|
| `IOptions<T>` | Singleton | No: read once | The value is fixed for the app's lifetime. |
| `IOptionsSnapshot<T>` | Scoped (per request) | Yes, once per request | Settings may change while the app runs and a request should see one consistent value. Cannot be used from singletons. |
| `IOptionsMonitor<T>` | Singleton | Yes, immediately, with `OnChange` callbacks | Singletons or background services that must react to changes, or named options. |

**This app uses `IOptions<JwtOptions>`.** JWT settings are security settings that should not
change while the app runs. The JWT bearer handler builds its signing key and validation
rules once at startup, so if `TokenService` saw a new signing key through
`IOptionsSnapshot` or `IOptionsMonitor`, it would issue tokens that the validation side
still rejects. Changing JWT settings therefore means restarting the app, which is what
`IOptions` expresses. `TokenService` is also a singleton, so `IOptionsSnapshot` could not
be injected into it anyway.

## C# features

No C# 14 features were needed or added. The code uses records, `init` properties and
primary constructors, which all come from earlier C# versions.

## Results

Full suite, one run with coverage (`Day4/piece6/coverlet.runsettings`, Migrations excluded):

| | Result |
|---|---|
| Tests | **49 / 49 passing** (47 from Piece 5 + 2 new configuration tests) |
| Line coverage | **85.38%** (870 / 1019) |
| Branch coverage | **68.82%** (128 / 186) |

All existing authentication tests (login, refresh, reuse detection, expiry with the fake
clock, logout, bearer and Entra tokens, startup validation) pass unchanged.
