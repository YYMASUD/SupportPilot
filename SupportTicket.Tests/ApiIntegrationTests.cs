using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SupportTicket.Tests;

public sealed class ApiIntegrationTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;
    private readonly ApiFactory _factory;
    public ApiIntegrationTests(ApiFactory factory) { _factory = factory; _client = factory.CreateClient(); }

    private async Task RegisterAndVerifyAsync(string name, string email, string password)
    {
        await PostAsync("/api/auth/register", new { name, email, password });
        var body = _factory.Emails.Emails.Last(e => e.Recipient == email).Body;
        var token = body.Split("Verify token: ")[1].Split('\n')[0].Trim();
        await PostAsync("/api/auth/verify-email", new { token });
    }

    private async Task<JsonElement> PostAsync(string path, object body, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{path} returned {(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<string> LoginAsync(string email, string password)
    {
        var data = await PostAsync("/api/auth/login", new { email, password });
        return data.GetProperty("token").GetString()!;
    }

    [Fact]
    public async Task UnauthenticatedTicketList_ReturnsUnauthorized()
    {
        var response = await _client.GetAsync("/api/tickets");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Customer_CannotAccessAnotherCustomersTicket()
    {
        var adminToken = await LoginAsync("admin@test.local", "AdminPassword123!");
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await RegisterAndVerifyAsync("Customer One", $"c1-{suffix}@test.local", "CustomerPassword123!");
        await RegisterAndVerifyAsync("Customer Two", $"c2-{suffix}@test.local", "CustomerPassword123!");
        var tokenOne = await LoginAsync($"c1-{suffix}@test.local", "CustomerPassword123!");
        var tokenTwo = await LoginAsync($"c2-{suffix}@test.local", "CustomerPassword123!");
        var ticket = await PostAsync("/api/tickets", new { title = "Private issue", description = "This belongs to customer one." }, tokenOne);
        var ticketId = ticket.GetProperty("id").GetInt32();

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/tickets/{ticketId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenTwo);
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var adminRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/tickets/{ticketId}");
        adminRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        using var adminResponse = await _client.SendAsync(adminRequest);
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
    }

    [Fact]
    public async Task UnverifiedCustomer_CannotLoginUntilEmailVerified()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"unverified-{suffix}@test.local";
        await PostAsync("/api/auth/register", new { name = "Unverified", email, password = "CustomerPassword123!" });
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email, password = "CustomerPassword123!" }) };
        using var loginResponse = await _client.SendAsync(loginRequest);
        Assert.Equal(HttpStatusCode.Forbidden, loginResponse.StatusCode);
        var token = _factory.Emails.Emails.Last(e => e.Recipient == email).Body.Split("Verify token: ")[1].Split('\n')[0].Trim();
        await PostAsync("/api/auth/verify-email", new { token });
        await LoginAsync(email, "CustomerPassword123!");
    }

    [Fact]
    public async Task Logout_RevokesRefreshToken()
    {
        var login = await PostAsync("/api/auth/login", new { email = "admin@test.local", password = "AdminPassword123!" });
        var refresh = login.GetProperty("refreshToken").GetString()!;
        var access = login.GetProperty("token").GetString()!;
        using (var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout") { Content = JsonContent.Create(new { refreshToken = refresh }) })
        {
            logoutRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var logoutResponse = await _client.SendAsync(logoutRequest);
            Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh") { Content = JsonContent.Create(new { refreshToken = refresh }) };
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        using var revokedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/tickets");
        revokedRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var revokedResponse = await _client.SendAsync(revokedRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedResponse.StatusCode);
    }

    [Fact]
    public async Task PasswordReset_UsesSingleUseTokenAndChangesPassword()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"reset-{suffix}@test.local";
        await RegisterAndVerifyAsync("Reset User", email, "CustomerPassword123!");
        using (var resetRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/password-reset") { Content = JsonContent.Create(new { email }) })
        using (var resetResponse = await _client.SendAsync(resetRequest))
            Assert.Equal(HttpStatusCode.Accepted, resetResponse.StatusCode);
        var body = _factory.Emails.Emails.Last(e => e.Recipient == email).Body;
        var token = body.Split("Reset token: ")[1].Trim();
        using (var confirmRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/password-reset/confirm") { Content = JsonContent.Create(new { token, newPassword = "ChangedPassword123!" }) })
        using (var confirmResponse = await _client.SendAsync(confirmRequest))
            Assert.Equal(HttpStatusCode.OK, confirmResponse.StatusCode);
        await LoginAsync(email, "ChangedPassword123!");
        using var reuse = new HttpRequestMessage(HttpMethod.Post, "/api/auth/password-reset/confirm") { Content = JsonContent.Create(new { token, newPassword = "AnotherPassword123!" }) };
        using var reuseResponse = await _client.SendAsync(reuse);
        Assert.Equal(HttpStatusCode.BadRequest, reuseResponse.StatusCode);
    }

    [Fact]
    public async Task TicketList_ReturnsPaginatedEnvelope()
    {
        var token = await LoginAsync("admin@test.local", "AdminPassword123!");
        await PostAsync("/api/tickets", new { title = "Page one", description = "Ticket one" }, token);
        await PostAsync("/api/tickets", new { title = "Page two", description = "Ticket two" }, token);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/tickets?page=1&pageSize=1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(1, data.GetProperty("pageSize").GetInt32());
        Assert.True(data.GetProperty("total").GetInt32() >= 2);
        Assert.Single(data.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Attachments_AreAuthorizedAndValidated()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await RegisterAndVerifyAsync("Owner", $"owner-{suffix}@test.local", "CustomerPassword123!");
        await RegisterAndVerifyAsync("Other", $"other-{suffix}@test.local", "CustomerPassword123!");
        var ownerToken = await LoginAsync($"owner-{suffix}@test.local", "CustomerPassword123!");
        var otherToken = await LoginAsync($"other-{suffix}@test.local", "CustomerPassword123!");
        var ticket = await PostAsync("/api/tickets", new { title = "Attachment test", description = "Please see attached file." }, ownerToken);
        var ticketId = ticket.GetProperty("id").GetInt32();

        async Task<HttpResponseMessage> UploadAsync(string token, string fileName, byte[] bytes)
        {
            using var form = new MultipartFormDataContent();
            using var content = new ByteArrayContent(bytes);
            form.Add(content, "file", fileName);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/tickets/{ticketId}/attachments") { Content = form };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await _client.SendAsync(request);
        }

        using (var bad = await UploadAsync(ownerToken, "fake.pdf", "not a pdf"u8.ToArray()))
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        using (var forbidden = await UploadAsync(otherToken, "note.txt", "hello"u8.ToArray()))
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using (var upload = await UploadAsync(ownerToken, "note.txt", "hello world"u8.ToArray()))
        {
            Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
            var attachmentId = JsonDocument.Parse(await upload.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();
            using var otherRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/tickets/{ticketId}/attachments/{attachmentId}");
            otherRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
            using var otherResponse = await _client.SendAsync(otherRequest);
            Assert.Equal(HttpStatusCode.Forbidden, otherResponse.StatusCode);
            using var ownerRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/tickets/{ticketId}/attachments/{attachmentId}");
            ownerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            using var ownerResponse = await _client.SendAsync(ownerRequest);
            Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
            Assert.Equal("hello world", await ownerResponse.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task RefreshToken_RotatesAndOldTokenCannotBeReused()
    {
        var login = await PostAsync("/api/auth/login", new { email = "admin@test.local", password = "AdminPassword123!" });
        var refresh = login.GetProperty("refreshToken").GetString()!;
        var rotated = await PostAsync("/api/auth/refresh", new { refreshToken = refresh });
        Assert.True(rotated.TryGetProperty("refreshToken", out _));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh") { Content = JsonContent.Create(new { refreshToken = refresh }) };
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
