using System.Net.Http.Json;
using ScannerService.Application.Interfaces;
using ScannerService.Domain.Models;

namespace ScannerService.Infrastructure.Trivy;

public class TrivyClient : ITrivyClient
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public TrivyClient(
        HttpClient httpClient,
        IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;

        Console.WriteLine(
            $"Trivy BaseAddress: {_httpClient.BaseAddress}");
    }

    public async Task<ScanResult> ScanAsync(
        ScanRequest request,
        CancellationToken cancellationToken = default)
    {
        var apiKey = GetApiKey();

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new ScanResult
            {
                AssetId = request.AssetId,
                ScanRunId = request.ScanRunId,
                Success = false,
                Scanner = "Trivy",
                Source = request.Source,
                Error = "TrivyService API key is not configured."
            };
        }

        using var httpRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/trivy/scan")
        {
            Content = JsonContent.Create(request)
        };

        httpRequest.Headers.Add("X-Internal-Api-Key", apiKey);

        var response = await _httpClient.SendAsync(
            httpRequest,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return new ScanResult
            {
                AssetId = request.AssetId,
                ScanRunId = request.ScanRunId,
                Success = false,
                Scanner = "Trivy",
                Source = request.Source,
                Error =
                    $"TrivyService returned an error. HTTP Status: {(int)response.StatusCode}"
            };
        }

        var result =
            await response.Content.ReadFromJsonAsync<ScanResult>(
                cancellationToken: cancellationToken);

        return result ?? new ScanResult
        {
            AssetId = request.AssetId,
            ScanRunId = request.ScanRunId,
            Success = false,
            Scanner = "Trivy",
            Source = request.Source,
            Error = "TrivyService returned an empty or invalid result."
        };
    }

    public async Task<SbomResult> GenerateSbomAsync(
        SbomRequest request,
        CancellationToken cancellationToken = default)
    {
        var apiKey = GetApiKey();

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new SbomResult
            {
                AssetId = request.AssetId,
                ScanRunId = request.ScanRunId,
                Source = request.Source,
                Success = false,
                Error = "TrivyService API key is not configured."
            };
        }

        using var httpRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/trivy/sbom")
        {
            Content = JsonContent.Create(request)
        };

        httpRequest.Headers.Add("X-Internal-Api-Key", apiKey);

        var response = await _httpClient.SendAsync(
            httpRequest,
            cancellationToken);

        var result =
            await response.Content.ReadFromJsonAsync<SbomResult>(
                cancellationToken: cancellationToken);

        if (result == null)
        {
            return new SbomResult
            {
                AssetId = request.AssetId,
                ScanRunId = request.ScanRunId,
                Source = request.Source,
                Success = false,
                Error =
                    $"TrivyService returned an empty or invalid SBOM result. HTTP Status: {(int)response.StatusCode}"
            };
        }

        if (!response.IsSuccessStatusCode &&
            string.IsNullOrWhiteSpace(result.Error))
        {
            result.Success = false;
            result.Error =
                $"TrivyService returned an error. HTTP Status: {(int)response.StatusCode}";
        }

        return result;
    }

    private string? GetApiKey()
    {
        return _configuration["TrivyService:InternalApiKey"];
    }
}