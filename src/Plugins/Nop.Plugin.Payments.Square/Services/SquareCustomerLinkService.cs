using Nop.Core;
using Square;
using Square.Exceptions;
using Square.Models;
using Square.Utilities;

namespace Nop.Plugin.Payments.Square.Services;

/// <summary>
/// Links Square customers to nopCommerce customers through a hidden customer custom attribute
/// </summary>
public class SquareCustomerLinkService
{
    #region Constants

    /// <summary>
    /// Key of the custom attribute holding the nopCommerce customer GUID
    /// </summary>
    public const string AttributeKey = "nop-customer-guid";

    #endregion

    #region Fields

    private readonly ISquareClientFactory _squareClientFactory;

    #endregion

    #region Ctor

    public SquareCustomerLinkService(ISquareClientFactory squareClientFactory)
    {
        _squareClientFactory = squareClientFactory;
    }

    #endregion

    #region Utilities

    private static bool IsNotFound(ApiException exception) => exception.ResponseCode == 404;

    /// <summary>
    /// Creates the attribute definition the first time a customer is linked
    /// </summary>
    private static async Task EnsureDefinitionAsync(ISquareClient client)
    {
        try
        {
            var response = await client.CustomerCustomAttributesApi.RetrieveCustomerCustomAttributeDefinitionAsync(AttributeKey);
            SquareResponse.ThrowIfErrors(response?.Errors);
        }
        catch (ApiException exception) when (IsNotFound(exception))
        {
            var definition = new CustomAttributeDefinition.Builder()
                .Key(AttributeKey)
                .Name("nopCommerce customer")
                .Description("GUID of the nopCommerce customer this Square customer belongs to")
                .Schema(JsonObject.FromJsonString(
                    "{\"$ref\":\"https://developer-production-s.squarecdn.com/schemas/v1/common.json#squareup.common.String\"}"))
                .Visibility("VISIBILITY_HIDDEN")
                .Build();
            var request = new CreateCustomerCustomAttributeDefinitionRequest.Builder(definition)
                .IdempotencyKey(Guid.NewGuid().ToString())
                .Build();
            var response = await client.CustomerCustomAttributesApi.CreateCustomerCustomAttributeDefinitionAsync(request)
                ?? throw new NopException("No service response");

            SquareResponse.ThrowIfErrors(response.Errors);
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Stores the nopCommerce customer GUID on the Square customer
    /// </summary>
    /// <param name="squareCustomerId">Square customer identifier</param>
    /// <param name="customerGuid">nopCommerce customer GUID</param>
    /// <param name="storeId">Store identifier</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task LinkAsync(string squareCustomerId, Guid customerGuid, int storeId)
    {
        ArgumentException.ThrowIfNullOrEmpty(squareCustomerId);

        var client = await _squareClientFactory.CreateAsync(storeId);
        await EnsureDefinitionAsync(client);

        var request = new UpsertCustomerCustomAttributeRequest.Builder(new CustomAttribute.Builder()
                .MValue(JsonValue.FromString(customerGuid.ToString()))
                .Build())
            .IdempotencyKey(Guid.NewGuid().ToString())
            .Build();
        var response = await client.CustomerCustomAttributesApi.UpsertCustomerCustomAttributeAsync(squareCustomerId, AttributeKey, request)
            ?? throw new NopException("No service response");

        SquareResponse.ThrowIfErrors(response.Errors);
    }

    /// <summary>
    /// Gets the nopCommerce customer GUID stored on the Square customer
    /// </summary>
    /// <param name="squareCustomerId">Square customer identifier</param>
    /// <param name="storeId">Store identifier</param>
    /// <returns>The asynchronous task whose result contains the customer GUID; null when the customer is not linked</returns>
    public async Task<Guid?> GetLinkedCustomerGuidAsync(string squareCustomerId, int storeId)
    {
        if (string.IsNullOrEmpty(squareCustomerId))
            return null;

        var client = await _squareClientFactory.CreateAsync(storeId);
        try
        {
            var response = await client.CustomerCustomAttributesApi.RetrieveCustomerCustomAttributeAsync(squareCustomerId, AttributeKey)
                ?? throw new NopException("No service response");

            SquareResponse.ThrowIfErrors(response.Errors);

            //a string attribute's value is stored as a string (or a JSON string token)
            var value = response.CustomAttribute?.MValue?.GetStoredObject()?.ToString();

            return Guid.TryParse(value, out var guid) ? guid : null;
        }
        catch (ApiException exception) when (IsNotFound(exception))
        {
            return null;
        }
    }

    #endregion
}
