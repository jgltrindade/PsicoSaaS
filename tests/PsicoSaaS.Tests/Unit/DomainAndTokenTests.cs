using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Infrastructure.Identity;

namespace PsicoSaaS.Tests.Unit;

public sealed class OrganizationMembershipTests
{
    private static readonly DateTime Now = new(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Membership_requires_at_least_one_role()
    {
        Assert.Throws<ArgumentException>(() => new OrganizationMembership(Guid.NewGuid(), Guid.NewGuid(), [], Now));
    }

    [Fact]
    public void Membership_ignores_duplicate_roles_and_keeps_organization_in_roles()
    {
        var organizationId = Guid.NewGuid();
        var membership = new OrganizationMembership(
            organizationId,
            Guid.NewGuid(),
            [OrganizationRole.Owner, OrganizationRole.Psychologist, OrganizationRole.Owner],
            Now);

        Assert.Equal(2, membership.Roles.Count);
        Assert.All(membership.Roles, r => Assert.Equal(organizationId, r.OrganizationId));
        Assert.All(membership.Roles, r => Assert.Equal(membership.Id, r.MembershipId));
        Assert.True(membership.HasRole(OrganizationRole.Psychologist));
        Assert.False(membership.HasRole(OrganizationRole.Financial));
    }

    [Fact]
    public void Membership_rejects_empty_identifiers()
    {
        Assert.Throws<ArgumentException>(() => new OrganizationMembership(Guid.Empty, Guid.NewGuid(), [OrganizationRole.Owner], Now));
        Assert.Throws<ArgumentException>(() => new OrganizationMembership(Guid.NewGuid(), Guid.Empty, [OrganizationRole.Owner], Now));
    }
}

public sealed class TokenServiceTests
{
    [Fact]
    public void Refresh_tokens_are_random_and_only_hash_is_derived()
    {
        var first = TokenService.GenerateRefreshToken();
        var second = TokenService.GenerateRefreshToken();

        Assert.NotEqual(first, second);
        Assert.True(first.Length >= 80);

        var hash = TokenService.HashRefreshToken(first);
        Assert.Equal(RefreshToken.TokenHashLength, hash.Length);
        Assert.Equal(hash, TokenService.HashRefreshToken(first));
        Assert.DoesNotContain(first, hash, StringComparison.Ordinal);
    }

    [Fact]
    public void Access_token_carries_organization_and_membership_but_no_roles()
    {
        var options = Options.Create(new JwtOptions { SigningKey = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i + 1)).ToArray()) });
        var service = new TokenService(options, TimeProvider.System);
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "teste@demo.psicosaas.test", FullName = "Pessoa Teste" };
        var organizationId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();

        var sessionId = Guid.NewGuid();

        var (token, expiresAt) = service.CreateAccessToken(user, organizationId, membershipId, sessionId);
        var jwt = new JsonWebToken(token);

        Assert.Equal(user.Id.ToString(), jwt.Subject);
        Assert.Equal(organizationId.ToString(), jwt.GetClaim(AppClaimTypes.OrganizationId).Value);
        Assert.Equal(membershipId.ToString(), jwt.GetClaim(AppClaimTypes.MembershipId).Value);
        Assert.Equal(sessionId.ToString(), jwt.GetClaim(AppClaimTypes.SessionId).Value);
        Assert.False(jwt.TryGetClaim(AppClaimTypes.Role, out _));
        Assert.InRange(expiresAt, DateTime.UtcNow.AddMinutes(14), DateTime.UtcNow.AddMinutes(16));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("curta")]
    [InlineData("c2hvcnQta2V5")]
    public void Signing_key_must_be_base64_with_at_least_256_bits(string? key)
    {
        Assert.False(JwtOptions.TryDecodeSigningKey(key, out _));
    }
}
