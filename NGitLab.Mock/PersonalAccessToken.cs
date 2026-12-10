using System;
using NGitLab.Models;

namespace NGitLab.Mock;

/// <summary>
/// A personal access token of a <see cref="Mock.User"/>.
/// Use <see cref="GitLabServer.CreateClientFromToken(string)"/> to get a client authenticated with it.
/// </summary>
public sealed class PersonalAccessToken : GitLabObject
{
    public long Id { get; set; }

    public string Name { get; set; }

    public string Token { get; set; }

    public string[] Scopes { get; set; } = [];

    public DateTime CreatedAt { get; set; }

    public DateTime? ExpiresAt { get; set; }

    public bool Revoked { get; set; }

    public bool Active => !Revoked;

    public User User => (User)Parent;

    public UserToken ToUserToken(bool includeToken)
    {
        return new UserToken
        {
            Id = Id,
            Name = Name,
            Token = includeToken ? Token : null,
            Scopes = Scopes,
            CreatedAt = CreatedAt,
            ExpiresAt = ExpiresAt,
            Revoked = Revoked,
            Active = Active,
            Impersonation = false,
        };
    }
}
