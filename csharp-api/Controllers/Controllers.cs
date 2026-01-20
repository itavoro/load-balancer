using Microsoft.AspNetCore.Mvc;
using CSharpApi.Models;
using CSharpApi.Services;

namespace CSharpApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class BackendsController : ControllerBase
{
    private readonly HealthCheckService _healthCheckService;

    public BackendsController(HealthCheckService healthCheckService)
    {
        _healthCheckService = healthCheckService;
    }

    [HttpGet]
    public ActionResult<IEnumerable<Backend>> GetAll()
    {
        return Ok(_healthCheckService.GetBackends());
    }

    [HttpGet("{id}")]
    public ActionResult<Backend> Get(string id)
    {
        var backend = _healthCheckService.GetBackend(id);
        if (backend == null) return NotFound();
        return Ok(backend);
    }

    [HttpPost]
    public ActionResult<Backend> Add(string id, [FromBody] Backend backend)
    {
        if (_healthCheckService.AddBackend(id, backend))
        {
            return CreatedAtAction(nameof(Get), new { id }, backend);
        }
        return Conflict();
    }

    [HttpDelete("{id}")]
    public ActionResult Delete(string id)
    {
        if (_healthCheckService.RemoveBackend(id))
        {
            return NoContent();
        }
        return NotFound();
    }
}

[ApiController]
[Route("api/[controller]")]
public class StatsController : ControllerBase
{
    private readonly HealthCheckService _healthCheckService;

    public StatsController(HealthCheckService healthCheckService)
    {
        _healthCheckService = healthCheckService;
    }

    [HttpGet]
    public ActionResult<LoadBalancerStats> GetStats()
    {
        return Ok(_healthCheckService.GetStats());
    }
}
