using System.Text;
using System.Text.Json;
using Dashboard.Api.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Dashboard.Api.Services;

public class TransportService(IHttpClientFactory httpClientFactory, IConfiguration config, ILogger<TransportService> logger)
{
    private const string Endpoint = "https://api.digitransit.fi/routing/v2/hsl/gtfs/v1";

    public async Task<List<DepartureData>> GetDeparturesAsync()
    {
        var apiKey = config["DIGITRANSIT_API_KEY"] ?? "";
        var stopId = config["BUS_STOP_ID"] ?? "HSL:2300";
        var busLine = config["BUS_LINE"] ?? "67";
        var headsign = config["BUS_HEADSIGN"] ?? "";
        var count = int.TryParse(config["BUS_DEPARTURES_COUNT"], out var c) ? c : 5;

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            logger.LogWarning("DIGITRANSIT_API_KEY is not configured");
            return [];
        }

        // Fetch extra so we can filter to the specific line
        var fetchCount = Math.Max(count * 6, 30);

        var query = $$"""
            {
              "query": "{ stop(id: \"{{stopId}}\") { name stoptimesWithoutPatterns(numberOfDepartures: {{fetchCount}}) { scheduledDeparture realtimeDeparture departureDelay realtime realtimeState headsign serviceDay trip { route { shortName } } } } }"
            }
            """;

        try
        {
            var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);

            var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(query, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("digitransit-subscription-key", apiKey);

            var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            return ParseDepartures(json, busLine, headsign, count);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch Digitransit departures");
            return [];
        }
    }

    private static List<DepartureData> ParseDepartures(string json, string busLine, string headsign, int count)
    {
        using var doc = JsonDocument.Parse(json);

        var stop = doc.RootElement
            .GetProperty("data")
            .GetProperty("stop");

        if (stop.ValueKind == JsonValueKind.Null)
            return [];

        var stoptimes = stop.GetProperty("stoptimesWithoutPatterns");

        var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("FLE Standard Time");
        var results = new List<DepartureData>();

        foreach (var st in stoptimes.EnumerateArray())
        {
            var line = st.GetProperty("trip").GetProperty("route").GetProperty("shortName").GetString() ?? "";
            var stopHeadsign = st.GetProperty("headsign").GetString() ?? "";

            var matchesFilter = string.IsNullOrEmpty(headsign)
                ? string.Equals(line, busLine, StringComparison.OrdinalIgnoreCase)
                : string.Equals(stopHeadsign, headsign, StringComparison.OrdinalIgnoreCase);

            if (!matchesFilter) continue;

            var serviceDay = st.GetProperty("serviceDay").GetInt64();
            var realtimeDep = st.GetProperty("realtimeDeparture").GetInt64();
            var scheduledDep = st.GetProperty("scheduledDeparture").GetInt64();
            var delay = st.GetProperty("departureDelay").GetInt32();
            var isRealtime = st.GetProperty("realtime").GetBoolean();
            var state = st.GetProperty("realtimeState").GetString() ?? "";

            var departureLocal = TimeZoneInfo.ConvertTimeFromUtc(epoch.AddSeconds(serviceDay + realtimeDep), tz);
            var scheduledLocal = TimeZoneInfo.ConvertTimeFromUtc(epoch.AddSeconds(serviceDay + scheduledDep), tz);

            results.Add(new DepartureData
            {
                Line = line,
                Headsign = stopHeadsign,
                DepartureTime = departureLocal.ToString("HH:mm"),
                ScheduledTime = scheduledLocal.ToString("HH:mm"),
                DelayMinutes = (int)Math.Round(delay / 60.0),
                IsRealtime = isRealtime,
                IsCancelled = state == "CANCELED"
            });

            if (results.Count >= count) break;
        }

        return results;
    }
}
