using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ScannerService.Application.Interfaces;
using ScannerService.Domain.Models;

namespace ScannerService.Infrastructure.Http;

public class OrganizationStatusClient : IOrganizationStatusClient
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<OrganizationStatusClient> _logger;

    public OrganizationStatusClient(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<OrganizationStatusClient> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<bool> IsOrganizationActiveAsync(
        int assetId,
        CancellationToken cancellationToken = default)
    {
        var result = await GetOrganizationScannerInfoAsync(
            assetId,
            cancellationToken);

        return result?.IsOrganizationActive == true;
    }

    public async Task<OrganizationScannerInfo?> GetOrganizationScannerInfoAsync(
        int assetId,
        CancellationToken cancellationToken = default)
    {
        var apiKey = _configuration["InternalServices:ApiKey"];

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _logger.LogError(
                "SPM API internal key is not configured.");

            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"api/organizations/internal/assets/{assetId}/status");

            request.Headers.Add("X-Internal-Api-Key", apiKey);

            using var response = await _httpClient.SendAsync(
                request,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Organization scanner info request failed. AssetId: {AssetId}, HTTP Status: {StatusCode}",
                    assetId,
                    (int)response.StatusCode);

                return null;
            }

            var result =
                await response.Content.ReadFromJsonAsync<OrganizationScannerInfo>(
                    cancellationToken: cancellationToken);

            if (result == null)
            {
                _logger.LogWarning(
                    "Organization scanner info response was empty. AssetId: {AssetId}",
                    assetId);

                return null;
            }

            return result;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Could not retrieve organization scanner info. AssetId: {AssetId}",
                assetId);

            return null;
        }
    }
}