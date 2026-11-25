using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AccessFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAppointmentExclusionConstraint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql(
                """
                ALTER TABLE "Appointments"
                ADD CONSTRAINT "EX_Appointments_Provider_Time"
                EXCLUDE USING gist (
                    "ProviderId" WITH =,
                    tstzrange("StartsAtUtc", "EndsAtUtc", '[)') WITH &&
                )
                WHERE ("Status" <> 'Cancelled');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "Appointments"
                DROP CONSTRAINT IF EXISTS "EX_Appointments_Provider_Time";
                """);
        }
    }
}
