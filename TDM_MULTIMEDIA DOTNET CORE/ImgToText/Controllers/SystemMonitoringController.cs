using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
        private readonly IDetectionEventWriter? _eventWriter;
        private readonly IDbContextFactory<StarMultimediaDbContext>? _dbFactory;
        private readonly ICacheService? _cache;

        public SystemMonitoringController(
            IMemoryMonitoringService memory,
            IApplicationLoggingService logs,
            IDetectionEventWriter? eventWriter = null,
            IDbContextFactory<StarMultimediaDbContext>? dbFactory = null,
            ICacheService? cache = null)
        {
            _memory = memory;
            _logs = logs;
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
    }
}
