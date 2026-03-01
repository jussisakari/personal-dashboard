using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Dashboard.Api.Services;

var host = new HostBuilder()
    .ConfigureFunctionsWebApplication()
    .ConfigureServices(services =>
    {
        services.AddHttpClient();
        services.AddSingleton<WeatherService>();
        services.AddSingleton<FmiWeatherService>();
        services.AddSingleton<TransportService>();
        services.AddSingleton<FlagDayService>();
        services.AddSingleton<CalendarService>();
    })
    .Build();

host.Run();
