using Jellyfin.Plugin.HdrLabels.Configuration;
using Jellyfin.Plugin.HdrLabels.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.HdrLabels.Controllers;

/// <summary>
/// Serves what the settings page needs besides the configuration itself.
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("HdrLabels/Settings")]
public class SettingsController : ControllerBase
{
    /// <summary>
    /// Returns the settings page texts in <paramref name="language"/> (English for anything not
    /// translated) and the suggested thresholds for each resolution class.
    /// </summary>
    /// <param name="language">A language code such as "pl" or "pt-BR".</param>
    [HttpGet("Ui")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<SettingsUi> GetUi([FromQuery] string? language)
    {
        var suggested = QualityThresholds.ResolutionClasses.ToDictionary(c => c, QualityThresholds.Suggested);
        return Ok(new SettingsUi(Translations.For(language), QualityThresholds.ResolutionClasses, suggested));
    }

    /// <summary>
    /// What the settings page needs.
    /// </summary>
    /// <param name="Strings">The page texts.</param>
    /// <param name="ResolutionClasses">The resolution classes, best first.</param>
    /// <param name="Suggested">The suggested thresholds per resolution class.</param>
    public sealed record SettingsUi(
        IReadOnlyDictionary<string, string> Strings,
        IReadOnlyList<string> ResolutionClasses,
        IReadOnlyDictionary<string, QualityThresholds> Suggested);
}
