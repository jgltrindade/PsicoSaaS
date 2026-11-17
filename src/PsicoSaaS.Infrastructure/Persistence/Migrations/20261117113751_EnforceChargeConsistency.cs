using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PsicoSaaS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EnforceChargeConsistency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Dados anteriores à regra: cobrança pendente e sem pagamento de consulta já cancelada é cancelada
            // (histórico preservado com o motivo). Cobranças com pagamento ficam como estão, para o financeiro.
            migrationBuilder.Sql(
                "UPDATE `Charges` c JOIN `Appointments` a ON a.`Id` = c.`AppointmentId` " +
                "SET c.`Status` = 'Cancelled', " +
                "c.`StatusReason` = 'Cancelada automaticamente na atualização: a consulta já estava cancelada.', " +
                "c.`UpdatedAtUtc` = UTC_TIMESTAMP(6) " +
                "WHERE a.`Status` = 'Cancelled' AND c.`Status` = 'Pending' AND c.`PaidAmount` = 0;");

            migrationBuilder.AddColumn<Guid>(
                name: "ActiveAppointmentId",
                table: "Charges",
                type: "char(36)",
                nullable: true,
                computedColumnSql: "(case when `Status` <> 'Cancelled' then `AppointmentId` else NULL end)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "UX_Charges_OrganizationId_ActiveAppointmentId",
                table: "Charges",
                columns: new[] { "OrganizationId", "ActiveAppointmentId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Charges_OrganizationId_ActiveAppointmentId",
                table: "Charges");

            migrationBuilder.DropColumn(
                name: "ActiveAppointmentId",
                table: "Charges");
        }
    }
}
