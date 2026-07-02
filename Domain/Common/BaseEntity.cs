namespace Gregbev.Domain.Common;

public abstract class BaseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string CreatedById { get; set; } = string.Empty;
    public string UpdatedById { get; set; } = string.Empty;
    public bool IsDeleted { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public abstract class OrgScopedEntity : BaseEntity
{
    public Guid OrganisationId { get; set; }
}
