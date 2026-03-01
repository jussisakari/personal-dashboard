using System.Xml.Linq;
using Dashboard.Api.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Dashboard.Api.Services;

public class WeatherService(IHttpClientFactory httpClientFactory, IConfiguration config, ILogger<WeatherService> logger)
{
    private static readonly XNamespace Wml2 = "http://www.opengis.net/waterml/2.0";
    private static readonly XNamespace Om = "http://www.opengis.net/om/2.0";
    private static readonly XNamespace Omso = "http://inspire.ec.europa.eu/schemas/omso/3.0";

    public async Task<WeatherData> GetWeatherAsync()
    {
        var place = config["WEATHER_PLACE"] ?? "Helsinki";
        // Numeric value = FMI station ID (fmisid), otherwise treat as place name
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

            // href is a URL: ...?...&param=t2m&... — extract the param query value
            var paramStart = propHref.IndexOf("param=", StringComparison.OrdinalIgnoreCase);
            var paramName = paramStart >= 0
                ? propHref[(paramStart + 6)..].Split('&')[0].ToLower()
                : propHref.Split("::").LastOrDefault()?.ToLower() ?? "";

            // Find the last non-NaN measurement
            var lastValue = obs.Descendants(Wml2 + "MeasurementTVP")
                               .Select(tvp => new
                               {
                                   Time = DateTime.TryParse(tvp.Element(Wml2 + "time")?.Value, out var t) ? t : (DateTime?)null,
                                   Raw = tvp.Element(Wml2 + "value")?.Value ?? ""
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
                    if (lastValue.Time > latestTime) { latestTime = lastValue.Time; }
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
        result.ApparentTemperature = CalculateApparentTemperature(result.Temperature, result.WindSpeed);
        return result;
    }

    // Wind chill formula (valid when T <= 10°C and wind > 1.33 m/s), otherwise returns actual temperature.
    // Source: Environment Canada / WMO wind chill index.
    private static double? CalculateApparentTemperature(double? tempC, double? windSpeedMs)
    {
        if (tempC == null || windSpeedMs == null) return null;

        var t = tempC.Value;
        var vKmh = windSpeedMs.Value * 3.6;

        if (t <= 10.0 && vKmh > 4.8)
        {
            var apparent = 13.12 + 0.6215 * t - 11.37 * Math.Pow(vKmh, 0.16) + 0.3965 * t * Math.Pow(vKmh, 0.16);
            return Math.Round(apparent, 1);
        }

        return Math.Round(t, 1);
    }
}
