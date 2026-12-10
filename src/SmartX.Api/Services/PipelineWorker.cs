namespace SmartX.Api.Services;

// background loop that empties the pipeline. it sleeps until the endpoint
// signals that something was queued, then drains until both lanes are empty
public class PipelineWorker : BackgroundService
{
    private readonly TelemetryPipeline _pipeline;
    private readonly PacketProcessor _processor;
    private readonly ILogger<PipelineWorker> _logger;
    private readonly int _processingDelayMs;

    public PipelineWorker(TelemetryPipeline pipeline, PacketProcessor processor, IConfiguration config, ILogger<PipelineWorker> logger)
    {
        _pipeline = pipeline;
        _processor = processor;
        _logger = logger;

        // tiny artificial delay per packet (simulates real work like a db write).
        // without it the queue empties so fast you can never see the priority lane doing anything
        _processingDelayMs = config.GetValue("SmartX:Pipeline:ProcessingDelayMs", 15);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _pipeline.WaitForWorkAsync(stoppingToken);

                while (_pipeline.TryDequeue(out var item) && item is not null)
                {
                    try
                    {
                        _processor.Process(item);
                    }
                    catch (Exception ex)
                    {
                        // one bad packet must not kill the worker
                        _logger.LogError(ex, "Failed processing packet #{Seq}", item.Seq);
                    }

                    if (_processingDelayMs > 0) await Task.Delay(_processingDelayMs, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
