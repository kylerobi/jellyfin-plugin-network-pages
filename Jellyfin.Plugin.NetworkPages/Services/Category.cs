namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>A kind of title to browse by. TMDB numbers them differently for shows and movies, and libraries name them in several ways.</summary>
/// <param name="Key">Short name used in addresses.</param>
/// <param name="Name">Shown name.</param>
/// <param name="Shows">TMDB's genres for shows, "|" between alternatives. Null when shows don't have it.</param>
/// <param name="Movies">The same for movies.</param>
/// <param name="Genres">Genres in the library that belong to it.</param>
/// <param name="Streaming">Genres of the Streaming Availability API that belong to it.</param>
public record Category(string Key, string Name, string? Shows, string? Movies, string[] Genres, params string[] Streaming)
{
    public static readonly Category[] All =
    {
        new("action", "Action & Adventure", "10759", "28|12", new[] { "Action", "Adventure", "Action & Adventure", "Action/Adventure", "Martial Arts" }, "action", "adventure"),
        new("comedy", "Comedy", "35", "35", new[] { "Comedy", "Sitcom", "Stand-Up" }, "comedy"),
        new("drama", "Drama", "18", "18", new[] { "Drama" }, "drama"),
        new("crime", "Crime", "80", "80", new[] { "Crime" }, "crime"),
        new("sci-fi", "Sci-Fi & Fantasy", "10765", "878|14", new[] { "Science Fiction", "Sci-Fi", "Science-Fiction", "Fantasy", "Sci-Fi & Fantasy" }, "scifi", "fantasy"),
        new("thriller", "Thriller", null, "53", new[] { "Thriller", "Suspense" }, "thriller"),
        new("horror", "Horror", null, "27", new[] { "Horror" }, "horror"),
        new("mystery", "Mystery", "9648", "9648", new[] { "Mystery" }, "mystery"),
        new("romance", "Romance", null, "10749", new[] { "Romance" }, "romance"),
        new("animation", "Animation", "16", "16", new[] { "Animation", "Anime" }, "animation"),
        new("family", "Kids & Family", "10762|10751", "10751", new[] { "Family", "Kids", "Children", "Kids & Family" }, "family"),
        new("documentary", "Documentary", "99", "99", new[] { "Documentary" }, "documentary"),
        new("reality", "Reality", "10764", null, new[] { "Reality", "Reality-TV", "Game Show", "Home and Garden", "Food", "Travel" }, "reality"),
        new("history", "History & War", "10768", "36|10752", new[] { "History", "War", "War & Politics" }, "history", "war"),
        new("music", "Music", null, "10402", new[] { "Music", "Musical" }, "music"),
        new("western", "Western", "37", "37", new[] { "Western" }, "western"),
        new("talk", "Talk & News", "10767|10763", null, new[] { "Talk", "Talk Show", "News" }, "talk", "news"),
    };

    /// <summary>Whether a title of a platform's list belongs to it.</summary>
    public bool Has(Title title)
        => title.Genres is { } genres && genres.Any(g => Streaming.Contains(g) || ((title.Type == "tv" ? Shows : Movies)?.Split('|').Contains(g) ?? false));

    public static Category? ByKey(string? key) => All.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}
