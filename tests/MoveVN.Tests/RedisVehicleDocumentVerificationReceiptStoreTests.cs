using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class RedisVehicleDocumentVerificationReceiptStoreTests
{
    [Fact]
    public async Task Receipt_is_stored_for_ten_minutes_and_consumed_once()
    {
        var handler = new RecordingHandler();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["UPSTASH_REDIS_REST_URL"] = "https://redis.test",
            ["UPSTASH_REDIS_REST_TOKEN"] = "test-token"
        }).Build();
        var store = new RedisVehicleDocumentVerificationReceiptStore(configuration, new TestHttpClientFactory(handler));
        var receipt = new VehicleDocumentVerificationReceipt
        {
            OwnerId = 20,
            FileHash = "SHA256",
            VehicleType = "Motorbike",
            BrandId = 1,
            ModelId = 2,
            LicensePlate = "59X112345",
            Result = new VehicleRegistrationVerificationResult { Recommendation = "Pass" }
        };

        var id = await store.CreateAsync(receipt);
        var read = await store.GetAsync(id);
        var consumed = await store.ConsumeAsync(id);
        var replay = await store.GetAsync(id);

        Assert.Equal(20, read?.OwnerId);
        Assert.Equal("Pass", consumed?.Result.Recommendation);
        Assert.Null(replay);
        Assert.InRange(receipt.ExpiresAt, DateTime.UtcNow.AddMinutes(9), DateTime.UtcNow.AddMinutes(11));
        Assert.Equal(["SET", "GET", "GETDEL", "GET"], handler.Commands);
        Assert.Equal("EX", handler.SetArguments[3]);
        Assert.Equal("600", handler.SetArguments[4]);
        Assert.Equal("NX", handler.SetArguments[5]);
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private string? _storedValue;
        public List<string> Commands { get; } = [];
        public string[] SetArguments { get; private set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("Bearer test-token", request.Headers.Authorization?.ToString());
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var args = payload.RootElement.EnumerateArray().Select(item => item.ToString()).ToArray();
            Commands.Add(args[0]);

            string? result = null;
            switch (args[0])
            {
                case "SET":
                    SetArguments = args;
                    _storedValue = args[2];
                    result = "OK";
                    break;
                case "GET":
                    result = _storedValue;
                    break;
                case "GETDEL":
                    result = _storedValue;
                    _storedValue = null;
                    break;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { result }), Encoding.UTF8, "application/json")
            };
        }
    }
}
