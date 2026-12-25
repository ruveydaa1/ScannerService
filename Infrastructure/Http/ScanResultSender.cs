
using System.Net.Http.Json;
using ScannerService.Application.Interfaces;
using ScannerService.Domain.Models;
using Microsoft.Extensions.Configuration;

namespace ScannerService.Infrastructure.Http;

public class ScanResultSender : IScanResultSender
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public ScanResultSender(
        HttpClient httpClient,
        IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public async Task SendAsync(
        ScanResult scanResult,
        CancellationToken cancellationToken)
    {
        var apiKey = _configuration["InternalServices:ApiKey"];

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "InternalServices:ApiKey configuration is missing.");
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "api/scan-runs/result");

        request.Headers.Add("X-Internal-Api-Key", apiKey);
        request.Content = JsonContent.Create(scanResult);

        var response = await _httpClient.SendAsync(
    request,
    cancellationToken);

        var responseBody = await response.Content.ReadAsStringAsync(
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Scan result gönderilemedi. " +
                $"Status: {(int)response.StatusCode} ({response.StatusCode}). " +
                $"Response: {responseBody}");
        }
    }
}
