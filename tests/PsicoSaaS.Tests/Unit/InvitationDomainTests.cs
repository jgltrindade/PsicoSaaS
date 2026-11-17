using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Tests.Unit;

public sealed class InvitationDomainTests
{
    private static readonly DateTime Now = new(2030, 1, 7, 12, 0, 0, DateTimeKind.Utc);

    private static OrganizationInvitation Create() => new(
        Guid.NewGuid(), " pessoa@demo.psicosaas.test ", " Pessoa ", [OrganizationRole.Psychologist, OrganizationRole.Psychologist, OrganizationRole.Financial],
        new string('A', 64), Guid.NewGuid(), Now, Now.AddDays(7));

    [Fact]
    public void New_invitation_is_pending_with_normalized_data()
    {
        var invitation = Create();

        Assert.Equal(InvitationStatus.Pending, invitation.StatusAt(Now));
        Assert.Equal("pessoa@demo.psicosaas.test", invitation.Email);
        Assert.Equal([OrganizationRole.Psychologist, OrganizationRole.Financial], invitation.Roles);
        Assert.Equal(InvitationStatus.Expired, invitation.StatusAt(Now.AddDays(7)));
    }

    [Fact]
    public void Accept_is_single_use_and_not_allowed_after_expiry_or_revocation()
    {
        var accepted = Create();
        accepted.Accept(Guid.NewGuid(), Now.AddHours(1));
        Assert.Equal(InvitationStatus.Accepted, accepted.StatusAt(Now.AddHours(2)));
        Assert.Throws<BusinessRuleException>(() => accepted.Accept(Guid.NewGuid(), Now.AddHours(2)));
        Assert.Throws<BusinessRuleException>(() => accepted.Revoke(Now.AddHours(2)));

        var expired = Create();
        Assert.Throws<BusinessRuleException>(() => expired.Accept(Guid.NewGuid(), Now.AddDays(8)));

        var revoked = Create();
        revoked.Revoke(Now.AddHours(1));
        Assert.Equal(InvitationStatus.Revoked, revoked.StatusAt(Now.AddHours(1)));
        Assert.Throws<BusinessRuleException>(() => revoked.Accept(Guid.NewGuid(), Now.AddHours(2)));
    }

    [Fact]
    public void Invitation_requires_roles_and_a_future_expiry()
    {
        Assert.Throws<ArgumentException>(() => new OrganizationInvitation(Guid.NewGuid(), "a@b.test", "Nome", [], new string('A', 64), Guid.NewGuid(), Now, Now.AddDays(1)));
        Assert.Throws<ArgumentException>(() => new OrganizationInvitation(Guid.NewGuid(), "a@b.test", "Nome", [OrganizationRole.Receptionist], new string('A', 64), Guid.NewGuid(), Now, Now));
    }
}
