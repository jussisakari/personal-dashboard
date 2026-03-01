using System.Xml.Linq;
using Dashboard.Api.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Dashboard.Api.Services;

/// <summary>
/// Fetches weather from FMI WFS open data (same station data as WeatherService)
/// but calculates ApparentTemperature using FMI's own feelsLike formula
/// (NFmiMetMath::FmiFeelsLikeTemperature), which combines a proprietary chill
/// component and the Summer Simmer Index — matching what ilmatieteenlaitos.fi shows.
/// </summary>
public class FmiWeatherService(IHttpClientFactory httpClientFactory, IConfiguration config, ILogger<FmiWeatherService> logger)
{
    private static readonly XNamespace Wml2 = "http://www.opengis.net/waterml/2.0";
    private static readonly XNamespace Om   = "http://www.opengis.net/om/2.0";
    private static readonly XNamespace Omso = "http://inspire.ec.europa.eu/schemas/omso/3.0";

    // FMI Summer Simmer Index only applies above this threshold (°C)
    private const double SimmerLimit = 14.5;

    public async Task<WeatherData> GetWeatherAsync()
    {
        var place = config["WEATHER_PLACE"] ?? "Helsinki";
        var locationParam = long.TryParse(place, out _)
            ? $"fmisid={place}"
            : $"place={Uri.EscapeDataString(place)}";

        var url = $"https://opendata.fmi.fi/wfs?service=WFS&version=2.0.0&request=getFeature" +
                  $"&storedquery_id=fmi::observations::weather::timevaluepair" +
                  $"&{locationParam}" +
                  $"&parameters=t2m,ws_10min,wd_10min,rh,r_1h";

        try
        {
            var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            var xml = await client.GetStringAsync(url);
            return ParseWeatherXml(xml);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to fetch FMI weather data");
            return new WeatherData { Error = "Weather data unavailable" };
        }
    }

    private static WeatherData ParseWeatherXml(string xml)
    {
        var doc = XDocument.Parse(xml);
        var result = new WeatherData();
        DateTime? latestTime = null;

        var observations = doc.Descendants(Omso + "PointTimeSeriesObservation");
        foreach (var obs in observations)
        {
            var propHref = obs.Descendants(Om + "observedProperty")
                              .FirstOrDefault()
                              ?.Attribute("{http://www.w3.org/1999/xlink}href")
                              ?.Value ?? "";

            var paramStart = propHref.IndexOf("param=", StringComparison.OrdinalIgnoreCase);
            var paramName = paramStart >= 0
                ? propHref[(paramStart + 6)..].Split('&')[0].ToLower()
                : propHref.Split("::").LastOrDefault()?.ToLower() ?? "";

            var lastValue = obs.Descendants(Wml2 + "MeasurementTVP")
                               .Select(tvp => new
                               {
                                   Time = DateTime.TryParse(tvp.Element(Wml2 + "time")?.Value, out var t) ? t : (DateTime?)null,
                                   Raw  = tvp.Element(Wml2 + "value")?.Value ?? ""
                               })
                               .Where(x => x.Time.HasValue && x.Raw != "NaN" && double.TryParse(x.Raw,
                                   System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture,
                                   out _))
                               .LastOrDefault();

            if (lastValue == null) continue;

            var value = double.Parse(lastValue.Raw, System.Globalization.CultureInfo.InvariantCulture);

            switch (paramName)
            {
                case "t2m":
                    result.Temperature = Math.Round(value, 1);
                    if (lastValue.Time > latestTime) latestTime = lastValue.Time;
                    break;
                case "ws_10min":
                    result.WindSpeed = Math.Round(value, 1);
                    break;
                case "wd_10min":
                    result.WindDirection = Math.Round(value);
                    break;
                case "rh":
                    result.Humidity = Math.Round(value);
                    break;
                case "r_1h":
                    result.Precipitation = Math.Round(value, 1);
                    break;
            }
        }

        result.ObservedAt = latestTime?.ToUniversalTime();
        result.ApparentTemperature = CalculateFeelsLike(result.Temperature, result.WindSpeed, result.Humidity);
        return result;
    }

    /// <summary>
    /// Port of NFmiMetMath::FmiFeelsLikeTemperature (without radiation correction).
    /// feels = T + (chill − T) + (heat − T)
    /// </summary>
    private static double? CalculateFeelsLike(double? tempC, double? windSpeedMs, double? humidityPct)
    {
        if (tempC == null || windSpeedMs == null || humidityPct == null) return null;

        double t  = tempC.Value;
        double v  = windSpeedMs.Value;
        double rh = humidityPct.Value;

        // FMI chill component (proprietary blend, not the Canadian wind-chill formula)
        const double a  = 15.0;
        const double t0 = 37.0;
        double chill = a + (1 - a / t0) * t + a / t0 * Math.Pow(v + 1, 0.16) * (t - t0);

        // FMI Summer Simmer Index — humidity-adjusted heat factor
        double heat;
        if (t > SimmerLimit)
        {
            const double rhRef = 0.50;
            double r = rh / 100.0;
            heat = (1.8 * t - 0.55 * (1 - r) * (1.8 * t - 26) - 0.55 * (1 - rhRef) * 26)
                   / (1.8 * (1 - 0.55 * (1 - rhRef)));
        }
        else
        {
            heat = t;
        }

        return Math.Round(t + (chill - t) + (heat - t), 1);
    }
}
