using Delaware.Optimizely.Sitemap.Core.Builders;
using Delaware.Optimizely.Sitemap.Core.Publishing;
using Delaware.Optimizely.Sitemap.Shared;
using EPiServer.DataAbstraction;
using EPiServer.Scheduler;
using EPiServer.ServiceLocation;
using Microsoft.Extensions.Logging;

namespace Delaware.Optimizely.Sitemap.Core.Jobs;

/// <summary>
/// Job is registered in Optimizely once assembly is referenced.
/// Initial schedule is once a day. This can be configured in CMS after installation.
/// </summary>
[ScheduledJob(
    GUID = JobId,
    DisplayName = "[delaware sitemaps] Full publish (only) of site catalogs",
    IntervalType = ScheduledIntervalType.None,
    IntervalLength = 1,
    DefaultEnabled = true)]
public class FullSiteCatalogJob : ScheduledJobBase
{
    public const string JobId = "B101435E-0754-4054-9513-2D5D082C7DD0";

    protected readonly IBackgroundContextFactory BackgroundContextFactory;
    protected readonly ISiteCatalogPublisher? SiteCatalogPublisher;
    protected readonly SiteCatalogDirectory? SiteCatalogDirectory;
    protected readonly ILogger<FullSiteCatalogJob> Logger;
    protected bool StopSignaled;

    public FullSiteCatalogJob(
        IBackgroundContextFactory backgroundContextFactory,
        ILoggerFactory loggerFactory,
        ISiteCatalogPublisher? siteCatalogPublisher = null,
        SiteCatalogDirectory? siteCatalogDirectory = null)
    {
        Logger = loggerFactory.CreateLogger<FullSiteCatalogJob>();
        BackgroundContextFactory = backgroundContextFactory;
        SiteCatalogPublisher = siteCatalogPublisher;
        SiteCatalogDirectory = siteCatalogDirectory;

        IsStoppable = true;
    }

    public override void Stop() => StopSignaled = true;

    public override string Execute()
    {
        // Ensure no parallel running of other sitemap jobs.
        using var mutex = new Mutex(false, SharedSitemapConstants.SitemapJobMutexName, out var isMutexAcquired);

        if (!isMutexAcquired)
        {
            const string alreadyRunningMsg = "Another sitemap processing job is already running. Skipping execution.";

            Logger.LogWarning(alreadyRunningMsg);

            return alreadyRunningMsg;
        }
        
        var result = Task.Run(DoSiteCatalogPublishes)
            .GetAwaiter()
            .GetResult();

        Logger.LogInformation("{JobName} finished: {Result}", GetType().Name, result);

        return result;
    }

    protected async Task<string> DoSiteCatalogPublishes()
    {
        using var backgroundContext = BackgroundContextFactory.Create();

        Logger.LogInformation("Started {JobName}.", GetType().Name);

        if (SiteCatalogPublisher == null)
        {
            Logger.LogWarning("Site catalog publishing not enabled.");

            return "[Sitemap] Site catalog publishing not enabled.";
        }

        if (SiteCatalogDirectory?.SiteIds.Any() != true)
        {
            Logger.LogWarning("No site catalogs found to publish.");

            return "[Sitemap] No site catalogs found to publish.";
        }

        OnStatusChanged($"[Sitemap] Starting '{nameof(FullSiteCatalogJob)}'.");

        foreach (var siteName in SiteCatalogDirectory.SiteIds)
        {
            if (!SiteCatalogDirectory.TryGetSiteCatalog(siteName, out var siteCatalog) || siteCatalog == null)
            {
                Logger.LogWarning("Inconsistent site catalog registration: catalog {SiteId} was not found!", siteName);

                continue;
            }

            if (StopSignaled)
            {
                Logger.LogInformation("Received stop signal.");

                break;
            }

            Logger.LogInformation("Processing site catalog for site {SiteId}.", siteName);

            OnStatusChanged($"[Sitemap] Triggering site catalog publish '{siteName}'.");

            await SiteCatalogPublisher.Publish(new OperationContext(logger: Logger), siteCatalog);

            await OnSiteCatalogPublishedAsync(siteCatalog);
        }

        var msg2 = $"[Sitemap] '{nameof(FullSiteCatalogJob)}' finished.";
        OnStatusChanged(msg2);

        return msg2;
    }

    protected virtual Task OnSiteCatalogPublishedAsync(ISiteCatalog siteCatalog)
    {
        return Task.CompletedTask;
    }
}