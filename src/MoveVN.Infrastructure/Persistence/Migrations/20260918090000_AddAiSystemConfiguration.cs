using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MoveVN.Infrastructure.Persistence;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260918090000_AddAiSystemConfiguration")]
    public partial class AddAiSystemConfiguration : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
CREATE TABLE IF NOT EXISTS ai_providers (
    id BIGSERIAL PRIMARY KEY,
    code VARCHAR(50) NOT NULL UNIQUE,
    name VARCHAR(100) NOT NULL,
    base_url TEXT NULL,
    is_enabled BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS ai_tasks (
    id BIGSERIAL PRIMARY KEY,
    code VARCHAR(80) NOT NULL UNIQUE,
    name VARCHAR(150) NOT NULL,
    description TEXT NULL,
    task_type VARCHAR(50) NOT NULL,
    is_enabled BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS ai_provider_keys (
    id BIGSERIAL PRIMARY KEY,
    provider_id BIGINT NOT NULL REFERENCES ai_providers(id) ON DELETE CASCADE,
    name VARCHAR(100) NOT NULL,
    api_key_encrypted TEXT NOT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    priority INTEGER NOT NULL DEFAULT 100,
    daily_limit INTEGER NULL,
    monthly_limit INTEGER NULL,
    last_test_status TEXT NULL,
    last_test_message TEXT NULL,
    last_tested_at TIMESTAMPTZ NULL,
    created_by TEXT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_ai_provider_keys_provider_name UNIQUE(provider_id, name)
);

CREATE TABLE IF NOT EXISTS ai_models (
    id BIGSERIAL PRIMARY KEY,
    provider_id BIGINT NOT NULL REFERENCES ai_providers(id) ON DELETE CASCADE,
    model_code VARCHAR(150) NOT NULL,
    display_name VARCHAR(150) NOT NULL,
    model_type VARCHAR(50) NOT NULL,
    context_window INTEGER NULL,
    max_output_tokens INTEGER NULL,
    supports_json BOOLEAN NOT NULL DEFAULT FALSE,
    supports_streaming BOOLEAN NOT NULL DEFAULT FALSE,
    supports_tools BOOLEAN NOT NULL DEFAULT FALSE,
    is_enabled BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_ai_models_provider_code UNIQUE(provider_id, model_code)
);

CREATE TABLE IF NOT EXISTS ai_prompt_templates (
    id BIGSERIAL PRIMARY KEY,
    task_id BIGINT NOT NULL REFERENCES ai_tasks(id) ON DELETE CASCADE,
    name TEXT NOT NULL,
    version INTEGER NOT NULL DEFAULT 1,
    system_prompt TEXT NULL,
    user_prompt_template TEXT NULL,
    output_schema TEXT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_by TEXT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_ai_prompt_templates_task_name_version UNIQUE(task_id, name, version)
);

CREATE TABLE IF NOT EXISTS ai_task_configs (
    id BIGSERIAL PRIMARY KEY,
    task_id BIGINT NOT NULL REFERENCES ai_tasks(id) ON DELETE CASCADE,
    provider_id BIGINT NOT NULL REFERENCES ai_providers(id) ON DELETE RESTRICT,
    model_id BIGINT NOT NULL REFERENCES ai_models(id) ON DELETE RESTRICT,
    provider_key_id BIGINT NULL REFERENCES ai_provider_keys(id) ON DELETE SET NULL,
    prompt_template_id BIGINT NULL REFERENCES ai_prompt_templates(id) ON DELETE SET NULL,
    temperature NUMERIC(5,2) NOT NULL DEFAULT 0,
    top_p NUMERIC(5,2) NOT NULL DEFAULT 1,
    top_k INTEGER NULL,
    max_tokens INTEGER NULL,
    stop_sequences TEXT NULL,
    response_format VARCHAR(50) NOT NULL DEFAULT 'json_object',
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    priority INTEGER NOT NULL DEFAULT 100,
    fallback_order INTEGER NOT NULL DEFAULT 1,
    timeout_seconds INTEGER NOT NULL DEFAULT 30,
    created_by TEXT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_ai_task_configs_task_active_priority ON ai_task_configs(task_id, is_active, priority);
");

            migrationBuilder.Sql(@"
INSERT INTO ai_providers(code, name, base_url)
VALUES
('groq', 'Groq', 'https://api.groq.com/openai/v1'),
('gemini', 'Google Gemini', 'https://generativelanguage.googleapis.com/v1beta'),
('openrouter', 'OpenRouter', 'https://openrouter.ai/api/v1')
ON CONFLICT (code) DO NOTHING;

INSERT INTO ai_tasks(code, name, description, task_type)
VALUES
('embedding', 'Embedding', 'Create vector embeddings for vehicle search.', 'embedding'),
('query_parser', 'Query parser', 'Parse natural language search into structured filters.', 'parser'),
('vehicle_reranker', 'Vehicle reranker', 'Rerank candidate vehicles and generate reasons.', 'rerank'),
('vehicle_chatbot', 'Vehicle chatbot', 'Conversational assistant for vehicle rental.', 'chat'),
('vehicle_description_generator', 'Vehicle description generator', 'Generate owner-facing vehicle descriptions.', 'generation')
ON CONFLICT (code) DO NOTHING;
");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TABLE IF EXISTS ai_task_configs;
DROP TABLE IF EXISTS ai_prompt_templates;
DROP TABLE IF EXISTS ai_models;
DROP TABLE IF EXISTS ai_provider_keys;
DROP TABLE IF EXISTS ai_tasks;
DROP TABLE IF EXISTS ai_providers;
");
        }
    }
}
