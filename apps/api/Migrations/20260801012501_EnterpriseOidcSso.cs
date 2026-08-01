using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Switchyard.Api.Migrations
{
    /// <inheritdoc />
    public partial class EnterpriseOidcSso : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "PasswordLoginDisabled",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AuthenticationMethod",
                table: "Sessions",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "password");

            migrationBuilder.AddColumn<Guid>(
                name: "OidcProviderId",
                table: "Sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EnterpriseOidcProviders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Issuer = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ClientId = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ClientSecretCiphertext = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    TokenEndpointAuthMethod = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AllowedDomainsJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    AccessMode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AutoProvision = table.Column<bool>(type: "boolean", nullable: false),
                    DefaultRole = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    RoleClaim = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AdminClaimValuesJson = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    DeveloperClaimValuesJson = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    BreakGlassEmailsJson = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnterpriseOidcProviders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EnterpriseOidcProviders_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EnterpriseOidcProviders_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OidcIdentities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OidcProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                    Subject = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastLoginAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OidcIdentities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OidcIdentities_EnterpriseOidcProviders_OidcProviderId",
                        column: x => x.OidcProviderId,
                        principalTable: "EnterpriseOidcProviders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OidcIdentities_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OidcLoginStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OidcProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                    StateHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NonceHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CodeVerifierCiphertext = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    RedirectUri = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OidcLoginStates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OidcLoginStates_EnterpriseOidcProviders_OidcProviderId",
                        column: x => x.OidcProviderId,
                        principalTable: "EnterpriseOidcProviders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EnterpriseOidcProviders_CreatedByUserId",
                table: "EnterpriseOidcProviders",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_EnterpriseOidcProviders_Issuer",
                table: "EnterpriseOidcProviders",
                column: "Issuer");

            migrationBuilder.CreateIndex(
                name: "IX_EnterpriseOidcProviders_OrganizationId",
                table: "EnterpriseOidcProviders",
                column: "OrganizationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OidcIdentities_OidcProviderId_Subject",
                table: "OidcIdentities",
                columns: new[] { "OidcProviderId", "Subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OidcIdentities_OidcProviderId_UserId",
                table: "OidcIdentities",
                columns: new[] { "OidcProviderId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OidcIdentities_UserId",
                table: "OidcIdentities",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_OidcLoginStates_OidcProviderId_ExpiresAt",
                table: "OidcLoginStates",
                columns: new[] { "OidcProviderId", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OidcLoginStates_StateHash",
                table: "OidcLoginStates",
                column: "StateHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OidcIdentities");

            migrationBuilder.DropTable(
                name: "OidcLoginStates");

            migrationBuilder.DropTable(
                name: "EnterpriseOidcProviders");

            migrationBuilder.DropColumn(
                name: "PasswordLoginDisabled",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AuthenticationMethod",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "OidcProviderId",
                table: "Sessions");
        }
    }
}
