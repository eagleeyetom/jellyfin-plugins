using Jellyfin.Plugin.HdrLabels.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.HdrLabels.Controllers;

/// <summary>
/// Serves the quality row of the item details page.
/// </summary>
[ApiController]
[Authorize]
[Route("HdrLabels")]
public class QualityController : ControllerBase
{
    private readonly ILibraryManager _libraryManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly IAuthorizationContext _authorizationContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="QualityController"/> class.
    /// </summary>
    public QualityController(ILibraryManager libraryManager, IMediaSourceManager mediaSourceManager, IAuthorizationContext authorizationContext)
    {
        _libraryManager = libraryManager;
        _mediaSourceManager = mediaSourceManager;
        _authorizationContext = authorizationContext;
    }

    /// <summary>
    /// Returns the video bitrate and its rating for each version (media source) of an item the
    /// user can see.
    /// </summary>
    /// <param name="itemId">The item.</param>
    [HttpGet("Quality/{itemId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<SourceQuality>>> GetQuality([FromRoute] Guid itemId)
    {
        var auth = await _authorizationContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        var item = _libraryManager.GetItemById<BaseItem>(itemId, auth.User);
        if (item is not IHasMediaSources)
        {
            return NotFound();
        }

        return Ok(_mediaSourceManager.GetStaticMediaSources(item, false, auth.User!)
            .Select(Describe)
            .ToList());
    }

    /// <summary>
    /// The quality of one media source, from its first video stream.
    /// </summary>
    internal static SourceQuality Describe(MediaSourceInfo source)
    {
        var video = source.MediaStreams?.FirstOrDefault(s => s.Type == MediaStreamType.Video);
        long? bitrate = video?.BitRate > 0 ? video.BitRate : null;
        var rating = QualityRater.Rate(bitrate, video?.Width, video?.Height, video?.Codec, video?.RealFrameRate ?? video?.AverageFrameRate, Plugin.Instance?.Configuration);
        return new SourceQuality(source.Id, bitrate, rating?.ToString());
    }

    /// <summary>
    /// The quality of one media source.
    /// </summary>
    /// <param name="MediaSourceId">The media source, as in the item's <c>MediaSources</c>.</param>
    /// <param name="VideoBitrate">The video stream's bitrate in bits per second, if known.</param>
    /// <param name="Rating">Great, Good, Average or Poor; null when it cannot be rated.</param>
    public sealed record SourceQuality(string? MediaSourceId, long? VideoBitrate, string? Rating);
}
