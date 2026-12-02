using System.Collections.Generic;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.PositionedSubtitles.Api;

/// <summary>Reads and writes the per-user styles file for the settings page.</summary>
[ApiController]
[Route("PositionedSubtitles/UserStyles")]
[Authorize(Policy = "RequiresElevation")]
public class UserStylesController : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<UserStyle>> Get()
    {
        var plugin = Plugin.Instance;
        return plugin is null ? Problem("Plugin not loaded") : Ok(plugin.UserStyles.GetAll());
    }

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public IActionResult Save([FromBody] List<UserStyle> styles)
    {
        var plugin = Plugin.Instance;
        if (plugin is null)
        {
            return Problem("Plugin not loaded");
        }

        plugin.UserStyles.Save(styles ?? new List<UserStyle>());
        return NoContent();
    }
}
