using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PsicoSaaS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPatientsAndAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Patients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "char(36)", nullable: false),
                    FullName = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    BirthDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Phone = table.Column<string>(type: "varchar(11)", maxLength: 11, nullable: false),
                    Email = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    Cpf = table.Column<string>(type: "char(11)", fixedLength: true, maxLength: 11, nullable: true),
                    EmergencyContactName = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    EmergencyContactPhone = table.Column<string>(type: "varchar(11)", maxLength: 11, nullable: true),
                    AdministrativeNotes = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Patients", x => x.Id);
                    table.UniqueConstraint("AK_Patients_OrganizationId_Id", x => new { x.OrganizationId, x.Id });
                    table.ForeignKey(
                        name: "FK_Patients_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PatientProfessionalAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "char(36)", nullable: false),
                    PatientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ProfessionalUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    AssignedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatientProfessionalAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PatientProfessionalAssignments_OrganizationMemberships_Organ~",
                        columns: x => new { x.OrganizationId, x.ProfessionalUserId },
                        principalTable: "OrganizationMemberships",
                        principalColumns: new[] { "OrganizationId", "UserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PatientProfessionalAssignments_Patients_OrganizationId_Patie~",
                        columns: x => new { x.OrganizationId, x.PatientId },
                        principalTable: "Patients",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_PatientProfessionalAssignments_OrganizationId_PatientId_Prof~",
                table: "PatientProfessionalAssignments",
                columns: new[] { "OrganizationId", "PatientId", "ProfessionalUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PatientProfessionalAssignments_OrganizationId_ProfessionalUs~",
                table: "PatientProfessionalAssignments",
                columns: new[] { "OrganizationId", "ProfessionalUserId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Patients_OrganizationId_Cpf",
                table: "Patients",
                columns: new[] { "OrganizationId", "Cpf" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Patients_OrganizationId_FullName",
                table: "Patients",
                columns: new[] { "OrganizationId", "FullName" });

            migrationBuilder.CreateIndex(
                name: "IX_Patients_OrganizationId_Phone",
                table: "Patients",
                columns: new[] { "OrganizationId", "Phone" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PatientProfessionalAssignments");

            migrationBuilder.DropTable(
                name: "Patients");
        }
    }
}
