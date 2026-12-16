using FluentAssertions;
using QuotesApi.DTOs;
using QuotesApi.Validators;

namespace Quotes.Tests.Unit.Validators;

public class LoginValidatorTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmailBlank_ReturnsEmailError(string email)
    {
        // Arrange
        var request = new LoginRequest { Email = email, Password = "secret" };

        // Act
        var errors = LoginValidator.Validate(request);

        // Assert
        errors.Should().ContainKey("email");
        errors.Should().NotContainKey("password");
    }

    [Fact]
    public void Validate_EmailTooLong_ReturnsEmailError()
    {
        // Arrange
        var request = new LoginRequest
        {
            Email = new string('e', LoginValidator.MaxEmailLength + 1),
            Password = "secret"
        };

        // Act
        var errors = LoginValidator.Validate(request);

        // Assert
        errors.Should().ContainKey("email");
    }

    [Fact]
    public void Validate_PasswordEmpty_ReturnsPasswordError()
    {
        // Arrange
        var request = new LoginRequest { Email = "bob@example.com", Password = "" };

        // Act
        var errors = LoginValidator.Validate(request);

        // Assert
        errors.Should().ContainKey("password");
        errors.Should().NotContainKey("email");
    }

    [Fact]
    public void Validate_PasswordTooLong_ReturnsPasswordError()
    {
        // Arrange
        var request = new LoginRequest
        {
            Email = "bob@example.com",
            Password = new string('p', LoginValidator.MaxPasswordLength + 1)
        };

        // Act
        var errors = LoginValidator.Validate(request);

        // Assert
        errors.Should().ContainKey("password");
    }

    [Fact]
    public void Validate_ValidRequest_ReturnsNoErrors()
    {
        // Arrange
        var request = new LoginRequest { Email = "bob@example.com", Password = "secret" };

        // Act
        var errors = LoginValidator.Validate(request);

        // Assert
        errors.Should().BeEmpty();
    }

    [Fact]
    public void Validate_EmailAndPasswordInvalid_ReturnsBothErrors()
    {
        // Arrange
        var request = new LoginRequest { Email = "", Password = "" };

        // Act
        var errors = LoginValidator.Validate(request);

        // Assert
        errors.Should().ContainKeys("email", "password");
    }
}
