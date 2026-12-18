using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NGitLab.Mock.Config;
using NGitLab.Models;
using NUnit.Framework;

namespace NGitLab.Mock.Tests;

public class ProjectServiceAccountsMockTests
{
    [TestCase(AccessLevel.Maintainer)]
    [TestCase(AccessLevel.Owner)]
    public async Task CreateAsync_AsMaintainerOrOwner_CreatesExternalAccountWithNoReplyEmail(AccessLevel accessLevel)
    {
        using var server = CreateServer(accessLevel);
        var project = server.AllProjects.Single();
        var client = server.CreateClient("member");

        var account = await client.GetProjectServiceAccountClient(project.Id).CreateAsync(new ServiceAccountCreate
        {
            Name = "Bot account",
            Username = "svc_bot",
        });

        Assert.That(account.Username, Is.EqualTo("svc_bot"));
        Assert.That(account.Name, Is.EqualTo("Bot account"));
        Assert.That(account.Email, Does.Match($"^service_account_project_{project.Id}_[0-9a-f]{{32}}@noreply\\.gitlab\\.example\\.com$"));

        var user = server.Users.GetById(account.Id);
        Assert.That(user.IsExternal, Is.True);
        Assert.That(user.ServiceAccountProjectId, Is.EqualTo(project.Id));
        Assert.That(client.Users[account.Id].External, Is.True);
    }

    [Test]
    public async Task CreateAsync_WithoutUsername_GeneratesUsernameAndDefaultName()
    {
        using var server = CreateServer(AccessLevel.Owner);
        var project = server.AllProjects.Single();
        var client = server.CreateClient("member");

        var account = await client.GetProjectServiceAccountClient(project.Id).CreateAsync(new ServiceAccountCreate());

        Assert.That(account.Username, Does.Match($"^service_account_project_{project.Id}_[0-9a-f]{{32}}$"));
        Assert.That(account.Email, Is.EqualTo($"{account.Username}@noreply.gitlab.example.com"));
        Assert.That(account.Name, Is.EqualTo("Service account user"));
    }

    [Test]
    public async Task CreateAsync_AsAdmin_CreatesAccount()
    {
        using var server = CreateServer(AccessLevel.Developer);
        var project = server.AllProjects.Single();
        var client = server.CreateClient("admin");

        var account = await client.GetProjectServiceAccountClient(project.Id).CreateAsync(new ServiceAccountCreate { Username = "svc_bot" });

        Assert.That(account.Id, Is.Not.Zero);
    }

    [TestCase(AccessLevel.Developer)]
    [TestCase(AccessLevel.Reporter)]
    public async Task CreateAsync_BelowMaintainer_IsRefusedWithBadRequest(AccessLevel accessLevel)
    {
        using var server = CreateServer(accessLevel);
        var project = server.AllProjects.Single();
        var client = server.CreateClient("member");

        var exception = await Assert.ThrowsAsync<GitLabException>(() => client.GetProjectServiceAccountClient(project.Id).CreateAsync(new ServiceAccountCreate { Username = "svc_bot" }));

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(exception.Message, Is.EqualTo("User does not have permission to create a service account in this project"));
        Assert.That(server.Users.Any(user => string.Equals(user.UserName, "svc_bot", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public async Task CreateAsync_AsServiceAccountMaintainer_IsRefusedWithBadRequest()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);
        var accountUser = server.Users.GetById(account.Id);
        project.Permissions.Add(new Permission(accountUser, AccessLevel.Maintainer));
        var token = accountUser.PersonalAccessTokens.Add("token", ["api"]);
        var accountClient = server.CreateClientFromToken(token.Token);

        var exception = await Assert.ThrowsAsync<GitLabException>(() => accountClient.GetProjectServiceAccountClient(project.Id).CreateAsync(new ServiceAccountCreate { Username = "svc_other" }));

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(exception.Message, Is.EqualTo("User does not have permission to create a service account in this project"));
        Assert.That(server.Users.Any(user => string.Equals(user.UserName, "svc_other", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public async Task CreateAsync_UsernameTaken_Conflicts()
    {
        using var server = CreateServer(AccessLevel.Owner);
        var project = server.AllProjects.Single();
        var serviceAccounts = server.CreateClient("member").GetProjectServiceAccountClient(project.Id);
        await serviceAccounts.CreateAsync(new ServiceAccountCreate { Username = "svc_bot" });

        var exception = await Assert.ThrowsAsync<GitLabException>(() => serviceAccounts.CreateAsync(new ServiceAccountCreate { Username = "svc_bot" }));

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task All_AsMaintainer_ReturnsOnlyAccountsOfTheProject()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);

        var all = server.CreateClient("member").GetProjectServiceAccountClient(project.Id).All.ToList();

        Assert.That(all.Select(a => a.Id), Is.EqualTo(new[] { account.Id }));
    }

    [Test]
    public async Task CreateTokenAsync_AsMaintainer_TokenAuthenticatesAsTheAccount()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);
        var serviceAccounts = server.CreateClient("member").GetProjectServiceAccountClient(project.Id);
        var expiresAt = DateTime.UtcNow.Date.AddDays(1);

        var token = await serviceAccounts.CreateTokenAsync(account.Id, new UserTokenCreate
        {
            Name = "token",
            Scopes = ["api", "write_repository"],
            ExpiresAt = expiresAt,
        });

        Assert.That(token.Token, Is.Not.Empty);
        Assert.That(token.Active, Is.True);
        Assert.That(token.Revoked, Is.False);
        Assert.That(token.Scopes, Is.EqualTo(new[] { "api", "write_repository" }));
        Assert.That(token.ExpiresAt, Is.EqualTo(expiresAt));

        var accountClient = server.CreateClientFromToken(token.Token);
        Assert.That(accountClient.Users.Current.Username, Is.EqualTo("svc_bot"));
    }

    [Test]
    public async Task CreateTokenAsync_AsDeveloper_IsForbidden()
    {
        using var server = CreateServer(AccessLevel.Developer);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);
        var serviceAccounts = server.CreateClient("member").GetProjectServiceAccountClient(project.Id);

        var exception = await Assert.ThrowsAsync<GitLabException>(() => serviceAccounts.CreateTokenAsync(account.Id, new UserTokenCreate { Name = "token", Scopes = ["api"] }));

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task CreateTokenAsync_ForUserNotServiceAccountOfTheProject_NotFound()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var project = server.AllProjects.Single();
        var serviceAccounts = server.CreateClient("member").GetProjectServiceAccountClient(project.Id);
        var member = server.Users.Single(user => string.Equals(user.UserName, "member", StringComparison.Ordinal));

        var exception = await Assert.ThrowsAsync<GitLabException>(() => serviceAccounts.CreateTokenAsync(member.Id, new UserTokenCreate { Name = "token", Scopes = ["api"] }));

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task RevokeTokenAsync_AsMaintainer_RevokedTokenIsRefused()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);
        var serviceAccounts = server.CreateClient("member").GetProjectServiceAccountClient(project.Id);
        var token = await serviceAccounts.CreateTokenAsync(account.Id, new UserTokenCreate { Name = "token", Scopes = ["api"] });
        var accountClient = server.CreateClientFromToken(token.Token);

        await serviceAccounts.RevokeTokenAsync(account.Id, token.Id);

        Assert.That(server.Users.GetById(account.Id).PersonalAccessTokens.GetById(token.Id).Revoked, Is.True);
        var existingClientException = Assert.Throws<GitLabException>(() => _ = accountClient.Users.Current);
        Assert.That(existingClientException.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var newClientException = Assert.Throws<GitLabException>(() => server.CreateClientFromToken(token.Token));
        Assert.That(newClientException.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task RevokeTokenAsync_UnknownToken_NotFound()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);
        var serviceAccounts = server.CreateClient("member").GetProjectServiceAccountClient(project.Id);

        var exception = await Assert.ThrowsAsync<GitLabException>(() => serviceAccounts.RevokeTokenAsync(account.Id, tokenId: 42));

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public void CreateClientFromToken_UnknownToken_Unauthorized()
    {
        using var server = CreateServer(AccessLevel.Maintainer);

        var exception = Assert.Throws<GitLabException>(() => server.CreateClientFromToken("unknown"));

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task RevokeCurrentTokenAsync_RevokesTheTokenOfTheClient()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var member = server.Users.Single(user => string.Equals(user.UserName, "member", StringComparison.Ordinal));
        var token = member.PersonalAccessTokens.Add("token", ["api"]);
        var client = server.CreateClientFromToken(token.Token);
        Assert.That(client.Users.Current.Username, Is.EqualTo("member"));

        await client.Users.RevokeCurrentTokenAsync();

        Assert.That(token.Revoked, Is.True);
        var exception = Assert.Throws<GitLabException>(() => _ = client.Users.Current);
        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task RevokeCurrentTokenAsync_ClientWithoutToken_NotSupported()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var client = server.CreateClient("member");

        await Assert.ThrowsAsync<NotSupportedException>(() => client.Users.RevokeCurrentTokenAsync());
    }

    [Test]
    public async Task UpdateUser_External_AsAdmin_UpdatesTheFlag()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);

        var updated = server.CreateClient("admin").Users.Update(account.Id, new UserUpsert { External = false });

        Assert.That(updated.External, Is.False);
        Assert.That(server.Users.GetById(account.Id).IsExternal, Is.False);
    }

    [Test]
    public async Task UpdateUser_External_AsNonAdmin_IsForbidden()
    {
        using var server = CreateServer(AccessLevel.Owner);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);

        var exception = Assert.Throws<GitLabException>(() => server.CreateClient("member").Users.Update(account.Id, new UserUpsert { External = false }));

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(server.Users.GetById(account.Id).IsExternal, Is.True);
    }

    [Test]
    public async Task UploadAvatarAsync_AsAdmin_SetsTheAvatarUrl()
    {
        using var server = CreateServer(AccessLevel.Maintainer);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);
        using var image = new MemoryStream([1, 2, 3]);

        var updated = await server.CreateClient("admin").Users.UploadAvatarAsync(account.Id, image, "bot.png");

        Assert.That(updated.AvatarURL, Is.EqualTo($"/uploads/-/system/user/avatar/{account.Id}/bot.png"));
        Assert.That(server.Users.GetById(account.Id).AvatarUrl, Is.EqualTo(updated.AvatarURL));
    }

    [Test]
    public async Task UploadAvatarAsync_AsNonAdmin_IsForbidden()
    {
        using var server = CreateServer(AccessLevel.Owner);
        var project = server.AllProjects.Single();
        var account = await CreateAccountAsAdminAsync(server, project);
        using var image = new MemoryStream([1, 2, 3]);

        var exception = await Assert.ThrowsAsync<GitLabException>(() => server.CreateClient("member").Users.UploadAvatarAsync(account.Id, image, "bot.png"));

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(server.Users.GetById(account.Id).AvatarUrl, Is.Null);
    }

    private static GitLabServer CreateServer(AccessLevel memberAccessLevel)
    {
        return new GitLabConfig()
            .WithUser("owner", isDefault: true)
            .WithUser("member")
            .WithUser("admin", isAdmin: true)
            .WithProject("project", @namespace: "owner", visibility: VisibilityLevel.Private, configure: project => project.WithUserPermission("member", memberAccessLevel))
            .BuildServer();
    }

    private static Task<ServiceAccount> CreateAccountAsAdminAsync(GitLabServer server, Project project)
    {
        return server.CreateClient("admin").GetProjectServiceAccountClient(project.Id).CreateAsync(new ServiceAccountCreate { Username = "svc_bot" });
    }
}
