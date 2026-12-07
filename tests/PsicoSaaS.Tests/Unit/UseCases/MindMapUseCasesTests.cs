using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.MindMaps;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Tests.Unit.UseCases;

/// <summary>Mapa mental (ADR-029): regras de acesso, validação, versão e criptografia sem banco.</summary>
public sealed class MindMapUseCasesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid PatientId = Guid.NewGuid();
    private static readonly Guid PsychologistId = Guid.NewGuid();

    private readonly FakeStore _store = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeAudit _audit = new();
    private readonly FakeProtector _protector = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MindMapUseCases UseCases(Guid? userId = null, params OrganizationRole[] roles) =>
        new(_store, _store, _store, _protector, _unitOfWork,
            new FakeTenant(OrganizationId, userId ?? PsychologistId, roles.Length > 0 ? roles : [OrganizationRole.Psychologist]),
            _audit, new FixedClock(Now));

    private static MindMapNodeDto Note(string id, string title, double x = 0, double y = 0) =>
        new(id, MindMapNodeKinds.Note, x, y, title, null, "yellow", null, null, null);

    private static SaveMindMapRequest Request(int version, IReadOnlyList<MindMapNodeDto> nodes, IReadOnlyList<MindMapEdgeDto>? edges = null) =>
        new() { Version = version, Nodes = nodes, Edges = edges ?? [] };

    public MindMapUseCasesTests() => _store.Assigned.Add((PatientId, PsychologistId));

    [Theory]
    [InlineData(OrganizationRole.Owner)]
    [InlineData(OrganizationRole.ClinicAdmin)]
    [InlineData(OrganizationRole.Receptionist)]
    [InlineData(OrganizationRole.Financial)]
    public async Task Administrative_roles_never_reach_the_map(OrganizationRole role)
    {
        var useCases = UseCases(roles: role);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.GetAsync(PatientId, Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.SaveAsync(PatientId, Request(0, [Note("a", "Sono")]), Ct));
        Assert.Empty(_audit.Actions);
    }

    [Fact]
    public async Task Psychologist_without_assignment_gets_not_found()
    {
        var useCases = UseCases(Guid.NewGuid());
        await Assert.ThrowsAsync<NotFoundException>(() => useCases.GetAsync(PatientId, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => useCases.GetMaterialAsync(PatientId, Ct));
    }

    [Fact]
    public async Task Empty_map_then_create_and_update_with_versions_and_encryption()
    {
        var useCases = UseCases();
        var empty = await useCases.GetAsync(PatientId, Ct);
        Assert.Equal((0, 0), (empty.Version, empty.Nodes.Count));

        var created = await useCases.SaveAsync(PatientId, Request(0,
            [new("f", MindMapNodeKinds.Focus, 0, 0, "Rotina e trabalho", null, null, null, null, null), Note("n1", "Sono", 200, -80)],
            [new MindMapEdgeDto("e1", "f", "n1", null)]), Ct);
        Assert.Equal(1, created.Version);
        Assert.Equal(["f", "n1"], created.Nodes.Select(n => n.Id));
        Assert.Equal("Ana", created.UpdatedByName);

        var stored = _store.Map!;
        Assert.StartsWith("PROT:", stored.ContentProtected, StringComparison.Ordinal);
        Assert.DoesNotContain("Sono", stored.ContentProtected, StringComparison.Ordinal);

        var updated = await useCases.SaveAsync(PatientId, Request(1, [Note("n1", "Sono melhorou", 220, -60)]), Ct);
        Assert.Equal(2, updated.Version);
        Assert.Single(updated.Nodes);
        Assert.Equal(["clinical.mindmap.viewed", "clinical.mindmap.updated", "clinical.mindmap.updated"], _audit.Actions);
    }

    [Fact]
    public async Task Saving_from_an_old_version_is_a_conflict()
    {
        var useCases = UseCases();
        await useCases.SaveAsync(PatientId, Request(0, [Note("a", "Primeira")]), Ct);
        await useCases.SaveAsync(PatientId, Request(1, [Note("a", "Segunda")]), Ct);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => useCases.SaveAsync(PatientId, Request(1, [Note("a", "Atrasada")]), Ct));
        Assert.Equal(2, _store.Map!.Version);

        // Mapa que ainda não existe só pode ser criado a partir da versão 0.
        var otherPatient = Guid.NewGuid();
        _store.Assigned.Add((otherPatient, PsychologistId));
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => useCases.SaveAsync(otherPatient, Request(3, [Note("a", "x")]), Ct));
    }

    [Fact]
    public async Task Attachments_must_belong_to_the_patient()
    {
        var audioId = Guid.NewGuid();
        var recordId = Guid.NewGuid();
        _store.References = new MindMapReferences(new HashSet<Guid> { audioId }, new HashSet<Guid> { recordId }, new HashSet<Guid>());
        var useCases = UseCases();

        await useCases.SaveAsync(PatientId, Request(0,
        [
            new("a", MindMapNodeKinds.Audio, 0, 0, null, null, null, audioId, null, null),
            new("t", MindMapNodeKinds.Excerpt, 0, 100, null, "retomada das caminhadas", null, null, null, recordId),
        ]), Ct);

        await AssertCodeAsync("mindmap.attachment-invalid", () => useCases.SaveAsync(PatientId,
            Request(1, [new("a", MindMapNodeKinds.Audio, 0, 0, null, null, null, Guid.NewGuid(), null, null)]), Ct));
        await AssertCodeAsync("mindmap.attachment-invalid", () => useCases.SaveAsync(PatientId,
            Request(1, [new("i", MindMapNodeKinds.Image, 0, 0, null, null, null, null, Guid.NewGuid(), null)]), Ct));
        await AssertCodeAsync("mindmap.attachment-invalid", () => useCases.SaveAsync(PatientId,
            Request(1, [new("t", MindMapNodeKinds.Excerpt, 0, 0, null, "texto", null, null, null, Guid.NewGuid())]), Ct));
    }

    [Theory]
    [InlineData("mindmap.node-kind")]
    [InlineData("mindmap.edge-invalid")]
    [InlineData("mindmap.duplicate-edge")]
    [InlineData("mindmap.duplicate-node")]
    [InlineData("mindmap.id-invalid")]
    [InlineData("mindmap.node-color")]
    [InlineData("mindmap.note-empty")]
    [InlineData("mindmap.node-position")]
    public async Task Malformed_documents_are_rejected(string code)
    {
        var request = code switch
        {
            "mindmap.node-kind" => Request(0, [new("a", "video", 0, 0, "x", null, null, null, null, null)]),
            "mindmap.edge-invalid" => Request(0, [Note("a", "x")], [new MindMapEdgeDto("e", "a", "fantasma", null)]),
            "mindmap.duplicate-edge" => Request(0, [Note("a", "x"), Note("b", "y")], [new MindMapEdgeDto("e1", "a", "b", null), new MindMapEdgeDto("e2", "b", "a", null)]),
            "mindmap.duplicate-node" => Request(0, [Note("a", "x"), Note("a", "y")]),
            "mindmap.id-invalid" => Request(0, [Note("a b<script>", "x")]),
            "mindmap.node-color" => Request(0, [new("a", MindMapNodeKinds.Note, 0, 0, "x", null, "#ff0000", null, null, null)]),
            "mindmap.note-empty" => Request(0, [new("a", MindMapNodeKinds.Note, 0, 0, " ", null, null, null, null, null)]),
            _ => Request(0, [Note("a", "x", double.PositiveInfinity)]),
        };

        await AssertCodeAsync(code, () => UseCases().SaveAsync(PatientId, request, Ct));
        Assert.Null(_store.Map);
    }

    [Fact]
    public async Task Image_is_stored_encrypted_and_read_back_only_by_assigned_psychologist()
    {
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        var image = await UseCases().UploadImageAsync(PatientId, new MindMapImageUpload(bytes, "image/png"), Ct);

        Assert.NotEqual(bytes, _store.Images.Single().ContentProtected);
        Assert.Equal(bytes, (await UseCases().ReadImageAsync(image.Id, Ct)).Content);
        await Assert.ThrowsAsync<NotFoundException>(() => UseCases(Guid.NewGuid()).ReadImageAsync(image.Id, Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => UseCases(roles: OrganizationRole.Receptionist).ReadImageAsync(image.Id, Ct));
        await AssertCodeAsync("mindmap.image-size", () => UseCases().UploadImageAsync(PatientId, new MindMapImageUpload(new byte[MindMapLimits.MaxImageBytes + 1], "image/png"), Ct));
        Assert.Contains("clinical.mindmap.image-uploaded", _audit.Actions);
        Assert.Contains("clinical.mindmap.image-viewed", _audit.Actions);
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }, "image/png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50 }, "image/webp")]
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67 }, null)]
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46 }, null)]
    public void Image_type_comes_from_the_content_signature(byte[] header, string? expected) =>
        Assert.Equal(expected, MindMapImageValidator.DetectContentType(header));

    private static async Task AssertCodeAsync(string code, Func<Task> action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<BusinessRuleException>(action)).Code);

    private sealed class FakeStore : IMindMapRepository, IMindMapQueries, IPatientClinicalAccess
    {
        public HashSet<(Guid Patient, Guid User)> Assigned { get; } = [];

        public PatientMindMap? Map { get; private set; }

        public List<MindMapImage> Images { get; } = [];

        public MindMapReferences References { get; set; } = new(new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());

        public Task<bool> IsAssignedAsync(Guid patientId, Guid professionalUserId, CancellationToken cancellationToken) =>
            Task.FromResult(Assigned.Contains((patientId, professionalUserId)));

        public Task<PatientMindMap?> FindByPatientAsync(Guid patientId, CancellationToken cancellationToken) =>
            Task.FromResult(Map?.PatientId == patientId ? Map : null);

        public void Add(PatientMindMap map) => Map = map;

        public void AddImage(MindMapImage image) => Images.Add(image);

        public Task<MindMapImage?> FindImageAsync(Guid imageId, CancellationToken cancellationToken) =>
            Task.FromResult(Images.SingleOrDefault(i => i.Id == imageId));

        public Task<MindMapMaterialDto> GetMaterialAsync(Guid patientId, CancellationToken cancellationToken) =>
            Task.FromResult(new MindMapMaterialDto([], [], []));

        public Task<MindMapReferences> GetReferencesAsync(Guid patientId, CancellationToken cancellationToken) =>
            Task.FromResult(References with { ImageIds = Images.Select(i => i.Id).Concat(References.ImageIds).ToHashSet() });

        public Task<string?> GetUserNameAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult<string?>("Ana");
    }

    /// <summary>Proteção reversível e reconhecível (o teste real de criptografia fica na integração).</summary>
    private sealed class FakeProtector : IClinicalDataProtector
    {
        public string ProtectText(string value) => "PROT:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));

        public string UnprotectText(string protectedValue) => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(protectedValue[5..]));

        public byte[] ProtectBytes(byte[] value) => [.. value.Reverse()];

        public byte[] UnprotectBytes(byte[] protectedValue) => [.. protectedValue.Reverse()];

        public byte[] ProtectAttachment(byte[] value) => [0xAA, .. value.Reverse()];

        public byte[] UnprotectAttachment(byte[] protectedValue) => [.. protectedValue.Skip(1).Reverse()];
    }
}
