
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ScannerService.Application.Interfaces;
using ScannerService.Domain.Models;

namespace ScannerService.Infrastructure.Kafka;

public class KafkaScanConsumer : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly ISemgrepClient _semgrepClient;
    private readonly ITrivyClient _trivyClient;
    private readonly IGitleaksClient _gitleaksClient;
    private readonly ISonarQubeClient _sonarQubeClient;
    private readonly IScanResultSender _scanResultSender;
    private readonly ISbomResultSender _sbomResultSender;
    private readonly IOrganizationStatusClient _organizationStatusClient;
    private readonly KafkaScanProgressProducer _progressProducer;
    private readonly ILogger<KafkaScanConsumer> _logger;

    public KafkaScanConsumer(
        IConfiguration configuration,
        ISemgrepClient semgrepClient,
        ITrivyClient trivyClient,
        IGitleaksClient gitleaksClient,
        ISonarQubeClient sonarQubeClient,
        IScanResultSender scanResultSender,
        ISbomResultSender sbomResultSender,
        IOrganizationStatusClient organizationStatusClient,
        KafkaScanProgressProducer progressProducer,
        ILogger<KafkaScanConsumer> logger)
    {
        _configuration = configuration;
        _semgrepClient = semgrepClient;
        _trivyClient = trivyClient;
        _gitleaksClient = gitleaksClient;
        _sonarQubeClient = sonarQubeClient;
        _scanResultSender = scanResultSender;
        _sbomResultSender = sbomResultSender;
        _organizationStatusClient = organizationStatusClient;
        _progressProducer = progressProducer;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        var bootstrapServers =
            _configuration["Kafka:BootstrapServers"] ?? "localhost:9092";

        var topic =
            _configuration["Kafka:ScanTopic"] ?? "asset-scan";

        var groupId =
            _configuration["Kafka:ConsumerGroup"] ?? "scanner-service-workers";

        var config = new ConsumerConfig
        {
            BootstrapServers = bootstrapServers,
            GroupId = groupId,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = true
        };

        using var consumer =
            new ConsumerBuilder<Ignore, string>(config).Build();

        consumer.Subscribe(topic);

        _logger.LogInformation(
            "Kafka scan consumer started. Topic: {Topic}",
            topic);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var result = consumer.Consume(stoppingToken);

                    if (string.IsNullOrWhiteSpace(result.Message.Value))
                        continue;

                    var scanRequest =
                        JsonSerializer.Deserialize<ScanRequest>(
                            result.Message.Value);

                    if (scanRequest == null)
                    {
                        _logger.LogWarning(
                            "Kafka message could not be deserialized.");
                        continue;
                    }

                    var scanner = scanRequest.Scanner.Trim();

                    _logger.LogInformation(
                        "Scan request received. AssetId: {AssetId}, ScanRunId: {ScanRunId}, Scanner: {Scanner}",
                        scanRequest.AssetId,
                        scanRequest.ScanRunId,
                        scanner);

                    // Retrieve organization and scanner assignment information.
                    var organizationInfo =
                        await _organizationStatusClient.GetOrganizationScannerInfoAsync(
                            scanRequest.AssetId,
                            stoppingToken);

                    if (organizationInfo == null ||
                        !organizationInfo.IsOrganizationActive)
                    {
                        _logger.LogWarning(
                            "Scan blocked because the organization is inactive or its status could not be verified. AssetId: {AssetId}, ScanRunId: {ScanRunId}",
                            scanRequest.AssetId,
                            scanRequest.ScanRunId);

                        await SendBlockedProgressAsync(
                            scanRequest,
                            scanner,
                            "Scan blocked: organization is inactive or unavailable.",
                            stoppingToken);

                        continue;
                    }

                    await _progressProducer.SendProgressAsync(
                        new ScanProgress
                        {
                            AssetId = scanRequest.AssetId,
                            ScanRunId = scanRequest.ScanRunId,
                            Status = "Started",
                            Message = $"{scanner} scan started.",
                            Timestamp = DateTime.UtcNow
                        });

                    await _progressProducer.SendProgressAsync(
                        new ScanProgress
                        {
                            AssetId = scanRequest.AssetId,
                            ScanRunId = scanRequest.ScanRunId,
                            Status = "Scanning",
                            Message = $"{scanner} scan is running.",
                            Timestamp = DateTime.UtcNow
                        });

                    ScanResult scanResult;

                    try
                    {
                        if (scanner.Equals(
                                "Semgrep",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            if (!organizationInfo.IsSemgrepActive ||
                                !organizationInfo.SemgrepInstanceId.HasValue ||
                                string.IsNullOrWhiteSpace(organizationInfo.SemgrepEndpoint))
                            {
                                const string errorMessage =
                                    "Scan blocked: no active Semgrep instance is assigned to this organization.";

                                _logger.LogWarning(
                                    "{Message} OrganizationId: {OrganizationId}, AssetId: {AssetId}, ScanRunId: {ScanRunId}",
                                    errorMessage,
                                    organizationInfo.OrganizationId,
                                    scanRequest.AssetId,
                                    scanRequest.ScanRunId);

                                await SendBlockedProgressAsync(
                                    scanRequest,
                                    scanner,
                                    errorMessage,
                                    stoppingToken);

                                continue;
                            }

                            scanResult = await _semgrepClient.ScanAsync(
                                scanRequest,
                                organizationInfo.SemgrepEndpoint,
                                stoppingToken);
                        }
                        else if (scanner.Equals(
                                     "Trivy",
                                     StringComparison.OrdinalIgnoreCase))
                        {
                            scanResult = await _trivyClient.ScanAsync(
                                scanRequest,
                                stoppingToken);
                        }
                        else if (scanner.Equals(
                                     "Gitleaks",
                                     StringComparison.OrdinalIgnoreCase))
                        {
                            scanResult = await _gitleaksClient.ScanAsync(
                                scanRequest,
                                stoppingToken);
                        }
                        else if (scanner.Equals(
                                     "SonarQube",
                                     StringComparison.OrdinalIgnoreCase))
                        {
                            scanResult = await _sonarQubeClient.ScanAsync(
                                scanRequest,
                                stoppingToken);
                        }
                        else
                        {
                            scanResult = new ScanResult
                            {
                                AssetId = scanRequest.AssetId,
                                ScanRunId = scanRequest.ScanRunId,
                                Scanner = scanner,
                                Source = scanRequest.Source,
                                Success = false,
                                Error = $"Unsupported scanner: {scanner}"
                            };
                        }
                    }
                    catch (OperationCanceledException)
                        when (stoppingToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(
                            ex,
                            "An error occurred while connecting to the {Scanner} service. AssetId: {AssetId}, ScanRunId: {ScanRunId}",
                            scanner,
                            scanRequest.AssetId,
                            scanRequest.ScanRunId);

                        scanResult = new ScanResult
                        {
                            AssetId = scanRequest.AssetId,
                            ScanRunId = scanRequest.ScanRunId,
                            Scanner = scanner,
                            Source = scanRequest.Source,
                            Success = false,
                            Error = $"Could not reach the {scanner} service: {ex.Message}"
                        };
                    }

                    // Check again in case the organization was deactivated
                    // while the scan was running.
                    var isOrganizationActive =
                            await _organizationStatusClient.IsOrganizationActiveAsync(
                                scanRequest.AssetId,
                                stoppingToken);

                    if (!isOrganizationActive)
                    {
                        _logger.LogWarning(
                            "Scan result was not sent because the organization became inactive or unavailable. AssetId: {AssetId}, ScanRunId: {ScanRunId}",
                            scanRequest.AssetId,
                            scanRequest.ScanRunId);

                        await SendBlockedProgressAsync(
                            scanRequest,
                            scanner,
                            "Scan result blocked: organization is inactive or unavailable.",
                            stoppingToken);

                        continue;
                    }

                    await _scanResultSender.SendAsync(
                        scanResult,
                        stoppingToken);

                    if (scanner.Equals(
                            "Trivy",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        await GenerateAndSendSbomAsync(
                            scanRequest,
                            stoppingToken);
                    }

                    _logger.LogInformation(
                        "Scan result sent to UserManagement. AssetId: {AssetId}, ScanRunId: {ScanRunId}, Scanner: {Scanner}, Success: {Success}",
                        scanResult.AssetId,
                        scanResult.ScanRunId,
                        scanResult.Scanner,
                        scanResult.Success);

                    await _progressProducer.SendProgressAsync(
                        new ScanProgress
                        {
                            AssetId = scanRequest.AssetId,
                            ScanRunId = scanRequest.ScanRunId,
                            Status = scanResult.Success ? "Completed" : "Failed",
                            Message = scanResult.Success
                                ? $"{scanner} scan completed. {scanResult.Findings.Count} finding(s) found."
                                : $"{scanner} scan failed: {scanResult.Error}",
                            Timestamp = DateTime.UtcNow
                        });

                    await _progressProducer.SendProgressAsync(
                        new ScanProgress
                        {
                            AssetId = scanRequest.AssetId,
                            ScanRunId = scanRequest.ScanRunId,
                            Status = "Finished",
                            Message = $"{scanner} scan finished.",
                            Timestamp = DateTime.UtcNow
                        });
                }
                catch (ConsumeException ex)
                {
                    _logger.LogError(
                        ex,
                        "An error occurred while consuming the Kafka message.");
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "An unexpected error occurred during the scan.");
                }
            }
        }
        finally
        {
            consumer.Close();

            _logger.LogInformation(
                "Kafka scan consumer stopped.");
        }
    }

    private async Task SendBlockedProgressAsync(
     ScanRequest scanRequest,
     string scanner,
     string message,
     CancellationToken cancellationToken)
    {
        // Başarısız tarama sonucunu API'ye gönder.
        // Böylece ScanRun veritabanında Failed olarak güncellenir.
        await _scanResultSender.SendAsync(
            new ScanResult
            {
                AssetId = scanRequest.AssetId,
                ScanRunId = scanRequest.ScanRunId,
                Scanner = scanner,
                Source = scanRequest.Source,
                Success = false,
                Error = message,
                Findings = []
            },
            cancellationToken);

        // Arayüze başarısız ilerleme bilgisini gönder.
        await _progressProducer.SendProgressAsync(
            new ScanProgress
            {
                AssetId = scanRequest.AssetId,
                ScanRunId = scanRequest.ScanRunId,
                Status = "Failed",
                Message = message,
                Timestamp = DateTime.UtcNow
            });

        await _progressProducer.SendProgressAsync(
            new ScanProgress
            {
                AssetId = scanRequest.AssetId,
                ScanRunId = scanRequest.ScanRunId,
                Status = "Finished",
                Message = $"{scanner} scan was not completed.",
                Timestamp = DateTime.UtcNow
            });
    }

    private async Task GenerateAndSendSbomAsync(
        ScanRequest scanRequest,
        CancellationToken cancellationToken)
    {
        try
        {
            var isOrganizationActive =
                await _organizationStatusClient.IsOrganizationActiveAsync(
                    scanRequest.AssetId,
                    cancellationToken);

            if (!isOrganizationActive)
            {
                _logger.LogWarning(
                    "Automatic SBOM generation blocked because the organization is inactive or unavailable. AssetId: {AssetId}, ScanRunId: {ScanRunId}",
                    scanRequest.AssetId,
                    scanRequest.ScanRunId);

                return;
            }

            var sbomRequest = new SbomRequest
            {
                AssetId = scanRequest.AssetId,
                ScanRunId = scanRequest.ScanRunId,
                Source = scanRequest.Source
            };

            var sbomResult = await _trivyClient.GenerateSbomAsync(
                sbomRequest,
                cancellationToken);

            if (!sbomResult.Success)
            {
                _logger.LogWarning(
                    "SBOM generation failed. AssetId: {AssetId}, ScanRunId: {ScanRunId}, Error: {Error}",
                    scanRequest.AssetId,
                    scanRequest.ScanRunId,
                    sbomResult.Error);

                return;
            }

            // Check once more before sending the generated SBOM.
            isOrganizationActive =
                await _organizationStatusClient.IsOrganizationActiveAsync(
                    scanRequest.AssetId,
                    cancellationToken);

            if (!isOrganizationActive)
            {
                _logger.LogWarning(
                    "Generated SBOM was not sent because the organization became inactive or unavailable. AssetId: {AssetId}, ScanRunId: {ScanRunId}",
                    scanRequest.AssetId,
                    scanRequest.ScanRunId);

                return;
            }

            await _sbomResultSender.SendAsync(
                sbomResult,
                cancellationToken);

            _logger.LogInformation(
                "SBOM generated and sent successfully. AssetId: {AssetId}, ScanRunId: {ScanRunId}",
                sbomResult.AssetId,
                sbomResult.ScanRunId);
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
                "SBOM generation or transmission failed. AssetId: {AssetId}, ScanRunId: {ScanRunId}",
                scanRequest.AssetId,
                scanRequest.ScanRunId);
        }
    }
}
