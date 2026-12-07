using Delaware.Optimizely.Sitemap.Core.Builders;
using Delaware.Optimizely.Sitemap.Core.Publishing;
using EPiServer;
using EPiServer.Applications;
using EPiServer.Core;
using EPiServer.Events;
using Microsoft.Extensions.Logging;

namespace Delaware.Optimizely.Sitemap.Core.Events
{
    public class SiteCatalogEventHandler(
        IContentEvents contentEvents,
        IContentLoader contentLoader,
        IEventPublisher eventPublisher,
        ISiteCatalogPublisher siteCatalogPublisher,
        IApplicationResolver applicationResolver,
        SiteCatalogDirectory siteCatalogDirectory,
        ILoggerFactory loggerFactory)
    {
        private static readonly string OriginalUrlSegmentToken = "PreviousUrlSegment";

        private readonly ILogger _logger = loggerFactory.CreateLogger<SiteCatalogEventHandler>();

        public virtual void Initialize()
        {
            contentEvents.PublishingContent += OnPublishingContent;
            contentEvents.PublishedContent += OnPublishedContent;
            contentEvents.MovingContent += OnMovingContent;
            contentEvents.MovedContent += OnMovedContent;
        }

        public virtual void Uninitialize()
        {
            contentEvents.PublishingContent -= OnPublishingContent;
            contentEvents.PublishedContent -= OnPublishedContent;
            contentEvents.MovingContent -= OnMovingContent;
            contentEvents.MovedContent -= OnMovedContent;
        }

        protected virtual async Task DoPublish(object? sender, ContentEventArgs e)
        {
            try
            {
                var context = new OperationContext(logger: _logger, eventArgs: e);
                var contentLinks = new[] { e.ContentLink };

                if (!TryGetSiteCatalog(e.Content, out var siteCatalog) || siteCatalog == null)
                {
                    // Content does not belong to a site catalog.
                    return;
                }

                if (e.Content is PageData changedPageData)
                {
                    var originalUrlSegment = e.Items[OriginalUrlSegmentToken] as string;

                    if (!string.IsNullOrWhiteSpace(originalUrlSegment)
                        && !originalUrlSegment.Equals(changedPageData.URLSegment,
                            StringComparison.InvariantCultureIgnoreCase))
                    {
                        // The URL segment has changed, this will have effect on the descending page URLs as well.
                        var childContentReferences = contentLoader
                            .GetDescendents(changedPageData.ContentLink)
                            .ToList();

                        if (childContentReferences.Any())
                        {
                            contentLinks = contentLinks.Concat(childContentReferences).ToArray();
                        }
                    }
                }

                if (e is MoveContentEventArgs { Descendents: not null } movedContentArgs)
                {
                    contentLinks = contentLinks
                        .Concat(movedContentArgs.Descendents)
                        .ToArray();
                }

                await siteCatalogPublisher.Publish(context, siteCatalog, contentLinks);

                _logger.LogInformation("[Sitemap] Publish done for {siteCatalog}", siteCatalog.SiteId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Sitemap] Error occurred when publishing to site catalog.");
            }
        }

        // Handlers must not throw: an exception escaping an 'async void' handler terminates the process.

        private void OnPublishingContent(object? sender, ContentEventArgs e)
        {
            try
            {
                if (e.Content is PageData content && !ContentReference.IsNullOrEmpty(content.ContentLink) /* Can be null when creating content! */)
                {
                    // Get the latest published version - if any.
                    var previousPageData = contentLoader.Get<PageData>(content.ContentLink.ToReferenceWithoutVersion());

                    if (previousPageData != null)
                    {
                        e.Items[OriginalUrlSegmentToken] = previousPageData.URLSegment;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Sitemap] Error occurred when handling the PublishingContent event for {ContentLink}.", e.ContentLink);
            }
        }

        private async void OnPublishedContent(object? sender, ContentEventArgs e)
        {
            try
            {
                await DoPublish(sender, e);

                // Broadcast event.
                await eventPublisher.PublishAsync(new UpdatedSiteCatalogEvent());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Sitemap] Error occurred when handling the PublishedContent event for {ContentLink}.", e.ContentLink);
            }
        }

        private async void OnMovedContent(object? sender, ContentEventArgs e)
        {
            try
            {
                await DoPublish(sender, e);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Sitemap] Error occurred when handling the MovedContent event for {ContentLink}.", e.ContentLink);
            }
        }

        private async void OnMovingContent(object? sender, ContentEventArgs e)
        {
            try
            {
                // Only trigger a publish if content editor is moving content to waste basket.
                if (e is MoveContentEventArgs moveContentArgs && moveContentArgs.TargetLink == ContentReference.WasteBasket)
                {
                    await DoPublish(sender, e);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Sitemap] Error occurred when handling the MovingContent event for {ContentLink}.", e.ContentLink);
            }
        }

        private bool TryGetSiteCatalog(IContent forContent, out ISiteCatalog? siteCatalog)
        {
            var application = applicationResolver.GetByContent(forContent.ContentLink, true);

            if (application == null)
            {
                siteCatalog = null;
                return false;
            }

            if (siteCatalogDirectory.TryGetSiteCatalog(application.Name, out siteCatalog))
            {
                return true;
            }

            siteCatalog = null;

            return false;
        }
    }
}