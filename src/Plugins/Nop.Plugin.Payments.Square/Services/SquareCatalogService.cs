using Nop.Core;
using Square.Models;

namespace Nop.Plugin.Payments.Square.Services;

/// <summary>
/// A nopCommerce product as it is published to the Square catalog (one item with one variation)
/// </summary>
/// <param name="ProductId">Product identifier</param>
/// <param name="StoreName">Name of the store the product is published from</param>
/// <param name="Sku">Product SKU</param>
/// <param name="Name">Product name</param>
/// <param name="VariationName">Name of the variation (e.g. "Regular")</param>
/// <param name="PriceAmount">Price in the smallest currency unit</param>
/// <param name="Currency">Currency code</param>
/// <param name="Published">Whether the product is published in the online store</param>
/// <param name="IsDownload">Whether the product is downloadable</param>
/// <param name="UpdatedOnUtc">When the product was last updated</param>
/// <param name="ItemId">Square item identifier, when the product was synchronized before</param>
/// <param name="VariationId">Square item variation identifier, when the product was synchronized before</param>
public record CatalogProductInfo(int ProductId, string StoreName, string Sku, string Name, string VariationName,
    long PriceAmount, string Currency, bool Published, bool IsDownload, DateTime UpdatedOnUtc,
    string ItemId = null, string VariationId = null);

/// <summary>
/// Square identifiers of a synchronized product
/// </summary>
/// <param name="ItemId">Square item identifier</param>
/// <param name="VariationId">Square item variation identifier</param>
public record CatalogSyncResult(string ItemId, string VariationId);

/// <summary>
/// Publishes nopCommerce products to the Square catalog
/// </summary>
public class SquareCatalogService
{
    #region Fields

    private readonly ISquareClientFactory _squareClientFactory;

    #endregion

    #region Ctor

    public SquareCatalogService(ISquareClientFactory squareClientFactory)
    {
        _squareClientFactory = squareClientFactory;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Builds the idempotency key of a product update: retrying the same update reuses the key,
    /// a later update of the product gets a new one
    /// </summary>
    /// <param name="product">Product</param>
    /// <returns>Idempotency key</returns>
    public static string BuildIdempotencyKey(CatalogProductInfo product)
    {
        return $"nop:{product.StoreName}:{product.ProductId}:{product.Sku}:{product.VariationName}:{product.UpdatedOnUtc:yyyyMMddHHmmssfff}";
    }

    /// <summary>
    /// Creates or updates the Square item of a product
    /// </summary>
    /// <param name="product">Product</param>
    /// <param name="storeId">Store identifier</param>
    /// <returns>The asynchronous task whose result contains the Square identifiers of the product</returns>
    public async Task<CatalogSyncResult> UpsertProductAsync(CatalogProductInfo product, int storeId)
    {
        ArgumentNullException.ThrowIfNull(product);

        //new objects get temporary "#" identifiers that Square maps to real ones
        var itemId = product.ItemId ?? $"#item-{product.ProductId}";
        var variationId = product.VariationId ?? $"#variation-{product.ProductId}";

        var variation = new CatalogObject.Builder("ITEM_VARIATION", variationId)
            .ItemVariationData(new CatalogItemVariation.Builder()
                .ItemId(itemId)
                .Name(product.VariationName)
                .Sku(product.Sku)
                .PricingType("FIXED_PRICING")
                .PriceMoney(new Money(product.PriceAmount, product.Currency))
                .TrackInventory(true)
                .Build())
            .Build();

        var item = new CatalogObject.Builder("ITEM", itemId)
            .ItemData(new CatalogItem.Builder()
                .Name(product.Name)
                .ProductType("REGULAR")
                .AvailableOnline(product.Published)
                .AvailableForPickup(product.Published && !product.IsDownload)
                .AvailableElectronically(product.IsDownload)
                .Variations([variation])
                .Build())
            .Build();

        var client = await _squareClientFactory.CreateAsync(storeId);
        var response = await client.CatalogApi.UpsertCatalogObjectAsync(new UpsertCatalogObjectRequest(BuildIdempotencyKey(product), item))
            ?? throw new NopException("No service response");

        SquareResponse.ThrowIfErrors(response.Errors);

        string resolve(string id) => response.IdMappings?.FirstOrDefault(mapping => mapping.ClientObjectId == id)?.ObjectId ?? id;

        return new CatalogSyncResult(resolve(itemId), resolve(variationId));
    }

    /// <summary>
    /// Deletes Square catalog objects (items are deleted together with their variations)
    /// </summary>
    /// <param name="objectIds">Square catalog object identifiers</param>
    /// <param name="storeId">Store identifier</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task DeleteObjectsAsync(IReadOnlyCollection<string> objectIds, int storeId)
    {
        if (!(objectIds?.Any() ?? false))
            return;

        var client = await _squareClientFactory.CreateAsync(storeId);
        var response = await client.CatalogApi.BatchDeleteCatalogObjectsAsync(new BatchDeleteCatalogObjectsRequest(objectIds.ToList()))
            ?? throw new NopException("No service response");

        SquareResponse.ThrowIfErrors(response.Errors);
    }

    #endregion
}
