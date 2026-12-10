using System.Text.Json.Serialization;

namespace NGitLab.Models;

/// <summary>
/// A service account owned by a project.
/// </summary>
public class ProjectServiceAccount
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("username")]
    public string Username { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("email")]
    public string Email { get; set; }

    [JsonPropertyName("public_email")]
    public string PublicEmail { get; set; }

    /// <summary>
    /// Email address awaiting confirmation. Returned only when a confirmation is pending.
    /// </summary>
    [JsonPropertyName("unconfirmed_email")]
    public string UnconfirmedEmail { get; set; }
}
