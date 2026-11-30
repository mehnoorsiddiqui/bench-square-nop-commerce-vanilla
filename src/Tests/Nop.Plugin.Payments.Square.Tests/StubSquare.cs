using System.Net;
using System.Text;
using Nop.Plugin.Payments.Square.Services;
using Square;
using Square.Authentication;
using Square.Utilities;
using SquareSdk = Square;

namespace Nop.Plugin.Payments.Square.Tests;

/// <summary>
/// Answers Square calls with canned SDK response objects and remembers the request bodies
/// </summary>
public class StubSquare : HttpMessageHandler, ISquareClientFactory
{
    private readonly Dictionary<string, (HttpStatusCode Status, object Body)> _responses = new();

    public Dictionary<string, string> RequestBodies { get; } = new();

    /// <summary>
    /// Sets the response of a call, e.g. Respond("GET /v2/customers/C1", new RetrieveCustomerResponse.Builder()...Build())
    /// </summary>
    public StubSquare Respond(string call, object body, HttpStatusCode status = HttpStatusCode.OK)
    {
        _responses[call] = (status, body);
        return this;
    }

    public T RequestBody<T>(string call) => ApiHelper.JsonDeserialize<T>(RequestBodies[call]);

    public Task<ISquareClient> CreateAsync(int storeId) => Task.FromResult<ISquareClient>(new SquareClient.Builder()
        .BearerAuthCredentials(new BearerAuthModel.Builder("test").Build())
        .Environment(SquareSdk.Environment.Production)
        .HttpClientConfig(config => config
            .HttpClientInstance(new HttpClient(this, false), true)
            .NumberOfRetries(0))
        .Build());

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var call = $"{request.Method} {request.RequestUri!.AbsolutePath}";
        if (request.Content != null)
            RequestBodies[call] = await request.Content.ReadAsStringAsync(cancellationToken);

        //the SDK's retry policy reads the request back from the response, as a real handler sets it
        if (!_responses.TryGetValue(call, out var response))
            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request, Content = new StringContent("{}", Encoding.UTF8, "application/json") };

        return new HttpResponseMessage(response.Status)
        {
            RequestMessage = request,
            Content = new StringContent(ApiHelper.JsonSerialize(response.Body), Encoding.UTF8, "application/json")
        };
    }
}
