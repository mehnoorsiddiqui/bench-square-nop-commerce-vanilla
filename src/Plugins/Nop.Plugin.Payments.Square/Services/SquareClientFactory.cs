using Nop.Core;
using Nop.Services.Configuration;
using Square;
using Square.Authentication;
using SquareSdk = Square;

namespace Nop.Plugin.Payments.Square.Services;

/// <summary>
/// Creates Square SDK clients for a store
/// </summary>
public interface ISquareClientFactory
{
    /// <summary>
    /// Creates the Square client configured for the store
    /// </summary>
    /// <param name="storeId">Store identifier for which configuration should be loaded</param>
    /// <returns>The asynchronous task whose result contains the Square client</returns>
    Task<ISquareClient> CreateAsync(int storeId);
}

/// <summary>
/// Creates Square SDK clients from the per-store plugin settings
/// </summary>
public class SquareClientFactory : ISquareClientFactory
{
    #region Fields

    private readonly ISettingService _settingService;

    #endregion

    #region Ctor

    public SquareClientFactory(ISettingService settingService)
    {
        _settingService = settingService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Creates the Square client configured for the store
    /// </summary>
    /// <param name="storeId">Store identifier for which configuration should be loaded</param>
    /// <returns>The asynchronous task whose result contains the Square client</returns>
    public async Task<ISquareClient> CreateAsync(int storeId)
    {
        var settings = await _settingService.LoadSettingAsync<SquarePaymentSettings>(storeId);

        //validate access token
        if (settings.UseSandbox && string.IsNullOrEmpty(settings.AccessToken))
            throw new NopException("Sandbox access token should not be empty");

        //settings are per store and read on every call, so the client is built per call
        var client = new SquareClient.Builder()
            .BearerAuthCredentials(new BearerAuthModel.Builder(settings.AccessToken).Build())
            .AddAdditionalHeader("user-agent", SquarePaymentDefaults.UserAgent);

        client.Environment(settings.UseSandbox ? SquareSdk.Environment.Sandbox : SquareSdk.Environment.Production);

        return client.Build();
    }

    #endregion
}
