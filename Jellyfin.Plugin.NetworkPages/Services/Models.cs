using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>A movie or show as a platform lists it. Id is its TMDB id.</summary>
public record Title(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("year")] int? Year,
    [property: JsonPropertyName("overview")] string Overview,
    [property: JsonPropertyName("poster")] string? Poster,
    [property: JsonPropertyName("backdrop")] string? Backdrop,
    [property: JsonPropertyName("rating")] double? Rating,
    [property: JsonPropertyName("note")] string? Note,
    [property: JsonPropertyName("date")] string? Date);

/// <summary>A network's rows before they are matched with anyone's library.</summary>
public class PageRows
{
    public List<Title> Featured { get; set; } = new();

    public List<Title> New { get; set; } = new();

    public List<Title> Popular { get; set; } = new();

    /// <summary>"streaming" (the platform's own lists), "tmdb" (popularity and release dates, through Seerr) or "none".</summary>
    public string NewSource { get; set; } = "none";

    public string PopularSource { get; set; } = "none";

    public DateTimeOffset At { get; set; }
}

/// <summary>A problem with a readable reason that is safe to show to the person using the page.</summary>
public class ReadableException : Exception
{
    public ReadableException(string message, int status = 502)
        : base(message)
    {
        Status = status;
    }

    public int Status { get; }
}
