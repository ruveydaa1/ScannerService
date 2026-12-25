
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ScannerService.Application.Interfaces;
using ScannerService.Domain.Models;

namespace ScannerService.Infrastructure.Kafka;

public class KafkaSbomConsumer : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly ITrivyClient _trivyClient;
    private readonly ISbomResultSender _sbomResultSender;
    private readonly IOrganizationStatusClient _organizationStatusClient;
    private readonly ILogger<KafkaSbomConsumer> _logger;

    public KafkaSbomConsumer(
        IConfiguration configuration,
        ITrivyClient trivyClient,
        ISbomResultSender sbomResultSender,
        IOrganizationStatusClient organizationStatusClient,
        ILogger<KafkaSbomConsumer> logger)
    {
        _configuration = configuration;
        _trivyClient = trivyClient;
        _sbomResultSender = sbomResultSender;
        _organizationStatusClient = organizationStatusClient;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        var bootstrapServers =
            _configuration["Kafka:BootstrapServers"] ?? "localhost:9092";

        var topic =
            _configuration["Kafka:SbomGenerationTopic"] ?? "asset-sbom-generation";

        var groupId =
            _configuration["Kafka:SbomConsumerGroup"] ?? "scanner-service-sbom-workers";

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
            "Kafka SBOM consumer started. Topic: {Topic}",
            topic);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var message = consumer.Consume(stoppingToken);

                    if (string.IsNullOrWhiteSpace(message.Message.Value))
                        continue;

                    var request =
                        JsonSerializer.Deserialize<SbomRequest>(
                            message.Message.Value);

                    if (request == null)
                    {
                        _logger.LogWarning(
                            "SBOM generation request could not be deserialized.");

                        continue;
                    }

                    _logger.LogInformation(
                        "Independent SBOM request received. AssetId: {AssetId}",
                        request.AssetId);

                    // Check organization status before generating the SBOM.
                    var isOrganizationActive =
                        await _organizationStatusClient.IsOrganizationActiveAsync(
                            request.AssetId,
                            stoppingToken);

                    if (!isOrganizationActive)
                    {
                        _logger.LogWarning(
                            "Independent SBOM generation blocked because the organization is inactive or unavailable. AssetId: {AssetId}",
                            request.AssetId);

                        continue;
                    }

                    var sbomResult =
                        await _trivyClient.GenerateSbomAsync(
                            request,
                            stoppingToken);

                    if (!sbomResult.Success)
                    {
                        _logger.LogWarning(
                            "Independent SBOM generation failed. AssetId: {AssetId}, Error: {Error}",
                            request.AssetId,
                            sbomResult.Error);

                        continue;
                    }

                    // Check again before sending the generated SBOM.
                    isOrganizationActive =
                        await _organizationStatusClient.IsOrganizationActiveAsync(
                            request.AssetId,
                            stoppingToken);

                    if (!isOrganizationActive)
                    {
                        _logger.LogWarning(
                            "Generated SBOM was not sent because the organization became inactive or unavailable. AssetId: {AssetId}",
                            request.AssetId);

                        continue;
                    }

                    await _sbomResultSender.SendAsync(
                        sbomResult,
                        stoppingToken);

                    _logger.LogInformation(
                        "Independent SBOM generated and sent successfully. AssetId: {AssetId}",
                        sbomResult.AssetId);
                }
                catch (ConsumeException ex)
                {
                    _logger.LogError(
                        ex,
                        "An error occurred while consuming the SBOM Kafka message.");
                }
                catch (OperationCanceledException)
                    when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "An unexpected error occurred during independent SBOM generation.");
                }
            }
        }
        finally
        {
            consumer.Close();

            _logger.LogInformation(
                "Kafka SBOM consumer stopped.");
        }
    }
}
