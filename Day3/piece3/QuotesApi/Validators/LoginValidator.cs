using QuotesApi.DTOs;

namespace QuotesApi.Validators;

public static class LoginValidator
{
    public const int MaxEmailLength = 254;
    public const int MaxPasswordLength = 128;

    // An empty dictionary means the request is valid.
    public static Dictionary<string, string[]> Validate(LoginRequest request)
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

        return errors;
    }
}
