using ScannerService.Domain.Models;

namespace ScannerService.Application.Interfaces;

public interface IOrganizationStatusClient
{
    Task<bool> IsOrganizationActiveAsync(
        int assetId,
        CancellationToken cancellationToken = default);

    Task<OrganizationScannerInfo?> GetOrganizationScannerInfoAsync(
        int assetId,
        CancellationToken cancellationToken = default);
}