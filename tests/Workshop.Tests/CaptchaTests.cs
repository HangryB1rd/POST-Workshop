using Workshop.Api.Features;
using Xunit;

namespace Workshop.Tests;

public sealed class TestCaptcha : RegistrationCaptcha
{
    public const string Code = "01234";
    protected override string GenerateCode() => Code;
}

public class CaptchaTests
{
    [Fact]
    public void Code_is_required_and_consumed_even_on_failure()
    {
        using var captcha = new TestCaptcha();
        var first = captcha.Issue();
        var second = captcha.Issue();
        Assert.NotEqual(first.Id, second.Id);
        Assert.StartsWith("data:image/bmp;base64,", first.Image);
        Assert.False(captcha.Consume(null, null));
        Assert.False(captcha.Consume(first.Id, "12345"));
        Assert.False(captcha.Consume(first.Id, TestCaptcha.Code));
        Assert.True(captcha.Consume(second.Id, TestCaptcha.Code));
        Assert.False(captcha.Consume(second.Id, TestCaptcha.Code));
    }
}
