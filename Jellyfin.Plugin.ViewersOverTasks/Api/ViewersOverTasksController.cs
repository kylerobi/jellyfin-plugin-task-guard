using Jellyfin.Plugin.ViewersOverTasks.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ViewersOverTasks.Api;

/// <summary>Endpoints behind the plugin's Dashboard page. Administrators only.</summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("ViewersOverTasks")]
public class ViewersOverTasksController(ViewerGate gate) : ControllerBase
{
    [HttpGet]
    public ActionResult<GateStatus> GetStatus() => gate.GetStatus();

    [HttpPost("RunAnyway")]
    public ActionResult<GateStatus> RunAnyway()
    {
        gate.SetRunAnyway(true);
        return gate.GetStatus();
    }

    [HttpDelete("RunAnyway")]
    public ActionResult<GateStatus> Wait()
    {
        gate.SetRunAnyway(false);
        return gate.GetStatus();
    }
}
