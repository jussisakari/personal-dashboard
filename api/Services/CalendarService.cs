using System.Net;
using System.Text.Json;
using Dashboard.Api.Models;
using Microsoft.Extensions.Logging;

namespace Dashboard.Api.Services;

public class CalendarService(IHttpClientFactory httpClientFactory, ILogger<CalendarService> logger)
{
    private const string Endpoint =
        "https://www.googleapis.com/calendar/v3/calendars/primary/events";

    /// <summary>
    /// Returns today's events (Helsinki time) for the token owner.
    /// Returns null if the token is invalid/expired (caller should return 401).
    /// </summary>
    public async Task<List<CalendarEventData>?> GetTodayEventsAsync(string accessToken)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("FLE Standard Time");
        var nowLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(nowLocal.Date, tz);
        var endUtc   = TimeZoneInfo.ConvertTimeToUtc(nowLocal.Date.AddDays(1), tz);

        var url = $"{Endpoint}" +
                  $"?timeMin={Uri.EscapeDataString(startUtc.ToString("o"))}" +
                  $"&timeMax={Uri.EscapeDataString(endUtc.ToString("o"))}" +
                  $"&singleEvents=true&orderBy=startTime&maxResults=20";

        try
        {
            var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);

            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("Authorization", $"Bearer {accessToken}");

            var response = await client.SendAsync(request);

            if (response.StatusCode == HttpStatusCode.Unauthorized ||
                response.StatusCode == HttpStatusCode.Forbidden)
                return null;

            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            return ParseEvents(json, tz);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch Google Calendar events");
            throw;
        }
    }

    private static List<CalendarEventData> ParseEvents(string json, TimeZoneInfo tz)
    {
        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.GetProperty("items");
        var results = new List<CalendarEventData>();

        foreach (var item in items.EnumerateArray())
        {
            var title = item.TryGetProperty("summary", out var s)
                ? s.GetString() ?? "(no title)"
                : "(no title)";

            // Google uses British spelling "cancelled"
            var isCancelled = item.TryGetProperty("status", out var st) &&
                              st.GetString() == "cancelled";

            string? startTime = null;
            string? endTime   = null;
            var isAllDay      = false;

            if (item.TryGetProperty("start", out var start))
            {
                if (start.TryGetProperty("dateTime", out var dtStart))
                {
                    var utc = DateTime.Parse(dtStart.GetString()!).ToUniversalTime();
                    startTime = TimeZoneInfo.ConvertTimeFromUtc(utc, tz).ToString("HH:mm");
                }
                else
                {
                    isAllDay = true;
                }
            }

            if (item.TryGetProperty("end", out var end) &&
                end.TryGetProperty("dateTime", out var dtEnd))
            {
                var utc = DateTime.Parse(dtEnd.GetString()!).ToUniversalTime();
                endTime = TimeZoneInfo.ConvertTimeFromUtc(utc, tz).ToString("HH:mm");
            }

            results.Add(new CalendarEventData
            {
                Title      = title,
                StartTime  = startTime,
                EndTime    = endTime,
                IsAllDay   = isAllDay,
                IsCancelled = isCancelled
            });
        }

        return results;
    }
}
