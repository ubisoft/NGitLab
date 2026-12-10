using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NGitLab.Models;

namespace NGitLab;

/// <summary>
/// Manages the service accounts owned by a project.
/// Requires the Maintainer or Owner role on the project, or an administrator.
/// A project service account cannot create other service accounts.
/// <para/>
/// See https://docs.gitlab.com/api/service_accounts/#project-service-accounts
/// </summary>
public interface IProjectServiceAccountClient
{
    /// <summary>
    /// Lists the service accounts of the project.
    /// </summary>
    IEnumerable<ProjectServiceAccount> All { get; }

    /// <summary>
    /// Creates a service account in the project.
    /// GitLab answers 400 Bad Request when the user is not allowed to create one.
    /// </summary>
    Task<ProjectServiceAccount> CreateAsync(ProjectServiceAccountCreate serviceAccount, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a personal access token for a service account of the project.
    /// <see cref="UserTokenCreate.UserId"/> is ignored, <paramref name="userId"/> is used instead.
    /// </summary>
    Task<UserToken> CreateTokenAsync(long userId, UserTokenCreate tokenRequest, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes a personal access token of a service account of the project.
    /// </summary>
    Task RevokeTokenAsync(long userId, long tokenId, CancellationToken cancellationToken = default);
}
