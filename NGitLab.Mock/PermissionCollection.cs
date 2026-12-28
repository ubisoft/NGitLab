using System.Linq;
using NGitLab.Models;

namespace NGitLab.Mock;

public sealed class PermissionCollection : Collection<Permission>
{
    public PermissionCollection(GitLabObject container)
        : base(container)
    {
    }

    /// <summary>
    /// Like GitLab, only returns the groups that are visible to the current user.
    /// </summary>
    internal SharedWithGroup[] ToClientSharedWithGroups(User currentUser)
    {
        return this
            .Where(permission => permission.Group?.CanUserViewGroup(currentUser) == true)
            .Select(permission => new SharedWithGroup
            {
                GroupId = permission.Group.Id,
                GroupName = permission.Group.Name,
                GroupFullPath = permission.Group.PathWithNameSpace,
                GroupAccessLevel = permission.AccessLevel,
            })
            .ToArray();
    }
}
