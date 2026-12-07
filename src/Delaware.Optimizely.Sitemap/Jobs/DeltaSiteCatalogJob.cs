using System.Text;
using Delaware.Optimizely.Sitemap.Client;
using Delaware.Optimizely.Sitemap.Core.Builders;
using Delaware.Optimizely.Sitemap.Core.Publishing;
using Delaware.Optimizely.Sitemap.Shared;
using Delaware.Optimizely.Sitemap.SitemapXml;
using EPiServer.DataAbstraction;
using EPiServer.Scheduler;
using Microsoft.Extensions.Logging;

namespace Delaware.Optimizely.Sitemap.Jobs;

[ScheduledJob(
    GUID = JobId,
    DisplayName = "[delaware sitemaps] Delta process site catalogs and create delta-sitemap XML files",
    IntervalType = ScheduledIntervalType.Hours,
    IntervalLength = 2,
    DefaultEnabled = true)]
public class DeltaSiteCatalogJob : ScheduledJobBase
{
    public const string JobId = "60EA0295-2477-4FD1-8185-A8091360A89D";

    private readonly SiteCatalogDirectory? _siteCatalogDirectory;
    private readonly IEmbeddedSiteCatalogClient? _embeddedSiteCatalogClient;
    private readonly ILogger<DeltaSiteCatalogJob> _logger;
    private readonly ISitemapGeneratorService _sitemapGeneratorService;

    private bool _stopSignaled;

    public DeltaSiteCatalogJob(
        SiteCatalogDirectory siteCatalogDirectory,
        IEmbeddedSiteCatalogClient embeddedSiteCatalogClient,
        ILoggerFactory loggerFactory, 
        ISitemapGeneratorService sitemapGeneratorService)
    {
        _siteCatalogDirectory = siteCatalogDirectory;
        _logger = loggerFactory.CreateLogger<DeltaSiteCatalogJob>();
        _sitemapGeneratorService = sitemapGeneratorService;
        _embeddedSiteCatalogClient = embeddedSiteCatalogClient;

        IsStoppable = true;
    }

    public override void Stop() => _stopSignaled = true;

    public override string Execute()
    {
        var msgBuilder = new StringBuilder();

        var context = new OperationContext(logger: _logger);

        // Ensure no parallel running of other sitemap jobs.
        using var mutex = new Mutex(false, SharedSitemapConstants.SitemapJobMutexName, out var isMutexAcquired);

        if (!isMutexAcquired)
        {
            const string alreadyRunningMsg = "A full rebuild is already running. Skipping execution.";

            _logger.LogWarning(alreadyRunningMsg);

            return alreadyRunningMsg;
        }

        if (_siteCatalogDirectory == null || _siteCatalogDirectory.SiteIds.Count <= 0 || _embeddedSiteCatalogClient == null)
        {
            const string noCatalogsMsg = "Could not find any site catalogs, stopping job.";
            _logger.LogWarning(noCatalogsMsg);

            return noCatalogsMsg;
        }

        foreach (var siteName in _siteCatalogDirectory!.SiteIds)
        {
            if (_stopSignaled)
            {
                const string stopMsg = "Stop signal received.";
                _logger.LogWarning(stopMsg);
                msgBuilder.AppendLine(stopMsg);

                break;
            }

            if (!_siteCatalogDirectory.TryGetSiteCatalog(siteName, out var siteCatalog) || siteCatalog == null)
            {
                _logger.LogWarning("Site catalog for site {SiteId} is missing. Skipping.", siteName);

                msgBuilder.AppendLine($"Site catalog for site {siteName} is missing. Skipping.");

                continue;
            }

            var state = _embeddedSiteCatalogClient.GetState(siteName);

            if (state.LastFullGenerationUtc == null)
            {
                _logger.LogWarning("Site catalog for site {SiteId} is empty, a full build is needed before a delta can be processed. Skipping.", siteName);

                msgBuilder.AppendLine($"Site catalog for site {siteName} is empty, a full build is needed before a delta can be processed. Skipping.");

                continue;
            }

            msgBuilder.AppendLine($"Processing delta for site {siteName}");

            // Determine time from which to try to find updates.
            var time = state.LastDeltaGenerationUtc ?? state.LastFullGenerationUtc ?? DateTime.MinValue;
            var updates = _embeddedSiteCatalogClient.GetCatalogUpdates(context, siteName, time);

            _sitemapGeneratorService.GenerateAndPersistDeltaAsync(context, siteCatalog, updates).GetAwaiter().GetResult();

            msgBuilder.AppendLine($"Done processing delta for site {siteName}");
        }

        return msgBuilder.ToString();
    }
}