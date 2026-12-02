using System.Globalization;
using Delaware.Optimizely.Sitemap.Core;
using Delaware.Optimizely.Sitemap.Shared;
using Delaware.Optimizely.Sitemap.Shared.Models;
using Delaware.Optimizely.Sitemap.Shared.Utilities;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using Microsoft.Extensions.Logging;

namespace Delaware.Optimizely.Sitemap.SitemapXml;

public class ConfiguredSitemapDataExtractor : ISitemapDataExtractor
{
    private readonly IContentLanguageSettingsHandler _contentLanguageSettingsHandler;
    private readonly ILogger<ConfiguredSitemapDataExtractor> _logger;
    protected SitemapDataExtractorConfig[] Configurations { get; }

    public ConfiguredSitemapDataExtractor(
        IContentLanguageSettingsHandler contentLanguageSettingsHandler,
        ILogger<ConfiguredSitemapDataExtractor> logger,
        params SitemapDataExtractorConfig[] configurations)
    {
        if (configurations == null || configurations.Length == 0)
            throw new ArgumentNullException(nameof(configurations));
        _contentLanguageSettingsHandler = contentLanguageSettingsHandler;
        _logger = logger;

        Configurations = configurations;
    }

    public virtual async Task<IReadOnlyList<SiteResourceUrls>> Extract(SourceSet sourceSet)
    {
        if (sourceSet is null)
            throw new ArgumentNullException(nameof(sourceSet));

        var resources = sourceSet.Resources;

        var results = new List<SiteResourceUrls>();
        foreach (var resource in resources)
        {
            var config = Configurations.FirstOrDefault(x => x.Matches(resource));
            if (config == null) continue;

            var urls = await Extract(resource, config, sourceSet.LanguageGroup);
            if (urls != null) results.Add(urls);
        }

        return results;
    }

    protected virtual async Task<SiteResourceUrls?> Extract(
        ISiteResource resource, 
        SitemapDataExtractorConfig config,
        SitemapLanguageGroup sourceSetLanguageGroup)
    {
        var urls = new List<Url>();

        // Track alternative languages for this resource so that we can automatically add language alternatives.
        // Every url should always have all alternatives, even itself.
        // We assume all domains basically show the same content, so they're all alternatives of one another.
        // We don't use this feature for 'old' urls / domains. Redirect should be used for that.
        var languageAlternatives = new List<LanguageAlternative>();
        string? defaultLanguage = null;

        await foreach (var multiplication in config.Multiplier.Multiply(resource))
        {
            // Default language is the first of the languages specified in the group - if any.
            defaultLanguage ??= sourceSetLanguageGroup.Languages.FirstOrDefault();

            // Still no default language? Allow multiplier to configure the default language.
            defaultLanguage ??= multiplication.Variables.GetValueOrDefault(SharedSitemapConstants.DefaultLanguageVariable, null) as string;

            // Every language of the group gets its own location (url), so that all languages of a group are
            // discoverable as primary urls - not just the first (default) one. All of them share the same alternatives.
            var groupLanguages = sourceSetLanguageGroup.Languages
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (groupLanguages.Count == 0)
                groupLanguages.Add(defaultLanguage!);

            var locations = new List<string>();

            foreach (var groupLanguage in groupLanguages)
            {
                // The language itself wins over its fallback languages.
                foreach (var possibleLanguage in WithFallbackLanguages(resource, groupLanguage).Distinct().OrderBy(l => !string.Equals(l, groupLanguage, StringComparison.OrdinalIgnoreCase)))
                {
                    var candidate = GenerateLocation(resource, config, multiplication.Variables, possibleLanguage, true);

                    if (candidate == null) continue;

                    if (!locations.Contains(candidate)) locations.Add(candidate);

                    break;
                }
            }

            if (locations.Count == 0) continue;

            var location = locations[0];

            // Track language version.
            if (multiplication.AllLanguages?.Length > 0)
            {
                // Generate url for each set language.
                // This supports the case where a resource only contains data for a single language.
                // This will probably result in wrongly localized urls, but we assume url resolving doesn't depend on localized parts.
                // The sitemap is used to discover urls, we assume there's no ranking impact.
                foreach (var language in multiplication.AllLanguages)
                {
                    foreach (var expandedLanguage in WithFallbackLanguages(resource, language).Distinct())
                    {
                        if (expandedLanguage == null) continue;

                        multiplication.Variables[SharedSitemapConstants.LanguageVariable] = expandedLanguage;

                        var alternativeLocation = GenerateLocation(resource, config, multiplication.Variables, expandedLanguage);
                        if (alternativeLocation == null || languageAlternatives.Any(la => la.Location.Equals(alternativeLocation))) continue;

                        languageAlternatives.Add(new LanguageAlternative(expandedLanguage, alternativeLocation));
                    }
                }
            }
            else if (multiplication.Variables.TryGetValue(SharedSitemapConstants.LanguageVariable, out var language))
            {
                // Use dynamically discovered languages from resource.
                // This works when all languages are contained within the resource.
                languageAlternatives.Add(new LanguageAlternative(language!.ToString()!, location));
            }

            foreach (var loc in locations)
            {
                urls.Add(CreateUrl(resource, config, languageAlternatives, loc));
            }
        }

        config.LanguageAlternativesProcessor?
            .Process(languageAlternatives, new LanguageAlternativeOptions
            {
                DefaultLanguage = defaultLanguage
            }
        );

        return urls.Count > 0
            ? new SiteResourceUrls(resource, urls)
            : null;
    }

    protected virtual IEnumerable<string?> WithFallbackLanguages(ISiteResource resource, string? language)
    {
        if (resource is DefaultSiteResource defaultSiteResource)
        {
            IEnumerable<ContentLanguageSetting>? settings;

            try
            {
                settings = _contentLanguageSettingsHandler.Get(defaultSiteResource.SourceId);
            }
            catch (ContentNotFoundException ex)
            {
                // Ghost content or content with 0 language branches will throw here.
                _logger.LogWarning(ex, "Skipping ghost content or content with 0 language branches for {ContentReference}.", defaultSiteResource.SourceId);
                yield break;
            }

            foreach (var contentLanguageSetting in settings.Where(cl => cl.LanguageBranch.Equals(language)))
            {
                foreach (var s in contentLanguageSetting.LanguageBranchFallback)
                {
                    yield return s;
                }
            }
        }

        yield return language;
    }

    protected virtual Url CreateUrl(ISiteResource resource,
        SitemapDataExtractorConfig config,
        List<LanguageAlternative> languageAlternatives,
        string location)
    {
        return new Url(location)
        {
            Modified = (DateTime?)config.ModifiedResolver?.GetValue(resource),
            // Don't copy list, track reference because alternatives might be added during next iteration.
            LanguageAlternatives = languageAlternatives
        };
    }

    protected virtual string? GenerateLocation(
        ISiteResource resource,
        SitemapDataExtractorConfig config,
        IDictionary<string, object?> variables,
        string? language = null,
        bool fallbackToNeutral = false)
    {
        if (resource is DefaultSiteResource optimizelySiteResource)
        {
            if (optimizelySiteResource.Localized.Count <= 0)
            {
                return null;
            }

            if (language == null)
            {
                language = optimizelySiteResource.Localized.Keys.First();
            }

            var asCultureInfo = CultureInfo.GetCultureInfo(language);

            if (optimizelySiteResource.Localized.TryGetValue(asCultureInfo.Name, out var value))
            {
                return value.Url;
            }

            // Fallback to neutral culture.
            if (fallbackToNeutral && !asCultureInfo.IsNeutralCulture && optimizelySiteResource.Localized.TryGetValue(asCultureInfo.Parent.Name, out value))
            {
                return value.Url;
            }
        }

        return null;
    }
}