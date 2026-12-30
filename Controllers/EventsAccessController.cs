using Microsoft.AspNetCore.Mvc;
using VSSAuthPrototype.Middleware;
using VSSAuthPrototype.Models.DTOs;
using VSSAuthPrototype.Repositories;
using VSSAuthPrototype.Services;

namespace VSSAuthPrototype.Controllers
{
    [ApiController]
    [Route("api/events")]
    public class EventsAccessController : ControllerBase
    {
        private readonly IStreamRepository _streamRepo;
        private readonly IStorageService _storageService;
        private readonly IBillingService _billing;

        public EventsAccessController(IStreamRepository streamRepo, IStorageService storageService, IBillingService billing)
        {
            _streamRepo = streamRepo;
            _storageService = storageService;
            _billing = billing;
        }

        [RequireAuth]
        [HttpGet("{id:guid}/access")]
        public async Task<IActionResult> GetEventAccess([FromRoute] Guid id)
        {
            var stream = await _streamRepo.GetByIdAsync(id);
            if (stream == null)
                return NotFound(new { error = "Event not found" });

            var access = await _billing.LoadAccessAsync(User);
            var allowed = _billing.CanWatch(access, stream);

            var status = stream.IsLive ? "live"
                : (stream.ScheduledStart.HasValue && stream.ScheduledStart > DateTime.UtcNow ? "upcoming" : "past");

            var dto = new StreamDto
            {
                Id = stream.Id.ToString(),
                Slug = stream.Slug,
                Title = stream.Title,
                League = stream.League ?? "Sports",
                SchoolA = stream.HomeTeamName ?? "Home",
                SchoolB = stream.AwayTeamName ?? "Away",
                StartAt = (stream.ScheduledStart ?? stream.CreatedAt).ToUniversalTime().ToString("o"),
                Status = status,
                Access = stream.Access,
                PriceUSD = stream.PriceUSD,
                ThumbnailUrl = stream.ThumbnailUrl,
                DacastIframeSrc = allowed ? stream.DacastIframeSrc : null,
                DacastChannelId = allowed ? stream.DacastStreamId : null,
                CreatedAt = stream.CreatedAt.ToUniversalTime().ToString("o"),
                UpdatedAt = (stream.UpdatedAt ?? stream.CreatedAt).ToUniversalTime().ToString("o")
            };

            if (!allowed)
            {
                return StatusCode(402, new
                {
                    error = "Payment Required",
                    message = BillingService.AccessKind(stream) == "ppv"
                        ? $"This game is pay-per-view · ${(stream.PriceUSD ?? 5.99m):F2}"
                        : "This content requires an active subscription.",
                    stream = dto,
                    upgradeUrl = "/billing"
                });
            }

            if (!stream.IsLive && string.IsNullOrEmpty(dto.DacastIframeSrc))
            {
                var vodKey = $"livestreams/{stream.Slug}.mp4";
                var vodUrl = await _storageService.GetSignedUrlAsync(vodKey);
                if (string.IsNullOrEmpty(vodUrl))
                    vodUrl = await _storageService.GetVideoUrlByFilenameAsync($"{stream.Slug}.mp4");
                if (!string.IsNullOrEmpty(vodUrl))
                    dto.DacastIframeSrc = vodUrl;
            }

            return Ok(new { allowed = true, stream = dto });
        }
    }
}