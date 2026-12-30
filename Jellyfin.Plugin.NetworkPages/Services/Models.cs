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
    [property: JsonPropertyName("date")] string? Date)
{
    /// <summary>Genres as the service that listed it has them: names from the Streaming Availability API, numbers from TMDB.</summary>
    [JsonPropertyName("genres")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Genres { get; init; }
}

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

/// <summary>What a platform added in about the last month, newest first.</summary>
public class AddedTitles
{
    public List<Title> Titles { get; set; } = new();

    public DateTimeOffset At { get; set; }
}

/// <summary>What someone wants to see on the page of one of a network's sections.</summary>
/// <param name="Type">"tv", "movie" or null for both.</param>
/// <param name="Days">Only titles of the last so many days. 0 for all.</param>
/// <param name="Sort">"new", "popular" or "rated".</param>
public record SectionFilter(string? Type, Category? Category, int Days, string Sort)
{
    /// <summary>The first day that counts.</summary>
    public DateOnly? Since => Days > 0 ? PageSource.Today.AddDays(-Days) : null;
}

/// <summary>A problem with a readable reason that is safe to show to the person using the page.</summary>
public class ReadableException : Exception
{
    public ReadableException(string message, int status = 502, int answer = 0)
        : base(message)
    {
        Status = status;
        Answer = answer;
    }

    /// <summary>What to answer the browser.</summary>
    public int Status { get; }

    /// <summary>What the other service answered, or 0 when it didn't.</summary>
    public int Answer { get; }
}
