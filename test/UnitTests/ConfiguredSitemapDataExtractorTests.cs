using Delaware.Optimizely.Sitemap.Core;
using Delaware.Optimizely.Sitemap.Core.Client;
using Delaware.Optimizely.Sitemap.Shared.Models;
using Delaware.Optimizely.Sitemap.SitemapXml;
using Delaware.Optimizely.Sitemap.SitemapXml.Multiply;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnitTests;

[TestClass]
public class ConfiguredSitemapDataExtractorTests
{
    private static readonly string[] AllLanguages = ["en-US", "fr-BE", "nl-BE", "nl-NL"];

    [TestMethod]
    public async Task MultiLanguageGroup_EmitsLocationForEveryGroupLanguage()
    {
        var urls = await Extract(
            new SitemapLanguageGroup(new SitemapLanguageGroupKey("Belgium"), ["fr-BE", "nl-BE"]),
            Entry(("en-US", "/en-us/"), ("fr-BE", "/fr-be/"), ("nl-BE", "/nl-be/"), ("nl-NL", "/nl-nl/")));

        CollectionAssert.AreEqual(new[] { "/fr-be/", "/nl-be/" }, urls.Select(u => u.Location).ToArray());
    }

    [TestMethod]
    public async Task SingleLanguageGroup_EmitsOnlyThatLanguage()
    {
        var urls = await Extract(
            new SitemapLanguageGroup(new SitemapLanguageGroupKey("France"), ["fr-FR"]),
            Entry(("fr-FR", "/fr-fr/"), ("fr-BE", "/fr-be/")));

        CollectionAssert.AreEqual(new[] { "/fr-fr/" }, urls.Select(u => u.Location).ToArray());
    }

    [TestMethod]
    public async Task Fallback_OwnVersionWinsOverFallback()
    {
        var urls = await Extract(
            new SitemapLanguageGroup(new SitemapLanguageGroupKey("Belgium"), ["fr-BE", "nl-BE"]),
            Entry(("fr-BE", "/fr-be/"), ("nl-BE", "/nl-be/"), ("nl-NL", "/nl-nl/")),
            ("nl-BE", ["nl-NL"]));

        CollectionAssert.AreEqual(new[] { "/fr-be/", "/nl-be/" }, urls.Select(u => u.Location).ToArray());
    }

    [TestMethod]
    public async Task Fallback_ResolvingToSameUrlAsOtherLanguage_IsNotDuplicated()
    {
        // nl-BE falls back to fr-BE: only one <loc>.
        var urls = await Extract(
            new SitemapLanguageGroup(new SitemapLanguageGroupKey("Belgium"), ["fr-BE", "nl-BE"]),
            Entry(("fr-BE", "/fr-be/")),
            ("nl-BE", ["fr-BE"]));

        CollectionAssert.AreEqual(new[] { "/fr-be/" }, urls.Select(u => u.Location).ToArray());
    }

    private static SiteCatalogEntry Entry(params (string Locale, string Url)[] localized) =>
        new()
        {
            SourceId = "10",
            ContentTypeId = 1,
            Localized = localized.ToDictionary(
                l => l.Locale,
                l => new LocalizedSiteCatalogEntry { Url = l.Url },
                StringComparer.OrdinalIgnoreCase)
        };

    private static async Task<IReadOnlyList<Url>> Extract(
        SitemapLanguageGroup group,
        SiteCatalogEntry entry,
        params (string Language, string[] Fallbacks)[] fallbacks)
    {
        var config = new SitemapDataExtractorConfig().WithMultiplier(new AllLanguagesMultiplier(AllLanguages));
        var extractor = new ConfiguredSitemapDataExtractor(
            Settings(fallbacks),
            NullLogger<ConfiguredSitemapDataExtractor>.Instance,
            config);

        var sourceSet = new SourceSet([new DefaultSiteResource(entry)], new Source("site"), group);
        var results = await extractor.Extract(sourceSet);

        return results.SelectMany(r => r.Urls).Cast<Url>().ToList();
    }

    private static FakeLanguageSettingsHandler Settings((string Language, string[] Fallbacks)[] fallbacks) =>
        new(fallbacks.Select(f => new ContentLanguageSetting { LanguageBranch = f.Language, LanguageBranchFallback = f.Fallbacks }));

    private class FakeLanguageSettingsHandler(IEnumerable<ContentLanguageSetting> settings) : IContentLanguageSettingsHandler
    {
        public IEnumerable<ContentLanguageSetting> Get(ContentReference contentLink) => settings;
        public ContentLanguageSetting? Get(ContentReference contentLink, string languageBranch) => throw new NotImplementedException();
        public string? GetDefaultAllowedLanguage(ContentReference contentLink) => throw new NotImplementedException();
        public string[] GetFallbackLanguages(ContentReference contentLink, string languageBranch) => throw new NotImplementedException();
        public bool IsLanguageAllowed(ContentReference contentLink, string languageBranch) => throw new NotImplementedException();
        public bool IsLanguageAllowedForCreation(ContentReference contentLink, string languageBranch) => throw new NotImplementedException();
        public bool IsSettingsDefined(ContentReference contentLink) => throw new NotImplementedException();
        public LanguageSelectionSource MatchLanguageSettings(IContent content, string languageBranch) => throw new NotImplementedException();
    }
}
