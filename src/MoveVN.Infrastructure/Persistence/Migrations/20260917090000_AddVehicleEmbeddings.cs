using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using MoveVN.Infrastructure.Persistence;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(AppDbContext))]
    [Migration("20260917090000_AddVehicleEmbeddings")]
    public partial class AddVehicleEmbeddings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"CREATE EXTENSION IF NOT EXISTS vector;");

            migrationBuilder.Sql(@"
CREATE TABLE IF NOT EXISTS vehicle_embeddings (
    id BIGSERIAL PRIMARY KEY,
    vehicle_id BIGINT NOT NULL REFERENCES ""Vehicles"" (id) ON DELETE CASCADE,
    embedding_model TEXT NOT NULL,
    embedding_dimension INTEGER NOT NULL,
    embedding_text TEXT NOT NULL,
    embedding VECTOR(768) NOT NULL,
    content_hash TEXT NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_vehicle_embeddings_vehicle_model UNIQUE (vehicle_id, embedding_model)
);");

            migrationBuilder.Sql(@"
CREATE INDEX IF NOT EXISTS ix_vehicle_embeddings_embedding_cosine
ON vehicle_embeddings
USING ivfflat (embedding vector_cosine_ops)
WITH (lists = 100);");

            migrationBuilder.Sql(@"
CREATE INDEX IF NOT EXISTS ix_vehicle_embeddings_vehicle_id
ON vehicle_embeddings (vehicle_id);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"DROP TABLE IF EXISTS vehicle_embeddings;");
        }
    }
}
