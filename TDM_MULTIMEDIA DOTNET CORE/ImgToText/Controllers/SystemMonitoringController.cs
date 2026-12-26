using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using STAR.Application.Abstractions;
using STAR.Infrastructure.Persistence;
using STAR_MUTIMEDIA.Services.Observability;

namespace STAR_MUTIMEDIA.Controllers
{
    [ApiController]
    [Route("api/system")]
    public class SystemMonitoringController : ControllerBase
    {
        private readonly IMemoryMonitoringService _memory;
        private readonly IApplicationLoggingService _logs;
        private readonly IConfiguration _config;
        private readonly IHttpClientFactory? _httpClientFactory;
        private readonly IDetectionEventWriter? _eventWriter;
        private readonly IDbContextFactory<StarMultimediaDbContext>? _dbFactory;
        private readonly ICacheService? _cache;

        public SystemMonitoringController(
            IMemoryMonitoringService memory,
            IApplicationLoggingService logs,
            IConfiguration config,
            IHttpClientFactory? httpClientFactory = null,
            IDetectionEventWriter? eventWriter = null,
            IDbContextFactory<StarMultimediaDbContext>? dbFactory = null,
            ICacheService? cache = null)
        {
            _memory = memory;
            _logs = logs;
            _config = config;
            _httpClientFactory = httpClientFactory;
            _eventWriter = eventWriter;
            _dbFactory = dbFactory;
            _cache = cache;
        }

        [HttpGet("health")]
        public IActionResult Health()
        {
            var latest = _memory.GetLatest();
            return Ok(new
            {
                status = "Healthy",
                timestampUtc = DateTime.UtcNow,
                memory = latest
            });
        }

        [HttpGet("memory")]
        public IActionResult Memory([FromQuery] int count = 120)
        {
            return Ok(new
            {
                latest = _memory.GetLatest(),
                recent = _memory.GetRecent(count)
            });
        }

        [HttpPost("memory/capture")]
        public IActionResult CaptureMemory()
        {
            var snapshot = _memory.CaptureSnapshot("manual");
            _logs.LogEvent("MemoryMonitoring", "Manual memory snapshot captured.");
            return Ok(snapshot);
        }

        [HttpGet("logs")]
        public IActionResult Logs([FromQuery] int count = 150)
        {
            return Ok(new
            {
                recent = _logs.GetRecent(count)
            });
        }

        [HttpGet("persistence")]
        public async Task<IActionResult> Persistence(CancellationToken ct)
        {
            bool? connected = null;
            if (_dbFactory != null)
            {
                try
                {
                    await using var db = await _dbFactory.CreateDbContextAsync(ct);
                    connected = await db.Database.CanConnectAsync(ct);
                }
                catch
                {
                    connected = false;
                }
            }

            return Ok(new
            {
                databaseEnabled = _dbFactory != null,
                databaseConnected = connected,
                eventWriter = _eventWriter?.GetMetrics()
            });
        }

        [HttpGet("cache")]
        public IActionResult Cache()
        {
            return Ok(new
            {
                metrics = _cache?.GetMetrics()
            });
        }

        [HttpGet("python-ai")]
        public async Task<IActionResult> PythonAi(CancellationToken ct)
        {
            var baseUrl = (_config["PythonAi:BaseUrl"] ?? "http://127.0.0.1:8000").TrimEnd('/');
            var enabled = _config.GetValue<bool>("PythonAi:Enabled");
            if (!enabled)
            {
                return Ok(new { enabled = false, reachable = false, baseUrl, status = "Disabled" });
            }

            try
            {
                var client = _httpClientFactory?.CreateClient("PythonAi") ?? new HttpClient();
                client.Timeout = TimeSpan.FromSeconds(2);
                var resp = await client.GetAsync($"{baseUrl}/ready", ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                return Ok(new
                {
                    enabled = true,
                    reachable = resp.IsSuccessStatusCode,
                    baseUrl,
                    statusCode = (int)resp.StatusCode,
                    detail = body
                });
            }
            catch (Exception ex)
            {
                return Ok(new { enabled = true, reachable = false, baseUrl, status = "Unreachable", error = ex.Message });
            }
        }
    }
}
