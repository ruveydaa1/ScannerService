using ScannerService.Domain.Models;

namespace ScannerService.Application.Interfaces;

public interface ISbomResultSender
{
    Task SendAsync(
        SbomResult sbomResult,
        CancellationToken cancellationToken);
}