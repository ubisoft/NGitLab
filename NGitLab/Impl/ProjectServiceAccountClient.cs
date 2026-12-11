using NGitLab.Models;

namespace NGitLab.Impl;

internal sealed class ProjectServiceAccountClient : ServiceAccountClient, IProjectServiceAccountClient
{
    public ProjectServiceAccountClient(API api, ProjectId projectId)
        : base(api, $"{Project.Url}/{projectId.ValueAsUriParameter()}/service_accounts")
    {
    }
}
