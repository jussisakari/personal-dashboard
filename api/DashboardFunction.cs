using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dashboard.Api.Models;
using Dashboard.Api.Services;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Dashboard.Api;

public class DashboardFunction(
    FmiWeatherService weatherService,
    TransportService transportService,
    FlagDayService flagDayService,
    CalendarService calendarService,
    IConfiguration config,
    ILogger<DashboardFunction> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [Function("weather")]
    public async Task<HttpResponseData> GetWeather(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "weather")] HttpRequestData req)
    {
        logger.LogInformation("Weather request received");
        var weather = await weatherService.GetWeatherAsync();
        return await JsonResponse(req, weather);
    }

    [Function("weather-options")]
    public HttpResponseData WeatherOptions(
        [HttpTrigger(AuthorizationLevel.Anonymous, "options", Route = "weather")] HttpRequestData req)
        => CorsResponse(req);

    [Function("departures")]
    public async Task<HttpResponseData> GetDepartures(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "departures")] HttpRequestData req)
    {
        logger.LogInformation("Departures request received");
        var departures = await transportService.GetDeparturesAsync();
        var result = new DeparturesResponse
        {
            Line = config["BUS_LINE"] ?? "?",
            Departures = departures
        };
        return await JsonResponse(req, result);
    }

    [Function("departures-options")]
    public HttpResponseData DeparturesOptions(
        [HttpTrigger(AuthorizationLevel.Anonymous, "options", Route = "departures")] HttpRequestData req)
        => CorsResponse(req);

    [Function("flagday")]
    public async Task<HttpResponseData> GetFlagDay(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "flagday")] HttpRequestData req)
    {
        logger.LogInformation("Flag day request received");
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2));
        var dateParam = System.Web.HttpUtility.ParseQueryString(req.Url.Query)["date"];
        if (dateParam != null && DateOnly.TryParse(dateParam, out var overrideDate))
            today = overrideDate;
        var flagDay = flagDayService.GetFlagDay(today);
        return await JsonResponse(req, flagDay);
    }

    [Function("flagday-options")]
    public HttpResponseData FlagDayOptions(
        [HttpTrigger(AuthorizationLevel.Anonymous, "options", Route = "flagday")] HttpRequestData req)
        => CorsResponse(req);

    [Function("calendar")]
    public async Task<HttpResponseData> GetCalendar(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "calendar")] HttpRequestData req)
    {
        logger.LogInformation("Calendar request received");

        var authHeader = req.Headers.TryGetValues("Authorization", out var values)
            ? values.FirstOrDefault()
            : null;

        if (string.IsNullOrWhiteSpace(authHeader) ||
            !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var unauth = req.CreateResponse(HttpStatusCode.Unauthorized);
            unauth.Headers.Add("Access-Control-Allow-Origin", "*");
            unauth.Headers.Add("WWW-Authenticate", "Bearer");
            return unauth;
        }

        var token = authHeader["Bearer ".Length..].Trim();

        List<CalendarEventData>? events;
        try
        {
            events = await calendarService.GetTodayEventsAsync(token);
        }
        catch
        {
            var err = req.CreateResponse(HttpStatusCode.BadGateway);
            err.Headers.Add("Access-Control-Allow-Origin", "*");
            return err;
        }

        if (events is null)
        {
            var unauth = req.CreateResponse(HttpStatusCode.Unauthorized);
            unauth.Headers.Add("Access-Control-Allow-Origin", "*");
            return unauth;
        }

        return await JsonResponse(req, new CalendarResponse { Events = events });
    }

    [Function("calendar-options")]
    public HttpResponseData CalendarOptions(
        [HttpTrigger(AuthorizationLevel.Anonymous, "options", Route = "calendar")] HttpRequestData req)
        => CorsResponse(req);

    private async Task<HttpResponseData> JsonResponse(HttpRequestData req, object data)
    {
        var response = req.CreateResponse(HttpStatusCode.OK);
        response.Headers.Add("Content-Type", "application/json; charset=utf-8");
        response.Headers.Add("Access-Control-Allow-Origin", "*");
        response.Headers.Add("Cache-Control", "no-cache");
        await response.WriteStringAsync(JsonSerializer.Serialize(data, JsonOptions));
        return response;
    }

    private static HttpResponseData CorsResponse(HttpRequestData req)
    {
        var response = req.CreateResponse(HttpStatusCode.OK);
        response.Headers.Add("Access-Control-Allow-Origin", "*");
        response.Headers.Add("Access-Control-Allow-Methods", "GET, OPTIONS");
        response.Headers.Add("Access-Control-Allow-Headers", "Content-Type, Authorization");
        return response;
    }
}
