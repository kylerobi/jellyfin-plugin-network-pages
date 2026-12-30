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

    /// <summary>
    /// Whether someone has limits on what they may watch. Titles outside the library have no rating to check those against,
    /// so they aren't shown to them.
    /// </summary>
    public static bool IsRestricted(User user)
        => user.MaxParentalRatingScore is not null || new InternalItemsQuery(user).UserHasContentRestrictions;
}
