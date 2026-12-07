using Delaware.Optimizely.Sitemap.SitemapXml.DynamicContent;
using EPiServer;
using EPiServer.Core;

namespace Delaware.Optimizely.IntegrationTests.TestSite;

/// <summary>
/// Adds a few dynamic press releases under the Alloy press releases page.
/// </summary>
public class PressReleaseDynamicContentRootProcessor(IContentLoader contentLoader) : IDynamicContentRootProcessor
{
    public const string ParentUrlSegment = "press-releases";

    public static readonly string[] ItemPaths =
    [
        "delaware-sitemap-now-available-for-cms-13",
        "delaware-sitemap-joins-the-optimizely-marketplace"
    ];

    public async IAsyncEnumerable<DynamicContentProcessingResult?> ExpandForPageAsync(
        ContentReference pageId,
        ContentReference contentTypeId,
        string[] languages)
    {
        await Task.CompletedTask;

        if (!contentLoader.TryGet<PageData>(pageId, out var page) || page.URLSegment != ParentUrlSegment)
        {
            yield break;
        }

        foreach (var itemPath in ItemPaths)
        {
            yield return new DynamicContentProcessingResult(
                new DynamicContentSourceId(itemPath),
                "en",
                itemPath,
                DynamicContentPathType.Relative);
        }
    }
}
