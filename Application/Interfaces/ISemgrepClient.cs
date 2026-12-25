using ScannerService.Domain.Models;

namespace ScannerService.Application.Interfaces;

public interface ISemgrepClient
{
    Task<ScanResult> ScanAsync(
        ScanRequest request,
        string endpoint,
        CancellationToken cancellationToken = default);
}