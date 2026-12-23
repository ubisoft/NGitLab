using System;
using System.Text.Json.Serialization;

namespace NGitLab.Models;

/// <summary>
/// A group with which a project or another group has been shared.
/// </summary>
public class SharedWithGroup
{
    [JsonPropertyName("group_id")]
    public long GroupId { get; set; }

    [JsonPropertyName("group_name")]
    public string GroupName { get; set; }

    [JsonPropertyName("group_full_path")]
    public string GroupFullPath { get; set; }

    /// <summary>
    /// The maximum access level granted to the members of the group.
    /// </summary>
    [JsonPropertyName("group_access_level")]
    public AccessLevel GroupAccessLevel { get; set; }

    /// <summary>
    /// The date at which the share expires, or <see langword="null"/> if it does not expire.
    /// </summary>
    [JsonPropertyName("expires_at")]
    public DateTime? ExpiresAt { get; set; }
}
