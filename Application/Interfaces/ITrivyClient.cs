using ScannerService.Domain.Models;

namespace ScannerService.Application.Interfaces;

public interface ITrivyClient
{
    Task<ScanResult> ScanAsync(
        ScanRequest request,
        CancellationToken cancellationToken = default);

    Task<SbomResult> GenerateSbomAsync(
        SbomRequest request,
        CancellationToken cancellationToken = default);
        
}