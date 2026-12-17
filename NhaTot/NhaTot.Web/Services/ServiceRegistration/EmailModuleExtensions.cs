using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NhaTot.Web.Services.Contracts;
using NhaTot.Web.Services.Email;

namespace NhaTot.Web.Services.ServiceRegistration;

public static class EmailModuleExtensions
{
    public static IServiceCollection AddEmailModule(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(SmtpOptions.SectionName);
        services.Configure<SmtpOptions>(section);

        var hasExplicitUseTls = section["UseTls"] is not null;
        var hasExplicitUseStartTls = section["UseStartTls"] is not null;

        services.PostConfigure<SmtpOptions>(opts =>
        {
            opts.Host = (opts.Host ?? string.Empty).Trim();
            opts.FromAddress = opts.ResolveFromAddress();
            opts.FromName = string.IsNullOrWhiteSpace(opts.FromName) ? "Nhà Tốt" : opts.FromName.Trim();

            // On loopback hosts (e.g. LocalSmtpTestSink with Smtp__Host=127.0.0.1 Smtp__Port=<port>),
            // default to plaintext TCP when TLS flags are not explicitly configured and Port != 465.
            // Never silently downgrade TLS on non-loopback hosts.
            if (SmtpOptions.IsLoopbackHost(opts.Host) && opts.Port != 465)
            {
                if (!hasExplicitUseTls && !hasExplicitUseStartTls)
                {
                    opts.UseTls = false;
                    opts.UseStartTls = false;
                }
                else if (!hasExplicitUseStartTls && !opts.UseTls)
                {
                    opts.UseStartTls = false;
                }
            }

            opts.TimeoutSeconds = Math.Max(1, opts.TimeoutSeconds);
            opts.MaxAttempts = Math.Max(1, opts.MaxAttempts);
            opts.BaseRetryDelaySeconds = Math.Max(1, opts.BaseRetryDelaySeconds);
            opts.WorkerPollSeconds = Math.Max(1, opts.WorkerPollSeconds);
            opts.LockTimeoutSeconds = Math.Max(Math.Max(60, opts.TimeoutSeconds + 30), opts.LockTimeoutSeconds);
        });

        services.TryAddSingleton<ISmtpRuntimeConfigStore>(sp =>
            new SmtpRuntimeConfigStore(sp.GetService<Microsoft.Extensions.Hosting.IHostEnvironment>()));
        services.TryAddSingleton<PasswordResetOtpService>();
        services.TryAddScoped<IEmailOutboxService, EmailOutboxService>();
        services.TryAddScoped<ISmtpEmailTransport, SmtpEmailTransport>();
        services.TryAddScoped<ITransactionalEmailService, TransactionalEmailService>();
        services.AddHostedService<EmailDeliveryWorker>();
        return services;
    }
}
