using System.Net.Http.Json;
using ScannerService.Application.Interfaces;
using ScannerService.Domain.Models;

namespace ScannerService.Infrastructure.Semgrep;

public class SemgrepClient : ISemgrepClient
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public SemgrepClient(
        HttpClient httpClient,
        IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public async Task<ScanResult> ScanAsync(
        ScanRequest request,
        string endpoint,
        CancellationToken cancellationToken = default)
    {
        var apiKey =
            _configuration["SemgrepService:InternalApiKey"];

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return CreateFailedResult(
                request,
                "SemgrepService API key is not configured.");
        }

        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return CreateFailedResult(
                request,
                "No Semgrep instance is assigned to this organization.");
        }

        if (!endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            endpoint = $"http://{endpoint}";
        }

        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp &&
             baseUri.Scheme != Uri.UriSchemeHttps))
        {
            return CreateFailedResult(
                request,
                "The assigned Semgrep instance endpoint is invalid.");
        }

        using var httpRequest = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(baseUri.ToString().TrimEnd('/') + "/api/semgrep/scan"));

        httpRequest.Headers.Add("X-Internal-Api-Key", apiKey);
        httpRequest.Content = JsonContent.Create(request);

        using var response = await _httpClient.SendAsync(
            httpRequest,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return CreateFailedResult(
                request,
                $"SemgrepService returned an error. HTTP Status: {(int)response.StatusCode}");
        }

        var result =
            await response.Content.ReadFromJsonAsync<ScanResult>(
                cancellationToken: cancellationToken);

        if (result == null)
        {
            return CreateFailedResult(
                request,
                "SemgrepService returned an empty or invalid result.");
        }

        return result;
    }

    private static ScanResult CreateFailedResult(
        ScanRequest request,
        string error)
    {
        return new ScanResult
        {
            AssetId = request.AssetId,
            ScanRunId = request.ScanRunId,
            Success = false,
            Scanner = "Semgrep",
            Source = request.Source,
            Error = error
        };
    }
}