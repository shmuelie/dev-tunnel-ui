using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevTunnelUi.Core.Models;

namespace DevTunnelUi.Core.Auth;

internal sealed record CachedGitHubToken(
    string AccessToken,
    string Username,
    DateTimeOffset ObtainedAt);

internal sealed class GitHubDeviceCodeResponse
{
    [JsonPropertyName("device_code")]
    public string? DeviceCode { get; set; }

    [JsonPropertyName("user_code")]
    public string? UserCode { get; set; }

    [JsonPropertyName("verification_uri")]
    public string? VerificationUri { get; set; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }

    [JsonPropertyName("interval")]
    public int Interval { get; set; }
}

internal sealed class GitHubTokenPollResponse
{
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("error_description")]
    public string? ErrorDescription { get; set; }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GitHubDeviceCodeResponse))]
[JsonSerializable(typeof(GitHubTokenPollResponse))]
[JsonSerializable(typeof(CachedGitHubToken))]
internal sealed partial class GitHubAuthJsonContext : JsonSerializerContext;

internal sealed class GitHubDeviceFlowClient
{
    private readonly HttpClient httpClient;

    public GitHubDeviceFlowClient(HttpClient? httpClient = null)
    {
        this.httpClient = httpClient ?? new HttpClient();
    }

    public async Task<CachedGitHubToken> SignInAsync(
        string clientId,
        DeviceCodeCallback deviceCodeCallback,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(deviceCodeCallback);

        using HttpRequestMessage startRequest = new(HttpMethod.Post, "https://github.com/login/device/code")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["scope"] = "read:user read:org",
            }),
        };
        startRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using HttpResponseMessage startResponse = await httpClient.SendAsync(startRequest, cancellationToken).ConfigureAwait(false);
        startResponse.EnsureSuccessStatusCode();

        string startBody = await startResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        GitHubDeviceCodeResponse? codeInfo = JsonSerializer.Deserialize(startBody, GitHubAuthJsonContext.Default.GitHubDeviceCodeResponse);
        if (codeInfo is null || string.IsNullOrWhiteSpace(codeInfo.DeviceCode) || string.IsNullOrWhiteSpace(codeInfo.UserCode))
        {
            throw new InvalidOperationException("GitHub did not return a valid device code response.");
        }

        string verificationUri = codeInfo.VerificationUri ?? "https://github.com/login/device";
        string promptMessage = $"To sign in with GitHub, open {verificationUri} and enter code {codeInfo.UserCode}.";
        await deviceCodeCallback(new DeviceCodePromptInfo(promptMessage, verificationUri, codeInfo.UserCode), cancellationToken)
            .ConfigureAwait(false);

        int intervalSeconds = Math.Max(codeInfo.Interval, 5);
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(codeInfo.ExpiresIn, 300));

        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), cancellationToken).ConfigureAwait(false);

            using HttpRequestMessage pollRequest = new(HttpMethod.Post, "https://github.com/login/oauth/access_token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = clientId,
                    ["device_code"] = codeInfo.DeviceCode,
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                }),
            };
            pollRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using HttpResponseMessage pollResponse = await httpClient.SendAsync(pollRequest, cancellationToken).ConfigureAwait(false);
            string pollBody = await pollResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            GitHubTokenPollResponse? poll = JsonSerializer.Deserialize(pollBody, GitHubAuthJsonContext.Default.GitHubTokenPollResponse);

            if (poll is null)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(poll.AccessToken))
            {
                string username = await FetchUsernameAsync(poll.AccessToken, cancellationToken).ConfigureAwait(false);
                return new CachedGitHubToken(poll.AccessToken, username, DateTimeOffset.UtcNow);
            }

            switch (poll.Error)
            {
                case "authorization_pending":
                    continue;
                case "slow_down":
                    intervalSeconds += 5;
                    continue;
                case "expired_token":
                    throw new TimeoutException("GitHub device code expired before sign-in completed.");
                case "access_denied":
                    throw new OperationCanceledException("GitHub sign-in was canceled.");
                default:
                    throw new InvalidOperationException($"GitHub sign-in failed: {poll.ErrorDescription ?? poll.Error ?? "unknown error"}");
            }
        }

        throw new TimeoutException("Timed out waiting for GitHub device sign-in.");
    }

    public async Task<string> FetchUsernameAsync(string accessToken, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "https://api.github.com/user");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("DevTunnelUi", "0.1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return "GitHub User";
        }

        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("login", out JsonElement login) && login.ValueKind == JsonValueKind.String)
        {
            return login.GetString() ?? "GitHub User";
        }

        return "GitHub User";
    }

    public static CachedGitHubToken? TryLoadProtected(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        try
        {
            byte[] encrypted = File.ReadAllBytes(filePath);
            byte[] plaintext = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize(plaintext, GitHubAuthJsonContext.Default.CachedGitHubToken);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveProtected(string filePath, CachedGitHubToken token)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(token, GitHubAuthJsonContext.Default.CachedGitHubToken);
        byte[] encrypted = ProtectedData.Protect(plaintext, null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(filePath, encrypted);
    }

    public static void DeleteProtected(string filePath)
    {
        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }
    }
}
