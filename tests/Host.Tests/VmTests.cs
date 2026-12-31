using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Http.Json;

public class VmTests
{
    const string Resource = "/subscriptions/11111111-2222-3333-4444-555555555555/resourceGroups/Game/providers/Microsoft.Compute/virtualMachines/Play";

    sealed class Azure(string operation) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            Calls++;
            if (Calls == 1)
            {
                Assert.Equal("identity.local", req.RequestUri!.Host);
                Assert.Equal("test", req.Headers.GetValues("X-IDENTITY-HEADER").Single());
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = JsonContent.Create(new { access_token = "fake" }) });
            }
            Assert.Equal($"https://management.azure.com{Resource}/{operation}?api-version=2024-11-01", req.RequestUri!.AbsoluteUri);
            Assert.Equal(operation == "instanceView" ? HttpMethod.Get : HttpMethod.Post, req.Method);
            Assert.Equal("Bearer fake", req.Headers.Authorization!.ToString());
            Assert.False(req.Headers.Contains("X-IDENTITY-HEADER"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = JsonContent.Create(new { statuses = new[] { new { code = "PowerState/running" } } }) });
        }
    }

    [Theory]
    [InlineData("instanceView")]
    [InlineData("start")]
    [InlineData("deallocate")]
    public async Task FixedResource(string operation)
    {
        var config = new ConfigurationManager {
            ["VmResourceId"] = Resource, ["IDENTITY_HEADER"] = "test", ["IDENTITY_ENDPOINT"] = "http://identity.local/token"
        };
        var mock = new Azure(operation);
        var vm = new VmControl(config, mock);
        Assert.Equal(400, ((IStatusCodeHttpResult)await vm.Send("delete", default)).StatusCode);
        var result = await vm.Send(operation, default);
        if (operation == "instanceView")
            Assert.Contains("running", ((IValueHttpResult)result).Value!.ToString());
        else {
            Assert.Equal(202, ((IStatusCodeHttpResult)result).StatusCode);
            Assert.Equal(429, ((IStatusCodeHttpResult)await vm.Send(operation, default)).StatusCode);
        }
        Assert.Equal(2, mock.Calls);
    }
}
