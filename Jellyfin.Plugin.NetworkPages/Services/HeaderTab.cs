using MediaBrowser.Common.Plugins;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>
/// The tab with all networks in Jellyfin's header. The Tabs and Menus plugin (or Custom Tabs, its older name) draws it, so the tab
/// is an entry in that plugin's settings, where its name, icon and place can be changed. Whether it's there is only
/// kept in those settings, so deleting it there is enough. Plugins can't reference each other's DLLs, so they are reached by name.
/// </summary>
public static class HeaderTab
{
    /// <summary>Marks the element client.js draws in, and the tab as ours.</summary>
    private const string Mark = "networkPagesTab";

    /// <summary>The text only shows while the pages are turned off, because client.css isn't there then.</summary>
    private const string Content = "<div class=\"" + Mark + "\"><p>The network pages are turned off.</p></div>";

    private static readonly object Gate = new();

    /// <summary>"missing" (no plugin that can show tabs), "off" or "on", and the name of that plugin.</summary>
    public static (string State, string? Plugin) Get()
    {
        var plugin = Find();
        return plugin is null ? ("missing", null) : (Tabs(plugin).Cast<object>().Any(t => IsOurs(t) && Read(t, "Enabled") is not false) ? "on" : "off", (string?)Read(plugin, "Name"));
    }

    /// <summary>Tabs and Menus also arranges the left menu. Custom Tabs, its older name, doesn't.</summary>
    public static bool IsTabsAndMenus => Find() is { } plugin && Read(plugin, "Name") is "Tabs and Menus";

    /// <summary>Adds the tab, or takes it out. Everything else in those settings stays as it is. False when there is no plugin for it.</summary>
    public static bool Set(bool on, string title)
    {
        lock (Gate)
        {
            if (Find() is not { } plugin)
            {
                return false;
            }

            var tabs = Tabs(plugin);
            var ours = tabs.Cast<object>().Where(IsOurs).ToList();
            if (on ? ours.Any(t => Read(t, "Enabled") is not false) : ours.Count == 0)
            {
                return true;
            }

            var kept = tabs.Cast<object>().Where(t => on || !IsOurs(t)).ToList();
            if (on && ours.Count > 0)
            {
                // Switched off over there: it comes back as it was.
                Write(ours[0], "Enabled", true);
            }
            else if (on)
            {
                var tab = Activator.CreateInstance(tabs.GetType().GetElementType()!)!;
                Write(tab, "ContentHtml", Content);
                Write(tab, "Title", string.IsNullOrWhiteSpace(title) ? "Networks" : title.Trim());
                Write(tab, "Id", Guid.NewGuid().ToString("N"));
                Write(tab, "Icon", "subscriptions");
                kept.Add(tab);
            }

            // A new list, as a page may be reading the current one.
            var changed = Array.CreateInstance(tabs.GetType().GetElementType()!, kept.Count);
            for (var i = 0; i < kept.Count; i++)
            {
                changed.SetValue(kept[i], i);
            }

            Write(plugin.Configuration, "Tabs", changed);
            plugin.UpdateConfiguration(plugin.Configuration);
            return true;
        }
    }

    private static bool IsOurs(object? tab) => tab is not null && Read(tab, "ContentHtml") is string html && html.Contains(Mark, StringComparison.Ordinal);

    private static Array Tabs(IHasPluginConfiguration plugin) => (Array)Read(plugin.Configuration, "Tabs")!;

    /// <summary>Two versions can be loaded right after an update: the newest one counts.</summary>
    private static IHasPluginConfiguration? Find() => AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name == "Jellyfin.Plugin.CustomTabs")
        .OrderByDescending(a => a.GetName().Version)
        .Select(a => a.GetType("Jellyfin.Plugin.CustomTabs.CustomTabsPlugin")?.GetProperty("Instance")?.GetValue(null) as IHasPluginConfiguration)
        .FirstOrDefault(p => p is not null && Read(p.Configuration, "Tabs") is Array);

    private static object? Read(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o);

    /// <summary>Older versions don't have every setting.</summary>
    private static void Write(object o, string name, object value) => o.GetType().GetProperty(name)?.SetValue(o, value);
}
