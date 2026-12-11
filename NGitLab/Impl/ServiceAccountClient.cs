using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NGitLab.Extensions;
using NGitLab.Models;

namespace NGitLab.Impl;

/// <summary>
/// Endpoints shared by project and group service accounts.
/// </summary>
internal abstract class ServiceAccountClient
{
    private readonly API _api;
    private readonly string _serviceAccountsPath;

    protected ServiceAccountClient(API api, string serviceAccountsPath)
    {
        _api = api;
        _serviceAccountsPath = serviceAccountsPath;
    }

    public IEnumerable<ServiceAccount> All => _api.Get().GetAll<ServiceAccount>(_serviceAccountsPath);

    public Task<ServiceAccount> CreateAsync(ServiceAccountCreate serviceAccount, CancellationToken cancellationToken = default)
        => _api.Post().With(serviceAccount).ToAsync<ServiceAccount>(_serviceAccountsPath, cancellationToken);

    public Task<UserToken> CreateTokenAsync(long userId, UserTokenCreate tokenRequest, CancellationToken cancellationToken = default)
        => _api.Post().With(tokenRequest).ToAsync<UserToken>($"{_serviceAccountsPath}/{userId.ToStringInvariant()}/personal_access_tokens", cancellationToken);

    public Task RevokeTokenAsync(long userId, long tokenId, CancellationToken cancellationToken = default)
        => _api.Delete().ExecuteAsync($"{_serviceAccountsPath}/{userId.ToStringInvariant()}/personal_access_tokens/{tokenId.ToStringInvariant()}", cancellationToken);
}
