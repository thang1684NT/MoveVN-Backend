using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoveVN.Infrastructure.Persistence.Migrations;

public partial class AddAssistantConversations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Earlier AI migrations use SQL without updating the snapshot. Do not recreate their tables.
        migrationBuilder.Sql("""
            CREATE TABLE assistant_conversations (
                id uuid CONSTRAINT "PK_assistant_conversations" PRIMARY KEY,
                user_id bigint NOT NULL CONSTRAINT "FK_assistant_conversations_Users_user_id" REFERENCES "Users"(id) ON DELETE RESTRICT,
                status text NOT NULL,
                ticket_id bigint CONSTRAINT "FK_assistant_conversations_SupportTickets_ticket_id" REFERENCES "SupportTickets"(id) ON DELETE RESTRICT,
                created_at timestamptz NOT NULL
            );
            CREATE UNIQUE INDEX "IX_assistant_conversations_ticket_id" ON assistant_conversations(ticket_id);
            CREATE INDEX "IX_assistant_conversations_user_id_created_at" ON assistant_conversations(user_id, created_at);
            CREATE TABLE assistant_messages (
                id uuid CONSTRAINT "PK_assistant_messages" PRIMARY KEY,
                conversation_id uuid NOT NULL CONSTRAINT "FK_assistant_messages_assistant_conversations_conversation_id" REFERENCES assistant_conversations(id) ON DELETE CASCADE,
                client_message_id uuid NOT NULL,
                content text NOT NULL,
                status text NOT NULL,
                result_json text,
                error_code text,
                attempt_id uuid,
                lease_until timestamptz,
                ticket_message_id bigint CONSTRAINT "FK_assistant_messages_TicketMessages_ticket_message_id" REFERENCES "TicketMessages"(id) ON DELETE RESTRICT,
                helpful boolean,
                created_at timestamptz NOT NULL,
                completed_at timestamptz
            );
            CREATE UNIQUE INDEX "IX_assistant_messages_conversation_id_client_message_id" ON assistant_messages(conversation_id, client_message_id);
            CREATE INDEX "IX_assistant_messages_status_lease_until" ON assistant_messages(status, lease_until);
            CREATE INDEX "IX_assistant_messages_ticket_message_id" ON assistant_messages(ticket_message_id);
            CREATE TABLE assistant_notifications (
                id uuid CONSTRAINT "PK_assistant_notifications" PRIMARY KEY,
                payload_json text NOT NULL,
                available_at timestamptz NOT NULL,
                sent_at timestamptz,
                attempt_id uuid,
                attempts integer NOT NULL
            );
            CREATE INDEX "IX_assistant_notifications_sent_at_available_at" ON assistant_notifications(sent_at, available_at);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE assistant_notifications;
        DROP TABLE assistant_messages;
        DROP TABLE assistant_conversations;
        """);
}
