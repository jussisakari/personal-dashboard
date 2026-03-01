namespace Dashboard.Api.Models;

public class DeparturesResponse
{
    public string Line { get; set; } = "";
    public List<DepartureData> Departures { get; set; } = [];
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

public class CalendarEventData
{
    public string Title { get; set; } = "";
    public string? StartTime { get; set; }  // "HH:mm" Helsinki, null = all-day
    public string? EndTime { get; set; }    // "HH:mm" Helsinki, null = all-day
    public bool IsAllDay { get; set; }
    public bool IsToday { get; set; }
    public int DaysFromNow { get; set; }
    public string? DateLabel { get; set; }  // e.g. "3.3." — null when IsToday
    public bool IsCancelled { get; set; }
    public string? HtmlLink { get; set; }
}

public class CalendarResponse
{
    public List<CalendarEventData> Events { get; set; } = [];
}
