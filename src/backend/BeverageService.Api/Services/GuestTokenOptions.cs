namespace BeverageService.Api.Services;

public sealed class GuestTokenOptions
{
    public const string SectionName = "Guest";

    public string SigningKey { get; set; } = string.Empty;

    public int PreOrderTokenMinutes { get; set; } = 15;

    public int SessionTokenHours { get; set; } = 12;
}
