using EPiServer.Applications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Delaware.Optimizely.Sitemap.Core.Builders;

public class SiteCatalogsBuilder : ISiteCatalogsBuilder
{
    private readonly IDictionary<string, Action<ISiteCatalogBuilder>?> _siteCatalogBuilders =
        new Dictionary<string, Action<ISiteCatalogBuilder>?>(StringComparer.OrdinalIgnoreCase);

    private readonly IServiceProvider _serviceProvider;

    public SiteCatalogsBuilder(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public virtual ISiteCatalogsBuilder AddSiteCatalog(string siteId, Action<ISiteCatalogBuilder>? configure = null)
    {
        _siteCatalogBuilders[siteId] = configure;

        return this;
    }

    public SiteCatalogDirectory Build()
    {
        var directory = new SiteCatalogDirectory(_serviceProvider);
        var applicationRepo = _serviceProvider.GetRequiredService<IApplicationRepository>();
        var logger = _serviceProvider.GetService<ILoggerFactory>()?.CreateLogger<SiteCatalogsBuilder>();

        foreach (var x in _siteCatalogBuilders)
        {
            // Translate key (site name) to an application.
            var application = applicationRepo.Get<InProcessWebsite>(x.Key);

            if (application == null)
            {
                logger?.LogWarning("[Sitemap] No in-process website found with name {SiteId}, site catalog will not be registered.", x.Key);
                continue;
            }

            directory.AddSiteCatalog(application, x.Value);
        }

        return directory;
    }
}