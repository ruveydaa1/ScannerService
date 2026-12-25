
using System.Net.Http.Json;
using System.Text;
using ScannerService.Application.Interfaces;
using ScannerService.Domain.Models;
using Microsoft.Extensions.Configuration;

namespace ScannerService.Infrastructure.Http;

public class SbomResultSender : ISbomResultSender
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public SbomResultSender(
        HttpClient httpClient,
        IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public async Task SendAsync(
        SbomResult sbomResult,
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
            "api/sboms/internal/result");

        request.Headers.Add("X-Internal-Api-Key", apiKey);

        request.Content = JsonContent.Create(sbomResult);

        var response = await _httpClient.SendAsync(
            request,
            cancellationToken);

        response.EnsureSuccessStatusCode();
    }
}
