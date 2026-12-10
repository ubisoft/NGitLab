using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NGitLab.Models;
using NGitLab.Tests.Docker;
using NuGet.Versioning;
using NUnit.Framework;

namespace NGitLab.Tests;

public class ProjectServiceAccountClientTests
{
    // Project service accounts are not available on older GitLab versions. 18.11 is the oldest version they were checked on.
    private static readonly VersionRange SupportedVersionRange = VersionRange.Parse("[18.11,)");

    [Test]
    [NGitLabRetry]
    public async Task CreateListAndManageTokens()
    {
        using var context = await GitLabTestContext.CreateAsync();
        context.IgnoreTestIfGitLabVersionOutOfRange(SupportedVersionRange);

        // The project owner can create project service accounts.
        var project = context.CreateProject();
        var serviceAccounts = context.Client.GetProjectServiceAccountClient(project.Id);
        var username = "svc_ngitlab_" + context.GetUniqueRandomString();

        var account = await serviceAccounts.CreateAsync(new ProjectServiceAccountCreate
        {
            Name = "NGitLab test account",
            Username = username,
        });

        Assert.That(account.Id, Is.Not.Zero);
        Assert.That(account.Username, Is.EqualTo(username));
        Assert.That(account.Name, Is.EqualTo("NGitLab test account"));
        Assert.That(account.Email, Does.StartWith(FormattableString.Invariant($"service_account_project_{project.Id}_")));
        Assert.That(serviceAccounts.All.Select(a => a.Id), Does.Contain(account.Id));

        var token = await serviceAccounts.CreateTokenAsync(account.Id, new UserTokenCreate
        {
            Name = "ngitlab-test",
            Scopes = ["api"],
            ExpiresAt = DateTime.UtcNow.Date.AddDays(1),
        });

        Assert.That(token.Token, Is.Not.Empty);
        Assert.That(token.Active, Is.True);

        var accountClient = new GitLabClient(context.DockerContainer.GitLabUrl.ToString(), token.Token);
        Assert.That((await accountClient.Users.GetCurrentUserAsync()).Username, Is.EqualTo(username));

        await serviceAccounts.RevokeTokenAsync(account.Id, token.Id);

        var exception = await Assert.ThrowsAsync<GitLabException>(() => accountClient.Users.GetCurrentUserAsync());
        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    [NGitLabRetry]
    public async Task RevokeCurrentToken()
    {
        using var context = await GitLabTestContext.CreateAsync();
        context.IgnoreTestIfGitLabVersionOutOfRange(SupportedVersionRange);

        var project = context.CreateProject();
        var serviceAccounts = context.Client.GetProjectServiceAccountClient(project.Id);
        var account = await serviceAccounts.CreateAsync(new ProjectServiceAccountCreate { Username = "svc_ngitlab_" + context.GetUniqueRandomString() });
        var token = await serviceAccounts.CreateTokenAsync(account.Id, new UserTokenCreate
        {
            Name = "ngitlab-test",
            Scopes = ["api"],
            ExpiresAt = DateTime.UtcNow.Date.AddDays(1),
        });
        var accountClient = new GitLabClient(context.DockerContainer.GitLabUrl.ToString(), token.Token);

        await accountClient.Users.RevokeCurrentTokenAsync();

        var exception = await Assert.ThrowsAsync<GitLabException>(() => accountClient.Users.GetCurrentUserAsync());
        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
