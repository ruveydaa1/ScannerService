namespace ScannerService.Domain.Models;

public class OrganizationScannerInfo
{
    public int AssetId { get; set; }
    public int OrganizationId { get; set; }
    public bool IsOrganizationActive { get; set; }

    public bool IsSemgrepActive { get; set; }
    public int? SemgrepInstanceId { get; set; }
    public string? SemgrepEndpoint { get; set; }
}