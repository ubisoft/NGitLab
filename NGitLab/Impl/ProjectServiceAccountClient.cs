using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NGitLab.Extensions;
using NGitLab.Models;

namespace NGitLab.Impl;

internal sealed class ProjectServiceAccountClient : IProjectServiceAccountClient
{
    private readonly API _api;
    private readonly string _serviceAccountsPath;

    public ProjectServiceAccountClient(API api, ProjectId projectId)
    {
        _api = api;
        _serviceAccountsPath = $"{Project.Url}/{projectId.ValueAsUriParameter()}/service_accounts";
    }

    public IEnumerable<ProjectServiceAccount> All => _api.Get().GetAll<ProjectServiceAccount>(_serviceAccountsPath);

    public Task<ProjectServiceAccount> CreateAsync(ProjectServiceAccountCreate serviceAccount, CancellationToken cancellationToken = default)
        => _api.Post().With(serviceAccount).ToAsync<ProjectServiceAccount>(_serviceAccountsPath, cancellationToken);

    public Task<UserToken> CreateTokenAsync(long userId, UserTokenCreate tokenRequest, CancellationToken cancellationToken = default)
        => _api.Post().With(tokenRequest).ToAsync<UserToken>($"{_serviceAccountsPath}/{userId.ToStringInvariant()}/personal_access_tokens", cancellationToken);

    public Task RevokeTokenAsync(long userId, long tokenId, CancellationToken cancellationToken = default)
        => _api.Delete().ExecuteAsync($"{_serviceAccountsPath}/{userId.ToStringInvariant()}/personal_access_tokens/{tokenId.ToStringInvariant()}", cancellationToken);
}
