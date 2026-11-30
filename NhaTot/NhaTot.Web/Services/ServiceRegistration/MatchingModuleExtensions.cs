using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.ServiceRegistration;

public static class MatchingModuleExtensions
{
    public static IServiceCollection AddMatchingModule(this IServiceCollection services)
    {
        services.AddScoped<CrawlSuggestionService>();
        services.TryAddScoped<IMatchingNotificationService, MatchingNotificationService>();
        return services;
    }
}
