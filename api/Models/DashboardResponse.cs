namespace Dashboard.Api.Models;

public class DashboardResponse
{
    public WeatherData Weather { get; set; } = new();
    public List<DepartureData> Departures { get; set; } = [];
    public FlagDayData FlagDay { get; set; } = new();
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}

public class WeatherData
{
    public double? Temperature { get; set; }
    public double? ApparentTemperature { get; set; }
    public double? WindSpeed { get; set; }
    public double? WindDirection { get; set; }
    public double? Humidity { get; set; }
    public double? Precipitation { get; set; }
    public DateTime? ObservedAt { get; set; }
    public string? Error { get; set; }
}

public class DepartureData
{
    public string Line { get; set; } = "";
    public string Headsign { get; set; } = "";
    public string DepartureTime { get; set; } = "";
    public string ScheduledTime { get; set; } = "";
    public int DelayMinutes { get; set; }
    public bool IsRealtime { get; set; }
    public bool IsCancelled { get; set; }
}

public class FlagDayData
{
    public bool IsToday { get; set; }
    public string? Name { get; set; }
}
