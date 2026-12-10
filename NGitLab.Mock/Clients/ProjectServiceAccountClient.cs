using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NGitLab.Models;

namespace NGitLab.Mock.Clients;

internal sealed class ProjectServiceAccountClient(ClientContext context, ProjectId projectId) : ClientBase(context), IProjectServiceAccountClient
{
    private const string DefaultName = "Service account user";
    private const string DefaultEmailHost = "gitlab.example.com";

    public IEnumerable<ProjectServiceAccount> All
    {
        get
        {
            EnsureUserIsAuthenticated();

            using (Context.BeginOperationScope())
            {
                var project = GetProject(projectId, ProjectPermission.Edit);
                return Server.Users
                    .Where(user => user.ServiceAccountProjectId == project.Id)
                    .Select(ToServiceAccount)
                    .ToList();
            }
        }
    }

    public async Task<ProjectServiceAccount> CreateAsync(ProjectServiceAccountCreate serviceAccount, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        if (serviceAccount is null)
            throw new ArgumentNullException(nameof(serviceAccount));

        EnsureUserIsAuthenticated();

        using (Context.BeginOperationScope())
        {
            // GitLab answers 400, not 403, when the caller is below Maintainer or is itself a project service account.
            var project = GetProject(projectId, ProjectPermission.View);
            if (Context.User.ServiceAccountProjectId.HasValue || !project.CanUserEditProject(Context.User))
                throw GitLabException.BadRequest("User does not have permission to create a service account in this project");

            var defaultIdentifier = "service_account_project_" + project.Id.ToString(CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N");
            var user = new User(string.IsNullOrEmpty(serviceAccount.Username) ? defaultIdentifier : serviceAccount.Username)
            {
                Name = string.IsNullOrEmpty(serviceAccount.Name) ? DefaultName : serviceAccount.Name,
                Email = string.IsNullOrEmpty(serviceAccount.Email) ? $"{defaultIdentifier}@noreply.{GetEmailHost()}" : serviceAccount.Email,
                State = UserState.active,
                IsExternal = true,
                ServiceAccountProjectId = project.Id,
            };

            Server.Users.Add(user);
            return ToServiceAccount(user);
        }
    }

    public async Task<UserToken> CreateTokenAsync(long userId, UserTokenCreate tokenRequest, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        if (tokenRequest is null)
            throw new ArgumentNullException(nameof(tokenRequest));

        if (string.IsNullOrEmpty(tokenRequest.Name))
            throw GitLabException.BadRequest("name is missing");

        if (tokenRequest.Scopes is null || tokenRequest.Scopes.Length == 0)
            throw GitLabException.BadRequest("scopes is missing");

        EnsureUserIsAuthenticated();

        using (Context.BeginOperationScope())
        {
            var user = GetServiceAccount(userId);
            var token = user.PersonalAccessTokens.Add(tokenRequest.Name, tokenRequest.Scopes, tokenRequest.ExpiresAt);
            return token.ToUserToken(includeToken: true);
        }
    }

    public async Task RevokeTokenAsync(long userId, long tokenId, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        EnsureUserIsAuthenticated();

        using (Context.BeginOperationScope())
        {
            var user = GetServiceAccount(userId);
            var token = user.PersonalAccessTokens.GetById(tokenId)
                ?? throw GitLabException.NotFound($"Token '{tokenId}' not found for service account '{userId}'");

            token.Revoked = true;
        }
    }

    // The server URL can be a local path (GitLabConfig default), which has no host.
    private string GetEmailHost() => string.IsNullOrEmpty(Server.Url?.Host) ? DefaultEmailHost : Server.Url.Host;

    private User GetServiceAccount(long userId)
    {
        var project = GetProject(projectId, ProjectPermission.Edit);
        var user = Server.Users.GetById(userId);
        if (user is null || user.ServiceAccountProjectId != project.Id)
            throw GitLabException.NotFound($"Service account '{userId}' not found in project '{project.Id}'");

        return user;
    }

    private static ProjectServiceAccount ToServiceAccount(User user) => new()
    {
        Id = user.Id,
        Username = user.UserName,
        Name = user.Name,
        Email = user.Email,
        PublicEmail = string.Empty,
    };
}
