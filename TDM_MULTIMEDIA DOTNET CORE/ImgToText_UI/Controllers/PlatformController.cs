using Microsoft.AspNetCore.Mvc;

namespace ImgToText_UI.Controllers;

public sealed class PlatformController : Controller
{
    private readonly IConfiguration _configuration;

    public PlatformController(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    private void SetApiBase()
    {
        ViewData["ApiBaseUrl"] = (_configuration["DetectionApi:BaseUrl"] ?? "http://localhost:5078").TrimEnd('/');
    }

    [HttpGet("/Dashboard")]
    [HttpGet("/Platform/Dashboard")]
    public IActionResult Dashboard() { SetApiBase(); return View(); }

    [HttpGet("/STARVision")]
    [HttpGet("/VisionAI")]
    [HttpGet("/Platform/Vision")]
    public IActionResult Vision() { SetApiBase(); return View(); }

    [HttpGet("/FaceIntelligence")]
    [HttpGet("/Platform/FaceIntelligence")]
    public IActionResult FaceIntelligence() { SetApiBase(); return View(); }

    [HttpGet("/DocumentAI")]
    [HttpGet("/Platform/DocumentAi")]
    public IActionResult DocumentAi() { SetApiBase(); return View(); }

    [HttpGet("/GestureControl")]
    [HttpGet("/Platform/GestureControl")]
    public IActionResult GestureControl() { SetApiBase(); return View(); }

    [HttpGet("/SafetyMonitor")]
    [HttpGet("/SecurityMonitor")]
    [HttpGet("/Platform/SafetyMonitor")]
    public IActionResult SafetyMonitor() { SetApiBase(); return View(); }

    [HttpGet("/InvestigationHub")]
    [HttpGet("/Platform/InvestigationHub")]
    public IActionResult InvestigationHub() { SetApiBase(); return View(); }

    [HttpGet("/EventCenter")]
    [HttpGet("/Platform/EventCenter")]
    public IActionResult EventCenter() { SetApiBase(); return View(); }

    [HttpGet("/AIResearchLab")]
    [HttpGet("/AILab")]
    [HttpGet("/Platform/ResearchLab")]
    public IActionResult ResearchLab() { SetApiBase(); return View(); }

    [HttpGet("/Analytics")]
    [HttpGet("/Platform/Analytics")]
    public IActionResult Analytics() { SetApiBase(); return View(); }

    [HttpGet("/Settings")]
    [HttpGet("/Platform/Settings")]
    public IActionResult Settings() { SetApiBase(); return View(); }
}
