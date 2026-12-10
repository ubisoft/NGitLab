using System.Text.Json.Serialization;

namespace NGitLab.Models;

public class ProjectServiceAccountCreate
{
    /// <summary>
    /// Name of the account. GitLab uses "Service account user" when not specified.
    /// </summary>
    [JsonPropertyName("name")]
    public string Name { get; set; }

    /// <summary>
    /// Username of the account. GitLab generates one prefixed with "service_account_project_" when not specified.
    /// </summary>
    [JsonPropertyName("username")]
    public string Username { get; set; }

    /// <summary>
    /// Email of the account. GitLab generates a no-reply one prefixed with "service_account_project_" when not specified.
    /// A custom email may require a confirmation.
    /// </summary>
    [JsonPropertyName("email")]
    public string Email { get; set; }
}
