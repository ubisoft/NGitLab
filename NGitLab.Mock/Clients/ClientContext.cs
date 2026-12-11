using System;
using System.Net;
using NeoSmart.AsyncLock;

namespace NGitLab.Mock.Clients;

internal sealed class ClientContext(GitLabServer server, User user, PersonalAccessToken token = null)
{
    private readonly AsyncLock _operationLock = new();

    public GitLabServer Server { get; } = server;

    public User User { get; } = user;

    /// <summary>
    /// The token used to authenticate, null when the client was created for a user.
    /// </summary>
    public PersonalAccessToken Token { get; } = token;

    public bool IsAuthenticated => User is not null;

    public IDisposable BeginOperationScope()
    {
        Server.RaiseOnClientOperation();
        if (Token is { Revoked: true })
            throw InvalidToken();

        return _operationLock.Lock();
    }

    internal static GitLabException InvalidToken() => new("401 Unauthorized")
    {
        StatusCode = HttpStatusCode.Unauthorized,
        ErrorMessage = "401 Unauthorized",
    };
}
