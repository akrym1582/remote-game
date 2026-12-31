using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

sealed class VmControl
{
    private readonly string? resource;
    private readonly HttpClient http;
    private readonly IConfiguration settings;
    private readonly SemaphoreSlim gate = new(1);
    private long nextAction;

    public VmControl(IConfiguration config, HttpMessageHandler? handler = null)
    {
        settings = config;
        resource = config["VmResourceId"];
        if (!string.IsNullOrEmpty(resource) && !Regex.IsMatch(resource,
            @"\A/subscriptions/[a-fA-F0-9-]{36}/resourceGroups/[\w.-]+/providers/Microsoft.Compute/virtualMachines/[\w-]+\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Invalid VmResourceId.");
        http = new HttpClient(handler ?? new SocketsHttpHandler {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false
        }) { Timeout = TimeSpan.FromSeconds(15) };
    }

    public async Task<IResult> Send(string operation, CancellationToken token)
    {
        if (string.IsNullOrEmpty(resource)) return Results.Json(new { state = "disabled" }, statusCode: 503);
        if (operation is not ("instanceView" or "start" or "deallocate")) return Results.BadRequest();
        var read = operation == "instanceView";
        if (!await gate.WaitAsync(0, token)) return Results.StatusCode(429);
        try {
            if (!read && Environment.TickCount64 < nextAction) return Results.StatusCode(429);
            if (string.IsNullOrEmpty(settings["IDENTITY_ENDPOINT"]) || string.IsNullOrEmpty(settings["IDENTITY_HEADER"]))
                return Results.StatusCode(503);
            using var auth = new HttpRequestMessage(HttpMethod.Get, settings["IDENTITY_ENDPOINT"] +
                "?resource=https%3A%2F%2Fmanagement.azure.com%2F&api-version=2019-08-01");
            auth.Headers.Add("X-IDENTITY-HEADER", settings["IDENTITY_HEADER"]);
            using var identity = await http.SendAsync(auth, token);
            identity.EnsureSuccessStatusCode();
            var data = await identity.Content.ReadFromJsonAsync<JsonElement>(token);
            using var req = new HttpRequestMessage(read ? HttpMethod.Get : HttpMethod.Post,
                $"https://management.azure.com{resource}/{operation}?api-version=2024-11-01");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("access_token").GetString());
            using var response = await http.SendAsync(req, token);
            if (!response.IsSuccessStatusCode) return Results.StatusCode(response.StatusCode == System.Net.HttpStatusCode.Forbidden ? 403 : 502);
            if (!read) {
                nextAction = Environment.TickCount64 + 15000;
                return Results.Accepted();
            }
            var view = await response.Content.ReadFromJsonAsync<JsonElement>(token);
            var state = view.GetProperty("statuses").EnumerateArray().Select(s => s.GetProperty("code").GetString())
                .FirstOrDefault(c => c?.StartsWith("PowerState/") == true);
            return Results.Json(new { state = state?[11..] ?? "unknown" });
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException or KeyNotFoundException) {
            return Results.StatusCode(502);
        }
        finally { gate.Release(); }
    }
}
