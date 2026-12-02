using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Jellyfin.Plugin.PositionedSubtitles.Configuration;

/// <summary>
/// Per-user subtitle styles, kept in their own JSON file next to the plugin's XML configuration
/// (plugins/configurations/Jellyfin.Plugin.PositionedSubtitles.UserStyles.json).
/// </summary>
public sealed class UserStyleStore
{
    public const string FileName = "Jellyfin.Plugin.PositionedSubtitles.UserStyles.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private readonly object _lock = new();
    private IReadOnlyList<UserStyle>? _styles;

    public UserStyleStore(string path)
    {
        FilePath = path;
    }

    public string FilePath { get; }

    public bool Exists => File.Exists(FilePath);

    public IReadOnlyList<UserStyle> GetAll()
    {
        var styles = _styles;
        if (styles is not null)
        {
            return styles;
        }

        lock (_lock)
        {
            return _styles ??= Load();
        }
    }

    /// <summary>Enabled style of the user, or null when the user gets Jellyfin's normal subtitles.</summary>
    public UserStyle? Find(Guid userId)
    {
        return userId == Guid.Empty ? null : GetAll().FirstOrDefault(u => u.Enabled && u.Matches(userId));
    }

    /// <summary>Replaces all styles. Entries without a valid user id are dropped; the last entry of a user wins.</summary>
    public void Save(IEnumerable<UserStyle> styles)
    {
        var list = new List<UserStyle>();
        foreach (var style in styles)
        {
            if (style is null || !Guid.TryParse(style.UserId, out var id) || id == Guid.Empty)
            {
                continue;
            }

            style.UserId = id.ToString("N");
            list.RemoveAll(s => s.UserId == style.UserId);
            list.Add(style);
        }

        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(list, Json));
            File.Move(temp, FilePath, overwrite: true);
            _styles = list;
        }
    }

    private List<UserStyle> Load()
    {
        if (!File.Exists(FilePath))
        {
            return new List<UserStyle>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<UserStyle>>(File.ReadAllText(FilePath), Json)?.Where(s => s is not null).ToList()
                   ?? new List<UserStyle>();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // Keep a copy so a later save cannot silently overwrite the only one.
            try
            {
                File.Copy(FilePath, FilePath + ".broken", overwrite: true);
            }
            catch (IOException)
            {
            }

            return new List<UserStyle>();
        }
    }
}
