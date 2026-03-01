using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dashboard.Api.Models;
using Dashboard.Api.Services;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;

namespace Dashboard.Api;

public class DashboardFunction(
    WeatherService weatherService,
    TransportService transportService,
    FlagDayService flagDayService,
    ILogger<DashboardFunction> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [Function("dashboard")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "dashboard")] HttpRequestData req)
    {
        logger.LogInformation("Dashboard request received");

        // Run all three in parallel
        var weatherTask = weatherService.GetWeatherAsync();
        var departuresTask = transportService.GetDeparturesAsync();

        await Task.WhenAll(weatherTask, departuresTask);

        // Allow ?date=YYYY-MM-DD override for testing flag days
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2)); // Helsinki time (EET/EEST)
        var dateParam = System.Web.HttpUtility.ParseQueryString(req.Url.Query)["date"];
        if (dateParam != null && DateOnly.TryParse(dateParam, out var overrideDate))
            today = overrideDate;

        var flagDay = flagDayService.GetFlagDay(today);

        var dashboardResponse = new DashboardResponse
        {
            Weather = weatherTask.Result,
            Departures = departuresTask.Result,
            FlagDay = flagDay,
            GeneratedAt = DateTime.UtcNow
        };

        var response = req.CreateResponse(HttpStatusCode.OK);
        response.Headers.Add("Content-Type", "application/json; charset=utf-8");
        response.Headers.Add("Access-Control-Allow-Origin", "*");
        response.Headers.Add("Cache-Control", "no-cache");

        await response.WriteStringAsync(JsonSerializer.Serialize(dashboardResponse, JsonOptions));
        return response;
    }

    [Function("dashboard-options")]
    public HttpResponseData Options(
        [HttpTrigger(AuthorizationLevel.Anonymous, "options", Route = "dashboard")] HttpRequestData req)
    {
        var response = req.CreateResponse(HttpStatusCode.OK);
        response.Headers.Add("Access-Control-Allow-Origin", "*");
        response.Headers.Add("Access-Control-Allow-Methods", "GET, OPTIONS");
        response.Headers.Add("Access-Control-Allow-Headers", "Content-Type");
        return response;
    }
}
