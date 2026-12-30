using System.Globalization;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>Finds which titles are in the part of the library someone may see.</summary>
public class LibraryMatcher
{
    private readonly ILibraryManager _library;

    public LibraryMatcher(ILibraryManager library)
    {
        _library = library;
    }

    /// <summary>Jellyfin item ids by "tv:123" or "movie:123".</summary>
    public Dictionary<string, Guid> Find(User user, IEnumerable<Title> titles)
    {
        var found = new Dictionary<string, Guid>();
        foreach (var group in titles.GroupBy(t => t.Type))
        {
            var ids = group.Select(t => t.Id.ToString(CultureInfo.InvariantCulture)).Distinct().ToArray();
            var items = _library.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = new[] { group.Key == "tv" ? BaseItemKind.Series : BaseItemKind.Movie },
                HasAnyProviderIds = new Dictionary<string, string[]> { [MetadataProvider.Tmdb.ToString()] = ids },
                Recursive = true,
                DtoOptions = new DtoOptions(false) { Fields = new[] { ItemFields.ProviderIds } }
            });
            foreach (var item in items)
            {
                if (item.GetProviderId(MetadataProvider.Tmdb) is { } id)
                {
                    found.TryAdd($"{group.Key}:{id}", item.Id);
                }
            }
        }

        return found;
    }

    /// <summary>How many of a network's titles someone has in each category.</summary>
    public Dictionary<string, int> Categories(User user, Network network)
    {
        var count = new Dictionary<string, int>();
        if (network.StudioIds.Count == 0)
        {
            return count;
        }

        var items = _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Series, BaseItemKind.Movie },
            StudioIds = network.StudioIds.ToArray(),
            Recursive = true,
            DtoOptions = new DtoOptions(false) { Fields = new[] { ItemFields.Genres } }
        });
        foreach (var category in Category.All)
        {
            var n = items.Count(i => i.Genres.Any(g => category.Genres.Contains(g, StringComparer.OrdinalIgnoreCase)));
            if (n > 0)
            {
                count[category.Key] = n;
            }
        }

        return count;
    }

    /// <summary>
    /// Whether someone has limits on what they may watch: a rating limit, blocked or allowed tags, or blocked unrated items.
    /// Titles outside the library can't be checked against those, so they aren't shown to them. Not having every library isn't
    /// such a limit (Jellyfin's own UserHasContentRestrictions counts that too).
    /// </summary>
    public static bool IsRestricted(User user)
    {
        var query = new InternalItemsQuery(user);
        return user.MaxParentalRatingScore is not null || query.BlockUnratedItems.Length > 0
            || query.ExcludeInheritedTags.Length > 0 || query.IncludeInheritedTags.Length > 0;
    }
}
