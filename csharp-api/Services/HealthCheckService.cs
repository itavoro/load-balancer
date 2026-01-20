using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Diagnostics;
using CSharpApi.Models;

namespace CSharpApi.Services;

public class HealthCheckService : BackgroundService
{
    private readonly ConcurrentDictionary<string, Backend> _backends;
    private readonly ILogger<HealthCheckService> _logger;

    public HealthCheckService(ILogger<HealthCheckService> logger)
    {
        _logger = logger;
        _backends = new ConcurrentDictionary<string, Backend>();
        
        InitializeBackends();
    }

    private void InitializeBackends()
    {
        _backends.TryAdd("backend1", new Backend { Host = "127.0.0.1", Port = 8081, Healthy = false });
        _backends.TryAdd("backend2", new Backend { Host = "127.0.0.1", Port = 8082, Healthy = false });
        _backends.TryAdd("backend3", new Backend { Host = "127.0.0.1", Port = 8083, Healthy = false });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await CheckAllBackends();
            await Task.Delay(3000, stoppingToken);
        }
    }

    private async Task CheckAllBackends()
    {
        var tasks = _backends.Values.Select(CheckBackend);
        await Task.WhenAll(tasks);
    }

    private async Task<HealthCheckResult> CheckBackend(Backend backend)
    {
        var sw = Stopwatch.StartNew();
        var result = new HealthCheckResult
        {
            BackendId = $"{backend.Host}:{backend.Port}",
            IsHealthy = false
        };

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(backend.Host, backend.Port);
            result.IsHealthy = true;
            backend.Healthy = true;
        }
        catch
        {
            backend.Healthy = false;
        }

        sw.Stop();
        result.ResponseTimeMs = sw.ElapsedMilliseconds;
        backend.LastCheck = DateTime.UtcNow;

        return result;
    }

    public IEnumerable<Backend> GetBackends() => _backends.Values;

    public Backend? GetBackend(string id) => _backends.TryGetValue(id, out var backend) ? backend : null;

    public bool AddBackend(string id, Backend backend)
    {
        return _backends.TryAdd(id, backend);
    }

    public bool RemoveBackend(string id)
    {
        return _backends.TryRemove(id, out _);
    }

    public LoadBalancerStats GetStats()
    {
        var backends = _backends.Values;
        return new LoadBalancerStats
        {
            TotalBackends = backends.Count,
            HealthyBackends = backends.Count(b => b.Healthy),
            TotalConnections = backends.Sum(b => b.Connections),
            BytesTransferred = 0
        };
    }
}
