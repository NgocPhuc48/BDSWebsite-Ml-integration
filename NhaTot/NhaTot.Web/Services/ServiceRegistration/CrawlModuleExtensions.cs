using System.Net;
using Microsoft.Extensions.DependencyInjection;
using NhaTot.Web.Services.Contracts;
using NhaTot.Web.Services.Crawler;

namespace NhaTot.Web.Services.ServiceRegistration;

public static class CrawlModuleExtensions
{
    public static IServiceCollection AddCrawlModule(this IServiceCollection services)
    {
        services.AddHttpClient("PublicWebCrawler", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(25);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NhaTotPublicCrawler/1.0 (+https://nhatot.local)");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        });

        services.AddSingleton<FacebookPlaywrightService>();
        services.AddSingleton<TikTokPlaywrightService>();
        services.AddScoped<CrawlImportService>();
        services.AddScoped<CrawlExtractionService>();
        services.AddScoped<CrawlPublishService>();
        services.AddScoped<RealEstatePostClassifierService>();
        services.AddScoped<IPublicWebCrawlerService, PublicWebCrawlerService>();
        services.AddScoped<IMultiSourcePlaywrightCrawler, MultiSourcePlaywrightCrawler>();
        services.AddScoped<ICrawlJobQueueService, CrawlJobQueueService>();
        services.AddScoped<ISaleRadarService, FacebookCommentScannerService>();
        services.AddScoped<SaleDealUnlockService>();
        services.AddHostedService<CrawlScheduleWorker>();
        services.AddHostedService<SaleRadarSchedulerWorker>();
        return services;
    }
}
