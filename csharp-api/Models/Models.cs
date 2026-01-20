namespace CSharpApi.Models;

public class Backend
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public bool Healthy { get; set; }
    public int Connections { get; set; }
    public DateTime LastCheck { get; set; }
}

public class HealthCheckResult
{
    public string BackendId { get; set; } = string.Empty;
    public bool IsHealthy { get; set; }
    public long ResponseTimeMs { get; set; }
}

public class LoadBalancerStats
{
    public int TotalBackends { get; set; }
    public int HealthyBackends { get; set; }
    public long TotalConnections { get; set; }
    public long BytesTransferred { get; set; }
}
