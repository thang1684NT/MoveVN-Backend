using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MoveVN.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20260929120000_AddAssistantPolicyIndex")]
public sealed class AddAssistantPolicyIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE assistant_policy_chunks (
            page_id integer NOT NULL, version integer NOT NULL, chunk_no integer NOT NULL,
            content_hash text NOT NULL, excerpt text NOT NULL, embedding_model text NOT NULL,
            embedding_dimension integer NOT NULL, embedding vector NOT NULL,
            PRIMARY KEY (page_id, embedding_model, chunk_no)
        );
        CREATE INDEX ix_assistant_policy_model ON assistant_policy_chunks (embedding_model, embedding_dimension);
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("assistant_policy_chunks");
}
