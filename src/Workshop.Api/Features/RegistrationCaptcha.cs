using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace Workshop.Api.Features;

public class RegistrationCaptcha : IDisposable
{
    private readonly MemoryCache pending = new(new MemoryCacheOptions { SizeLimit = 4096 });
    private readonly Lock gate = new();
    public record Puzzle(string Id, string Image);

    protected virtual string GenerateCode() =>
        RandomNumberGenerator.GetInt32(100_000).ToString("D5", CultureInfo.InvariantCulture);

    public Puzzle Issue()
    {
        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var code = GenerateCode();
        var image = CaptchaImage.Render(code);
        pending.Set(id, code, new MemoryCacheEntryOptions().SetSize(1)
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(5)));
        return new Puzzle(id, image);
    }

    public bool Consume(string? id, string? code)
    {
        if (id is not { Length: 48 }) return false;
        lock (gate)
        {
            if (!pending.TryGetValue<string>(id, out var expected)) return false;
            pending.Remove(id);
            return code is { Length: 5 } && code == expected;
        }
    }

    public void Dispose() => pending.Dispose();
}
