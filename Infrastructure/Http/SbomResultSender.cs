using System.Net.Http.Json;
using ScannerService.Application.Interfaces;
using ScannerService.Domain.Models;

namespace ScannerService.Infrastructure.Http;

public class SbomResultSender : ISbomResultSender
{
    private readonly HttpClient _httpClient;

    public SbomResultSender(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task SendAsync(
        SbomResult sbomResult,
        CancellationToken cancellationToken)
    {
        var response =
            await _httpClient.PostAsJsonAsync(
                "api/sboms",
                sbomResult,
                cancellationToken);

        response.EnsureSuccessStatusCode();
    }
}