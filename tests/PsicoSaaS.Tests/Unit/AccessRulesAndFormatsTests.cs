using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Tests.Unit;

public sealed class BrazilianFormatsTests
{
    [Theory]
    [InlineData("529.982.247-25", "52998224725")]
    [InlineData("52998224725", "52998224725")]
    [InlineData("111.444.777-35", "11144477735")]
    public void Valid_cpf_is_normalized_to_digits(string input, string expected)
    {
        Assert.True(BrazilianFormats.TryNormalizeCpf(input, out var cpf));
        Assert.Equal(expected, cpf);
    }

    [Theory]
    [InlineData("529.982.247-26")]
    [InlineData("111.111.111-11")]
    [InlineData("1234567890")]
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_cpf_is_rejected(string? input)
    {
        Assert.False(BrazilianFormats.TryNormalizeCpf(input, out _));
    }

    [Theory]
    [InlineData("(11) 98765-4321", "11987654321")]
    [InlineData("+55 11 98765-4321", "11987654321")]
    [InlineData("21 3456-7890", "2134567890")]
    public void Valid_phone_is_normalized_to_area_code_and_number(string input, string expected)
    {
        Assert.True(BrazilianFormats.TryNormalizePhone(input, out var phone));
        Assert.Equal(expected, phone);
    }

    [Theory]
    [InlineData("98765-4321")]
    [InlineData("(01) 98765-4321")]
    [InlineData("123")]
    [InlineData(null)]
    public void Invalid_phone_is_rejected(string? input)
    {
        Assert.False(BrazilianFormats.TryNormalizePhone(input, out _));
    }
}

public sealed class AccessRulesTests
{
    private static TenantInfo Tenant(params OrganizationRole[] roles) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), roles.ToHashSet());

    [Theory]
    [InlineData(OrganizationRole.Owner, true)]
    [InlineData(OrganizationRole.ClinicAdmin, true)]
    [InlineData(OrganizationRole.Receptionist, true)]
    [InlineData(OrganizationRole.Financial, true)]
    [InlineData(OrganizationRole.Psychologist, false)]
    public void Only_administrative_roles_see_all_patients(OrganizationRole role, bool expected)
    {
        Assert.Equal(expected, AccessRules.CanViewAllPatients(Tenant(role)));
    }

    [Fact]
    public void Financial_cannot_create_or_edit_patients()
    {
        var financial = Tenant(OrganizationRole.Financial);

        Assert.False(AccessRules.CanCreatePatients(financial));
        Assert.False(AccessRules.CanEditPatient(financial, isAssignedToCurrentUser: true));
        Assert.False(AccessRules.CanManagePatientAssignments(financial));
    }

    [Fact]
    public void Psychologist_edits_only_assigned_patients_and_does_not_manage_assignments()
    {
        var psychologist = Tenant(OrganizationRole.Psychologist);

        Assert.True(AccessRules.CanEditPatient(psychologist, isAssignedToCurrentUser: true));
        Assert.False(AccessRules.CanEditPatient(psychologist, isAssignedToCurrentUser: false));
        Assert.False(AccessRules.CanManagePatientAssignments(psychologist));
    }

    [Fact]
    public void Roles_are_combined_for_members_with_multiple_roles()
    {
        var ownerPsychologist = Tenant(OrganizationRole.Owner, OrganizationRole.Psychologist);

        Assert.True(AccessRules.CanViewAllPatients(ownerPsychologist));
        Assert.True(AccessRules.CanEditPatient(ownerPsychologist, isAssignedToCurrentUser: false));
    }

    [Fact]
    public void Only_owner_can_grant_owner_role()
    {
        Assert.False(AccessRules.CanGrantRole(Tenant(OrganizationRole.ClinicAdmin), OrganizationRole.Owner));
        Assert.True(AccessRules.CanGrantRole(Tenant(OrganizationRole.ClinicAdmin), OrganizationRole.Psychologist));
        Assert.True(AccessRules.CanGrantRole(Tenant(OrganizationRole.Owner), OrganizationRole.Owner));
        Assert.False(AccessRules.CanGrantRole(Tenant(OrganizationRole.Receptionist), OrganizationRole.Financial));
    }

    [Fact]
    public void Membership_SetRoles_applies_only_the_difference()
    {
        var membership = new OrganizationMembership(Guid.NewGuid(), Guid.NewGuid(), [OrganizationRole.Owner, OrganizationRole.Psychologist], DateTime.UtcNow);
        var psychologistRole = membership.Roles.Single(r => r.Role == OrganizationRole.Psychologist);

        membership.SetRoles([OrganizationRole.Psychologist, OrganizationRole.ClinicAdmin]);

        Assert.Equal([OrganizationRole.ClinicAdmin, OrganizationRole.Psychologist], membership.Roles.Select(r => r.Role).Order());
        Assert.Same(psychologistRole, membership.Roles.Single(r => r.Role == OrganizationRole.Psychologist));
        Assert.Throws<ArgumentException>(() => membership.SetRoles([]));
    }
}
