using Benlirad.Application.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using System.Text.RegularExpressions;

namespace Benlirad.Infrastructure.Services;

public class KleinanzeigenScraperService : IKleinanzeigenScraperService
{
    private const string GallerySelector =
        "img#viewad-image, #viewad-image img, .galleryimage img, img[data-imgsrc], .gallery-container img";

    // Newer detail-page layout: "#viewad-image" is the <img> itself (so "#viewad-image img" finds
    // nothing) and the other photos are sibling slides without data-imgsrc, all inside one
    // component. Scoped to that component because the page also shows photos of similar ads.
    private const string SlideImagesScript = @"() => {
        const main = document.querySelector('img#viewad-image');
        if (!main) return [];
        const scope = main.closest('astro-island');
        const imgs = scope
            ? [...scope.querySelectorAll('img')]
            : [...document.querySelectorAll('img')].filter(i => i.className === main.className);
        return imgs.map(i => i.currentSrc || i.getAttribute('src') || '').filter(s => s);
    }";

    // ".../images/ab/<uuid>" — identifies one photo regardless of the requested size
    private static readonly Regex ImageIdRegex = new(
        @"/images/[0-9a-z]{2}/[0-9a-f-]{36}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // "?rule=$_2.AUTO" (current) or "/$_2.JPG" (legacy)
    private static readonly Regex ImageSizeRegex = new(
        @"(?<prefix>rule=|/)\$_\d+\.(?<ext>AUTO|JPG)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Time after which no more detail pages are visited. The coordinator cuts a sync off after
    /// 10 minutes and a cut-off sync saves nothing, so stop early and let the next run continue.
    /// </summary>
    private static readonly TimeSpan DetailScrapeBudget = TimeSpan.FromMinutes(6);

    /// <summary>Upper bound for one detail page. A crashed page can otherwise hang a call forever.</summary>
    private static readonly TimeSpan DetailPageTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Detail pages visited before the browser context is thrown away and recreated. A detail page
    /// adds ~100 MB to its renderer and only closing the context frees that, so each gets its own.
    /// </summary>
    private const int DetailPagesPerContext = 1;

    private readonly ILogger<KleinanzeigenScraperService> _logger;

    public KleinanzeigenScraperService(ILogger<KleinanzeigenScraperService> logger)
    {
        _logger = logger;
    }

    public async Task<List<ScrapedListingData>> ScrapeListingsAsync(
        string profileUrl,
        HashSet<string>? existingExternalIds = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ScrapedListingData>();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        _logger.LogInformation("Starting Kleinanzeigen scrape from: {Url}", profileUrl);

        IPlaywright? playwright = null;
        IBrowser? browser = null;

        try
        {
            playwright = await Playwright.CreateAsync();
            browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
                Args = new[] { "--no-sandbox", "--disable-setuid-sandbox", "--disable-dev-shm-usage" }
            });

            var context = await NewScrapeContextAsync(browser);
            var page = await context.NewPageAsync();

            // Navigate to profile listing page
            await page.GotoAsync(profileUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = 30000
            });

            // Handle cookie consent
            await AcceptCookieConsentAsync(page);
            await page.WaitForTimeoutAsync(1000);

            // Collect all listing URLs from the listing page
            var listingCards = await ScrapeListingCardsAsync(page, profileUrl);
            _logger.LogInformation("Found {Count} listing cards on profile page", listingCards.Count);

            existingExternalIds ??= new HashSet<string>();
            var newCards = listingCards.Where(c => !existingExternalIds.Contains(c.ExternalId)).ToList();
            var existingCards = listingCards.Where(c => existingExternalIds.Contains(c.ExternalId)).ToList();
            _logger.LogInformation(
                "Listings breakdown: {New} new (need detail scrape), {Existing} existing (skip detail)",
                newCards.Count, existingCards.Count);

            // For existing listings, return card-level data only (no detail page visit)
            foreach (var card in existingCards)
            {
                cancellationToken.ThrowIfCancellationRequested();
                results.Add(ToCardData(card));
            }

            // Visit detail pages ONLY for new listings
            var detailsStopped = false;
            var recycleContext = false;
            // Paging through the profile bloated the first context's renderer (~450 MB); start the
            // detail pages in a fresh one instead of piling them on top of it.
            var visitsInContext = DetailPagesPerContext;
            foreach (var card in newCards)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!detailsStopped && (stopwatch.Elapsed > DetailScrapeBudget || !browser.IsConnected))
                {
                    // Known listings stay active with card data; unknown or photo-less ones are
                    // picked up by the next sync.
                    _logger.LogWarning(
                        "Detail scraping stopped after {Seconds:F0}s (time budget {Minutes} min or browser gone), remaining listings wait for the next sync",
                        stopwatch.Elapsed.TotalSeconds, DetailScrapeBudget.TotalMinutes);
                    detailsStopped = true;
                }

                if (detailsStopped)
                {
                    results.Add(ToCardData(card));
                    continue;
                }

                // A fresh browser context every few listings keeps Chromium's memory bounded on
                // the small server, and a page that failed (crashed, hung) is never reused.
                if (recycleContext || visitsInContext >= DetailPagesPerContext)
                {
                    await CloseQuietlyAsync(context);
                    try
                    {
                        context = await NewScrapeContextAsync(browser);
                        page = await context.NewPageAsync();
                        visitsInContext = 0;
                        recycleContext = false;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not open a new browser context, stopping detail scraping");
                        detailsStopped = true;
                        results.Add(ToCardData(card));
                        continue;
                    }
                }

                visitsInContext++;
                ScrapedListingData? detailData = null;
                try
                {
                    detailData = await ScrapeListingDetailAsync(page, card).WaitAsync(DetailPageTimeout, cancellationToken);
                    if (detailData != null)
                    {
                        _logger.LogInformation(
                            "Scraped listing: {Title} ({Id}) with {Images} photos",
                            detailData.Title, detailData.ExternalId, detailData.ImageUrls.Count);
                    }

                    // Rate limiting between requests (reduced from 2-4s to 1-2s)
                    await Task.Delay(Random.Shared.Next(1000, 2000), cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to scrape listing detail: {Url}", card.Url);
                    recycleContext = true;
                }

                // The card was on the profile page, so the listing is still live. If its detail
                // page failed, hand back card data instead of nothing — otherwise a known listing
                // that is being re-scraped for photos would look removed and get deactivated.
                results.Add(detailData ?? ToCardData(card));
            }

            await CloseQuietlyAsync(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during Kleinanzeigen scraping");
            throw;
        }
        finally
        {
            if (browser != null)
            {
                try { await browser.CloseAsync().WaitAsync(TimeSpan.FromSeconds(15)); }
                catch { /* browser already gone */ }
            }
            playwright?.Dispose();
        }

        _logger.LogInformation("Scraping completed. Total listings scraped: {Count}", results.Count);
        return results;
    }

    private static async Task<IBrowserContext> NewScrapeContextAsync(IBrowser browser)
    {
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36",
            ViewportSize = new ViewportSize { Width = 1920, Height = 1080 },
            Locale = "de-DE"
        });
        await BlockHeavyResourcesAsync(context);
        return context;
    }

    private static async Task CloseQuietlyAsync(IBrowserContext context)
    {
        try { await context.CloseAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
        catch { /* context or browser already gone */ }
    }

    /// <summary>
    /// The scraper only reads attributes (including photo URLs), so images, media and fonts are
    /// never downloaded. Keeps Chromium small and fast on the shared server.
    /// </summary>
    private static Task BlockHeavyResourcesAsync(IBrowserContext context) =>
        context.RouteAsync("**/*", route =>
            route.Request.ResourceType is "image" or "media" or "font"
                ? route.AbortAsync()
                : route.ContinueAsync());

    private static ScrapedListingData ToCardData(ListingCard card) => new()
    {
        ExternalId = card.ExternalId,
        Title = card.Title ?? string.Empty,
        PriceText = card.PriceText,
        Category = card.Category,
        ExternalUrl = card.Url,
        IsCardDataOnly = true
    };

    private async Task AcceptCookieConsentAsync(IPage page)
    {
        try
        {
            // Try multiple selectors for cookie consent button
            var consentSelectors = new[]
            {
                "#gdpr-banner-accept",
                "button[data-testid='gdpr-banner-accept']",
                "button:has-text('Alle akzeptieren')",
                "button:has-text('Accept All')",
                "#ConsentManagementPage button.sc-gKsewC",
                "button.sc-dcJsrY"
            };

            foreach (var selector in consentSelectors)
            {
                try
                {
                    var button = page.Locator(selector).First;
                    if (await button.IsVisibleAsync(new LocatorIsVisibleOptions { Timeout = 3000 }))
                    {
                        await button.ClickAsync();
                        _logger.LogInformation("Cookie consent accepted via: {Selector}", selector);
                        await page.WaitForTimeoutAsync(1000);
                        return;
                    }
                }
                catch { /* Try next selector */ }
            }

            _logger.LogInformation("No cookie consent dialog found or already accepted");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error handling cookie consent");
        }
    }

    private async Task<List<ListingCard>> ScrapeListingCardsAsync(IPage page, string profileUrl)
    {
        var cards = new List<ListingCard>();
        var seenIds = new HashSet<string>();
        const int maxPages = 50; // Safety limit

        // Build base URL for pagination
        // Input:  https://www.kleinanzeigen.de/s-bestandsliste.html?userId=82831364
        // Page N: https://www.kleinanzeigen.de/s-bestandsliste.html?userId=82831364&pageNum=N&sortingField=SORTING_DATE
        var baseUri = new Uri(profileUrl);
        var baseUrl = $"{baseUri.Scheme}://{baseUri.Host}{baseUri.AbsolutePath}";
        var queryParams = System.Web.HttpUtility.ParseQueryString(baseUri.Query);
        var userId = queryParams["userId"] ?? "";

        for (int pageNum = 1; pageNum <= maxPages; pageNum++)
        {
            // Build page URL
            string pageUrl;
            if (pageNum == 1)
            {
                pageUrl = profileUrl;
            }
            else
            {
                pageUrl = $"{baseUrl}?userId={userId}&pageNum={pageNum}&sortingField=SORTING_DATE";
            }

            _logger.LogInformation("Scraping listing page {Page}: {Url}", pageNum, pageUrl);

            // Navigate to page (skip for page 1 since we're already there)
            if (pageNum > 1)
            {
                await page.GotoAsync(pageUrl, new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded,
                    Timeout = 30000
                });
                await page.WaitForTimeoutAsync(1000);
            }

            // Get all ad items on the current page
            var adElements = await page.QuerySelectorAllAsync("article.aditem, li.ad-listitem article, .aditem");

            if (adElements.Count == 0)
            {
                // Try alternative selectors
                adElements = await page.QuerySelectorAllAsync("[data-adid], .ad-listitem");
            }

            if (adElements.Count == 0)
            {
                _logger.LogInformation("No listings found on page {Page}, stopping pagination", pageNum);
                break;
            }

            var cardsFoundOnPage = 0;

            foreach (var element in adElements)
            {
                try
                {
                    var card = new ListingCard();

                    // Extract ad ID
                    var adId = await element.GetAttributeAsync("data-adid");
                    if (string.IsNullOrEmpty(adId))
                    {
                        var href = await element.QuerySelectorAsync("a[href*='/s-anzeige/']");
                        if (href != null)
                        {
                            var hrefVal = await href.GetAttributeAsync("href");
                            if (hrefVal != null)
                            {
                                // Extract ID from URL like /s-anzeige/fahrrad-xxx/12345678
                                var parts = hrefVal.TrimEnd('/').Split('/');
                                adId = parts.LastOrDefault();
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(adId)) continue;

                    // Skip duplicates (same listing can appear across pages)
                    if (!seenIds.Add(adId)) continue;

                    card.ExternalId = adId;

                    // Extract URL
                    var linkEl = await element.QuerySelectorAsync("a[href*='/s-anzeige/']");
                    if (linkEl != null)
                    {
                        var hrefAttr = await linkEl.GetAttributeAsync("href");
                        if (hrefAttr != null)
                        {
                            card.Url = hrefAttr.StartsWith("http") ? hrefAttr : $"https://www.kleinanzeigen.de{hrefAttr}";
                        }
                    }

                    // Extract title
                    var titleEl = await element.QuerySelectorAsync("a.ellipsis, h2.text-module-begin, .aditem-main--middle--title, .text-module-begin a");
                    if (titleEl != null)
                    {
                        card.Title = (await titleEl.InnerTextAsync()).Trim();
                    }

                    // Extract price
                    var priceEl = await element.QuerySelectorAsync(".aditem-main--middle--price-shipping--price, .aditem-main--middle--price, p.aditem-main--middle--price-shipping--price");
                    if (priceEl != null)
                    {
                        card.PriceText = (await priceEl.InnerTextAsync()).Trim();
                    }

                    // Extract category from simpletag (more reliable for bicycle categories)
                    var categoryEl = await element.QuerySelectorAsync(".simpletag, .aditem-main--top--left span");
                    if (categoryEl != null)
                    {
                        var catText = (await categoryEl.InnerTextAsync()).Trim();
                        // Only use if it's a real bicycle category, not a location
                        if (!catText.Contains("Kleinanzeigen") && !catText.Contains("Freiburg") &&
                            !catText.Contains("Baden") && !catText.Contains("Breisgau"))
                        {
                            card.Category = catText;
                        }
                    }

                    if (!string.IsNullOrEmpty(card.Url))
                    {
                        cards.Add(card);
                        cardsFoundOnPage++;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to parse listing card");
                }
            }

            _logger.LogInformation("Page {Page}: found {Count} new listings (total so far: {Total})", pageNum, cardsFoundOnPage, cards.Count);

            // If no new cards were found on this page, we've reached the end
            if (cardsFoundOnPage == 0)
            {
                _logger.LogInformation("No new listings on page {Page}, stopping pagination", pageNum);
                break;
            }

            // Rate limiting between page navigations
            if (pageNum < maxPages)
            {
                await page.WaitForTimeoutAsync(Random.Shared.Next(1000, 2000));
            }
        }

        return cards;
    }

    private async Task<ScrapedListingData?> ScrapeListingDetailAsync(IPage page, ListingCard card)
    {
        await page.GotoAsync(card.Url, new PageGotoOptions
        {
            WaitUntil = WaitUntilState.DOMContentLoaded,
            Timeout = 30000
        });

        await page.WaitForTimeoutAsync(800);

        // Give the gallery a moment to appear; a listing without photos simply times out here
        try
        {
            await page.WaitForSelectorAsync(GallerySelector, new PageWaitForSelectorOptions
            {
                State = WaitForSelectorState.Attached,
                Timeout = 5000
            });
        }
        catch (TimeoutException) { /* no gallery on this page */ }

        var data = new ScrapedListingData
        {
            ExternalId = card.ExternalId,
            Title = card.Title ?? string.Empty,
            PriceText = card.PriceText,
            ExternalUrl = card.Url
        };

        // Extract title (more accurate from detail page)
        var titleEl = await page.QuerySelectorAsync("#viewad-title, h1.boxedarticle--title, h1[itemprop='name']");
        if (titleEl != null)
        {
            data.Title = (await titleEl.InnerTextAsync()).Trim();
        }

        // Extract price
        var priceEl = await page.QuerySelectorAsync("#viewad-price, .boxedarticle--price, h2.boxedarticle--price");
        if (priceEl != null)
        {
            var priceText = (await priceEl.InnerTextAsync()).Trim();
            data.PriceText = priceText;
            data.Price = ParsePrice(priceText);
        }

        // Extract description
        var descEl = await page.QuerySelectorAsync("#viewad-description-text, .boxedarticle--detail--text, p[itemprop='description']");
        if (descEl != null)
        {
            data.Description = (await descEl.InnerTextAsync()).Trim();
        }

        // PRIORITY 1: Extract "Art" (Kinder, Damen, Herren) from detail attributes table
        // This is the most reliable source for bicycle type classification
        var artValue = await ExtractAttributeValueAsync(page, "Art");
        if (!string.IsNullOrEmpty(artValue))
        {
            // Map "Art" value to category
            var artLower = artValue.ToLower();
            if (artLower.Contains("kinder") || artLower.Contains("kind"))
                data.Category = "Kinder-Fahrräder";
            else if (artLower.Contains("damen") || artLower.Contains("frau"))
                data.Category = "Damen-Fahrräder";
            else if (artLower.Contains("herren") || artLower.Contains("mann") || artLower.Contains("männer"))
                data.Category = "Herren-Fahrräder";
            else if (artLower.Contains("e-bike") || artLower.Contains("ebike") || artLower.Contains("pedelec") || artLower.Contains("elektro"))
                data.Category = "E-Bikes";
            else if (artLower.Contains("unisex"))
                data.Category = "Sonstige Fahrräder";
            else
                _logger.LogInformation("Unknown Art value: {Art}", artValue);
        }

        // PRIORITY 2: Extract category from breadcrumb - only if Art wasn't found
        if (string.IsNullOrEmpty(data.Category))
        {
            var breadcrumbLinks = await page.QuerySelectorAllAsync("#vap-brdcrmb .breadcrump-link, .breadcrump-link, a[itemprop='item'] span");
            foreach (var link in breadcrumbLinks)
            {
                var text = (await link.InnerTextAsync()).Trim();
                // Check if it's a bicycle category
                if (text.Contains("Fahrräder") || text.Contains("Herren") || text.Contains("Damen") ||
                    text.Contains("Kinder") || text.Contains("E-Bike") || text.Contains("Pedelec") ||
                    text.Contains("Rennr") || text.Contains("Mountain") || text.Contains("Trekking") ||
                    text.Contains("City") || text.Contains("Zubehör") || text.Contains("BMX") ||
                    text.Contains("Cruiser") || text.Contains("Holland"))
                {
                    // Prefer more specific categories (skip generic "Fahrräder")
                    if (text != "Fahrräder" && text != "Fahrräder & Zubehör")
                    {
                        data.Category = text;
                        break;
                    }
                }
            }
        }

        // No title-based detection - only use Art attribute from Kleinanzeigen
        // Final fallback: use card category if still empty and valid
        if (string.IsNullOrEmpty(data.Category) && !string.IsNullOrEmpty(card.Category) &&
            !card.Category.Contains("Kleinanzeigen") && !card.Category.Contains("Freiburg"))
        {
            data.Category = card.Category;
        }

        // Extract location
        var locationEl = await page.QuerySelectorAsync("#viewad-locality, .boxedarticle--detail--location, span[itemprop='locality']");
        if (locationEl != null)
        {
            data.Location = (await locationEl.InnerTextAsync()).Trim();
        }

        var imageUrls = await ExtractImageUrlsAsync(page);
        if (imageUrls.Count == 0)
        {
            // The gallery sometimes is not populated yet; look once more before giving up
            await page.WaitForTimeoutAsync(2000);
            imageUrls = await ExtractImageUrlsAsync(page);
        }

        if (imageUrls.Count == 0)
        {
            _logger.LogWarning("No photos found on {Url}", card.Url);
        }

        data.ImageUrls = imageUrls;

        return data;
    }

    private async Task<List<string>> ExtractImageUrlsAsync(IPage page)
    {
        var imageUrls = new List<string>();
        var seenImageIds = new HashSet<string>();

        // The page renders every photo twice (slide and thumbnail), so de-duplicate by image id.
        void AddImage(string? rawUrl)
        {
            if (string.IsNullOrEmpty(rawUrl) || !rawUrl.Contains("img.kleinanzeigen")) return;

            var fullSizeUrl = ConvertToFullSizeUrl(rawUrl);
            var idMatch = ImageIdRegex.Match(fullSizeUrl);
            if (seenImageIds.Add(idMatch.Success ? idMatch.Value : fullSizeUrl))
            {
                imageUrls.Add(fullSizeUrl);
            }
        }

        // Gallery images
        foreach (var img in await page.QuerySelectorAllAsync(GallerySelector))
        {
            var dataSrc = await img.GetAttributeAsync("data-imgsrc");
            var src = await img.GetAttributeAsync("src");
            AddImage(!string.IsNullOrEmpty(dataSrc) ? dataSrc : src);
        }

        // Also try from picture/source elements
        foreach (var source in await page.QuerySelectorAllAsync("picture source[srcset], .gallery-container source[srcset]"))
        {
            var srcset = await source.GetAttributeAsync("srcset");
            if (!string.IsNullOrEmpty(srcset))
            {
                AddImage(srcset.Split(',').Last().Trim().Split(' ').First());
            }
        }

        // Newer page layout: only the main photo matched above, the rest are plain slides
        if (imageUrls.Count <= 1)
        {
            foreach (var slideUrl in await page.EvaluateAsync<string[]>(SlideImagesScript))
            {
                AddImage(slideUrl);
            }
        }

        // Last resort: the main photo from the page's Open Graph tag. Not the whole page HTML —
        // that also carries photos of unrelated "similar ads".
        if (imageUrls.Count == 0)
        {
            var ogImage = await page.QuerySelectorAsync("meta[property='og:image']");
            AddImage(ogImage != null ? await ogImage.GetAttributeAsync("content") : null);
        }

        return imageUrls;
    }

    private static decimal? ParsePrice(string priceText)
    {
        if (string.IsNullOrEmpty(priceText)) return null;

        // Remove common non-numeric text
        var cleaned = priceText
            .Replace("€", "")
            .Replace("EUR", "")
            .Replace("VB", "")
            .Replace("VHB", "")
            .Replace("Zu verschenken", "")
            .Replace(".", "")  // 1.000 → 1000
            .Replace(",", ".") // German decimal separator
            .Trim();

        if (decimal.TryParse(cleaned, System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var price))
        {
            return price;
        }

        return null;
    }

    private static string ConvertToFullSizeUrl(string imgUrl)
    {
        // Kleinanzeigen image URL patterns:
        // Current:   .../images/ab/<id>?rule=$_2.AUTO  (or .JPG), $_59 is the large size
        // Legacy:    .../$_2.JPG or .../$_57.JPG
        if (string.IsNullOrEmpty(imgUrl)) return imgUrl;

        // Replace thumbnail size with large size. "$$" is a literal "$" in a .NET replacement
        // string ("$_" on its own would paste the whole input back in).
        return ImageSizeRegex.Replace(imgUrl, "${prefix}$$_59.${ext}");
    }

    private async Task<string?> ExtractAttributeValueAsync(IPage page, string attributeName)
    {
        try
        {
            // Kleinanzeigen detail page has attribute table with format:
            // <li class="addetailslist--detail"> 
            //   Art
            //   <span class="addetailslist--detail--value">Kinder</span>
            // </li>
            var detailItems = await page.QuerySelectorAllAsync("#viewad-details li, .addetailslist--detail, .boxedarticle--details--item");
            foreach (var item in detailItems)
            {
                var text = (await item.InnerTextAsync()).Trim();
                if (text.StartsWith(attributeName, StringComparison.OrdinalIgnoreCase))
                {
                    // Try to get value from span
                    var valueEl = await item.QuerySelectorAsync("span.addetailslist--detail--value, span:last-child, .boxedarticle--details--item-value");
                    if (valueEl != null)
                    {
                        return (await valueEl.InnerTextAsync()).Trim();
                    }
                    // Fallback: parse from text (remove attribute name)
                    var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length > 1)
                    {
                        return lines[1].Trim();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to extract attribute: {Attribute}", attributeName);
        }
        return null;
    }

    private class ListingCard
    {
        public string ExternalId { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string? Title { get; set; }
        public string? PriceText { get; set; }
        public string? Category { get; set; }
    }
}

