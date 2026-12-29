using Jellyfin.Plugin.ViewersOverTasks.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ViewersOverTasks.Api;

/// <summary>Endpoints behind the plugin's Dashboard page. Administrators only.</summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("ViewersOverTasks")]
public class ViewersOverTasksController(ViewerGate gate, InterruptedTasks tasks) : ControllerBase
{
    [HttpGet]
    public ActionResult<GateStatus> GetStatus() => gate.GetStatus();

    [HttpPost("RunAnyway")]
    public ActionResult<GateStatus> RunAnyway()
    {
        gate.SetRunAnyway(true);
        return gate.GetStatus();
    }

    [HttpGet("Blocked")]
    public ActionResult<IReadOnlyList<BlockedTask>> GetBlocked() => Ok(tasks.GetBlocked());

    [HttpDelete("Blocked")]
    public ActionResult<IReadOnlyList<BlockedTask>> Allow([FromQuery] string key)
    {
        tasks.Allow(key);
        return Ok(tasks.GetBlocked());
    }

    [HttpDelete("RunAnyway")]
    public ActionResult<GateStatus> Wait()
    {
        gate.SetRunAnyway(false);
        return gate.GetStatus();
    }
}
