namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>A kind of title to browse by. TMDB numbers them differently for shows and movies, and libraries name them in several ways.</summary>
/// <param name="Key">Short name used in addresses.</param>
/// <param name="Name">Shown name.</param>
/// <param name="Shows">TMDB's genres for shows, "|" between alternatives. Null when shows don't have it.</param>
/// <param name="Movies">The same for movies.</param>
/// <param name="Genres">Genres in the library that belong to it.</param>
public record Category(string Key, string Name, string? Shows, string? Movies, string[] Genres)
{
    public static readonly Category[] All =
    {
        new("action", "Action & Adventure", "10759", "28|12", new[] { "Action", "Adventure", "Action & Adventure", "Action/Adventure", "Martial Arts" }),
        new("comedy", "Comedy", "35", "35", new[] { "Comedy", "Sitcom", "Stand-Up" }),
        new("drama", "Drama", "18", "18", new[] { "Drama" }),
        new("crime", "Crime", "80", "80", new[] { "Crime" }),
        new("sci-fi", "Sci-Fi & Fantasy", "10765", "878|14", new[] { "Science Fiction", "Sci-Fi", "Science-Fiction", "Fantasy", "Sci-Fi & Fantasy" }),
        new("thriller", "Thriller", null, "53", new[] { "Thriller", "Suspense" }),
        new("horror", "Horror", null, "27", new[] { "Horror" }),
        new("mystery", "Mystery", "9648", "9648", new[] { "Mystery" }),
        new("romance", "Romance", null, "10749", new[] { "Romance" }),
        new("animation", "Animation", "16", "16", new[] { "Animation", "Anime" }),
        new("family", "Kids & Family", "10762|10751", "10751", new[] { "Family", "Kids", "Children", "Kids & Family" }),
        new("documentary", "Documentary", "99", "99", new[] { "Documentary" }),
        new("reality", "Reality", "10764", null, new[] { "Reality", "Reality-TV", "Game Show", "Home and Garden", "Food", "Travel" }),
        new("history", "History & War", "10768", "36|10752", new[] { "History", "War", "War & Politics" }),
        new("music", "Music", null, "10402", new[] { "Music", "Musical" }),
        new("western", "Western", "37", "37", new[] { "Western" }),
        new("talk", "Talk & News", "10767|10763", null, new[] { "Talk", "Talk Show", "News" }),
    };

    public static Category? ByKey(string? key) => All.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}
