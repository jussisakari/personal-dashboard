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
        var nowUtc = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz));

        var url = $"{Endpoint}" +
                  $"?timeMin={Uri.EscapeDataString(nowUtc.ToString("o"))}" +
                  $"&singleEvents=true&orderBy=startTime&maxResults=5";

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
            return ParseEvents(json, tz, today);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch Google Calendar events");
            throw;
        }
    }

    private static List<CalendarEventData> ParseEvents(string json, TimeZoneInfo tz, DateOnly today)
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

            var htmlLink = item.TryGetProperty("htmlLink", out var hl) ? hl.GetString() : null;

            // Determine event date for "today" label
            DateOnly eventDate;
            if (isAllDay && item.TryGetProperty("start", out var startEl) &&
                startEl.TryGetProperty("date", out var dateEl) &&
                DateOnly.TryParse(dateEl.GetString(), out var parsedDate))
                eventDate = parsedDate;
            else if (startTime != null && item.TryGetProperty("start", out var startEl2) &&
                     startEl2.TryGetProperty("dateTime", out var dtEl) &&
                     DateTime.TryParse(dtEl.GetString(), out var dtParsed))
                eventDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(dtParsed.ToUniversalTime(), tz));
            else
                eventDate = today;

            var daysFromNow = eventDate.DayNumber - today.DayNumber;
            var isToday = daysFromNow == 0;
            var dateLabel = isToday ? null : $"{eventDate.Day}.{eventDate.Month}.";

            results.Add(new CalendarEventData
            {
                Title      = title,
                StartTime  = startTime,
                EndTime    = endTime,
                IsAllDay   = isAllDay,
                IsToday    = isToday,
                DaysFromNow = daysFromNow,
                DateLabel  = dateLabel,
                IsCancelled = isCancelled,
                HtmlLink   = htmlLink
            });
        }

        return results;
    }
}
