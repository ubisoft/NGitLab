using System;
using System.Linq;

namespace NGitLab.Mock;

public sealed class PersonalAccessTokenCollection : Collection<PersonalAccessToken>
{
    public PersonalAccessTokenCollection(User user)
        : base(user)
    {
    }

    public PersonalAccessToken GetById(long id) => this.FirstOrDefault(token => token.Id == id);

    /// <summary>
    /// Creates a token for the user. Its value is generated.
    /// </summary>
    public PersonalAccessToken Add(string name, string[] scopes = null, DateTime? expiresAt = null)
    {
        var token = new PersonalAccessToken
        {
            Name = name,
            Scopes = scopes ?? [],
            ExpiresAt = expiresAt,
        };

        Add(token);
        return token;
    }

    public override void Add(PersonalAccessToken item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (item.Id == default)
        {
            item.Id = Server.GetNewPersonalAccessTokenId();
        }

        if (string.IsNullOrEmpty(item.Token))
        {
            item.Token = "glpat-" + Guid.NewGuid().ToString("N");
        }

        if (item.CreatedAt == default)
        {
            item.CreatedAt = DateTime.UtcNow;
        }

        base.Add(item);
    }
}
