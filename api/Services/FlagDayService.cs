using System.Reflection;
using System.Text.Json;
using Dashboard.Api.Models;
using Microsoft.Extensions.Logging;

namespace Dashboard.Api.Services;

public class FlagDayService(ILogger<FlagDayService> logger)
{
    private readonly Dictionary<string, string> _fixed = [];
    private readonly Dictionary<string, string> _floating = [];
    private bool _loaded;

    private void EnsureLoaded()
    {
        if (_loaded) return;

        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            var resourceName = assembly.GetManifestResourceNames()
                .First(n => n.EndsWith("flag-days.json"));

            using var stream = assembly.GetManifestResourceStream(resourceName)!;
            using var doc = JsonDocument.Parse(stream);

            foreach (var kv in doc.RootElement.GetProperty("fixed").EnumerateObject())
                _fixed[kv.Name] = kv.Value.GetString()!;

            foreach (var kv in doc.RootElement.GetProperty("floating").EnumerateObject())
                _floating[kv.Name] = kv.Value.GetString()!;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load flag-days.json");
        }

        _loaded = true;
    }

    public FlagDayData GetFlagDay(DateOnly today)
    {
        EnsureLoaded();

        // Specific YYYY-MM-DD takes priority over MM-DD
        var specificKey = today.ToString("yyyy-MM-dd");
        if (_floating.TryGetValue(specificKey, out var floatingName))
            return new FlagDayData { IsToday = true, Name = floatingName };

        var monthDay = today.ToString("MM-dd");
        if (_fixed.TryGetValue(monthDay, out var fixedName))
            return new FlagDayData { IsToday = true, Name = fixedName };

        return new FlagDayData { IsToday = false };
    }
}
