using System.Net;
using System.Text.Json;
using Dashboard.Api.Models;
using Microsoft.Extensions.Logging;

namespace Dashboard.Api.Services;

public class CalendarService(IHttpClientFactory httpClientFactory, ILogger<CalendarService> logger)
{
    private const string BaseUrl = "https://www.googleapis.com/calendar/v3";

    /// <summary>
    /// Returns the next 5 upcoming events across all selected calendars.
    /// Returns null if the token is invalid/expired (caller should return 401).
    /// </summary>
    public async Task<List<CalendarEventData>?> GetTodayEventsAsync(string accessToken)
    {
        var tz     = TimeZoneInfo.FindSystemTimeZoneById("FLE Standard Time");
        var nowUtc = DateTime.UtcNow;
        var today  = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz));

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(15);

        // 1. Get the list of all calendars the user has selected in their UI
        var calendarIds = await GetCalendarIdsAsync(client, accessToken);
        if (calendarIds == null) return null;  // 401 — signal expired token

        // 2. Fetch events from every calendar in parallel
        var timeMin = Uri.EscapeDataString(nowUtc.ToString("o"));
        var fetches = calendarIds
            .Select(id => FetchCalendarEventsAsync(client, accessToken, id, timeMin, tz, today));

        var perCalendar = await Task.WhenAll(fetches);

        // 3. Merge, sort by time, return top 5
        return perCalendar
            .SelectMany(list => list)
            .OrderBy(e => e.DaysFromNow)
            .ThenBy(e => e.StartTime ?? "00:00")
            .Take(5)
            .ToList();
    }

    /// <summary>
    /// Returns IDs of all calendars the user has selected (visible) in their Google Calendar UI.
    /// Returns null on 401/403.
    /// </summary>
    private async Task<List<string>?> GetCalendarIdsAsync(HttpClient client, string accessToken)
    {
        var url = $"{BaseUrl}/users/me/calendarList?minAccessRole=reader";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Authorization", $"Bearer {accessToken}");

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch calendar list");
            throw;
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;

        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);

        return doc.RootElement.GetProperty("items")
            .EnumerateArray()
            .Where(item => !item.TryGetProperty("selected", out var sel) || sel.GetBoolean())
            .Select(item => item.GetProperty("id").GetString()!)
            .Where(id => !string.IsNullOrEmpty(id))
            .ToList();
    }

    /// <summary>
    /// Fetches upcoming events from a single calendar. Returns an empty list on any error
    /// so one failing calendar doesn't block the others.
    /// </summary>
    private async Task<List<CalendarEventData>> FetchCalendarEventsAsync(
        HttpClient client, string accessToken, string calendarId,
        string timeMin, TimeZoneInfo tz, DateOnly today)
    {
        var encodedId = Uri.EscapeDataString(calendarId);
        var url = $"{BaseUrl}/calendars/{encodedId}/events" +
                  $"?timeMin={timeMin}&singleEvents=true&orderBy=startTime&maxResults=5";

        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Authorization", $"Bearer {accessToken}");

        try
        {
            var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Calendar {Id} returned {Status}", calendarId, response.StatusCode);
                return [];
            }

            var json = await response.Content.ReadAsStringAsync();
            return ParseEvents(json, tz, today);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch events for calendar {Id}", calendarId);
            return [];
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
            var isToday     = daysFromNow == 0;
            var dateLabel   = isToday ? null : $"{eventDate.Day}.{eventDate.Month}.";

            results.Add(new CalendarEventData
            {
                Title       = title,
                StartTime   = startTime,
                EndTime     = endTime,
                IsAllDay    = isAllDay,
                IsToday     = isToday,
                DaysFromNow = daysFromNow,
                DateLabel   = dateLabel,
                IsCancelled = isCancelled,
                HtmlLink    = htmlLink
            });
        }

        return results;
    }
}
