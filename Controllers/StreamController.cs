using Microsoft.AspNetCore.Mvc;
using VSSAuthPrototype.Middleware;
using VSSAuthPrototype.Models;
using VSSAuthPrototype.Models.DTOs;
using VSSAuthPrototype.Repositories;
using VSSAuthPrototype.Services;

namespace VSSAuthPrototype.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class StreamController : ControllerBase
    {
        private readonly IStreamRepository _streamRepo;
        private readonly IStorageService _storageService;
        private readonly IBillingService _billing;

        public StreamController(
            IStreamRepository streamRepo,
            IStorageService storageService,
            IBillingService billing)
        {
            _streamRepo = streamRepo;
            _storageService = storageService;
            _billing = billing;
        }

        [HttpGet("my-streams")]
        [RequireAuth]
        public async Task<IActionResult> GetMyStreams()
        {
            var access = await _billing.LoadAccessAsync(User);
            var streams = await _streamRepo.GetAllAsync();
            var streamList = streams.Select(s => MapToStreamDto(s, _billing.CanWatch(access, s))).ToList();

            return Ok(new StreamListResponse
            {
                Streams = streamList,
                UserSubscription = access.HasActiveSubscription ? "premium" : "basic"
            });
        }

        [HttpGet("{slug}")]
        [RequireAuth]
        public async Task<IActionResult> GetStreamBySlug(string slug)
        {
            var stream = await _streamRepo.GetBySlugAsync(slug);

            if (stream == null)
                return NotFound(new { error = "Stream not found" });

            var access = await _billing.LoadAccessAsync(User);
            bool hasAccess = _billing.CanWatch(access, stream);
            var dto = MapToStreamDto(stream, hasAccess);

            if (!hasAccess)
            {
                dto.DacastIframeSrc = null;
                dto.DacastChannelId = null;
                var kind = BillingService.AccessKind(stream);
                var price = stream.PriceUSD ?? 5.99m;

                return StatusCode(402, new
                {
                    error = "Payment Required",
                    message = kind == "ppv"
                        ? $"This game is pay-per-view · ${price:F2}"
                        : "This content requires a subscription",
                    stream = dto,
                    upgradeUrl = kind == "ppv" ? $"/live/{stream.Slug}" : "/billing"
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

            return Ok(dto);
        }

        [HttpGet("{slug}/access-check")]
        [RequireAuth]
        public async Task<IActionResult> CheckStreamAccess(string slug)
        {
            var stream = await _streamRepo.GetBySlugAsync(slug);

            if (stream == null)
                return NotFound(new { error = "Stream not found" });

            var access = await _billing.LoadAccessAsync(User);
            bool hasAccess = _billing.CanWatch(access, stream);

            return Ok(new
            {
                hasAccess,
                streamTitle = stream.Title,
                requiredSubscription = stream.RequiredSubscription,
                access = BillingService.AccessKind(stream),
                userSubscription = access.HasActiveSubscription ? "premium" : "basic",
                isAdmin = access.IsAdmin
            });
        }

        private StreamDto MapToStreamDto(VssStream s, bool hasAccess)
        {
            var status = ComputeStatus(s);

            return new StreamDto
            {
                Id = s.Id.ToString(),
                Slug = s.Slug,
                Title = s.Title,
                League = s.League ?? "Sports",
                SchoolA = s.HomeTeamName ?? "Home",
                SchoolB = s.AwayTeamName ?? "Away",
                StartAt = (s.ScheduledStart ?? s.CreatedAt).ToUniversalTime().ToString("o"),
                Status = status,
                Access = s.Access,
                PriceUSD = s.PriceUSD,
                ThumbnailUrl = s.ThumbnailUrl,
                DacastIframeSrc = hasAccess ? s.DacastIframeSrc : null,
                DacastChannelId = hasAccess ? s.DacastStreamId : null,
                CreatedAt = s.CreatedAt.ToUniversalTime().ToString("o"),
                UpdatedAt = (s.UpdatedAt ?? s.CreatedAt).ToUniversalTime().ToString("o")
            };
        }

        private string ComputeStatus(VssStream s)
        {
            if (s.IsLive) return "live";
            var now = DateTime.UtcNow;
            var start = s.ScheduledStart ?? s.CreatedAt;
            if (now < start) return "upcoming";
            if ((now - start).TotalHours > 4) return "past";
            return "live";
        }
    }
}